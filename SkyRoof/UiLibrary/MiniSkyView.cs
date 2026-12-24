namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Media;

  // The path of a satellite pass, or a part of it, in a small polar plot
  public class MiniSkyView : FrameworkElement
  {
    private static readonly Pen GridPen = WpfDrawing.CreatePen(Brushes.Silver); // fixed: silver in both themes
    private static readonly Pen PathPen = WpfDrawing.CreatePen(WpfBrushes.Now, 2);

    public static readonly DependencyProperty PassProperty = DependencyProperty.Register(nameof(Pass), typeof(SatellitePass),
      typeof(MiniSkyView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    // coordinates in the range of -1..1, used if there is no Pass. XAML does not accept an array type in a template
    public static readonly DependencyProperty PathProperty = DependencyProperty.Register(nameof(Path), typeof(IReadOnlyList<System.Drawing.PointF>),
      typeof(MiniSkyView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<System.Drawing.PointF>? Path { get => (IReadOnlyList<System.Drawing.PointF>?)GetValue(PathProperty); set => SetValue(PathProperty, value); }

    public SatellitePass? Pass { get => (SatellitePass?)GetValue(PassProperty); set => SetValue(PassProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
      double radius = Math.Min(ActualWidth, ActualHeight) / 2 - 1;
      if (radius <= 0) return;
      var center = new Point(ActualWidth / 2, ActualHeight / 2);

      // grid
      dc.DrawEllipse(null, GridPen, center, radius, radius);
      dc.DrawEllipse(null, GridPen, center, radius / 2, radius / 2);
      dc.DrawLine(GridPen, new(center.X - radius, center.Y), new(center.X + radius, center.Y));
      dc.DrawLine(GridPen, new(center.X, center.Y - radius), new(center.X, center.Y + radius));

      // computed here, i.e. only for the passes that are on the screen
      Pass?.MakeMiniPath();
      if ((Pass == null ? Path : Pass.MiniPath) is not { Count: > 1 } path) return;

      // path
      var points = path.Select(p => new Point(center.X + p.X * radius, center.Y - p.Y * radius)).ToArray();
      dc.DrawPolyline(null, PathPen, points);

      // end points
      dc.DrawEllipse(WpfBrushes.Now, null, points.First(), 3, 3);
      dc.DrawEllipse(Brushes.Red, null, points.Last(), 3, 3);
    }
  }
}
