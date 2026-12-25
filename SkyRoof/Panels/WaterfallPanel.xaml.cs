using Serilog;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media;
  using UILibrary.Wpf.Controls;

  public partial class WaterfallPanel : WpfPanel
  {
    public Context ctx;
    private double SdrCenterFrequency => ctx?.Sdr == null || !ctx.Sdr.Enabled ? 
      DefaultNoSdrCenter() : ctx.FrequencyControl.GetSdrRfCenter();
    private double MaxBandwidth => ctx?.Sdr?.Info?.MaxBandwidth ?? SdrConst.MAX_BANDWIDTH;
    private double SamplingRate => ctx?.Sdr?.Info?.SampleRate ?? SdrConst.MAX_BANDWIDTH;

    // the sizes in the settings are in pixels
    private double PixelsPerUnit => VisualTreeHelper.GetDpi(this).DpiScaleY;

    public WaterfallPanel(Context ctx)
    {
      Log.Information("Creating WaterfallPanel");
      this.ctx = ctx;

      InitializeComponent();
      LabelToolTip = new(ScaleControl);

      ctx.WaterfallPanel = this;

      ScaleRow.Height = new(Math.Max(ScaleRow.MinHeight, ctx.Settings.Waterfall.SplitterDistance / PixelsPerUnit));
      ctx.MainWindow.CreateSpectrumAnalyzer();
      ApplySettings();
      ctx.MainWindow.ConfigureWaterfall();

      ScaleControl.ctx = ctx;
      ScaleControl.BuildLabels();
      if (ctx.Sdr == null || !ctx.Sdr.Enabled) InitScaleForNoSdr();
      ShowResolution();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing WaterfallPanel");
      SlidersPopup.IsOpen = false;
      LabelToolTip.Hide();
      ctx.MainWindow.DestroySpectrumAnalyzer();
      ctx.WaterfallPanel = null;

      ctx.Settings.Waterfall.SplitterDistance = (int)Math.Round(ScaleRow.Height.Value * PixelsPerUnit);

      ctx.SdrPasses.UpdateFrequencyRange();
      WaterfallControl.Dispose();
    }

    // may be called from any thread
    internal void Redraw()
    {
      if (!CheckAccess())
      {
        Dispatcher.BeginInvoke(Redraw);
        return;
      }

      ScaleControl.InvalidateVisual();
      WaterfallControl.InvalidateVisual();
    }

    private WaterfallQuality lastAppliedQuality = WaterfallQuality.Auto;

    public void ApplySettings()
    {
      var sett = ctx.Settings.Waterfall;
      WaterfallControl.Quality = sett.Quality;
      WaterfallControl.PerfCountersEnabled = sett.ShowPerformanceCounters;
      WaterfallControl.Brightness = sett.Brightness;
      WaterfallControl.Contrast = sett.Contrast;
      int paletteIndex = Math.Min(ctx.PaletteManager.Palettes.Count() - 1, sett.PaletteIndex);
      WaterfallControl.SetPalette(ctx.PaletteManager.Palettes[paletteIndex]);
      WaterfallControl.InvalidateVisual();

      ctx.MainWindow.SetWaterfallSpeed();
      if (SlidersPopup.IsOpen) Sliders.SyncPerformanceCountersFromSettings();

      if (sett.Quality != lastAppliedQuality)
      {
        lastAppliedQuality = sett.Quality;

        // Spectrum analyzer depends on WaterfallControl.SpectraWidth. It is stopped first, otherwise
        // it could still send a spectrum of the old size to the new texture
        ctx.MainWindow.DestroySpectrumAnalyzer();
        WaterfallControl.RecreateTexturesIfNeeded();
        ctx.MainWindow.CreateSpectrumAnalyzer();
        ctx.MainWindow.ConfigureWaterfall();
      }
    }

    internal void SetPassband()
    {
      ScaleControl.CenterFrequency = SdrCenterFrequency;
      ScaleControl.VisibleBandwidth = ctx.Sdr!.Info.MaxBandwidth;

      // the brightness correction depends on the visible bandwidth
      WaterfallControl.VisibleBandwidth = ScaleControl.VisibleBandwidth;
      SetZoomAndPan();

      ctx.SdrPasses.UpdateFrequencyRange();
      ScaleControl.BuildLabels();
      ShowResolution();
      Redraw();
    }

    // center frequency to use for the scale when no SDR is configured;
    // follows the selected downlink so its satellite labels stay in view
    private double DefaultNoSdrCenter()
    {
      double downlink = ctx?.FrequencyControl?.RadioLink?.CorrectedDownlinkFrequency ?? 0;
      return downlink > 1e6 ? downlink : SdrConst.UHF_CENTER_FREQUENCY;
    }

    // no SDR configured: ConfigureWaterfall/SetPassband never run, so set the scale
    // to a default window centered on the selected downlink instead of leaving it at 0 Hz
    private void InitScaleForNoSdr()
    {
      ScaleControl.CenterFrequency = SdrCenterFrequency;
      ScaleControl.VisibleBandwidth = SdrConst.MAX_BANDWIDTH;
      ValidateWaterfallViewport();
      ScaleControl.InvalidateVisual();
    }

    public void SetCenterFrequency(double frequency)
    {
      ScaleControl.CenterFrequency = frequency;
      ValidateWaterfallViewport();
      if (ctx.Sdr != null) SetZoomAndPan();
      Redraw();
    }

    // the waterfall must show the same frequencies as the scale does
    private void SetZoomAndPan()
    {
      WaterfallControl.Zoom = SamplingRate / ScaleControl.VisibleBandwidth;

      // the rows were received around the SDR frequency, even if the SDR is now disabled and the scale follows the downlink
      WaterfallControl.Pan = (ctx.FrequencyControl.GetSdrRfCenter() - ScaleControl.CenterFrequency) / ScaleControl.VisibleBandwidth * 2;
      ClearIfRetuned();
    }

    // the band that the rows of the waterfall were received in
    private (double Center, double SamplingRate) HistoryBand;

    // a row does not know its frequencies. When the band of the SDR changes, the rows received before
    // would be shown at wrong frequencies
    private void ClearIfRetuned()
    {
      if (ctx.Sdr == null) return;

      var band = (ctx.FrequencyControl.GetSdrRfCenter(), SamplingRate);
      if (band == HistoryBand) return;

      HistoryBand = band;
      ClearWaterfall();
    }

    private void ShowResolution()
    {
      ResolutionLabel.Text = ScaleControl.PixelWidth == 0 ? "" : $"{ScaleControl.VisibleBandwidth / ScaleControl.PixelWidth:F0} Hz/pix";
    }

    internal void ClearWaterfall()
    {
      WaterfallControl.ClearBitmap();
    }

    // the popup closes when the mouse button goes down, the click comes when it goes up. That click must not
    // open the popup again
    private bool ClosedByButton;

    private void SlidersBtn_Click(object sender, RoutedEventArgs e)
    {
      if (!ClosedByButton) SlidersPopup.IsOpen = !SlidersPopup.IsOpen;
      ClosedByButton = false;
    }

    private void SlidersBtn_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
      // after the click, if there is one
      Dispatcher.BeginInvoke(() => ClosedByButton = false);
    }

    private void SlidersBtn_MouseLeave(object sender, MouseEventArgs e)
    {
      ClosedByButton = false;
    }

    private void SlidersPopup_Opened(object sender, EventArgs e)
    {
      Sliders.Open(ctx);
    }

    private void SlidersPopup_Closed(object sender, EventArgs e)
    {
      Sliders.Close();
      ClosedByButton = Mouse.LeftButton == MouseButtonState.Pressed &&
        new Rect(SlidersBtn.RenderSize).Contains(Mouse.GetPosition(SlidersBtn));
    }

    private void Sliders_CloseRequested(object? sender, EventArgs e)
    {
      SlidersPopup.IsOpen = false;
      SlidersBtn.Focus();
    }

    private const double MinHzPerPixel = 20;
    private void ValidateWaterfallViewport()
    {
      double minBandwidth = ScaleControl.PixelWidth * MinHzPerPixel;
      double visibleBandwidth = Math.Min(MaxBandwidth, Math.Max(minBandwidth, ScaleControl.VisibleBandwidth));

      double minFreq = SdrCenterFrequency - MaxBandwidth / 2 + visibleBandwidth / 2;
      double maxFreq = SdrCenterFrequency + MaxBandwidth / 2 - visibleBandwidth / 2;
      double centerFrequency = Math.Max(minFreq, Math.Min(maxFreq, ScaleControl.CenterFrequency));

      ScaleControl.VisibleBandwidth = visibleBandwidth;
      ScaleControl.CenterFrequency = centerFrequency;
      WaterfallControl.VisibleBandwidth = visibleBandwidth;
      ShowResolution();
    }

    private void WaterfallControl_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      ScaleControl.HistoryRowCount = WaterfallControl.PixelHeight;
      ValidateWaterfallViewport();
      if (ctx.Sdr != null) SetZoomAndPan();
      ScaleControl.InvalidateVisual();
    }




    //----------------------------------------------------------------------------------------------
    //                                   waterfall mouse 
    //----------------------------------------------------------------------------------------------
    Point MouseMovePos;
    double MouseDownX;
    double MouseDownFrequency;
    bool Dragging;

    private void WaterfallControl_MouseDown(object sender, MouseButtonEventArgs e)
    {
      MouseMovePos = e.GetPosition(WaterfallControl);
      MouseDownX = MouseMovePos.X;
      MouseDownFrequency = ScaleControl.CenterFrequency;
      WaterfallControl.CaptureMouse();
    }

    // the button was released somewhere else, or another window has come up
    private void Control_LostMouseCapture(object sender, MouseEventArgs e)
    {
      Dragging = false;
    }

    private void WaterfallControl_MouseMove(object sender, MouseEventArgs e)
    {
      var location = e.GetPosition(WaterfallControl);
      if (location == MouseMovePos) return;
      MouseMovePos = location;

      // dragging
      if (WaterfallControl.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
      {
        var dx = MouseMovePos.X - MouseDownX;
        if (!Dragging && Math.Abs(dx) > 2)
        {
          Dragging = true;
          WaterfallControl.Cursor = Cursors.ScrollWE;
        }

        if (Dragging)
        {
          double frequency = MouseDownFrequency - dx * ScaleControl.VisibleBandwidth / ScaleControl.width;
          SetCenterFrequency(frequency);
        }
      }
      // moving over transponder
      else
      {
        var label = ScaleControl.GetTransponderUnderCursor(location.X);
        if (label == null)
          WaterfallControl.Cursor = Cursors.Cross;
        else
          WaterfallControl.Cursor = Cursors.ScrollS;
      }
    }

    private void WaterfallControl_MouseUp(object sender, MouseButtonEventArgs e)
    {
      // the button was pressed somewhere else
      if (!WaterfallControl.IsMouseCaptured) return;

      bool wasDragging = Dragging;
      WaterfallControl.ReleaseMouseCapture();
      if (!wasDragging)
        HandleFrequencyClick(e.GetPosition(WaterfallControl).X, double.MaxValue);

      WaterfallControl.Cursor = Cursors.Cross;
    }

    private void WaterfallControl_MouseWheel(object sender, MouseWheelEventArgs e)
    {
      double dx = e.GetPosition(WaterfallControl).X - ScaleControl.width / 2;
      double freq = ScaleControl.CenterFrequency + dx * ScaleControl.VisibleBandwidth / ScaleControl.width;

      ScaleControl.VisibleBandwidth = ScaleControl.VisibleBandwidth * Math.Pow(1.2, -e.Delta / 120d);
      ValidateWaterfallViewport();

      ScaleControl.CenterFrequency = freq - dx * ScaleControl.VisibleBandwidth / ScaleControl.width;

      ValidateWaterfallViewport();
      SetZoomAndPan();
      Redraw();
    }




    //----------------------------------------------------------------------------------------------
    //                                    scale mouse 
    //----------------------------------------------------------------------------------------------
    private readonly DrawingToolTip LabelToolTip;
    private SatnogsDbSatellite? ToolTipSatellite;
    private TransmitterLabel? MenuLabel;
    private double MenuFrequency;

    private void HideToolTip()
    {
      LabelToolTip.Hide();
      ToolTipSatellite = null;
    }

    private void ScaleControl_MouseMove(object sender, MouseEventArgs e)
    {
      var location = e.GetPosition(ScaleControl);
      if (location == MouseMovePos) return;
      MouseMovePos = location;

      // dragging
      if (ScaleControl.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
      {
        HideToolTip();
        var dx = location.X - MouseDownX;

        if (!Dragging && Math.Abs(dx) > 2 && ScaleControl.IsMouseInFilter(MouseDownX))
        {
          Dragging = true;
          MouseDownFrequency = ctx.FrequencyControl.GetDraggableFrequency();
          ScaleControl.Cursor = Cursors.ScrollWE;
        }

        if (Dragging)
        {
          // adjust manual correction, or transponder offset, or RIT
          double freq = MouseDownFrequency + dx * ScaleControl.VisibleBandwidth / ScaleControl.width;
          ctx.FrequencyControl.SetDraggableFrequency(freq);
          ScaleControl.InvalidateVisual();
        }

        return;
      }

      // satellite label hover
      var label = ScaleControl.GetLabelUnderCursor(location);
      if (label != null)
      {
        if (ToolTipSatellite != label.Pass.Satellite)
        {
          var parts = label.Pass.GetTooltipText(true);
          string tooltip = $"{parts[0]}  ({parts[2]})\n{parts[4]}\n{parts[5]}\n{label.Tooltip}";

          LabelToolTip.Show(label.Pass.Satellite.name, tooltip, label.Rect);
          ToolTipSatellite = label.Pass.Satellite;
        }
        ScaleControl.Cursor = Cursors.Hand;
        return;
      }

      HideToolTip();

      // transponder span hover
      label = ScaleControl.GetTransponderUnderCursor(location.X);
      ScaleControl.Cursor = label != null ? Cursors.ScrollS : Cursors.Cross;
    }

    private void ScaleControl_MouseDown(object sender, MouseButtonEventArgs e)
    {
      MouseMovePos = e.GetPosition(ScaleControl);
      MouseDownX = MouseMovePos.X;
      MouseDownFrequency = ScaleControl.CenterFrequency;
      if (e.ChangedButton == MouseButton.Left) ScaleControl.CaptureMouse();
    }

    private void ScaleControl_MouseUp(object sender, MouseButtonEventArgs e)
    {
      if (e.ChangedButton == MouseButton.Left)
      {
        // the button was pressed somewhere else
        if (!ScaleControl.IsMouseCaptured) return;

        bool wasDragging = Dragging;
        ScaleControl.ReleaseMouseCapture();
        if (!wasDragging) HandleFrequencyClick(e.GetPosition(ScaleControl).X, e.GetPosition(ScaleControl).Y);
      }

      // in the other places the right button opens a menu
      if (e.ChangedButton == MouseButton.Right && IsRitClick(e.GetPosition(ScaleControl))) ctx.FrequencyControl.ToggleRit();

      if (ScaleControl.GetTransponderUnderCursor(MouseDownX) != null)
        ScaleControl.Cursor = Cursors.ScrollS;
      else
        ScaleControl.Cursor = Cursors.Cross;
    }

    private void ScaleControl_MouseLeave(object sender, MouseEventArgs e)
    {
      HideToolTip();
    }

    private void ScaleControl_MouseWheel(object sender, MouseWheelEventArgs e)
    {
      var freq = ctx.FrequencyControl.RadioLink.CorrectedDownlinkFrequency;
      var x = ScaleControl.FreqToPixel(freq);
      if (Math.Abs(x - e.GetPosition(ScaleControl).X) > 200) return;

      int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) ? 500 : 20;
      ctx.FrequencyControl.IncrementDownlinkFrequency(e.Delta > 0 ? step : -step);
      ScaleControl.InvalidateVisual();
    }

    private void HandleFrequencyClick(double x, double y)
    {
      var label = ScaleControl.GetLabelUnderCursor(new(x, y));

      // label clicked
      if (label != null)
      {
        ctx.SatelliteSelector.SetSelectedTransmitter(label.Transmitters.First());
        ctx.SatelliteSelector.SetSelectedPass(label.Pass);
        return;
      }

      // ctrl-click, rit offset
      else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
      {
        ctx.FrequencyControl.SetRitFrequency(ScaleControl.PixelToFreq(x));
        return;
      }

      // tarnasponder bar clicked
      label = ScaleControl.GetTransponderUnderCursor(x);

      // tune to offset in transponder passband
      if (label != null)
      {
        double offset = ScaleControl.PixelToNominalFreq(label.Pass, DateTime.UtcNow, x) - label.Transponder!.DownlinkLow;
        ctx.FrequencyControl.SetTransponderOffset(label.Transponder, offset);
      }

      // tune to terrestrial frequency
      else
      {
        ctx.FrequencyControl.SetTerrestrialFrequency(ScaleControl.PixelToFreq(x));
      }
    }


    internal void BringInView(double value)
    {
      if (!ScaleControl.IsFrequencyVisible(value)) SetCenterFrequency(value);
    }




    //----------------------------------------------------------------------------------------------
    //                                    popup menu
    //----------------------------------------------------------------------------------------------
    private void ScaleControl_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
      MenuLabel = ScaleControl.GetLabelUnderCursor(MouseMovePos);
      HideToolTip();
      e.Handled = IsRitClick(MouseMovePos);
      if (e.Handled) return;

      // an empty place of the scale, or one of the labels
      MenuFrequency = ScaleControl.PixelToFreq(MouseMovePos.X);
      AddTransmitterMNU.Header = new TextBlock() { Text = $"Add Transmitter to {ctx.SatelliteSelector.SelectedSatellite.name}..." };
      foreach (var item in ScaleControl.ContextMenu.Items.OfType<MenuItem>())
        item.Visibility = (item == AddTransmitterMNU) == (MenuLabel == null) ? Visibility.Visible : Visibility.Collapsed;
      if (MenuLabel == null) return;

      var sat = MenuLabel.Pass.Satellite;

      SelectTransmitterMNU.Items.Clear();
      SelectTransmitterMNU.IsEnabled = MenuLabel.Transmitters.Count > 1;
      if (SelectTransmitterMNU.IsEnabled)
        foreach (var tx in MenuLabel.Transmitters)
          AddMenuItem(SelectTransmitterMNU, tx.description, () => ctx.SatelliteSelector.SetSelectedTransmitter(tx));

      AddToGroupMNU.Items.Clear();
      foreach (var group in ctx.Settings.Satellites.SatelliteGroups)
        AddMenuItem(AddToGroupMNU, group.Name, () => ctx.SatelliteSelector.AddToGroup(sat, group))
          .IsEnabled = !group.SatelliteIds.Contains(sat.sat_id);

      ReportToAmsatMNU.IsEnabled = sat.AmsatEntries.Any();
    }

    private static MenuItem AddMenuItem(MenuItem parent, string text, Action action)
    {
      // a text block, because an underscore in a header is an access key
      var item = new MenuItem() { Header = new TextBlock() { Text = text } };
      item.Click += (s, e) => action();
      parent.Items.Add(item);
      return item;
    }

    // on or near the green rectangle, but not on a label
    private bool IsRitClick(System.Windows.Point location)
    {
      const int MARGIN = 10;
      return ScaleControl.GetLabelUnderCursor(location) == null
        && ScaleControl.IsMouseInFilter(location.X, MARGIN);
    }

    private void AddTransmitterMNU_Click(object sender, RoutedEventArgs e)
    {
      AddTransmitterDialog.Show(ctx, MenuFrequency);
    }

    private void ReportToAmsatMNU_Click(object sender, RoutedEventArgs e)
    {
      if (string.IsNullOrEmpty(ctx.Settings.User.Call))
      {
        UiMessage.Show(ctx.MainWindow, "Please set your callsign in Settings before sending a report.", "Callsign not set", Tone.Warning);
        return;
      }

      AmsatReportDialog.SendReport(ctx, MenuLabel!.Pass.Satellite);
    }

    private void SatelliteDetailsMNU_Click(object sender, RoutedEventArgs e)
    {
      SatelliteDetailsForm.ShowSatellite(MenuLabel!.Pass.Satellite, ctx);
    }
  }
}
