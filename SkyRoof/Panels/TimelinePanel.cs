using Serilog;
using VE3NEA.Clock;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Automation;
  using System.Windows.Input;
  using System.Windows.Media;

  // The panel has no controls, it draws everything in OnRender
  public class TimelinePanel : WpfPanel
  {
    private const double MaxPixelsPerMinute = 60; // at max zoom, 1 pixel = 1 second. The pixels here are those of WPF, 1/96 inch
    private double ScaleHeight;
    private double TopMargin;
    private double DisplayScale;

    private static readonly TimeSpan HistoryTimeSpan = TimeSpan.FromMinutes(-30);
    private static readonly TimeSpan PredictionTimeSpan = TimeSpan.FromDays(2);
    private static double TotalMinutes = PredictionTimeSpan.Subtract(HistoryTimeSpan).TotalMinutes;

    private Context ctx;
    private double PixelsPerMinute;
    private DateTime LastAdvanceTime;
    private TimeSpan LeftSpan = TimeSpan.FromMinutes(5); // Now minus time at leftmost pixel
    double Zoom = 16;
    private readonly DrawingToolTip ToolTipOnLabel;




    public TimelinePanel(Context ctx)
    {
      Log.Information("Creating TimelinePanel");
      this.ctx = ctx;
      ClipToBounds = true;
      AutomationProperties.SetName(this, "Timeline of satellite passes");
      ToolTipOnLabel = new(this);

      ctx.TimelinePanel = this;
    }

    protected override void OnClosing()
    {
      Log.Information("Closing TimelinePanel");
      ToolTipOnLabel.Hide();
      ctx.TimelinePanel = null;
    }

    // UTC or local time
    internal void RefreshTimes()
    {
      InvalidateVisual();
    }

    internal void Advance()
    {
      if ((DateTime.UtcNow - LastAdvanceTime).TotalMinutes < 0.5 / PixelsPerMinute) return;
      LastAdvanceTime = DateTime.UtcNow;

      InvalidateVisual();
    }





    //----------------------------------------------------------------------------------------------
    //                                          draw
    //----------------------------------------------------------------------------------------------
    private static readonly Brush ShadowBrush = WpfBrushes.Create(System.Drawing.Color.FromArgb(25, 0, 0, 0));

    private static readonly Brush SkyBrush = CreateSkyBrush();
    private Brush TextBrush = null!;

    private static Brush CreateSkyBrush()
    {
      var brush = new LinearGradientBrush(WpfBrushes.Create(Theme.TimelineTop).Color, WpfBrushes.Create(Theme.TimelineBottom).Color, 90);
      brush.Freeze();
      return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
      TextBrush = this.ThemeBrush("Text");
      DisplayScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
      TopMargin = this.CreateText("0", TextBrush).Height;
      ScaleHeight = TopMargin * 2 + 7;

      // no place for the chart
      if (ActualWidth < 1 || ActualHeight <= ScaleHeight + TopMargin)
      {
        SatLabels.Clear();
        return;
      }

      ValidateZoom();
      ValidateLeftSpan();
      // the scale is drawn in the zone the clock widget is set to. DrawPasses converts back to
      // UTC, so the humps land on the same pixels in either mode
      var now = ClockWidget.Now;

      DrawBg(dc, now);
      DrawDateLabels(dc, now);
      DrawtimeLabels(dc, now);
      DrawElevationlabels(dc);
      DrawPasses(dc, now);
    }

    // todo: bg brightness for day/night
    private void DrawBg(DrawingContext dc, DateTime now)
    {
      // chart
      double chartHeight = ActualHeight - ScaleHeight;
      dc.DrawRectangle(SkyBrush, null, new(0, 0, ActualWidth, chartHeight));

      // time scale
      dc.DrawRectangle(this.ThemeBrush("Window"), null, new(0, chartHeight, ActualWidth, ScaleHeight));

      // past time shadow
      double x = TimeToPixel(now, now);
      if (x > 0) dc.DrawRectangle(ShadowBrush, null, new(0, 0, x, chartHeight));
    }




    //----------------------------------------------------------------------------------------------
    //                                    draw labels
    //----------------------------------------------------------------------------------------------
    private void DrawDateLabels(DrawingContext dc, DateTime now)
    {
      var date1 = now.Date;
      double x1 = -1;
      double x2;

      do
      {
        var date2 = date1.AddDays(1);
        x2 = Math.Min(ActualWidth, TimeToPixel(date2, now));
        dc.DrawTick(TextBrush, x2, ActualHeight - ScaleHeight, ActualHeight, DisplayScale);

        // the date names the zone the whole scale is drawn in. Where the day is too narrow for
        // that, the date alone is shown rather than nothing
        var label = this.CreateText($"{date1:MMM dd} ({ClockWidget.ModeName})", TextBrush);
        if (x2 - x1 <= label.Width + 18) label = this.CreateText($"{date1:MMM dd}", TextBrush);
        if (x2 - x1 > label.Width + 18)
          dc.DrawText(label, new((x1 + x2 - label.Width) / 2, ActualHeight - label.Height - 1));

        date1 = date2;
        x1 = Math.Max(-1, x2);
      }
      while (x2 < ActualWidth);
    }


    double[] Steps = [1, 2, 5, 10, 20, 30, 60, 120, 240, 360, 720];
    double[] SmallSteps = [1 / 6d, 1 / 2d, 1, 2, 5, 5, 15, 30, 60, 60, 120];

    private void DrawtimeLabels(DrawingContext dc, DateTime now)
    {
      // compute steps
      TimeSpan step = TimeSpan.Zero;
      TimeSpan smallStep = TimeSpan.Zero;

      for (int i = 0; i < Steps.Count(); i++)
        if (Steps[i] * PixelsPerMinute > 59)
        {
          step = TimeSpan.FromMinutes(Steps[i]);
          smallStep = TimeSpan.FromMinutes(SmallSteps[i]);
          break;
        }
      if (step == TimeSpan.Zero) return;

      // draw ticks
      var time = TruncateTime(now.Add(HistoryTimeSpan), smallStep);
      var x = TimeToPixel(time, now);
      while (x < ActualWidth)
      {
        dc.DrawTick(TextBrush, x, ActualHeight - ScaleHeight, ActualHeight - ScaleHeight + 5, DisplayScale);
        time = time.Add(smallStep);
        x = TimeToPixel(time, now);
      }

      // draw labels
      time = TruncateTime(now.Add(HistoryTimeSpan), step);
      x = TimeToPixel(time, now);
      while (x < ActualWidth)
      {
        var label = this.CreateText($"{time:HH:mm}", TextBrush);
        dc.DrawText(label, new(x - label.Width / 2, ActualHeight - ScaleHeight + 7));

        dc.DrawTick(TextBrush, x, ActualHeight - ScaleHeight, ActualHeight - ScaleHeight + 10, DisplayScale);
        time = time.Add(step);
        x = TimeToPixel(time, now);
      }
    }

    private void DrawElevationlabels(DrawingContext dc)
    {
      double y = ActualHeight - ScaleHeight;
      double dy = (y - TopMargin) / 3;
      for (int el = 0; el <= 90; el += 30)
      {
        dc.DrawRectangle(TextBrush, null, new(0, Math.Floor(y * DisplayScale) / DisplayScale, 7, 1 / DisplayScale));
        dc.DrawText(this.CreateText($"{el:00}°", TextBrush), new(8, y - TopMargin));
        y -= dy;
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                    draw passes
    //----------------------------------------------------------------------------------------------
    private readonly Dictionary<SatnogsDbSatellite, int> SatColorIndices = new();

    // hand-picked colors for the humps
    private const string ColorsString =
      "#FF0000,#FF8000,#FFBF00,#B2B200,#ACE600,#00E600,#00CC66,#00CCCC,#00ACE6,#1A8CFF,#9999FF,#B266FF,#FF33FF,#FF3399";
    private static System.Drawing.Color[] SatColors = ColorsString.Split([',']).Select(System.Drawing.ColorTranslator.FromHtml).ToArray();
    private static Pen[] SatPens = SatColors.Select(c => WpfDrawing.CreatePen(WpfBrushes.Create(c))).ToArray();
    private static Brush[] SatBrushes = SatColors.Select(c => WpfBrushes.Create(System.Drawing.Color.FromArgb(50, c))).ToArray();

    // in the order of drawing, the last one is on top
    private readonly List<(Rect Rect, SatellitePass Pass)> SatLabels = new();

    private int getColorIndex(SatnogsDbSatellite sat)
    {
      if (!SatColorIndices.ContainsKey(sat))
        SatColorIndices[sat] = SatColorIndices.Count % SatBrushes.Length;
      return SatColorIndices[sat];
    }

    private void DrawPasses(DrawingContext dc, DateTime now)
    {
      SatLabels.Clear();
      if (ctx.GroupPasses == null) return;
      var passes = ctx.GroupPasses.Passes.Where(p => !p.Geostationary);

      now = now.ToUniversalTime();
      double y0 = ActualHeight - ScaleHeight;
      double scaleY = (y0 - TopMargin) / 90;

      foreach (var pass in passes)
      {
        // skip if not visible
        var firstUtc = pass.StartTime;
        var firstX = TimeToPixel(firstUtc, now);
        var lastX = TimeToPixel(pass.EndTime, now);
        if (lastX < 0 || firstX > ActualWidth) continue;

        // hump
        var points = pass.ComputeHump((float)firstX, (float)y0, (float)PixelsPerMinute, (float)scaleY);
        int colorIndex = getColorIndex(pass.Satellite);
        dc.DrawPolyline(SatBrushes[colorIndex], SatPens[colorIndex], points.Select(p => new Point(p.X, p.Y)).ToArray());

        // label
        var text = this.CreateText(pass.Satellite.name, TextBrush);
        var rect = new Rect(
          TimeToPixel(pass.CulminationTime, now) - text.Width / 2,
          y0 - pass.MaxElevation * scaleY - text.Height,
          text.Width, text.Height);

        dc.DrawText(text, rect.TopLeft);
        SatLabels.Add((rect, pass));
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                    viewport
    //----------------------------------------------------------------------------------------------
    private void ValidateZoom()
    {
      double minPixelsPerMinute = ActualWidth / TotalMinutes;
      double maxZoom = MaxPixelsPerMinute / minPixelsPerMinute;
      Zoom = Math.Max(1, Math.Min(maxZoom, Zoom));
      PixelsPerMinute = minPixelsPerMinute * Zoom;
    }

    private void ValidateLeftSpan()
    {
      var maxLeftOffset = TimeSpan.FromMinutes(ActualWidth / PixelsPerMinute - TotalMinutes);
      if (LeftSpan > -HistoryTimeSpan) LeftSpan = -HistoryTimeSpan;
      if (LeftSpan < maxLeftOffset) LeftSpan = maxLeftOffset;
    }

    private double TimeToPixel(DateTime time, DateTime now)
    {
      return (time - (now - LeftSpan)).TotalMinutes * PixelsPerMinute;
    }

    private DateTime PixelToTime(double x, DateTime now)
    {
      return now - LeftSpan + TimeSpan.FromMinutes(x / PixelsPerMinute);
    }

    DateTime TruncateTime(DateTime time, TimeSpan span)
    {
      return new DateTime((time.Ticks / span.Ticks) * span.Ticks, time.Kind);
    }




    //----------------------------------------------------------------------------------------------
    //                                        mouse
    //----------------------------------------------------------------------------------------------
    private double MouseDownX;
    private TimeSpan MouseDownLeftSpan;
    private Point MouseMovePos;
    private bool Dragging;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
      base.OnMouseWheel(e);
      e.Handled = true;
      if (PixelsPerMinute == 0) return;

      double x = e.GetPosition(this).X;
      var now = ClockWidget.Now;
      var timeUnderCursor = PixelToTime(x, now);

      double dZoom = e.Delta / 120d;// WHEEL_DELTA;
      Zoom *= Math.Pow(2, dZoom / 4d);
      ValidateZoom();

      LeftSpan -= timeUnderCursor - PixelToTime(x, now);

      // the label moves away from it
      ToolTipOnLabel.Hide();
      InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
      base.OnMouseLeftButtonDown(e);

      var location = e.GetPosition(this);
      MouseDownX = location.X;
      MouseDownLeftSpan = LeftSpan;
      CaptureMouse();

      if (GetPassAt(location, out _) is SatellitePass pass)
      {
        ctx.SatelliteSelector.SetSelectedSatellite(pass.Satellite);
        ctx.SatelliteSelector.SetSelectedPass(pass);
      }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
      base.OnMouseMove(e);

      var location = e.GetPosition(this);
      if (location == MouseMovePos) return;
      MouseMovePos = location;

      // moving with button pressed: switch to dragging
      if (IsMouseCaptured && !Dragging && Math.Abs(location.X - MouseDownX) > 2)
      {
        Dragging = true;
        Cursor = Cursors.ScrollWE;
        ToolTipOnLabel.Hide();
      }

      // dragging: scroll
      if (Dragging)
      {
        LeftSpan = MouseDownLeftSpan - TimeSpan.FromMinutes((MouseDownX - location.X) / PixelsPerMinute);
        ValidateLeftSpan();
        InvalidateVisual();
      }

      // moving over label: show tooltip
      else if (GetPassAt(location, out var rect) is SatellitePass pass)
      {
        Cursor = Cursors.Hand;
        ToolTipOnLabel.Show(pass.Satellite.name, pass.Satellite.GetTooltipText() + "\n\n" + string.Join("\n", pass.GetTooltipText(false)), rect);
      }

      // hide tooltip
      else
      {
        Cursor = null;
        ToolTipOnLabel.Hide();
      }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
      base.OnMouseLeftButtonUp(e);
      ReleaseMouseCapture();
    }

    // the button is released, or another window has taken the mouse
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
      base.OnLostMouseCapture(e);
      Dragging = false;
      Cursor = null;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
      base.OnMouseLeave(e);
      ToolTipOnLabel.Hide();
    }

    private SatellitePass? GetPassAt(Point point, out Rect rect)
    {
      (rect, var pass) = SatLabels.LastOrDefault(label => label.Rect.Contains(point));
      return pass;
    }
  }
}
