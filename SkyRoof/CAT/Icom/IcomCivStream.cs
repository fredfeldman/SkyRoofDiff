using System.Net;

namespace SkyRoof
{
  // The CI-V stream: sends a command, waits for the reply. Ported from NineTether
  public class IcomCivStream(IPEndPoint remoteEndPoint, uint localId, IcomLog log) : IcomStream(remoteEndPoint, localId, log)
  {
    private const int HandshakeTimeout = 5000;
    private const int OpenPeriod = 100;

    // no replies for this long: open the stream again, and then give up
    public int ReopenAfter = 2000;
    public int LostAfter = 10_000;

    // the radio may be set to another address
    private byte RadioAddress = CivFrame.Radio;
    private bool AnyAddress;

    private readonly SemaphoreSlim OneCommand = new(1, 1);
    private readonly object lockObject = new();
    private readonly List<byte> Buffer = new();
    private TaskCompletionSource<byte[]>? Reply;
    private byte[] Command = [];

    private int CivSequence = -1;
    private volatile bool IsOpen;
    private volatile bool HasData;
    private long LastCommandTime;
    private long UnansweredSince;

    private ushort NextCivSequence() => (ushort)Interlocked.Increment(ref CivSequence);

    public async Task OpenAsync(CancellationToken token)
    {
      await HandshakeAsync(HandshakeTimeout, token).ConfigureAwait(false);
      IsOpen = true;

      // the radio often misses the first request
      AddTimer(OpenPeriod, () => { if (!HasData) SendOpenClose(true); }, 0);
      AddTimer(500, CheckReplies);
    }

    private void SendOpenClose(bool open)
    {
      SendNumbered(IcomPacket.BuildOpenClose(LocalId, RemoteId, NextCivSequence(), open));
    }

    // Asks for the model of the radio, which is its default address, and finds the address that it is set to.
    // Returns null if the radio does not reply
    public async Task<byte?> FindRadioAsync(CancellationToken token)
    {
      for (int i = 0; i < 6; i++)
        try
        {
          // all radios reply to address 0
          AnyAddress = i % 2 == 1;
          byte to = AnyAddress ? (byte)0 : CivFrame.Radio;
          var reply = await ExchangeAsync(CivFrame.BuildFor(to, CivFrame.Controller, 0x19, 0x00), 500, token).ConfigureAwait(false);
          var data = CivFrame.GetData(reply);
          if (data.Length == 2) return data[1];
        }
        catch (TimeoutException) { }
        finally { AnyAddress = false; }

      return null;
    }

    public async Task<byte[]> ExchangeAsync(byte[] command, int timeout, CancellationToken token)
    {
      await OneCommand.WaitAsync(token).ConfigureAwait(false);
      try
      {
        if (command[2] == CivFrame.Radio)
        {
          command = (byte[])command.Clone();
          command[2] = RadioAddress;
        }

        var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (lockObject) { Command = command; Reply = reply; }

        long now = Environment.TickCount64;
        Interlocked.Exchange(ref LastCommandTime, now);
        Interlocked.CompareExchange(ref UnansweredSince, now, 0);

        Log.Civ("sent", command);
        SendNumbered(IcomPacket.BuildCivData(LocalId, RemoteId, NextCivSequence(), command));

        // a late reply must not be taken for the reply to the next command
        try { return await reply.Task.WaitAsync(TimeSpan.FromMilliseconds(timeout), token).ConfigureAwait(false); }
        finally { lock (lockObject) Reply = null; }
      }
      finally { OneCommand.Release(); }
    }

    // The control stream may be fine when this one is not. One command without a reply is not an error
    private void CheckReplies()
    {
      long since = Interlocked.Read(ref UnansweredSince);
      long unanswered = since == 0 ? 0 : Interlocked.Read(ref LastCommandTime) - since;

      if (SilenceMs > LostAfter || unanswered > LostAfter) ReportLost(new("The radio does not reply to the CI-V commands"));
      else if (unanswered > ReopenAfter) HasData = false;
    }




    //----------------------------------------------------------------------------------------------
    //                                        receive
    //----------------------------------------------------------------------------------------------
    protected override void OnPacket(IcomPacketType type, ushort sequence, byte[] packet)
    {
      if (type == IcomPacketType.Disconnect)
      {
        ReportLost(new("The radio has closed the CI-V connection"));
        return;
      }

      var data = IcomPacket.ParseCivData(packet);
      if (data.IsEmpty) return;

      HasData = true;
      Interlocked.Exchange(ref UnansweredSince, 0);

      lock (lockObject)
      {
        Buffer.AddRange(data);
        while (CivFrame.Extract(Buffer) is { } frame) ProcessFrame(frame);
      }
    }

    // the radio also sends the changes of its settings that nobody has asked for, they are ignored
    private void ProcessFrame(byte[] frame)
    {
      if (Reply == null || frame[2] != CivFrame.Controller) return;

      bool isReply = frame[4] == Command[4] && (Command.Length <= CivFrame.MinSize || frame.Length > CivFrame.MinSize && frame[5] == Command[5]);
      bool isResult = frame[4] == CivFrame.Ok || frame[4] == CivFrame.Rejected;
      if (!isReply && !isResult) return;

      if (AnyAddress && isReply) RadioAddress = frame[3];
      else if (frame[3] != RadioAddress) return;

      Log.Civ("received", frame);
      Reply.TrySetResult(frame);
      Reply = null;
    }

    protected override void SendGoodbye()
    {
      if (IsOpen) SendOpenClose(false);
    }
  }




  // The audio stream, only from the radio to the computer. Ported from NineTether
  public class IcomAudioStream(IPEndPoint remoteEndPoint, uint localId, IcomLog log) : IcomStream(remoteEndPoint, localId, log)
  {
    private const int HandshakeTimeout = 5000;

    private readonly AudioReorderer Reorderer = new();
    protected override int RetransmitPeriod => 20;

    // raised on a worker thread
    public event Action<float[]>? AudioReceived;

    public Task OpenAsync(CancellationToken token) => HandshakeAsync(HandshakeTimeout, token);

    protected override void OnPacket(IcomPacketType type, ushort sequence, byte[] packet)
    {
      if (type != IcomPacketType.Data) return;

      // the keep-alive packets have no audio, but they are numbered
      var audio = packet.Length > IcomPacket.AudioHeaderSize ? packet[IcomPacket.AudioHeaderSize..] : null;
      foreach (var bytes in Reorderer.Add(sequence, audio)) AudioReceived?.Invoke(ToFloat(bytes));
    }

    public static float[] ToFloat(byte[] bytes)
    {
      var samples = new float[bytes.Length / 2];
      for (int i = 0; i < samples.Length; i++) samples[i] = (short)(bytes[2 * i] | bytes[2 * i + 1] << 8) / 32768f;
      return samples;
    }
  }
}
