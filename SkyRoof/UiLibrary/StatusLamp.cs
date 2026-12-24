using System.Windows;
using System.Windows.Media;

namespace SkyRoof
{
  // A colored lamp with a caption in the status bar. Looks are in MainWindow.xaml
  public class StatusLamp : System.Windows.Controls.Button
  {
    public static readonly DependencyProperty LampBrushProperty = DependencyProperty.Register(
      nameof(LampBrush), typeof(System.Windows.Media.Brush), typeof(StatusLamp), new PropertyMetadata(System.Windows.Media.Brushes.Gray));

    public System.Windows.Media.Brush LampBrush
    {
      get => (System.Windows.Media.Brush)GetValue(LampBrushProperty);
      set => SetValue(LampBrushProperty, value);
    }

    public System.Drawing.Color LampColor
    {
      set => LampBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(value.R, value.G, value.B));
    }
  }
}