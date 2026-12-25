using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media;
  using System.Windows.Threading;

  // The content of the popup window of the waterfall
  public partial class WaterfallSlidersWidget : UserControl
  {
    private static readonly int[] Speeds = [1, 2, 4, 8, 16];

    private Context ctx = null!;
    private bool changing;
    private readonly DispatcherTimer perfTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private WaterfallControl.WaterfallPerfSnapshot? lastSnapshot;
    private DateTime lastSnapshotUtc;

    public event EventHandler? CloseRequested;

    public WaterfallSlidersWidget()
    {
      // the sliders send their first events from InitializeComponent
      changing = true;
      InitializeComponent();
      SpeedSlider.Maximum = Speeds.Length - 1;
      changing = false;

      perfTimer.Tick += perfTimer_Tick;
    }

    internal void Open(Context ctx)
    {
      this.ctx = ctx;
      SettingsToDialog();
      SyncPerformanceCountersFromSettings();
      BrightnessSlider.Focus();
    }

    internal void Close()
    {
      perfTimer.Stop();
    }

    private void Widget_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      // Esc in the open list of palettes closes only the list
      if (e.Key != Key.Escape || PaletteComboBox.IsDropDownOpen) return;

      CloseRequested?.Invoke(this, EventArgs.Empty);
      e.Handled = true;
    }




    //----------------------------------------------------------------------------------------------
    //                                       settings
    //----------------------------------------------------------------------------------------------
    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
      ApplyChanges();
    }

    private void PaletteComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      ApplyChanges();
    }

    private void ApplyChanges()
    {
      if (changing) return;

      ShowValues();
      DialogToSettings();
      ctx.WaterfallPanel?.ApplySettings();
    }

    private int Speed => Speeds[(int)SpeedSlider.Value];

    private void ShowValues()
    {
      BrightnessLabel.Text = BrightnessSlider.Value.ToString("F0");
      ContrastLabel.Text = ContrastSlider.Value.ToString("F0");
      SpeedLabel.Text = Speed.ToString();
    }

    private void SettingsToDialog()
    {
      changing = true;
      var sett = ctx.Settings.Waterfall;

      BrightnessSlider.Value = Math.Round(50 * (1 + sett.Brightness));
      ContrastSlider.Value = Math.Round(100 * sett.Contrast);
      SpeedSlider.Value = Math.Max(0, Array.IndexOf(Speeds, sett.Speed));

      var palettes = ctx.PaletteManager.Palettes;
      PaletteComboBox.ItemsSource = palettes.Select(CreateImage).ToArray();
      PaletteComboBox.SelectedIndex = Math.Max(0, Math.Min(palettes.Length - 1, sett.PaletteIndex));

      ShowValues();
      changing = false;
    }

    private static ImageSource CreateImage(Palette palette)
    {
      using var bitmap = palette.ToBitmap();
      return WpfDrawing.LoadImage(bitmap);
    }

    private void DialogToSettings()
    {
      var sett = ctx.Settings.Waterfall;
      sett.Brightness = (float)(BrightnessSlider.Value / 50 - 1); // 0..100 -> -1..1
      sett.Contrast = (float)(ContrastSlider.Value / 100);        // 0..100 -> 0..1
      sett.Speed = Speed;
      sett.PaletteIndex = PaletteComboBox.SelectedIndex;
    }




    //----------------------------------------------------------------------------------------------
    //                                  performance counters
    //----------------------------------------------------------------------------------------------
    internal void SyncPerformanceCountersFromSettings()
    {
      bool showPerf = ctx.Settings.Waterfall.ShowPerformanceCounters;
      PerfLabel.Visibility = showPerf ? Visibility.Visible : Visibility.Collapsed;

      if (!showPerf) perfTimer.Stop();
      else if (!perfTimer.IsEnabled)
      {
        lastSnapshot = null;
        lastSnapshotUtc = DateTime.UtcNow;
        PerfLabel.Text = "FPS —\ndrop —\nupd —\ndraw —";
        perfTimer.Start();
      }
    }

    private void perfTimer_Tick(object? sender, EventArgs e)
    {
      var wc = ctx.WaterfallPanel?.WaterfallControl;
      if (wc == null) return;

      var snap = wc.GetPerfSnapshot();
      var now = DateTime.UtcNow;
      double dt = (now - lastSnapshotUtc).TotalSeconds;

      double uploadsPerSec = 0;
      double drawsPerSec = 0;
      double uploadMsAvg = 0;
      double drawMsAvg = 0;

      if (dt > 0.1 && lastSnapshot is WaterfallControl.WaterfallPerfSnapshot prev)
      {
        long dUploads = snap.UploadCalls - prev.UploadCalls;
        long dDraws = snap.DrawCalls - prev.DrawCalls;
        long dUploadTicks = snap.UploadTimeTicks - prev.UploadTimeTicks;
        long dDrawTicks = snap.DrawTimeTicks - prev.DrawTimeTicks;

        uploadsPerSec = dUploads / dt;
        drawsPerSec = dDraws / dt;

        if (dUploads > 0)
          uploadMsAvg = 1000.0 * dUploadTicks / snap.StopwatchFrequency / dUploads;

        if (dDraws > 0)
          drawMsAvg = 1000.0 * dDrawTicks / snap.StopwatchFrequency / dDraws;
      }

      lastSnapshot = snap;
      lastSnapshotUtc = now;

      PerfLabel.Text =
        $"FPS {snap.Fps:0.0}\n" +
        $"drop {snap.DroppedUploads}\n" +
        $"upd {uploadsPerSec:0.0}/s  {uploadMsAvg:0.00} ms\n" +
        $"draw {drawsPerSec:0.0}/s  {drawMsAvg:0.00} ms";
    }
  }
}
