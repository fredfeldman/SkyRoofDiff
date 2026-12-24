using System.Windows.Interop;
using System.Windows.Threading;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using UILibrary.Wpf.Controls;

  public partial class AmsatReportDialog : DialogWindow
  {
    private const int AutoCloseMs = 30000;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_NCLBUTTONDOWN = 0x00A1;

    private DispatcherTimer? AutoCloseTimer;

    private AmsatReportDialog(SatnogsDbSatellite satellite, string? preferredEntryToken)
    {
      InitializeComponent();

      EntryComboBox.ItemsSource = satellite.AmsatEntries.ToArray();
      // Status-page entries are shaped "Name_[Mode]" (see AmsatStatusDownloader.tupleRx), so a satellite
      // carrying several of them — ISS_[SSTV] beside ISS_[FM Voice] — must not default to the first when the
      // caller knows which mode was actually heard; the token matches the bracketed mode. No match falls
      // back to the first entry: the single-entry case, and every caller that names no token.
      int preferred = preferredEntryToken == null ? -1 : satellite.AmsatEntries
        .FindIndex(entry => entry.Contains(preferredEntryToken, StringComparison.OrdinalIgnoreCase));
      EntryComboBox.SelectedIndex = Math.Max(0, preferred);

      if (satellite.norad_cat_id == 25544)
        StatusComboBox.ItemsSource = new[] { "Heard", "Telemetry Only", "Not Heard", "Crew Active" };
      else
        StatusComboBox.ItemsSource = new[] { "Heard", "Telemetry Only", "Not Heard" };

      StatusComboBox.SelectedIndex = 0;

      Loaded += (s, e) => StartAutoClose();
    }

    /// <param name="preferredEntryToken">when set, the AMSAT entry whose name contains this token is preselected
    /// instead of the first one</param>
    public static async void SendReport(Context ctx, SatnogsDbSatellite satellite, string? preferredEntryToken = null)
    {
      var dialog = new AmsatReportDialog(satellite, preferredEntryToken);
      if (!dialog.ShowDialog()) return;

      string? errorMessage = await ctx.AmsatStatusLoader.SendAmsatStatusAsync(dialog.EntryComboBox.Text, dialog.StatusComboBox.Text);
      if (errorMessage != null) UiMessage.Show(ctx.MainWindow, errorMessage, "Error", Tone.Danger);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      DialogResult = true;
    }




    // ----------------------------------------------------------------------------------------------------
    //                                             auto close
    // ----------------------------------------------------------------------------------------------------
    // an unattended dialog dismisses itself, but the first mouse click anywhere means the operator is here,
    // so the timer is cancelled for good and the dialog then waits for OK or Cancel as usual
    private void StartAutoClose()
    {
      AutoCloseTimer = new() { Interval = TimeSpan.FromMilliseconds(AutoCloseMs) };
      AutoCloseTimer.Tick += AutoCloseTimer_Tick;
      AutoCloseTimer.Start();

      ComponentDispatcher.ThreadFilterMessage += ThreadFilterMessage;
    }

    private void CancelAutoClose()
    {
      if (AutoCloseTimer == null) return;

      ComponentDispatcher.ThreadFilterMessage -= ThreadFilterMessage;
      AutoCloseTimer.Stop();
      AutoCloseTimer = null;
    }

    private void AutoCloseTimer_Tick(object? sender, EventArgs e)
    {
      CancelAutoClose();
      Close();
    }

    // clicks go also to the dropdown windows and to the title bar, not only to the dialog, so they are seen here
    private void ThreadFilterMessage(ref MSG msg, ref bool handled)
    {
      if (msg.message is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_NCLBUTTONDOWN)
        CancelAutoClose();
    }

    protected override void OnClosed(EventArgs e)
    {
      CancelAutoClose();
      base.OnClosed(e);
    }
  }
}
