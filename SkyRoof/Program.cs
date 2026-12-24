using System.Windows.Forms.Integration;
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
          ExceptionLogger.Initialize();
          Application.SetHighDpiMode(HighDpiMode.SystemAware); // compatibility with Wine 9
          // first, because the dark color mode may create a hidden window, and this call throws if there is one
          ApplicationConfiguration.Initialize();
          Theme.Initialize(); // must run before any window is created
          UiStyle.Initialize();

          // the main window is WPF, the panels and dialogs in it are still Windows Forms
          var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
          app.DispatcherUnhandledException += ExceptionLogger.Dispatcher_UnhandledException;
          ThemeManager.Apply(app, Theme.IsDark ? ThemeManager.ModernDark : ThemeManager.ModernLight);
          WindowsFormsHost.EnableWindowsFormsInterop();
          app.Run(new MainWindow());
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