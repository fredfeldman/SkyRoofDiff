using Serilog;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;

  // Status panel for the current group's auto-selection (design-docs/auto_selection_plan.md §3.1).
  // Shows the current group, an ON/OFF toggle for the engine, Edit/Clear buttons, and live status.
  public partial class AutoSelectionPanel : WpfPanel
  {
    private readonly Context ctx;

    //----------------------------------------------------------------------------------------------
    //                                        startup
    //----------------------------------------------------------------------------------------------
    public AutoSelectionPanel(Context ctx)
    {
      Log.Information("Creating AutoSelectionPanel");
      this.ctx = ctx;
      InitializeComponent();

      ctx.AutoSelectionPanel = this;

      UpdateStatus();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing AutoSelectionPanel");

      // closing the panel stops the rotation - there is no longer anywhere to monitor or control it
      bool wasEnabled = ctx.AutoSelector.Enabled;
      ctx.AutoSelector.SetEnabled(false);

      ctx.AutoSelectionPanel = null;

      if (wasEnabled)
        MessageBox.Show(ctx.MainWindow, "Auto-selection stopped because the Auto Selection panel was closed.",
          "Auto Selection", MessageBoxButton.OK, MessageBoxImage.Information);
    }




    //----------------------------------------------------------------------------------------------
    //                                      button events
    //----------------------------------------------------------------------------------------------
    // Click comes only from the user, not when UpdateStatus changes the state of the button
    private void EnableCheck_Click(object sender, RoutedEventArgs e)
    {
      ctx.AutoSelector.SetEnabled(EnableCheck.IsChecked == true);
      UpdateStatus();
    }

    private void EditBtn_Click(object sender, RoutedEventArgs e)
    {
      bool trackedBefore = ctx.AutoSelector.CurrentSchedule?.TrackAntenna == true;

      if (new AutoSelectionConfigForm(ctx).ShowDialog())
      {
        ctx.AutoSelector.ReapplyActivePass();               // apply a transmitter change to the active sat now
        ctx.AutoSelector.SetEnabled(true);                  // saving the schedule with OK starts auto-selection
        ctx.AutoSelector.ApplyTrackAntennaChange(trackedBefore);   // start or stop the antenna if the option changed
        UpdateStatus();
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                        status
    //----------------------------------------------------------------------------------------------
    // refreshed once per second from MainWindow.OneSecondTick
    public void UpdateStatus()
    {
      EnableCheck.IsEnabled = ctx.AutoSelector.CanEnable();
      EnableCheck.IsChecked = ctx.AutoSelector.Enabled;
      EnableCheck.Content = $"Auto Selection: {(ctx.AutoSelector.Enabled ? "ON" : "OFF")}";

      var now = DateTime.UtcNow;

      var active = ctx.AutoSelector.ActivePass;
      if (active != null)
        ActiveLabel.Text = $"Active:  {active.Satellite.name}   LOS in {Utils.TimespanToString(active.EndTime - now, true)}";
      else
        ActiveLabel.Text = "Active:  none";

      var next = ctx.AutoSelector.GetNextSelection();
      if (next != null)
        NextLabel.Text = $"Next:  {next.Value.Pass.Satellite.name}   in {Utils.TimespanToString(next.Value.When - now, true)}";
      else
        NextLabel.Text = "Next:  none";

      if (ctx.AutoSelector.IsRecording)
        RecLabel.Text = $"Recording:  {RecordModeText(ctx.AutoSelector.SegmentRecordMode)}  ● {DateTime.Now - ctx.AutoSelector.SegmentStartLocal:mm\\:ss}";
      else
        RecLabel.Text = "Recording:  Off";
    }

    private static string RecordModeText(RecordMode mode)
    {
      return mode switch
      {
        RecordMode.Audio => "Audio",
        RecordMode.Iq => "I/Q",
        _ => "Off"
      };
    }
  }
}
