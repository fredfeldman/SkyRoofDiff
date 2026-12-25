using System.Net;
using System.Net.Sockets;

namespace SkyRoof
{
  // The connection to the radio: login, CI-V commands and the received audio. CatControl makes new CAT engines when another
  // satellite is selected, but the connection stays open, because it takes seconds to connect
  public class IcomLink : IDisposable
  {
    private const byte SetPttCommand = 0x1C;
    private const int CivTimeout = 1000;

    private readonly IcomNetworkSettings Settings;
    private readonly IcomLog Log;
    private readonly object lockObject = new();
    private IcomControlStream? ControlStream;
    private IcomCivStream? CivStream;
    private IcomAudioStream? AudioStream;
    private bool IsAudioRefused;
    private CancellationTokenSource? Connection;
    private volatile IcomException? LostReason;

    // the radio transmits because we have told it to
    private bool IsKeyed;

    public string Address => $"{Settings.Host}:{Settings.ControlPort}";
    public bool HasAudio { get; }
    public bool IsConnected { get; private set; }

    // raised on a worker thread
    public event Action<float[]>? AudioReceived;

    public IcomLink(IcomNetworkSettings settings, bool hasAudio, IcomLog log)
    {
      Settings = settings;
      HasAudio = hasAudio;
      Log = log;
    }




    //----------------------------------------------------------------------------------------------
    //                                   connect / disconnect
    //----------------------------------------------------------------------------------------------
    // Called on the thread of the CAT engine. Throws IcomException
    public void Connect(CancellationToken token)
    {
      if (IsConnected && LostReason == null) return;
      Disconnect();

      if (string.IsNullOrWhiteSpace(Settings.Host)) throw new IcomException("Enter the address of the radio in the Settings", false);
      if (string.IsNullOrWhiteSpace(Settings.UserName)) throw new IcomException("Enter the user name and password in the Settings", false);
      if (Settings.Password == "") throw new IcomException("Enter the password in the Settings", false);

      try
      {
        var address = FindAddress(Settings.Host.Trim());
        Log.Info($"Connecting to {address}:{Settings.ControlPort}");
        ConnectAsync(address, HasAudio && !IsAudioRefused, token).GetAwaiter().GetResult();
        IsConnected = true;
        Log.Info("Connected");

        // the connection was lost while the radio was transmitting
        Unkey();
      }
      catch
      {
        Disconnect();
        throw;
      }
    }

    private static IPAddress FindAddress(string host)
    {
      try
      {
        if (IPAddress.TryParse(host, out var address) && address.AddressFamily == AddressFamily.InterNetwork) return address;
        return Dns.GetHostAddresses(host, AddressFamily.InterNetwork).First();
      }
      catch (Exception ex) when (ex is SocketException or InvalidOperationException or ArgumentException)
      {
        throw new IcomException($"The address of the radio is not found: {host}");
      }
    }

    private async Task ConnectAsync(IPAddress address, bool withAudio, CancellationToken token)
    {
      // Canceled when the radio closes the connection. It stays in use after connecting, so it does not depend on the token
      LostReason = null;
      var connection = new CancellationTokenSource();
      Connection = connection;
      using var connecting = CancellationTokenSource.CreateLinkedTokenSource(connection.Token, token);

      void OnLost(IcomException reason)
      {
        lock (lockObject)
        {
          if (Connection != connection || LostReason != null) return;
          LostReason = reason;
        }
        Log.Info(reason.Message);
        try { connection.Cancel(); } catch (ObjectDisposedException) { }
      }

      uint localId = (uint)Random.Shared.Next(1, int.MaxValue);
      ControlStream = new(new(address, Settings.ControlPort), localId, Log);
      ControlStream.Lost += OnLost;
      CivStream = new(new(address, Settings.CivPort), localId, Log);
      CivStream.Lost += OnLost;

      if (withAudio)
      {
        // the CI-V commands are more important, they work without the audio
        AudioStream = new(new(address, Settings.AudioPort), localId, Log);
        AudioStream.Lost += reason => Log.Info($"No audio: {reason.Message}");
        AudioStream.AudioReceived += samples => AudioReceived?.Invoke(samples);
      }

      try
      {
        // the radio needs to know our ports before it opens the streams
        var status = await ControlStream.LoginAsync(Settings.UserName.Trim(), Settings.Password, CivStream.LocalPort,
          AudioStream?.LocalPort ?? 0, connecting.Token).ConfigureAwait(false);

        if (status?.Error == IcomPacket.AudioRefusedError && withAudio)
        {
          Log.Info("The radio has refused the audio, connecting without it");
          IsAudioRefused = true;
          await DisconnectAsync().ConfigureAwait(false);
          await ConnectAsync(address, false, token).ConfigureAwait(false);
          return;
        }

        if (status != null && status.Error != 0) throw new IcomException($"The radio has refused the connection, error 0x{status.Error:X8}");
        SetPorts(status);

        try { await CivStream.OpenAsync(connecting.Token).ConfigureAwait(false); }
        catch (TimeoutException)
        {
          throw ControlStream.IsUsedByOther ? ControlStream.GetBusyError() : new IcomException("The radio does not open the CI-V connection");
        }

        byte? model = await CivStream.FindRadioAsync(connecting.Token).ConfigureAwait(false);
        if (model == null) throw new IcomException("The radio does not reply to the CI-V commands. Check that it is turned on");
        if (model != CivFrame.Radio) throw new IcomException($"The radio is not an IC-9700, its model code is {model:X2}h", false);

        if (AudioStream != null)
          try { await AudioStream.OpenAsync(connecting.Token).ConfigureAwait(false); }
          catch (TimeoutException) { Log.Info("The radio does not open the audio connection"); }
      }
      catch (OperationCanceledException) when (LostReason != null)
      {
        throw LostReason;
      }
    }

    // the radio tells its ports, but the settings are used if the user has changed them, e.g., for port forwarding
    private void SetPorts(IcomPacket.Status? status)
    {
      if (status == null) return;
      if (status.CivPort != 0 && Settings.CivPort == IcomNetworkSettings.DefaultCivPort) CivStream!.RemoteEndPoint.Port = status.CivPort;
      if (status.AudioPort != 0 && Settings.AudioPort == IcomNetworkSettings.DefaultAudioPort && AudioStream != null)
        AudioStream.RemoteEndPoint.Port = status.AudioPort;
    }

    private async Task DisconnectAsync()
    {
      IcomStream?[] streams = [AudioStream, CivStream, ControlStream];
      AudioStream = null;
      CivStream = null;
      ControlStream = null;

      CancellationTokenSource? connection;
      lock (lockObject) { connection = Connection; Connection = null; }

      foreach (var stream in streams)
        if (stream != null) await stream.DisposeAsync().ConfigureAwait(false);

      connection?.Dispose();
    }

    public void Disconnect()
    {
      if (IsConnected && LostReason == null) Unkey();
      IsConnected = false;
      DisconnectAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => Disconnect();




    //----------------------------------------------------------------------------------------------
    //                                        commands
    //----------------------------------------------------------------------------------------------
    // true until the radio or the network closes the connection
    public bool IsAlive => IsConnected && LostReason == null;
    public string? GetLostReason() => LostReason?.Message;

    // Throws TimeoutException if there is no reply, and SocketException if the connection is lost
    public byte[] Exchange(byte[] command)
    {
      var civStream = CivStream;
      if (!IsAlive || civStream == null) throw new SocketException((int)SocketError.NotConnected);

      bool isPtt = command.Length == 8 && command[4] == SetPttCommand && command[5] == 0;

      // even if there is no reply, the radio may have received the command
      if (isPtt && command[6] == 1) IsKeyed = true;

      byte[] reply;
      try { reply = civStream.ExchangeAsync(command, CivTimeout, Connection?.Token ?? default).GetAwaiter().GetResult(); }
      catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { throw new SocketException((int)SocketError.ConnectionReset); }

      if (isPtt && command[6] == 0 && reply[4] == CivFrame.Ok) IsKeyed = false;
      return reply;
    }

    // the radio must not stay in the transmit mode when nobody controls it
    public void Unkey()
    {
      for (int i = 0; i < 3 && IsKeyed; i++)
        try { Exchange(CivFrame.Build(SetPttCommand, 0, 0)); }
        catch (TimeoutException) { }
        catch (SocketException) { return; }
    }
  }
}
