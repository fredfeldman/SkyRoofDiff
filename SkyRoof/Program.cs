using Serilog;
using UILibrary.Wpf.Theming;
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
          // before the logger creates the data folder
          bool imported = OriginalDataImporter.ImportOnFirstRun();
          ExceptionLogger.Initialize();
          if (imported) Log.Information("The data of the original SkyRoof was copied to the data folder");
          Theme.Initialize(); // must run before any window is created

          var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
          app.DispatcherUnhandledException += ExceptionLogger.Dispatcher_UnhandledException;
          ThemeManager.Apply(app, Theme.IsDark ? ThemeManager.ModernDark : ThemeManager.ModernLight);
          app.Run(new MainWindow());
        }
        finally
        {
          Log.Information("Stopping SkyRoof FF\r\n\r\n-----------------------\r\n");
          Log.CloseAndFlush();
        }
      }
    }
  }
}