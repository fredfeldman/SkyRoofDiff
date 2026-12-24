using System.Text;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Media;

  internal partial class QsoScheduleForm : DialogWindow
  {
    private readonly QsoSchedulerPanel.OverlapPass overlap;
    private readonly ImageSource OkImage = WpfDrawing.LoadImage(Properties.Resources.ok);
    private readonly ImageSource XMarkImage = WpfDrawing.LoadImage(Properties.Resources.xmark);
    private readonly Brush SkyBrush = WpfBrushes.Create(Theme.SkyRealTimeDisk);
    private readonly Pen GridPen = WpfDrawing.CreatePen(Brushes.Teal);
    private readonly Pen CommonPathPen = WpfDrawing.CreatePen(Brushes.Green, 5);

    internal QsoScheduleForm(QsoSchedulerPanel.OverlapPass overlap)
    {
      this.overlap = overlap;
      ClosesOnEscape = true;

      InitializeComponent();

      Title = $"QSO Schedule  -  {overlap.Satellite.name}  #{overlap.OrbitNumber}";
      SetupDetails();
    }




    //----------------------------------------------------------------------------------------------
    //                                       details text
    //----------------------------------------------------------------------------------------------
    private void SetupDetails()
    {
      var sb = new StringBuilder();
      sb.AppendLine($"Satellite:  {overlap.Satellite.name}     Orbit:  #{overlap.OrbitNumber}" +
        (overlap.Geostationary ? "   (Geostationary)" : ""));

      var localStart = overlap.CommonStart.ToLocalTime();
      var localEnd = overlap.CommonEnd.ToLocalTime();
      sb.AppendLine($"Common segment (local):   {localStart:yyyy-MM-dd  HH:mm:ss}  to  {localEnd:HH:mm:ss}");
      sb.AppendLine($"Common segment (UTC):     {overlap.CommonStart:yyyy-MM-dd  HH:mm:ss}  to  {overlap.CommonEnd:HH:mm:ss}");

      var duration = overlap.CommonEnd - overlap.CommonStart;
      sb.AppendLine($"Duration:  {Utils.TimespanToString(duration, false)}");

      var now = DateTime.UtcNow;
      string wait;
      if (overlap.CommonStart > now) wait = $"Starts in  {Utils.TimespanToString(overlap.CommonStart - now)}";
      else if (overlap.CommonEnd > now) wait = $"In progress, ends in  {Utils.TimespanToString(overlap.CommonEnd - now)}";
      else wait = "Ended.";
      sb.AppendLine(wait);

      sb.Append($"Max elevation -  Me ({overlap.MySquare}):  {overlap.MyMaxElevation:F0}°     " +
        $"DX ({overlap.DxSquare}):  {overlap.DxMaxElevation:F0}°");

      DetailsLabel.Text = sb.ToString();
    }




    //----------------------------------------------------------------------------------------------
    //                                          paint
    //----------------------------------------------------------------------------------------------
    private void ChartsPanel_Paint(DrawingContext dc)
    {
      double half = ChartsPanel.ActualWidth / 2;

      DrawChart(dc, new(0, 0, half, ChartsPanel.ActualHeight), overlap.MySquare, overlap.MyPass);
      DrawChart(dc, new(half, 0, half, ChartsPanel.ActualHeight), overlap.DxSquare, overlap.DxPass);
    }

    private void DrawChart(DrawingContext dc, Rect area, string label, SatellitePass pass)
    {
      // grid-square label above the chart
      var text = this.CreateText(label, this.ThemeBrush("Text"), typeface: WpfDrawing.BoldTypeface);
      dc.DrawText(text, new(area.X + (area.Width - text.Width) / 2, area.Y + 6));

      double top = text.Height + 14;
      if (area.Height <= top) return;
      var chartArea = new Rect(area.X, area.Y + top, area.Width, area.Height - top);

      DrawBackground(dc, chartArea, out var center, out var radius);
      DrawPath(dc, pass, center, radius);
    }

    private void DrawBackground(DrawingContext dc, Rect area, out Point center, out double radius)
    {
      var textN = this.CreateText("N", Brushes.Teal);
      var textS = this.CreateText("S", Brushes.Teal);
      var textE = this.CreateText("E", Brushes.Teal);
      var textW = this.CreateText("W", Brushes.Teal);

      center = new(area.X + area.Width / 2, area.Y + area.Height / 2);
      double radiusX = area.Width / 2 - Math.Max(textE.Width, textW.Width) - 8;
      double radiusY = area.Height / 2 - Math.Max(textN.Height, textS.Height) - 4;
      radius = Math.Min(radiusX, radiusY);
      if (radius < 10) return;

      // background disc - light teal sky
      dc.DrawEllipse(SkyBrush, null, center, radius, radius);

      // elevation rings at 30/60 deg
      for (int i = 1; i <= 3; i++) dc.DrawEllipse(null, GridPen, center, radius * i / 3, radius * i / 3);

      // cross-hairs
      dc.DrawLine(GridPen, new(center.X - radius, center.Y), new(center.X + radius, center.Y));
      dc.DrawLine(GridPen, new(center.X, center.Y - radius), new(center.X, center.Y + radius));

      // compass labels
      dc.DrawText(textN, new(center.X - textN.Width / 2, center.Y - radius - textN.Height - 2));
      dc.DrawText(textS, new(center.X - textS.Width / 2, center.Y + radius + 2));
      dc.DrawText(textE, new(center.X + radius + 4, center.Y - textE.Height / 2));
      dc.DrawText(textW, new(center.X - radius - textW.Width - 4, center.Y - textW.Height / 2));
    }

    private void DrawPath(DrawingContext dc, SatellitePass pass, Point center, double radius)
    {
      if (radius < 10) return;

      // full pass arc in silver
      var fullPoints = pass.Track
        .Where(t => t.Observation != null)
        .Select(t => AzElToXY(center, radius, t.Observation!.Azimuth.Radians, t.Observation.Elevation.Radians))
        .ToArray();
      if (fullPoints.Length < 2) return;

      dc.DrawPolyline(null, WpfDrawing.CreatePen(this.ThemeBrush("BorderStrong"), 2), fullPoints);

      // common segment in green, finely sampled so the endpoints land exactly at common start/end
      const int CommonSteps = 30;
      var commonDur = overlap.CommonEnd - overlap.CommonStart;
      var commonPoints = new List<Point>();
      if (commonDur > TimeSpan.Zero)
      {
        var step = commonDur / CommonSteps;
        for (int i = 0; i <= CommonSteps; i++)
        {
          var utc = overlap.CommonStart + step * i;
          var obs = pass.GetObservationAt(utc);
          if (obs == null) continue;
          commonPoints.Add(AzElToXY(center, radius, obs.Azimuth.Radians, obs.Elevation.Radians));
        }
        dc.DrawPolyline(null, CommonPathPen, commonPoints);
      }

      // AOS/LOS icons at the ends of the WHOLE pass
      double iconSize = Math.Min(20, 0.05 * radius + 8);

      DrawIcon(dc, OkImage, fullPoints.First(), iconSize);
      DrawIcon(dc, XMarkImage, fullPoints.Last(), iconSize);
    }

    private static Point AzElToXY(Point center, double radius, double azimuth, double elevation)
    {
      double ro = 1 - elevation / Utils.HalfPi;
      double phi = Utils.HalfPi - azimuth;
      return new(center.X + radius * ro * Math.Cos(phi), center.Y - radius * ro * Math.Sin(phi));
    }

    private static void DrawIcon(DrawingContext dc, ImageSource image, Point location, double size)
    {
      // white background inside the circle so transparent icons stay visible
      dc.DrawEllipse(Brushes.White, null, location, size / 2, size / 2); // fixed: backdrop for the transparent icon
      dc.DrawImage(image, new(location.X - size / 2, location.Y - size / 2, size, size));
    }
  }
}
