using FontAwesome;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Controls.Primitives;
  using System.Windows.Input;
  using System.Windows.Media;
  using System.Windows.Threading;

  public partial class Ft4MessageListWidget : UserControl
  {
    public class Ft4MessageEventArgs : EventArgs
    {
      public DecodedItem? Item { get; }
      public Ft4MessageEventArgs(DecodedItem? item) { Item = item; }
    }

    // a token background is a bit wider than the text
    private const double LEFT_MARGIN = 5;
    private const double TOKEN_PADDING = 2;

    private readonly DispatcherTimer freezeTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DrawingToolTip toolTip;
    public readonly List<DecodedItem> Items = new();
    public DecodedItem? HotItem, ClickedItem;
    private Point lastMouseLocation;
    private bool AutoScrollMode = true;
    private bool Frozen;
    private int TopIndex;
    private int wheelDelta;

    private static readonly Typeface MessageTypeface = new("Courier New");
    private double MessageFontSize = 15;
    private double RowHeight = 18;
    private double CharWidth = 9;

    private Brush? SeparatorBkBrush;
    private Brush? TxBkBrush;
    private Brush? ToMeBkBrush;
    private Brush? FromMeBkBrush;
    private Brush? HotBkBrush;

    public string? MyCall;
    public Context ctx = null!;

    public event EventHandler<Ft4MessageEventArgs>? MessageHover;
    public event EventHandler<Ft4MessageEventArgs>? MessageClick;


    public Ft4MessageListWidget()
    {
      InitializeComponent();

      toolTip = new(Area, 500);
      freezeTimer.Tick += (s, e) => Freeze(false);
    }

    internal void ApplySettings(Settings settings)
    {
      MyCall = settings.User.Call;

      var sett = settings.Ft4Console.Messages;
      // font, its size in the settings is in points
      MessageFontSize = Math.Max(1, sett.FontSize) * 96 / 72;
      CharWidth = this.CreateText("0", Brushes.Black, MessageFontSize, MessageTypeface).Width;

      // whole pixels, otherwise there are thin lines between the rows
      double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
      RowHeight = Math.Ceiling(MessageTypeface.FontFamily.LineSpacing * MessageFontSize * scale) / scale;

      // bg colors
      SeparatorBkBrush = WpfBrushes.Create(sett.BkColors.Separator);
      TxBkBrush = WpfBrushes.Create(sett.BkColors.TxMessage);
      ToMeBkBrush = WpfBrushes.Create(sett.BkColors.ToMe);
      FromMeBkBrush = WpfBrushes.Create(sett.BkColors.FromMe);
      HotBkBrush = WpfBrushes.Create(sett.BkColors.Hot);

      foreach (var item in Items) item.SetColors(sett);
      UpdateScrollBar();
    }

    public void Close()
    {
      freezeTimer.Stop();
      toolTip.Hide();
    }




    //--------------------------------------------------------------------------------------------------------------
    //                                                mouse
    //--------------------------------------------------------------------------------------------------------------
    private void Area_MouseMove(object sender, MouseEventArgs e)
    {
      var location = e.GetPosition(Area);
      if (location == lastMouseLocation) return;
      lastMouseLocation = location;

      // freeze
      Freeze(true);

      // hot tracking
      var newHotItem = GetItemAt(location, out var rect);
      if (newHotItem != HotItem) Area.InvalidateVisual();
      HotItem = newHotItem;

      // hand cursor
      bool clickable = HotItem?.IsClickable() == true && HotItem.Parse.DECallsign != MyCall;
      Area.Cursor = clickable ? Cursors.Hand : null;

      // tooltip, placemark and waterfall call
      if (HotItem?.Type == DecodedItemType.Separator)
        ShowSeparatorTooltip(HotItem, rect);
      else if (HotItem?.Type == DecodedItemType.RxMessage)
        ShowTooltip(HotItem.Parse.DECallsign, HotItem.GetTooltip(), rect);
      else
        toolTip.Hide();

      OnMessageHover(HotItem?.Type == DecodedItemType.RxMessage ? HotItem : null);
    }

    private void Area_MouseWheel(object sender, MouseWheelEventArgs e)
    {
      e.Handled = true;

      // a touchpad sends many small steps
      int linesPerNotch = SystemParameters.WheelScrollLines;
      if (linesPerNotch < 0) linesPerNotch = VisibleItemCount; // one screen at a time
      if (linesPerNotch == 0) return;

      wheelDelta += e.Delta * linesPerNotch;
      int lines = wheelDelta / Mouse.MouseWheelDeltaForOneLine;
      wheelDelta -= lines * Mouse.MouseWheelDeltaForOneLine;
      if (lines != 0) ScrollByUser(TopIndex - lines);
    }

    private void Area_MouseLeave(object sender, MouseEventArgs e)
    {
      Freeze(false);
      HotItem = null;
      toolTip.Hide();
      OnMessageHover(null);
      Area.InvalidateVisual();
    }

    private void Area_MouseDown(object sender, MouseButtonEventArgs e)
    {
      ClickedItem = GetItemAt(e.GetPosition(Area), out _);
      if (ClickedItem?.IsClickable() == true)
        OnMessageClick(ClickedItem);
    }

    private void Area_MouseUp(object sender, MouseButtonEventArgs e)
    {
      Freeze(false);
    }

    private DecodedItem? GetItemAt(Point location, out Rect rect)
    {
      int row = (int)Math.Floor(location.Y / RowHeight);
      rect = new(0, row * RowHeight, Math.Max(0, location.X), RowHeight);

      int index = TopIndex + row;
      return index >= 0 && index < Items.Count ? Items[index] : null;
    }




    //--------------------------------------------------------------------------------------------------------------
    //                                                scroll
    //--------------------------------------------------------------------------------------------------------------
    // full rows only
    private int VisibleItemCount => Math.Max(1, (int)(Area.ActualHeight / RowHeight));
    private int MaxTopIndex => Math.Max(0, Items.Count - VisibleItemCount);

    private void Area_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      UpdateScrollBar();
      CheckAndScrollToBottom();
    }

    private void ScrollBar_Scroll(object sender, ScrollEventArgs e)
    {
      ScrollByUser((int)Math.Round(e.NewValue));
    }

    // auto scroll mode is updated when the user scrolls the list manually,
    // using a mouse wheel or a scroll bar
    private void ScrollByUser(int topIndex)
    {
      ScrollTo(topIndex);
      AutoScrollMode = TopIndex >= MaxTopIndex;
    }

    private void ScrollTo(int topIndex)
    {
      TopIndex = Math.Clamp(topIndex, 0, MaxTopIndex);
      ScrollBar.Value = TopIndex;
      Area.InvalidateVisual();
    }

    private void UpdateScrollBar()
    {
      ScrollBar.Maximum = MaxTopIndex;
      ScrollBar.ViewportSize = VisibleItemCount;
      ScrollBar.LargeChange = VisibleItemCount;
      ScrollBar.IsEnabled = MaxTopIndex > 0;
      ScrollTo(TopIndex);
    }

    private void ScrollToBottom()
    {
      ScrollTo(MaxTopIndex);
    }

    private void Freeze(bool value)
    {
      Frozen = value;

      freezeTimer.Stop();

      if (Frozen)
        freezeTimer.Start();
      else
        CheckAndScrollToBottom();

      Frame.SetResourceReference(Border.BorderBrushProperty, Frozen ? "Ui.Brush.Accent" : "Ui.Brush.Border");
    }

    internal void CheckAndScrollToBottom()
    {
      if (AutoScrollMode && !Frozen) ScrollToBottom();
    }




    //--------------------------------------------------------------------------------------------------------------
    //                                                items
    //--------------------------------------------------------------------------------------------------------------

    // message from current or new slot: append
    // message from old slot: instert
    private int FindInsertionPoint(DecodedItem item)
    {
      int count = Items.Count;

      for (int i = count; i > 0; i--)
        if (Items[i - 1].SlotNumber <= item.SlotNumber)
          return i;

      return 0;
    }

    public void AddMessage(DecodedItem item)
    {
      int index = FindInsertionPoint(item);
      Items.Insert(index, item);
    }

    // sending message 
    public void AddTxMessage(DecodedItem item)
    {
      Items.Add(item);
      UpdateItems();
    }

    // previously sent message has been received back from the sat
    public void AddMessageFromMe(DecodedItem item)
    {
      for (int i = Items.Count - 1; i >= 0; i--)
      {
        // replace TX message if present
        var itm = Items[i];
        if (itm.SlotNumber < item.SlotNumber) break;
        else if (itm.Type == DecodedItemType.TxMessage && itm.SlotNumber == item.SlotNumber)
        {
          Items[i] = item;
          return;
        }
      }

      // add new RX message
      AddMessage(item);
    }

    internal void AddSeparator(DecodedItem separator)
    {
      int index = FindInsertionPoint(separator);

      // separator already present
      if (index > 0 && Items[index - 1].SlotNumber == separator.SlotNumber) return;

      // merge with older separators
      if (index >= 2 &&
        Items[index - 1].Type == DecodedItemType.Separator &&
        Items[index - 2].Type == DecodedItemType.Separator)

        if (Items[index - 2].Tokens[0].text[0] == '.')
        {
          var interval = separator.Utc - Items[index - 2].Utc;// + 2 * TimeSpan.FromSeconds(NativeFT4Coder.TIMESLOT_SECONDS);
          var token = Items[index - 2].Tokens[0];
          token.text = $"... ({Utils.TimespanToString(interval)})";
          Items[index - 1] = separator;
        }
        else
        {
          Items[index - 1].Tokens = [new("... (7s)")];
          Items.Insert(index, separator);
        }

      // add new
      else
        Items.Insert(index, separator);
    }

    internal DecodedItem? FindItem(long slotNumber, int audioFrequency)
    {
      foreach (var item in Items)
      {
        if (
          item.Type == DecodedItemType.RxMessage &&
          item.SlotNumber == slotNumber &&
          audioFrequency >= item.Decode.OffsetFrequencyHz &&
          audioFrequency <= item.Decode.OffsetFrequencyHz + Ft4Decoder.FT4_SIGNAL_BANDWIDTH
          )
          return item;
      }

      return null;
    }

    // call this after the items have been added
    internal void UpdateItems()
    {
      DeleteOldItems();
      UpdateScrollBar();
      CheckAndScrollToBottom();
    }

    public const int MAX_LINE_COUNT = 5000;

    internal void DeleteOldItems()
    {
      int count = Items.Count - MAX_LINE_COUNT;
      if (count <= 0) return;

      // the rows on the screen stay where they are
      Items.RemoveRange(0, count);
      TopIndex = Math.Max(0, TopIndex - count);
    }




    //--------------------------------------------------------------------------------------------------------------
    //                                                paint
    //--------------------------------------------------------------------------------------------------------------
    private void Area_Paint(DrawingContext dc)
    {
      dc.DrawRectangle(this.ThemeBrush("Surface"), null, new(0, 0, Area.ActualWidth, Area.ActualHeight));

      double y = 0;
      for (int i = TopIndex; i < Items.Count && y < Area.ActualHeight; i++)
      {
        DrawItem(dc, Items[i], y);
        y += RowHeight;
      }
    }

    private void DrawItem(DrawingContext dc, DecodedItem item, double y)
    {
      var bounds = new Rect(0, y, Area.ActualWidth, RowHeight);

      // background
      Brush? bgBrush = null;
      if (item.ToMe) bgBrush = ToMeBkBrush;
      else if (item.FromMe) bgBrush = FromMeBkBrush;
      else if (item.Type == DecodedItemType.Separator) bgBrush = SeparatorBkBrush;
      else if (item.Type == DecodedItemType.TxMessage) bgBrush = TxBkBrush;
      if (bgBrush != null) dc.DrawRectangle(bgBrush, null, bounds);

      // text ink: the theme color only on the console's own background. Every other row color is a
      // fixed user color, light in both themes, so the text on it stays black
      Brush inkBrush = bgBrush == null
        ? this.ThemeBrush("Text") : Brushes.Black; // fixed: the other row colors are light user colors

      // hot item
      if (item == HotItem)
        dc.DrawRectangle(HotBkBrush, null, bounds);

      // print each token
      double x = LEFT_MARGIN;
      foreach (var token in item.Tokens)
      {
        // a token background is a fixed user color too, so it takes the black ink as well
        Brush fgBrush = token.fgBrush
          ?? (token.bgBrush == null ? inkBrush : Brushes.Black); // fixed: light user chip

        if (token.text == FontAwesomeIcons.Circle)
        {
          double radius = CharWidth * 0.75;
          dc.DrawEllipse(fgBrush, null, new(x + CharWidth, y + RowHeight / 2), radius, radius);
          x += CharWidth * 3;
          continue;
        }

        var text = this.CreateText(token.text, fgBrush, MessageFontSize, MessageTypeface);
        if (token.Underlined) text.SetTextDecorations(TextDecorations.Underline);
        double width = text.WidthIncludingTrailingWhitespace;

        if (token.bgBrush != null)
          dc.DrawRectangle(token.bgBrush, null, new(x - TOKEN_PADDING, y, width + 2 * TOKEN_PADDING, RowHeight));
        dc.DrawText(text, new(x, y));

        x += width;
        if (token.AppendSpace) x += CharWidth;
      }
    }

    private void ShowTooltip(string? title, string? tooltip, Rect rect)
    {
      if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(tooltip))
        toolTip.Hide();
      else
        toolTip.Show(title, tooltip, rect);
    }

    private void ShowSeparatorTooltip(DecodedItem hotItem, Rect rect)
    {
      string title = hotItem.Odd ? "Odd (2-nd)" : "Even (1-st)";
      string tooltip = string.Format("slot {0}\n{1:%h} hours {1:%m} minutes ago",
        hotItem.SlotNumber % NativeFT4Coder.SLOTS_PER_DAY, DateTime.UtcNow - hotItem.Utc);
      ShowTooltip(title, tooltip, rect);
    }

    private void OnMessageHover(DecodedItem? item)
    {
      MessageHover?.Invoke(this, new Ft4MessageEventArgs(item));
    }

    private void OnMessageClick(DecodedItem item)
    {
      MessageClick?.Invoke(this, new Ft4MessageEventArgs(item));
    }

    internal void HighlightCallsign(HighlightCallsignEventArgs e)
    {
      if (DecodedItem.CqWords.Contains(e.Callsign)) return;

      for (int i = Items.Count - 1; i >= 0; i--)
      {
        var item = Items[i];

        if (item.Type != DecodedItemType.RxMessage)
          break;
        else if (item.Parse.DECallsign != e.Callsign || item.FromMe)
          continue;
        else
        {
          var token = item.Tokens.FirstOrDefault(t => t.text == e.Callsign);
          if (token == null) continue;
          token.bgBrush = WpfBrushes.Create(e.BackColor);
          token.fgBrush = WpfBrushes.Create(e.ForeColor);
          Area.InvalidateVisual();
        }
      }
    }




    //--------------------------------------------------------------------------------------------------------------
    //                                                menu
    //--------------------------------------------------------------------------------------------------------------
    private void ClearMNU_Click(object sender, RoutedEventArgs e)
    {
      Items.Clear();
      HotItem = null;
      AutoScrollMode = true;
      UpdateScrollBar();
    }

    private void ScrollMNU_Click(object sender, RoutedEventArgs e)
    {
      ScrollByUser(MaxTopIndex);
    }

    private void FindOnQrzMNU_Click(object sender, RoutedEventArgs e)
    {
      Utils.OpenUrl("https://www.qrz.com/db/" + MenuCall);
    }

    private void FindOnGoogleMNU_Click(object sender, RoutedEventArgs e)
    {
      Utils.OpenUrl("https://www.google.com/search?q=" + MenuCall);
    }

    string? MenuCall = null;
    private void Area_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
      toolTip.Hide();

      MenuCall = HotItem?.Parse?.DECallsign ?? "";
      FindOnQrzMNU.Header = string.Format("Find {0} on QRZ.COM...", MenuCall);
      FindOnGoogleMNU.Header = string.Format("Find {0} on Google...", MenuCall);

      bool callClicked = MenuCall != "";
      FindOnQrzMNU.IsEnabled = callClicked;
      FindOnGoogleMNU.IsEnabled = callClicked;
    }

    private void SettingsMNU_Click(object sender, RoutedEventArgs e)
    {
      new SettingsDialog(ctx, "SkyRoof.Settings.Ft4Console").ShowDialog();
    }
  }
}

/*

|aP|Message components
|a1|CQ   &#160; &#160;   ?   &#160; &#160;   ? 
|a2|MyCall &#160; &#160; ?   &#160; &#160;   ? 
|a3|MyCall DxCall &#160; &#160;  ? 
|a4|MyCall DxCall RRR
|a5|MyCall DxCall 73
|a6|MyCall DxCall RR73

 */