using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Input;
  using System.Windows.Media;
  using System.Windows.Media.Imaging;

  public class AudioWaterfallWidget : FrameworkElement
  {
    public const int TOP_BAR_HEIGHT = 31;
    public const int LEFT_BAR_WIDTH = 15;
    public const int MIN_FREQUENCY = 50;
    public const int MAX_FREQUENCY = 5000;
    private const int SPECTRUM_SIZE = 8192;
    private const int SPECTRA_PER_SECOND = 4;
    private const int BMP_HEIGHT = 1024;
    private const double SCALE_FONT_SIZE = 13;
    private const double CALLSIGN_FONT_SIZE = 18.7;

    private static readonly Typeface CallsignTypeface = new("Courier New");
    private static readonly Pen TrianglePen = WpfDrawing.CreatePen(Brushes.Green);
    private static readonly int SeparatorColor = System.Drawing.Color.Lime.ToArgb();

    // both bitmaps are ring buffers, WriteRow is the newest row. A row is one pixel of the display
    private readonly Palette Palette = new Palette();
    private WriteableBitmap? WaterfallBmp;
    private readonly WriteableBitmap LeftBmp = new(2, BMP_HEIGHT, 96, 96, PixelFormats.Bgr32, null);
    private readonly long[] leftBarSlots = new long[BMP_HEIGHT];
    private int[] RowPixels = [];
    private DecodedItem? HotItem;
    private int BmpWidth;
    private int WriteRow;
    private long LastSlot;
    private readonly DrawingToolTip LeftBarToolTip;
    private int rxAudioFrequency = NativeFT4Coder.DEFAULT_AUDIO_FREQUENCY;
    private int txAudioFrequency = NativeFT4Coder.DEFAULT_AUDIO_FREQUENCY;

    public SpectrumAnalyzer<float>? SpectrumAnalyzer;
    private readonly object AnalyzerLock = new();
    public int RxAudioFrequency { get => rxAudioFrequency; set { rxAudioFrequency = value; InvalidateVisual(); } }
    public int TxAudioFrequency { get => txAudioFrequency; set { txAudioFrequency = value; InvalidateVisual(); } }
    public int Bandwidth = 0;
    public volatile bool CanProcess = false;
    public int Brightness = 50;
    public int Contrast = 50;

    public AudioWaterfallWidget()
    {
      ClipToBounds = true;
      Cursor = Cursors.Cross;
      LeftBarToolTip = new(this, 500);
    }

    public void SetBandwidth()
    {
      var newBmpWidth = SPECTRUM_SIZE * Bandwidth / (SdrConst.AUDIO_SAMPLING_RATE / 2);
      if (newBmpWidth == BmpWidth) return;
      BmpWidth = newBmpWidth;

      DestroyAnalyzer();

      WaterfallBmp = new(BmpWidth, BMP_HEIGHT, 96, 96, PixelFormats.Bgr32, null);
      RowPixels = new int[BmpWidth];

      // Show a wait box while the spectrum analyzer is built, since FFTW plan creation
      // can be slow on first run (before wisdom is cached).
      WaitBox.Run(() =>
        SpectrumAnalyzer = new SpectrumAnalyzer<float>(SPECTRUM_SIZE, SdrConst.AUDIO_SAMPLING_RATE / SPECTRA_PER_SECOND, BmpWidth));

      SpectrumAnalyzer!.SpectrumAvailable += (s, e) => Dispatcher.BeginInvoke(() => AppendSpectrum(e));

      CanProcess = true;
      InvalidateVisual();
    }

    public void Close()
    {
      LeftBarToolTip.Hide();
      DestroyAnalyzer();
    }

    private void DestroyAnalyzer()
    {
      // AddSamples may be using the analyzer in another thread
      lock (AnalyzerLock) CanProcess = false;

      SpectrumAnalyzer?.Dispose();
      SpectrumAnalyzer = null;
    }

    // called in the thread that produces the samples
    public void AddSamples(DataEventArgs<float> e)
    {
      lock (AnalyzerLock)
        if (CanProcess) SpectrumAnalyzer!.StartProcessing(e);
    }




    //----------------------------------------------------------------------------------------------
    //                                      paint
    //----------------------------------------------------------------------------------------------
    private double DisplayScale => VisualTreeHelper.GetDpi(this).DpiScaleY;

    // whole pixels, otherwise the rows of the waterfall are blurred
    private double TopBarHeight => Math.Round(TOP_BAR_HEIGHT * DisplayScale) / DisplayScale;

    protected override void OnRender(DrawingContext dc)
    {
      double waterfallWidth = ActualWidth - LEFT_BAR_WIDTH;
      double top = TopBarHeight;

      // top bar bg
      dc.DrawRectangle(this.ThemeBrush("Window"), null, new(0, 0, ActualWidth, ActualHeight));

      if (WaterfallBmp == null || waterfallWidth <= 0 || ActualHeight <= top) return;

      double pixelsPerHz = waterfallWidth / Bandwidth;
      DrawTopBar(dc, pixelsPerHz);

      // waterfall and left bar
      double rowHeight = 1 / DisplayScale;
      double bitmapHeight = BMP_HEIGHT * rowHeight;
      dc.PushClip(new RectangleGeometry(new(0, top, ActualWidth, ActualHeight - top)));
      dc.DrawRectangle(Brushes.Black, null, new(0, top, ActualWidth, ActualHeight - top)); // fixed: no signal

      // from the newest row to the end of the ring buffer, then from its beginning
      double y = top - WriteRow * rowHeight;
      dc.DrawImage(WaterfallBmp, new(LEFT_BAR_WIDTH, y, waterfallWidth, bitmapHeight));
      dc.DrawImage(LeftBmp, new(0, y, LEFT_BAR_WIDTH, bitmapHeight));

      dc.DrawImage(WaterfallBmp, new(LEFT_BAR_WIDTH, y + bitmapHeight, waterfallWidth, bitmapHeight));
      dc.DrawImage(LeftBmp, new(0, y + bitmapHeight, LEFT_BAR_WIDTH, bitmapHeight));
      dc.Pop();
    }

    private void DrawTopBar(DrawingContext dc, double pixelsPerHz)
    {
      // rx and tx marks
      double dx = Ft4Decoder.FT4_SIGNAL_BANDWIDTH * pixelsPerHz;

      double x = LEFT_BAR_WIDTH + TxAudioFrequency * pixelsPerHz;
      dc.DrawRectangle(Brushes.LightCoral, null, new(x, 0, dx, TOP_BAR_HEIGHT / 2 - 1));

      x = LEFT_BAR_WIDTH + RxAudioFrequency * pixelsPerHz;
      dc.DrawRectangle(Brushes.LightGreen, null, new(x, TOP_BAR_HEIGHT / 2 + 1, dx, TOP_BAR_HEIGHT / 2));

      // scale
      var textBrush = this.ThemeBrush("Text");
      for (int f = 0; f <= Bandwidth; f += 100)
      {
        x = LEFT_BAR_WIDTH + f * pixelsPerHz;
        bool major = f % 500 == 0;
        dc.DrawTick(textBrush, x, TOP_BAR_HEIGHT - (major ? 12 : 7), TOP_BAR_HEIGHT, DisplayScale);
        if (!major) continue;

        // the last label must not be cut off
        var text = this.CreateText(f.ToString(), textBrush, SCALE_FONT_SIZE);
        dc.DrawText(text, new(Math.Min(x - text.Width / 2, ActualWidth - text.Width - 2), 0));
      }

      // callsign
      if (HotItem?.Type == DecodedItemType.RxMessage) DrawCallsign(dc, pixelsPerHz, HotItem);
    }

    private void DrawCallsign(DrawingContext dc, double pixelsPerHz, DecodedItem item)
    {
      double x = LEFT_BAR_WIDTH + pixelsPerHz * item.Decode.OffsetFrequencyHz;
      DrawTriangle(dc, x);
      if (string.IsNullOrEmpty(item.Parse.DECallsign)) return;

      Brush fgBrush = this.ThemeBrush("Text");
      Brush bgBrush = this.ThemeBrush("Surface");

      if (item.FromMe)
      {
        fgBrush = Brushes.White; // fixed: white on the red 'from me' chip
        bgBrush = Brushes.Red;
      }
      else
      {
        var token = item.Tokens.FirstOrDefault(t => t.text == item.Parse.DECallsign);
        if (token?.bgBrush != null)
        {
          bgBrush = token.bgBrush;
          fgBrush = Brushes.Black; // fixed: a token background is a light user color in both themes
        }
        if (token?.fgBrush != null && (token.fgBrush as SolidColorBrush)?.Color != Colors.Silver) // fixed: sentinel, not painted
          fgBrush = token.fgBrush;
      }

      // to the right of the triangle, or to the left if there is no place
      var text = this.CreateText(item.Parse.DECallsign, fgBrush, CALLSIGN_FONT_SIZE, CallsignTypeface);
      var textRect = new Rect(x + 13, 4, text.Width + 6, text.Height);
      if (textRect.Right > ActualWidth) textRect.X = x - 13 - textRect.Width;
      dc.DrawRectangle(Brushes.Green, null, Rect.Inflate(textRect, 1, 1));
      dc.DrawRectangle(bgBrush, null, textRect);
      dc.DrawText(text, new(textRect.Left + 3, textRect.Top));
    }

    const int TRI_SIZE = 7;
    private static void DrawTriangle(DrawingContext dc, double x)
    {
      var p = new Point(x, TOP_BAR_HEIGHT - 2);
      dc.DrawPolyline(Brushes.Lime, TrianglePen, [p, new(p.X - TRI_SIZE, p.Y - TRI_SIZE), new(p.X + TRI_SIZE, p.Y - TRI_SIZE), p]);
    }




    //----------------------------------------------------------------------------------------------
    //                                      spectra
    //----------------------------------------------------------------------------------------------
    private readonly Ft4Slot Slot = new();

    private void AppendSpectrum(DataEventArgs<float> args)
    {
      if (!CanProcess || WaterfallBmp == null || WaterfallBmp.PixelWidth != args.Count) return;

      if (--WriteRow < 0) WriteRow = BMP_HEIGHT - 1;

      // left bar slot number
      Slot.Utc = args.Utc;
      leftBarSlots[WriteRow] = Slot.SlotNumber;

      // separator
      if (Slot.SlotNumber != LastSlot)
      {
        Array.Fill(RowPixels, SeparatorColor);
        WriteRowPixels(SeparatorColor);
        if (--WriteRow < 0) WriteRow = BMP_HEIGHT - 1;
        leftBarSlots[WriteRow] = Slot.SlotNumber;
        LastSlot = Slot.SlotNumber;
      }

      // waterfall
      var brightness = -40 + Brightness;
      var contrast = Contrast;
      for (int i = 0; i < RowPixels.Length; i++)
      {
        byte v = (byte)Math.Max(0, Math.Min(255, (int)(brightness + args.Data[i] * contrast)));
        RowPixels[i] = Palette.Colors[v];
      }

      var leftColor = Slot.Odd ? System.Drawing.Color.Olive : System.Drawing.Color.Teal;
      WriteRowPixels(leftColor.ToArgb());
      InvalidateVisual();
    }

    private void WriteRowPixels(int leftColor)
    {
      WaterfallBmp!.WritePixels(new(0, WriteRow, BmpWidth, 1), RowPixels, BmpWidth * sizeof(int), 0);
      LeftBmp.WritePixels(new(0, WriteRow, 2, 1), new int[] { leftColor, leftColor }, 2 * sizeof(int), 0);
    }

    public void SetFrequenciesFromMouseClick(Point location)
    {
      if (location.X <= LEFT_BAR_WIDTH) return;

      int audioFrequency = Math.Clamp(PixelToFrequency(location.X), MIN_FREQUENCY, MAX_FREQUENCY);

      if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
      {
        RxAudioFrequency = audioFrequency;
        TxAudioFrequency = audioFrequency;
      }
      else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        TxAudioFrequency = audioFrequency;
      else
        RxAudioFrequency = audioFrequency;
    }

    public int PixelToFrequency(double x)
    {
      if (x <= LEFT_BAR_WIDTH) return 0;
      return (int)((x - LEFT_BAR_WIDTH) * Bandwidth / (ActualWidth - LEFT_BAR_WIDTH));
    }

    internal void ShowCallsign(DecodedItem? hotItem)
    {
      if (hotItem == HotItem) return;
      HotItem = hotItem;
      InvalidateVisual();
    }

    public bool IsOnWaterfall(Point location)
    {
      return location.X >= LEFT_BAR_WIDTH && location.Y > TopBarHeight;
    }

    // the slot is 0 if nothing has been received there yet
    internal (long slotNumber, int audioFreq) GetSlotAndFreq(Point location)
    {
      int row = (int)((location.Y - TopBarHeight) * DisplayScale);
      long slot = row is >= 0 and < BMP_HEIGHT ? leftBarSlots[(WriteRow + row) % BMP_HEIGHT] : 0;

      return (slot, PixelToFrequency(location.X));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
      base.OnMouseMove(e);

      var location = e.GetPosition(this);
      long slot = location.X <= LEFT_BAR_WIDTH ? GetSlotAndFreq(location).slotNumber : 0;
      if (slot == 0)
      {
        LeftBarToolTip.Hide();
        return;
      }

      slot %= NativeFT4Coder.SLOTS_PER_DAY;
      string odd = (slot & 1) == 1 ? "Odd (2-nd)" : "Even (1-st)";
      DateTime start = DateTime.Today + TimeSpan.FromSeconds(slot * NativeFT4Coder.TIMESLOT_SECONDS);
      LeftBarToolTip.Show(odd, $"slot {slot}\n{start:HH:mm:ss.f} Z", new(0, location.Y, LEFT_BAR_WIDTH, 1));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
      base.OnMouseLeave(e);
      LeftBarToolTip.Hide();
    }
  }
}
