using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Media;
  using System.Windows.Threading;

  public class Ft4TimeBar : FrameworkElement
  {
    private readonly Ft4Slot Slot = new();
    private readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(40) };

    // set on the thread of the sender
    public volatile bool Transmitting;

    public Ft4TimeBar()
    {
      Timer.Tick += (s, e) => InvalidateVisual();
      IsVisibleChanged += (s, e) => Timer.IsEnabled = IsVisible;
    }

    protected override void OnRender(DrawingContext dc)
    {
      Slot.Utc = DateTime.UtcNow;

      double activeSeconds = NativeFT4Coder.ENCODE_SAMPLE_COUNT / NativeFT4Coder.SAMPLING_RATE;
      double activeFraction = activeSeconds / NativeFT4Coder.TIMESLOT_SECONDS;
      double currentFraction = Slot.SecondsIntoSlot / NativeFT4Coder.TIMESLOT_SECONDS;

      // tx colors
      var FgBrush = Brushes.Red;
      var BgBrush = Brushes.LightCoral;

      // rx colors
      if (!Transmitting || Slot.SecondsIntoSlot > activeSeconds)
      {
        FgBrush = Slot.Odd ? Brushes.Olive : Brushes.Teal;
        BgBrush = Slot.Odd ? Brushes.Khaki : Brushes.SkyBlue;
      }

      double w = ActualWidth;
      double h = ActualHeight;

      double x1 = Math.Clamp(currentFraction, 0, 1) * w;
      double x2 = activeFraction * w;
      double x3 = Math.Max(x1, x2);

      dc.DrawRectangle(FgBrush, null, new(0, 0, x1, h));
      if (x2 > x1) dc.DrawRectangle(BgBrush, null, new(x1, 0, x2 - x1, h));
      dc.DrawRectangle(this.ThemeBrush("BorderSubtle"), null, new(x3, 0, w - x3, h));
    }
  }
}
