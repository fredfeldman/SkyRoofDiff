using System.Windows.Media;

namespace SkyRoof
{
  // The colors of Theme as WPF brushes
  internal static class WpfBrushes
  {
    // the theme does not change while the program is running
    public static readonly SolidColorBrush VhfTint = Create(Theme.VhfTint);
    public static readonly SolidColorBrush UhfTint = Create(Theme.UhfTint);
    public static readonly SolidColorBrush Now = Create(Theme.Now);

    public static SolidColorBrush Create(System.Drawing.Color color)
    {
      var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B));
      brush.Freeze();
      return brush;
    }
  }
}
