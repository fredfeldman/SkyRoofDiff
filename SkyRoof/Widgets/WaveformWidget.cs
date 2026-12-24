using System.Globalization;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Controls.Primitives;
  using System.Windows.Input;
  using System.Windows.Media;

  public class WaveformWidget : FrameworkElement
  {
    private const double FONT_SIZE = 12;
    private const double TEXT_HEIGHT = 16;
    private const double SCALE_HEIGHT = TEXT_HEIGHT * 2;
    private const double MARKER_SIZE = 13;
    private const double LARGE_MARKER_SIZE = 15;

    private static readonly Typeface LabelTypeface = new("Segoe UI");
    private static readonly Brush AxisBrush = Brushes.Teal;
    private static readonly Pen AxisPen = CreatePen(AxisBrush);
    private static readonly Pen WaveformPen = CreatePen(Brushes.Aqua);
    private static readonly Pen MarkerPen = CreatePen(Brushes.Black); // fixed: on the black display
    private static readonly Pen PlaybackPen = CreatePen(Brushes.Red);
    private static readonly Pen StoppedPen = CreatePen(Brushes.Red, DashStyles.Dot);

    private readonly List<MarkerInfo> waveformMarkers = [];
    private readonly ToolTip toolTip = new() { Placement = PlacementMode.Mouse };
    private RecordingManager? recordingManager;

    // the waveform is computed from up to 86 million samples, do it only when something changes
    private Geometry? waveformGeometry;
    private object? waveformKey;

    public RecordingManager? RecordingManager
    {
      get => recordingManager;
      set
      {
        if (recordingManager != null) recordingManager.Changed -= RecordingManager_Changed;
        recordingManager = value;
        if (recordingManager != null) recordingManager.Changed += RecordingManager_Changed;
        InvalidateVisual();
      }
    }

    public int GainDb { get; set; }

    public event EventHandler<SeekRequestedEventArgs>? SeekRequested;

    private enum MarkerShape { Circle, Triangle, Square }

    private sealed record MarkerInfo(RecordingEvents.RecordingEvent RecordingEvent, Rect Bounds);

    public sealed class SeekRequestedEventArgs(int position) : EventArgs
    {
      public int Position { get; } = position;
    }

    public WaveformWidget()
    {
      ClipToBounds = true;
      RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
      toolTip.PlacementTarget = this;
      Unloaded += (s, e) => toolTip.IsOpen = false;
    }

    private static Pen CreatePen(Brush brush, DashStyle? dashStyle = null)
    {
      var pen = new Pen(brush, 1) { DashStyle = dashStyle ?? DashStyles.Solid };
      pen.Freeze();
      return pen;
    }




    //----------------------------------------------------------------------------------------------
    //                                        mouse
    //----------------------------------------------------------------------------------------------
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
      base.OnMouseDown(e);

      if (RecordingManager == null || !RecordingManager.IsPlayingBack || RecordingManager.SamplesInBuffer <= 0 || ActualWidth <= 0) return;

      int position = (int)Math.Round(e.GetPosition(this).X * RecordingManager.SamplesInBuffer / ActualWidth);
      SeekRequested?.Invoke(this, new(position));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
      base.OnMouseMove(e);

      string? text = GetMarkerInfo(e.GetPosition(this))?.RecordingEvent.GetTooltipText();
      if (toolTip.IsOpen && text == (string?)toolTip.Content) return;

      // closed first, so that it opens at the new position
      toolTip.IsOpen = false;
      toolTip.Content = text;
      toolTip.IsOpen = !string.IsNullOrEmpty(text);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
      base.OnMouseLeave(e);
      toolTip.IsOpen = false;
    }

    private MarkerInfo? GetMarkerInfo(Point location)
    {
      return waveformMarkers.LastOrDefault(m => m.Bounds.Contains(location));
    }




    //----------------------------------------------------------------------------------------------
    //                                        draw
    //----------------------------------------------------------------------------------------------
    protected override void OnRender(DrawingContext dc)
    {
      var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
      dc.DrawRectangle(Brushes.Black, null, bounds); // fixed: instrument display

      if (RecordingManager == null || ActualWidth < 1) return;

      var waveformRect = new Rect(0, LARGE_MARKER_SIZE, Math.Floor(ActualWidth),
        Math.Max(1, Math.Floor(ActualHeight - SCALE_HEIGHT - LARGE_MARKER_SIZE)));

      DrawAxes(dc, waveformRect);
      DrawWaveformSamples(dc, waveformRect);
      DrawRecordingMarkers(dc, waveformRect);
      DrawTimeScale(dc, waveformRect);
      DrawPlaybackPosition(dc, waveformRect, bounds);
    }

    // the middle of a pixel, where a thin line is sharp
    private static double Snap(double value) => Math.Floor(value) + 0.5;

    private static void DrawVerticalLine(DrawingContext dc, Pen pen, double x, double top, double bottom)
    {
      dc.DrawLine(pen, new(Snap(x), top), new(Snap(x), bottom));
    }

    private static void DrawHorizontalLine(DrawingContext dc, Pen pen, double y, double left, double right)
    {
      dc.DrawLine(pen, new(left, Snap(y)), new(right, Snap(y)));
    }

    private static void DrawAxes(DrawingContext dc, Rect rect)
    {
      DrawHorizontalLine(dc, AxisPen, rect.Top + rect.Height / 2, rect.Left, rect.Right);
      DrawVerticalLine(dc, AxisPen, rect.Left, rect.Top, rect.Bottom);
    }

    private void DrawPlaybackPosition(DrawingContext dc, Rect rect, Rect bounds)
    {
      if (RecordingManager!.SamplesInBuffer <= 0) return;
      if (!RecordingManager.IsPlayingBack && RecordingManager.PlaybackPosition <= 0) return;

      double x = rect.Left + (rect.Width - 1) * RecordingManager.PlaybackPosition / RecordingManager.SamplesInBuffer;
      x = Math.Clamp(x, rect.Left, rect.Right - 1);

      var pen = RecordingManager.IsPlayingBack ? PlaybackPen : StoppedPen;
      DrawVerticalLine(dc, pen, x, bounds.Top, Math.Min(bounds.Bottom, rect.Bottom + 10));
    }

    private void DrawTimeScale(DrawingContext dc, Rect rect)
    {
      double totalSeconds = RecordingManager!.GetVisibleDurationSeconds();
      if (totalSeconds <= 0 || rect.Width <= 10) return;

      double[] stepsSec = { 1, 2, 5, 10, 20, 30, 60, 120, 300, 600, 1200, 1800, 3600 };
      double[] smallStepsSec = { 1.0 / 6.0, 0.5, 1, 2, 5, 10, 30, 60, 150, 300, 600, 900, 1800 };

      double pixelsPerSecond = rect.Width / Math.Max(1.0, totalSeconds);

      int index = Array.FindIndex(stepsSec, s => s * pixelsPerSecond > 59);
      if (index < 0) return;
      double step = stepsSec[index];
      double smallStep = smallStepsSec[index];

      double top = rect.Bottom + 2;
      DrawHorizontalLine(dc, AxisPen, top, rect.Left, rect.Right);

      const int smallLen = 4;
      for (double t = 0; t <= totalSeconds; t += smallStep)
        DrawVerticalLine(dc, AxisPen, rect.Left + t * pixelsPerSecond, top, top + smallLen);

      const int majorLen = 8;
      double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
      for (double t = 0; t <= totalSeconds; t += step)
      {
        double x = rect.Left + t * pixelsPerSecond;
        DrawVerticalLine(dc, AxisPen, x, top, top + majorLen);

        TimeSpan ts = TimeSpan.FromSeconds(t);
        string label = ts.TotalHours >= 1 ? $"{(int)ts.TotalHours:D2}:{ts:mm\\:ss}" : $"{ts:mm\\:ss}";
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, FONT_SIZE, AxisBrush, pixelsPerDip);
        dc.DrawText(text, new(x - text.Width / 2, top + majorLen + 1));
      }
    }

    private void DrawWaveformSamples(DrawingContext dc, Rect rect)
    {
      var manager = RecordingManager!;
      int recordedSamples = Math.Max(manager.SamplesInBuffer, 0);
      if (recordedSamples == 0) return;

      int visibleSamples = manager.IsRecording ? manager.AudioBuffer?.Length ?? manager.IqBuffer?.Length ?? 0 : recordedSamples;
      if (visibleSamples <= 0) return;

      var key = ((object?)manager.AudioBuffer ?? manager.IqBuffer, recordedSamples, visibleSamples, rect, GainDb);
      if (!key.Equals(waveformKey))
      {
        waveformGeometry = CreateWaveformGeometry(rect, recordedSamples, visibleSamples);
        waveformKey = key;
      }

      dc.DrawGeometry(null, WaveformPen, waveformGeometry);
    }

    private Geometry CreateWaveformGeometry(Rect rect, int recordedSamples, int visibleSamples)
    {
      double halfHeight = Math.Max(1, (rect.Height - 2) / 2);
      double middle = Snap(rect.Top + rect.Height / 2);
      double gain = 0.1 * Dsp.FromDb2((float)GainDb);
      int pixelWidth = Math.Max(1, (int)rect.Width);

      var audioBuffer = RecordingManager!.AudioBuffer;
      var iqBuffer = RecordingManager.IqBuffer;

      var geometry = new StreamGeometry();
      using (var context = geometry.Open())
        for (int x = 0; x < pixelWidth; x++)
        {
          int start = (int)((long)x * visibleSamples / pixelWidth);
          int end = (int)((long)(x + 1) * visibleSamples / pixelWidth);
          if (end <= start) end = Math.Min(visibleSamples, start + 1);
          if (start >= recordedSamples) break;
          if (end > recordedSamples) end = recordedSamples;

          float maxMagnitude = 0;
          if (audioBuffer != null)
            for (int i = start; i < end; i++)
              maxMagnitude = Math.Max(maxMagnitude, Math.Abs(audioBuffer[i]));
          else if (iqBuffer != null)
            for (int i = start; i < end; i++)
              maxMagnitude = Math.Max(maxMagnitude, iqBuffer[i].Magnitude);

          double amplitude = Math.Min(Math.Round(maxMagnitude * gain * halfHeight), halfHeight);
          if (!(amplitude > 0)) continue;

          context.BeginFigure(new(rect.Left + x + 0.5, middle - amplitude), false, false);
          context.LineTo(new(rect.Left + x + 0.5, middle + amplitude), true, false);
        }

      geometry.Freeze();
      return geometry;
    }

    private void DrawRecordingMarkers(DrawingContext dc, Rect rect)
    {
      waveformMarkers.Clear();

      double totalSeconds = RecordingManager!.GetVisibleDurationSeconds();
      if (totalSeconds <= 0 || RecordingManager.RecordingEvents.Events.Count == 0) return;

      foreach (var recordingEvent in RecordingManager.RecordingEvents.Events.OrderBy(e => e.Utc))
      {
        double eventSeconds = RecordingManager.RecordingEvents.GetRelativeSeconds(recordingEvent);
        if (eventSeconds < 0 || eventSeconds > totalSeconds) continue;

        double x = rect.Left + Math.Round((rect.Width - 1) * eventSeconds / totalSeconds);
        double size = recordingEvent.EventType is "transmitter" or "mode" ? LARGE_MARKER_SIZE : MARKER_SIZE;
        var bounds = new Rect(x - size / 2, rect.Top - size, size, size);

        DrawMarker(dc, bounds, recordingEvent.EventType);
        waveformMarkers.Add(new(recordingEvent, bounds));
      }
    }

    private static void DrawMarker(DrawingContext dc, Rect bounds, string eventType)
    {
      var (brush, shape) = GetMarkerStyle(eventType);

      switch (shape)
      {
        case MarkerShape.Circle:
          var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
          dc.DrawEllipse(brush, MarkerPen, center, bounds.Width / 2, bounds.Height / 2);
          break;

        case MarkerShape.Triangle:
          var geometry = new StreamGeometry();
          using (var context = geometry.Open())
          {
            context.BeginFigure(bounds.TopLeft, true, true);
            context.LineTo(new(bounds.Right, bounds.Top + bounds.Height / 2), true, false);
            context.LineTo(bounds.BottomLeft, true, false);
          }
          dc.DrawGeometry(brush, MarkerPen, geometry);
          break;

        case MarkerShape.Square:
          dc.DrawRectangle(brush, MarkerPen, bounds);
          break;
      }
    }

    private static (Brush brush, MarkerShape shape) GetMarkerStyle(string eventType)
    {
      return eventType switch
      {
        "satellite" => (Brushes.Lime, MarkerShape.Circle),
        "transmitter" => (Brushes.Fuchsia, MarkerShape.Triangle),
        "mode" => (Brushes.Yellow, MarkerShape.Triangle),
        "qso" => (Brushes.Aqua, MarkerShape.Square),
        _ => (Brushes.White, MarkerShape.Circle), // fixed: on the black display
      };
    }

    private void RecordingManager_Changed(object? sender, EventArgs e)
    {
      if (CheckAccess()) InvalidateVisual();
      else Dispatcher.BeginInvoke(InvalidateVisual);
    }
  }
}
