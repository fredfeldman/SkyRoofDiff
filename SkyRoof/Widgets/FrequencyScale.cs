using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Input;
  using System.Windows.Media;

  public class FrequencyScale : FrameworkElement
  {
    private static readonly double[] TickMults = { 2, 2.5, 2 };

    public Context ctx = null!;
    private List<TransmitterLabel> Labels = new();
    private List<TransmitterLabel> VisibleLabels = new();

    private readonly List<double> LastXPositions = new();
    private static readonly Brush ActiveSpanBrush = WpfBrushes.Create(Theme.ScaleActiveSpan);
    private static readonly Brush IdleSpanBrush = WpfBrushes.Create(Theme.ScaleIdleSpan);
    private static readonly Brush PassbandBrush = WpfBrushes.Create(Theme.PassbandFill);
    private static readonly Brush PassbandFrameBrush = WpfBrushes.Create(Theme.PassbandFrame);

    public double CenterFrequency = SdrConst.UHF_CENTER_FREQUENCY;
    internal double VisibleBandwidth = SdrConst.MAX_BANDWIDTH;
    internal int HistoryRowCount = 1500;
    internal double width => ActualWidth;
    private double height => ActualHeight;

    // the pixels of the display, all other sizes are in the units of WPF
    internal double PixelWidth => ActualWidth * DisplayScale;
    private double DisplayScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public FrequencyScale()
    {
      ClipToBounds = true;
      Cursor = Cursors.Cross;
    }

    public double FreqToPixel(double f)
    {
      double df = f - CenterFrequency;
      double dx = df * width / VisibleBandwidth;
      return width / 2 + dx;
    }

    internal double PixelToFreq(double x)
    {
      double dx = x - width / 2;
      return CenterFrequency + dx * VisibleBandwidth / width;
    }

    public double CorrectedFreqToPixel(SatellitePass pass, DateTime time, double freq)
    {
      var cust = ctx.Settings.Satellites.SatelliteCustomizations.GetOrCreate(pass.Satellite.sat_id);

      if (cust.DownlinkDopplerCorrectionEnabled)
      {
        var obs = pass.GetObservationAt(time);
        if (obs != null) freq *= 1 - obs.RangeRate / SdrConst.SPEED_OF_LIGHT;
      }
      if (cust.DownlinkManualCorrectionEnabled) freq += cust.DownlinkManualCorrection;

      return FreqToPixel(freq);
    }

    public double PixelToNominalFreq(SatellitePass pass, DateTime time, double x)
    {
      double freq = PixelToFreq(x);

      var cust = ctx.Settings.Satellites.SatelliteCustomizations.GetOrCreate(pass.Satellite.sat_id);
      if (cust.DownlinkDopplerCorrectionEnabled)
      {
        var obs = pass.GetObservationAt(time);
        if (obs != null) freq /= 1 - obs.RangeRate / SdrConst.SPEED_OF_LIGHT;
      }
      if (cust.DownlinkManualCorrectionEnabled) freq -= cust.DownlinkManualCorrection;
      return freq;
    }




    //----------------------------------------------------------------------------------------------
    //                                        paint
    //----------------------------------------------------------------------------------------------
    // todo: simplify draw when only the green rect moves
    protected override void OnRender(DrawingContext dc)
    {
      dc.DrawRectangle(this.ThemeBrush("Window"), null, new(RenderSize));
      if (ctx == null || width == 0) return;

      DrawTicks(dc);
      DrawPassband(dc);
      DrawTransmitters(dc);
    }

    // true when the radio is tuned to a downlink (satellite or terrestrial);
    // the passband and carrier are drawn from RadioLink, independent of the SDR/Slicer
    private bool HasTunedDownlink => ctx?.FrequencyControl?.RadioLink?.CorrectedDownlinkFrequency > 0;

    private Rect GetPassbandRect(bool includeRit = false)
    {
      var radioLink = ctx.FrequencyControl.RadioLink;
      var mode = radioLink.DownlinkMode;
      double centerFrequency = radioLink.CorrectedDownlinkFrequency + Slicer.GetModeOffset(mode);

      if (radioLink.RitEnabled && !includeRit)
        centerFrequency -= radioLink.RitOffset;

      double minWing = 3 * VisibleBandwidth / width;
      double wing = Math.Max(minWing, Slicer.GetBandwidth(mode) / 2);

      double centerPix = Math.Round(FreqToPixel(centerFrequency));
      double wingPix = Math.Round(wing * width / VisibleBandwidth);

      double top = Math.Max(0, includeRit ? height - 42 : height - 45);
      return new Rect(centerPix - wingPix, top, 2 * wingPix, height);
    }

    private void DrawPassband(DrawingContext dc)
    {
      if (!HasTunedDownlink) return;

      // main passband
      var rect = GetPassbandRect();
      DrawBox(dc, PassbandBrush, PassbandFrameBrush, rect);

      // rit
      if (ctx.FrequencyControl.RadioLink.RitEnabled)
      {
        rect = GetPassbandRect(true);
        DrawBox(dc, null, PassbandFrameBrush, rect);
      }

      // carrier frequency
      double carrierFrequency = (double)ctx.FrequencyControl.RadioLink.CorrectedDownlinkFrequency!;
      double x = Math.Round(FreqToPixel(carrierFrequency));
      double y = height - 62;
      dc.DrawTick(Brushes.Red, x, y, height, DisplayScale);
      dc.DrawEllipse(Brushes.Red, null, new(x + 0.5, y), 3, 3);
    }

    // a sharp frame, one pixel thick
    private void DrawBox(DrawingContext dc, Brush? brush, Brush frameBrush, Rect rect)
    {
      double pixel = Math.Max(1, Math.Floor(DisplayScale)) / DisplayScale;
      double Snap(double value) => Math.Round(value * DisplayScale) / DisplayScale + pixel / 2;

      // a very wide frame, when zoomed in, is slow to draw
      double left = Snap(Math.Clamp(rect.Left, -10, width + 10)), right = Snap(Math.Clamp(rect.Right, -10, width + 10));
      dc.DrawRectangle(brush, WpfDrawing.CreatePen(frameBrush, pixel), new(new Point(left, Snap(rect.Top)), new Point(right, Snap(rect.Bottom))));
    }

    private void DrawTicks(DrawingContext dc)
    {
      var textBrush = this.ThemeBrush("Text");
      double leftFreq = CenterFrequency - VisibleBandwidth / 2;
      double pixPerHz = width / VisibleBandwidth;

      string sampleText = (CenterFrequency * 1e-6).ToString("F3");
      var labelSize = this.CreateText(sampleText, textBrush);

      //select tick step
      double TickStep = 200;
      double LabelStep = 1000;
      for (int i = 0; i <= 24; ++i)
      {
        if (LabelStep * pixPerHz > labelSize.Width + 25) break;
        LabelStep *= TickMults[i % 3];
        TickStep *= TickMults[(i + 1) % 3];
      }

      //first label's frequency
      double leftmostLabelFrequency = Math.Round(Math.Truncate(leftFreq / LabelStep) * LabelStep);
      double freq = leftmostLabelFrequency;

      //draw lagre ticks and labels
      while (true)
      {
        // large tick
        double x = FreqToPixel(freq);
        if (x > width) break;
        dc.DrawTick(textBrush, x, height - 0.7 * labelSize.Height, height, DisplayScale);

        // label
        string freqText = (freq * 1e-6).ToString("F3");
        var text = this.CreateText(freqText, textBrush);
        dc.DrawText(text, new(x - text.Width / 2, height - 1.8 * labelSize.Height));

        freq += LabelStep;
      }

      //draw small ticks 
      freq = leftmostLabelFrequency;
      while (true)
      {
        double x = FreqToPixel(freq);
        if (x > width) break;
        dc.DrawTick(textBrush, x, height - 0.35 * labelSize.Height, height, DisplayScale);
        freq += TickStep;
      }
    }

    private bool IsLabelVisible(TransmitterLabel label)
    {
      // vertical
      var historyLength = TimeSpan.FromSeconds(HistoryRowCount / ctx.Settings.Waterfall.Speed);
      if (label.Pass.EndTime < DateTime.UtcNow - historyLength) return false;

      // horizontal
      if (label.Span != null) return true;
      return label.x >= 0 && label.x <= width;
    }

    private void DrawTransmitters(DrawingContext dc)
    {
      if (Labels.Count == 0) return;

      // recompute labels' X
      var now = DateTime.UtcNow;
      foreach (var label in Labels) label.x = CorrectedFreqToPixel(label.Pass, now, label.Frequency);
      VisibleLabels = Labels.Where(IsLabelVisible).OrderByDescending(label => label.x).ToList();

      // draw spans
      foreach (var label in VisibleLabels.Where(lb => lb.Span != null)) DrawSpan(label, dc);

      // draw labels
      LastXPositions.Clear();
      foreach (var label in VisibleLabels) DrawLabel(dc, label, now);

      // past triangles. BorderStrong keeps the light theme's relationship to the surface - past is
      // darker than it - which a fixed gray would lose
      var outlinePen = WpfDrawing.CreatePen(this.ThemeBrush("Text"));
      foreach (var label in VisibleLabels)
        if (label.Pass.EndTime < now)
          DrawTriangle(label, dc, this.ThemeBrush("BorderStrong"), outlinePen);

      // future triangles, the satellites awaiting AOS. White in both themes, the surface color
      // would make the triangle vanish on the dark scale
      foreach (var label in VisibleLabels)
        if (label.Pass.StartTime > now && label.Pass.StartTime < now.AddMinutes(6))
          DrawTriangle(label, dc, Brushes.White, outlinePen); // fixed: awaiting AOS, white on either scale

      // current triangles. Both halves of the marker are fixed: the lime fill is a signal color,
      // and only green frames it without the outline reading as the darker "past" triangle
      foreach (var label in VisibleLabels)
        if (label.Pass.StartTime <= now && label.Pass.EndTime >= now)
          DrawTriangle(label, dc, Brushes.Lime, GreenPen); // fixed: lime on green, both themes
    }

    private static readonly Pen GreenPen = WpfDrawing.CreatePen(Brushes.Green);

    private void DrawLabel(DrawingContext dc, TransmitterLabel label, DateTime now)
    {
      if (label.x < 0 || label.x > width) return;

      bool inGroup = ctx.SatelliteSelector.GroupSatellites.Contains(label.Pass.Satellite);
      bool selected = label.Transmitters.Contains(ctx.SatelliteSelector.SelectedTransmitter);

      // sat name. The selected label sits on a fixed aqua chip, so its text is fixed too -
      // the accent is a blue in either theme and has too little contrast against the chip
      var accentBrush = this.ThemeBrush("AccentText");
      Brush brush = accentBrush;
      if (selected) brush = Brushes.Black; // fixed: on the aqua chip
      else if (label.Pass.StartTime > now) brush = this.ThemeBrush("Text");
      else if (label.Pass.EndTime < now) brush = this.ThemeBrush("TextMuted");

      var text = this.CreateText(label.Pass.Satellite.name, brush, typeface: inGroup ? WpfDrawing.BoldTypeface : null);

      // find the lowest row with enough space for the label
      int row = 0;
      while (true)
      {
        if (LastXPositions.Count <= row) LastXPositions.Add(double.MaxValue);
        if ((label.x + text.Width) < LastXPositions[row]) break;
        row++;
      }
      LastXPositions[row] = label.x;

      // rect from x, row and size
      double LastY = height - 1.8 * text.Height - row * (text.Height - 3);

      label.Rect = new Rect(label.x, LastY - text.Height, text.Width + 4, text.Height);

      // line
      dc.DrawTick(accentBrush, label.x, LastY, height, DisplayScale);

      // selected sat BG. Fixed in both themes: aqua is bright on either surface
      if (selected)
        dc.DrawRectangle(ctx.FrequencyControl.RadioLink.IsTerrestrial ? Brushes.PaleTurquoise : Brushes.Aqua, null, label.Rect);

      dc.DrawText(text, new(label.x + 2, label.Rect.Top));
    }

    const int SPAN_HEIGHT = 14;
    private void DrawSpan(TransmitterLabel label, DrawingContext dc)
    {
      label.endX = CorrectedFreqToPixel(label.Pass, DateTime.UtcNow, label.Frequency + (long)label.Span!);
      if (label.x > width || label.endX < 0) return;

      // endX is not less than x, the downlink range is positive
      Rect r = new(label.x, height - SPAN_HEIGHT - 1, Math.Max(0, label.endX - label.x), SPAN_HEIGHT);

      bool isNow = label.Pass.StartTime <= DateTime.UtcNow && label.Pass.EndTime >= DateTime.UtcNow;
      DrawBox(dc, isNow ? ActiveSpanBrush : IdleSpanBrush, this.ThemeBrush(isNow ? "AccentText" : "TextMuted"), r);
    }

    private void DrawTriangle(TransmitterLabel label, DrawingContext dc, Brush brush, Pen pen)
    {
      if (label.Span != null && label.Span != 0) return;
      if (label.x < 0 || label.x > width) return;

      double x = label.x + 0.5;
      double y = height - 1;
      dc.DrawPolyline(brush, pen, [new(x, y), new(x - 5, y - 9), new(x + 5, y - 9), new(x, y)]);
    }




    //----------------------------------------------------------------------------------------------
    //                                        labels
    //----------------------------------------------------------------------------------------------
    public void BuildLabels()
    {
      if (ctx == null) return;

      var now = DateTime.UtcNow;
      Labels.Clear();

      bool hamBand = ctx.Sdr == null || SatnogsDbTransmitter.IsHamFrequency(ctx.FrequencyControl.GetSdrRfCenter());
      SatellitePasses passes = hamBand ? ctx.HamPasses : ctx.SdrPasses;
      
      foreach (var pass in passes.Passes)
        if (pass.StartTime < now.AddMinutes(6) && pass.EndTime > now.AddMinutes(-25))
        {
          var transmitters = pass.Satellite.Transmitters.Where(tx => tx.alive);
          var freqs = transmitters.Select(tx => tx.DownlinkLow).Distinct();

          foreach (var freq in freqs)
            Labels.Add(new TransmitterLabel(pass, freq));
        }
    }

    internal TransmitterLabel? GetLabelUnderCursor(Point location)
    {
      return VisibleLabels.FirstOrDefault(label => label.Rect.Contains(location));
    }

    internal bool IsFrequencyVisible(double value)
    {
      var x = FreqToPixel(value);
      return x >= 0 && x < width;
    }

    internal TransmitterLabel? GetTransponderUnderCursor(double x)
    {
      return Labels.FirstOrDefault(label => label.Transponder != null && x >= label.x  && x <= label.endX);      
    }

    internal bool IsMouseInFilter(double x, double margin = 0)
    {
      if (!HasTunedDownlink) return false;

      var rect = GetPassbandRect();
      return x >= rect.Left - margin && x <= rect.Right + margin;
    }
  }
}
