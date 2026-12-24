using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Media;
  using System.Windows.Threading;

  public class Ft4AmplitudeBar : FrameworkElement
  {
    private const float Alpha = 0.1f;
    private float Amplitude = 0.01f;
    private int Invalidating;

    // called on the audio thread
    public void UpdateAmplitude(DataEventArgs<float> e, float scale=1)
    {
      // an empty block has no amplitude to show. LINQ would throw on it, and this runs on the
      // audio thread for every block, so scan the block with a plain loop
      if (e.Count == 0) return;

      float max = 0;
      for (int i = 0; i < e.Count; i++) max = Math.Max(max, Math.Abs(e.Data[i]));
      max *= scale;

      if (max > Amplitude)
        Amplitude = max;
      else
        Amplitude = Amplitude * (1 - Alpha) + max * Alpha;

      // no more than one request at a time
      if (Interlocked.Exchange(ref Invalidating, 1) == 0)
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { Invalidating = 0; InvalidateVisual(); });
    }

    internal string GetTooltip()
    {
      return $"RX Amplitude  {Dsp.ToDb2(Amplitude):F0} dBFS";
    }

    protected override void OnRender(DrawingContext dc)
    {
      var fgBrush = Amplitude >= 0.1f ? Brushes.Red : Brushes.PaleGreen;

      double w = ActualWidth;
      double h = ActualHeight;

      double y = -Dsp.ToDb2(Amplitude);
      y = Math.Max(0, Math.Min(h, y));

      dc.DrawRectangle(this.ThemeBrush("BorderSubtle"), null, new(0, 0, w, y));
      dc.DrawRectangle(fgBrush, null, new(0, y, w, h - y));
    }
  }
}
