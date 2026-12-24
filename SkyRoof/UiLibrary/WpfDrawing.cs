using System.Globalization;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Controls.Primitives;
  using System.Windows.Media;
  using System.Windows.Media.Imaging;
  using System.Windows.Threading;

  // Helpers of the elements that draw themselves in OnRender
  internal static class WpfDrawing
  {
    public static readonly Typeface TextTypeface = new("Segoe UI");
    public static readonly Typeface BoldTypeface = new(new("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    public const double FONT_SIZE = 12;

    // a neutral color from the theme of UILibrary
    public static Brush ThemeBrush(this FrameworkElement element, string name)
    {
      return (Brush)element.FindResource("Ui.Brush." + name);
    }

    public static FormattedText CreateText(this Visual visual, string text, Brush brush, double size = FONT_SIZE, Typeface? typeface = null)
    {
      return new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface ?? TextTypeface, size, brush,
        VisualTreeHelper.GetDpi(visual).PixelsPerDip);
    }

    public static Pen CreatePen(Brush brush, double thickness = 1)
    {
      var pen = new Pen(brush, thickness);
      pen.Freeze();
      return pen;
    }

    // an open line, the area under it is filled if there is a brush
    public static void DrawPolyline(this DrawingContext dc, Brush? brush, Pen pen, IReadOnlyList<Point> points)
    {
      if (points.Count < 2) return;

      var geometry = new StreamGeometry();
      using (var context = geometry.Open())
      {
        context.BeginFigure(points[0], brush != null, false);
        context.PolyLineTo(points.Skip(1).ToArray(), true, true);
      }
      geometry.Freeze();
      dc.DrawGeometry(brush, pen, geometry);
    }

    // a thin vertical line that is sharp at any scaling of the display
    public static void DrawTick(this DrawingContext dc, Brush brush, double x, double top, double bottom, double scale)
    {
      double width = Math.Max(1, Math.Floor(scale)) / scale;
      dc.DrawRectangle(brush, null, new(Math.Floor(x * scale) / scale, top, width, Math.Max(0, bottom - top)));
    }

    public static BitmapSource LoadImage(byte[] bytes)
    {
      using var stream = new MemoryStream(bytes);
      return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    // keeps the transparency
    public static BitmapSource LoadImage(System.Drawing.Bitmap bitmap)
    {
      using var stream = new MemoryStream();
      bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
      return LoadImage(stream.ToArray());
    }
  }




  // The part of a control that is drawn by the code of that control
  public class DrawingArea : FrameworkElement
  {
    public event Action<DrawingContext>? Paint;

    protected override void OnRender(DrawingContext dc)
    {
      Paint?.Invoke(dc);
    }
  }




  // The tooltip of a thing drawn on an element, the ToolTip property is only for the whole element
  internal class DrawingToolTip
  {
    private readonly ToolTip ToolTip = new() { Placement = PlacementMode.Right };
    private readonly TextBlock TitleBlock = new() { FontWeight = FontWeights.Bold };
    private readonly TextBlock TextBlock = new();
    private readonly DispatcherTimer Timer = new();

    public bool IsOpen => ToolTip.IsOpen;
    public string Text => $"{TitleBlock.Text}\n{TextBlock.Text}";

    // the delay is in milliseconds
    public DrawingToolTip(FrameworkElement owner, int delay = 0)
    {
      var panel = new StackPanel();
      panel.Children.Add(TitleBlock);
      panel.Children.Add(TextBlock);
      ToolTip.Content = panel;
      ToolTip.PlacementTarget = owner;

      Timer.Interval = TimeSpan.FromMilliseconds(delay);
      Timer.Tick += (s, e) => { Timer.Stop(); ToolTip.IsOpen = true; };

      owner.IsVisibleChanged += (s, e) => Hide();
    }

    // shows the text to the right of the rectangle
    public void Show(string title, string text, Rect rect)
    {
      bool active = ToolTip.IsOpen || Timer.IsEnabled;
      if (active && title == TitleBlock.Text && text == TextBlock.Text) return;

      // closed first, so that it opens at the new position
      Hide();
      TitleBlock.Text = title;
      TextBlock.Text = text;
      TextBlock.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
      ToolTip.PlacementRectangle = rect;

      if (Timer.Interval == TimeSpan.Zero) ToolTip.IsOpen = true;
      else Timer.Start();
    }

    public void Hide()
    {
      Timer.Stop();
      ToolTip.IsOpen = false;
    }
  }
}
