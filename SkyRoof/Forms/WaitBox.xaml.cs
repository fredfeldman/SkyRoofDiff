using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Serilog;

namespace VE3NEA
{
  public partial class WaitBox : System.Windows.Window
  {
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    private const int DWMWA_CLOAK = 13;

    public WaitBox()
    {
      InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
      base.OnSourceInitialized(e);

      // Windows fades a new top level window in over about 200 ms, and the box often lives for
      // less than that: a cached FFTW plan is built in a few tens of milliseconds. It would then
      // never reach full opacity and only the pixels behind it would ever show. With the
      // transition off it appears at once, and Run() below makes sure it appears painted.
      SetAttribute(DWMWA_TRANSITIONS_FORCEDISABLED, true);
      SetAttribute(DWMWA_CLOAK, true);
    }

    private void SetAttribute(int attribute, bool on)
    {
      try
      {
        int value = on ? 1 : 0;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, attribute, ref value, sizeof(int));
      }
      catch (Exception ex)
      {
        // dwmapi may be missing under Wine, in which case the box just keeps the fade
        Log.Warning(ex, "DwmSetWindowAttribute failed");
      }
    }

    /// <summary>
    /// Shows a wait box, runs <paramref name="action"/>, then closes the box.
    /// Use around slow operations such as FFTW plan creation. Call on the UI thread.
    /// </summary>
    public static void Run(Action action)
    {
      var box = new WaitBox();

      // The caller blocks the UI thread, so the box must be painted before that. Until it is, the box
      // would be a white pane even in the dark theme, so it is on the screen but cloaked, i.e. not visible.
      box.Show();
      box.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
      Flush();
      box.SetAttribute(DWMWA_CLOAK, false);

      // and wait for the composition engine to put it on screen before the wait begins
      Flush();
      try
      {
        action();
      }
      finally
      {
        box.Close();
      }
    }

    private static void Flush()
    {
      try { DwmFlush(); } catch (Exception ex) { Log.Warning(ex, "DwmFlush failed"); }
    }
  }
}
