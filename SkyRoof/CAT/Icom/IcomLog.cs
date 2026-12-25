using Serilog;

namespace SkyRoof
{
  // The packets of the control stream have the password and the session token in them, only their names are written.
  // The CI-V commands and replies are written if Log Traffic is enabled
  public class IcomLog(bool logTraffic, Action<string>? write = null)
  {
    public void Info(string message)
    {
      message = "IC-9700 network: " + message;
      if (write != null) write(message); else Log.Information(message);
    }

    public void Civ(string direction, byte[] frame)
    {
      if (logTraffic) Info($"CI-V {direction} {BitConverter.ToString(frame).Replace('-', ' ')}");
    }
  }
}
