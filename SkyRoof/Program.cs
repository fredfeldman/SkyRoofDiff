using Serilog;
using VE3NEA;

namespace SkyRoof
{
  internal static class Program
  {
    [STAThread]
    static void Main()
    {
      using (new SingleInstanceEnforcer())
      {
        try
        {
          ExceptionLogger.Initialize();
          Application.SetHighDpiMode(HighDpiMode.SystemAware); // compatibility with Wine 9
          // first, because the dark color mode may create a hidden window, and this call throws if there is one
          ApplicationConfiguration.Initialize();
          Theme.Initialize(); // must run before any window is created
          UiStyle.Initialize();
          Application.Run(new MainForm());
        }
        finally
        {
          Log.Information("Stopping SkyRoof\r\n\r\n-----------------------\r\n");
          Log.CloseAndFlush();
        }
      }
    }
  }
}