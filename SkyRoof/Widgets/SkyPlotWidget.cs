using SGPdotNET.Observation;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Input;
  using System.Windows.Media;
  using System.Windows.Media.Imaging;

  // The polar plot of SkyViewPanel, with the satellites that are up now or with the path of one pass
  public class SkyPlotWidget : FrameworkElement
  {
    private const double COMPASS_FONT_SIZE = 14.7;

    // icons from https://www.iconsdb.com/
    private static readonly BitmapSource OkImage = WpfDrawing.LoadImage(Properties.Resources.ok);
    private static readonly BitmapSource XMarkImage = WpfDrawing.LoadImage(Properties.Resources.xmark);
    private static readonly BitmapSource ArrowImage = WpfDrawing.LoadImage(Properties.Resources.arrow);
    private static readonly BitmapSource SatImage = WpfDrawing.LoadImage(Properties.Resources.satellite);

    private static readonly Brush BlueBrush = WpfBrushes.Create(Theme.SkyRealTimeDisk);
    private static readonly Brush SilverBrush = WpfBrushes.Create(Theme.SkyOrbitDisk);
    private static readonly Brush PinkBrush = WpfBrushes.Create(System.Drawing.Color.FromArgb(50, 255, 0, 0));
    private static readonly Pen TrackPen = WpfDrawing.CreatePen(Brushes.Green, 2);

    // in the order of drawing, the last one is on top
    private readonly List<(Rect Rect, SatellitePass Pass)> SatLabels = new();
    private readonly DrawingToolTip ToolTipOnLabel;
    private SatellitePass? Pass;
    private bool IsOrbit;
    private Point Center;
    private double Radius;

    public Context? ctx;

    public SkyPlotWidget()
    {
      ClipToBounds = true;
      RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
      ToolTipOnLabel = new(this);
    }

    // either the given pass or all passes that are in progress
    internal void Show(bool isOrbit, SatellitePass? pass)
    {
      IsOrbit = isOrbit;
      Pass = pass;
      InvalidateVisual();
    }




    //----------------------------------------------------------------------------------------------
    //                                          draw
    //----------------------------------------------------------------------------------------------
    protected override void OnRender(DrawingContext dc)
    {
      SatLabels.Clear();

      // this also makes the whole area sensitive to the mouse
      dc.DrawRectangle(this.ThemeBrush("Surface"), null, new(0, 0, ActualWidth, ActualHeight));

      if (ctx == null || !DrawBackground(dc)) return;
      DrawRotatorPosition(dc);

      if (IsOrbit) DrawPass(dc, Pass);
      else DrawRealTime(dc);
    }

    private void DrawRotatorPosition(DrawingContext dc)
    {
      if (!ctx!.RotatorControl.IsRunning()) return;
      if (ctx.RotatorControl.AntBearing == null) return;

      // Use Az/El (radians) for coordinate calculations
      var center = AzElToXY(ctx.RotatorControl.AntBearing.Az, ctx.RotatorControl.AntBearing.El);
      double size = 2 * Math.Min(16, 0.04 * Radius + 5);
      dc.DrawEllipse(PinkBrush, null, center, size, size);
    }

    private bool DrawBackground(DrawingContext dc)
    {
      // the compass labels are in the grid's color
      var brush = IsOrbit ? this.ThemeBrush("TextMuted") : Brushes.Teal;
      var textN = this.CreateText("N", brush, COMPASS_FONT_SIZE);
      var textS = this.CreateText("S", brush, COMPASS_FONT_SIZE);
      var textE = this.CreateText("E", brush, COMPASS_FONT_SIZE);
      var textW = this.CreateText("W", brush, COMPASS_FONT_SIZE);

      Center = new(ActualWidth / 2, ActualHeight / 2);
      double radiusX = Center.X - Math.Max(textE.Width, textW.Width) - 5;
      double radiusY = Center.Y - Math.Max(textN.Height, textS.Height) - 1;
      Radius = Math.Min(radiusX, radiusY);
      if (Radius < 10) return false;

      dc.DrawEllipse(IsOrbit ? SilverBrush : BlueBrush, null, Center, Radius, Radius);

      // circles
      var pen = WpfDrawing.CreatePen(brush);
      for (int i = 1; i <= 3; i++) dc.DrawEllipse(null, pen, Center, Radius * i / 3, Radius * i / 3);

      // straight lines
      dc.DrawLine(pen, new(Center.X - Radius, Center.Y), new(Center.X + Radius, Center.Y));
      dc.DrawLine(pen, new(Center.X, Center.Y - Radius), new(Center.X, Center.Y + Radius));

      dc.DrawText(textN, new(Center.X - textN.Width / 2, Center.Y - Radius - textN.Height));
      dc.DrawText(textS, new(Center.X - textS.Width / 2, Center.Y + Radius));
      dc.DrawText(textE, new(Center.X + Radius + 4, Center.Y - textE.Height / 2));
      dc.DrawText(textW, new(Center.X - Radius - textW.Width - 4, Center.Y - textW.Height / 2));
      return true;
    }

    private void DrawRealTime(DrawingContext dc)
    {
      foreach (var pass in ctx!.GroupPasses.Passes.Where(p => p.IsActive())) DrawPass(dc, pass);
    }

    private void DrawPass(DrawingContext dc, SatellitePass? pass)
    {
      if (pass == null) return;

      // compute track points
      var points = pass.Track.Where(p => p.Observation != null).Select(p => ObservationToXY(p.Observation!)).ToArray();
      if (points.Length < 2) return;

      // draw track
      dc.DrawPolyline(null, TrackPen, points);

      // draw end icons
      double size = Math.Min(16, 0.04 * Radius + 5);
      DrawImage(dc, OkImage, points.First(), 0, size / OkImage.PixelWidth, true);
      DrawImage(dc, XMarkImage, points.Last(), 0, size / XMarkImage.PixelWidth, true);

      // draw arrow in the middle
      int idx = points.Length / 2;
      double angle = ComputeAngle(points[idx - 1], points[Math.Min(idx + 1, points.Length - 1)]);
      DrawImage(dc, ArrowImage, points[idx], angle, 0.8 * size / ArrowImage.PixelWidth);

      // sat
      if (pass.IsActive()) DrawSat(dc, pass);
    }




    //----------------------------------------------------------------------------------------------
    //                                   helper functions
    //----------------------------------------------------------------------------------------------
    private void DrawSat(DrawingContext dc, SatellitePass pass)
    {
      var now = DateTime.UtcNow;
      var obs = pass.GetObservationAt(now);
      if (obs == null) return;

      var location = ObservationToXY(obs);
      double scale = Math.Min(1, 0.5 + 0.0013 * Radius);
      DrawImage(dc, SatImage, location, ComputeDirection(pass, now) + 45, scale);

      var typeface = pass.Satellite == ctx!.SatelliteSelector.SelectedSatellite ? WpfDrawing.BoldTypeface : WpfDrawing.TextTypeface;
      var text = this.CreateText(pass.Satellite.name, this.ThemeBrush("Text"), typeface: typeface);
      double offset = SatImage.PixelHeight / 3d * scale;
      var rect = new Rect(location.X + offset, Math.Max(0, location.Y - text.Height - offset), text.Width, text.Height);
      if (rect.Right > ActualWidth) rect.X -= 2 * offset + rect.Width;
      dc.DrawText(text, rect.TopLeft);
      SatLabels.Add((rect, pass));
    }

    private static void DrawImage(DrawingContext dc, BitmapSource image, Point center, double angle, double scale, bool whiteBg = false)
    {
      double width = image.PixelWidth * scale, height = image.PixelHeight * scale;
      if (whiteBg) dc.DrawEllipse(Brushes.White, null, center, width / 2, height / 2); // fixed: backdrop for the transparent icon

      dc.PushTransform(new RotateTransform(angle, center.X, center.Y));
      dc.DrawImage(image, new(center.X - width / 2, center.Y - height / 2, width, height));
      dc.Pop();
    }

    private double ComputeDirection(SatellitePass pass, DateTime utc)
    {
      if (pass.Geostationary) return 0;

      var obs1 = pass.GetObservationAt(utc.AddSeconds(-10));
      if (obs1 == null) return 0;

      var obs2 = pass.GetObservationAt(utc.AddSeconds(10));
      if (obs2 == null) return 0;

      return ComputeAngle(ObservationToXY(obs1), ObservationToXY(obs2));
    }

    private static double ComputeAngle(Point p1, Point p2)
    {
      return Math.Atan2(p2.Y - p1.Y, p2.X - p1.X) * 180 / Math.PI;
    }

    private Point ObservationToXY(TopocentricObservation obs)
    {
      return AzElToXY(obs.Azimuth.Radians, obs.Elevation.Radians);
    }

    private Point AzElToXY(double azimuth, double elevation)
    {
      double ro = 1 - elevation / Utils.HalfPi;
      double phi = Utils.HalfPi - azimuth;

      return new(Center.X + Radius * ro * Math.Cos(phi), Center.Y - Radius * ro * Math.Sin(phi));
    }

    private SatellitePass? GetPassAt(Point point, out Rect rect)
    {
      (rect, var pass) = SatLabels.LastOrDefault(label => label.Rect.Contains(point));
      return pass;
    }




    //----------------------------------------------------------------------------------------------
    //                                        mouse
    //----------------------------------------------------------------------------------------------
    private Point MouseMovePos;

    protected override void OnMouseMove(MouseEventArgs e)
    {
      base.OnMouseMove(e);

      var location = e.GetPosition(this);
      if (location == MouseMovePos) return;
      MouseMovePos = location;

      if (GetPassAt(location, out var rect) is SatellitePass pass)
      {
        Cursor = Cursors.Hand;
        ToolTipOnLabel.Show(pass.Satellite.name, pass.Satellite.GetTooltipText() + "\n\n" + string.Join("\n", pass.GetTooltipText(false)), rect);
      }
      else
      {
        Cursor = null;
        ToolTipOnLabel.Hide();
      }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
      base.OnMouseLeftButtonDown(e);
      if (GetPassAt(e.GetPosition(this), out _) is SatellitePass pass) ctx!.SatelliteSelector.SetSelectedSatellite(pass.Satellite);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
      base.OnMouseLeave(e);
      ToolTipOnLabel.Hide();
    }
  }
}
