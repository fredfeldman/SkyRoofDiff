using System.Net.Sockets;
using Serilog;

namespace SkyRoof
{
  // Controls the IC-9700 via the network, without rigctld or skycatd. Only the way the commands are sent is different
  // from CatControlEngine
  public class IcomCatEngine : CatControlEngine
  {
    private readonly IcomLink Link;
    private readonly Ic9700Commands Commands;
    private readonly CancellationTokenSource Stopping = new();
    private string Status;
    private bool CanRetry = true;
    private string LastError = "";

    // the radio may be transmitting though it should not, because it did not confirm the last PTT command
    private bool MustUnkey;

    public IcomCatEngine(IcomLink link, CatSettings settings) : base(new CatRadioSettings { Host = link.Address }, settings)
    {
      Link = link;
      Commands = new(link.Exchange);
      Status = $"Connecting to {link.Address}";
    }

    public override string GetStatusString() => IsRunning ? $"Connected to IC-9700 at {Link.Address}" : Status;

    private void SetStatus(string status)
    {
      if (status == Status) return;
      Status = status;
      OnStatusChanged();
    }




    //----------------------------------------------------------------------------------------------
    //                                       connection
    //----------------------------------------------------------------------------------------------
    protected override bool IsConnected => Link.IsAlive;

    protected override bool Connect()
    {
      // do not start transmitting when the connection is restored
      CancelPtt();

      try
      {
        Link.Connect(Stopping.Token);
        return true;
      }
      catch (OperationCanceledException) { return false; }
      catch (IcomException ex)
      {
        CanRetry = ex.CanRetry;
        if (Status != ex.Message) Log.Error($"IC-9700 network: {ex.Message}");
        SetStatus(ex.Message);
        return false;
      }
      catch (Exception ex)
      {
        Log.Error(ex, "IC-9700 network: unable to connect");
        SetStatus($"Unable to connect: {ex.Message}");
        return false;
      }
    }

    // the connection stays open for the next engine, CatControl closes it
    protected override void Disconnect()
    {
      if (Link.IsAlive) Link.Unkey();
      else if (Link.GetLostReason() is { } reason) SetStatus(reason);
    }

    // there is no use in trying the wrong password again, the user has to change it first
    protected override int GetReconnectDelay() => CanRetry ? base.GetReconnectDelay() : Timeout.Infinite;




    //----------------------------------------------------------------------------------------------
    //                                        commands
    //----------------------------------------------------------------------------------------------
    protected override RadioCapabilities ReadCapabilities() => Ic9700Commands.GetCapabilities();

    protected override bool Setup()
    {
      // after a reconnect, the radio may have other settings
      ForgetWrittenValues();

      bool ok = base.Setup();
      if (!ok && Link.IsAlive) SetStatus("The radio did not accept the setup commands");
      return ok;
    }

    protected override void Cycle()
    {
      try
      {
        if (MustUnkey) Link.Unkey();
        MustUnkey = false;

        base.Cycle();
        LastError = "";
      }

      // no reply to a command: skip the rest, try again in the next cycle
      catch (TimeoutException ex)
      {
        if (ex.Message != LastError) Log.Error($"IC-9700 network: {ex.Message}");
        LastError = ex.Message;
      }
    }

    protected override string SendCommand(string command)
    {
      if (log) Log.Information($"Sending command to IC-9700: {command}");

      bool isPtt = command.StartsWith("T ");
      if (isPtt) MustUnkey = true;
      string reply = Commands.Execute(command);
      if (isPtt) MustUnkey = false;

      return reply;
    }

    public override void Dispose()
    {
      Stopping.Cancel();
      base.Dispose();
    }
  }
}
