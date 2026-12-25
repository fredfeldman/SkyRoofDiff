using System.Diagnostics;
using System.Text;
using MathNet.Numerics;
using Serilog;
using VE3NEA;
using VE3NEA.Clock;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Controls.Primitives;
  using System.Windows.Input;
  using System.Windows.Media;
  using System.Windows.Media.Imaging;
  using System.Windows.Threading;

  // Shows what TelemetrySession has received
  public partial class TelemetryPanel : WpfPanel
  {
    private readonly Context ctx;
    private readonly TelemetrySession Session;
    private readonly AudioClipPlayer Player;
    private TelemetryTree Tree => Session.Tree;

    // the FM transcript currently shown in DetailsBox (null while showing telemetry/SSTV) — routes the
    // click-to-play mouse handling to the right content
    private FmTranscriptInfo? CurrentFmTranscript;
    // the voice message currently shown in DetailsBox, routing the same click-to-play handling. A message
    // is one clip rather than a list of lines, so there is no per-span routing to do — the pane either is a
    // voice message or is not.
    private VoiceMessageInfo? CurrentVoice;




    //----------------------------------------------------------------------------------------------
    //                                         system
    //----------------------------------------------------------------------------------------------
    public TelemetryPanel(Context ctx)
    {
      Log.Information("Creating TelemetryPanel");
      InitializeComponent();

      this.ctx = ctx;
      ctx.TelemetryPanel = this;

      Player = new(ctx);
      Session = new(ctx);
      Session.StateChanged += ShowState;
      Session.ContentChanged += Session_ContentChanged;
      Session.ReportOffered += Session_ReportOffered;
      Tree.SelectionChanged += Tree_SelectionChanged;
      TreeList.ItemsSource = Tree.Rows;

      // saved in pixels
      TreeColumn.Width = new(ctx.Settings.Telemetry.SplitterDistance / PixelsPerUnit);

      Session.SetTransmitter();
      ShowState();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing TelemetryPanel");
      ctx.TelemetryPanel = null;
      ctx.Settings.Telemetry.SplitterDistance = (int)Math.Round(TreeColumn.Width.Value * PixelsPerUnit);

      // stop any click-to-play clip
      Player.Stop();
      Session.Dispose();
    }

    internal void SetTransmitter()
    {
      Session.SetTransmitter();
    }

    internal void UpdateTxStatus()
    {
      Session.UpdateTxStatus();
    }

    // called on the thread of the SDR
    internal void ProcessSamples(DataEventArgs<Complex32> e)
    {
      Session.ProcessSamples(e);
    }

    private void ShowState()
    {
      SatNameLabel.Text = Session.Title;
      StatusLabel.Text = Session.StatusText;
      StatusLabel.Foreground = this.ThemeBrush(Session.Status switch
      {
        TelemetryStatus.Decoding => "Success",
        TelemetryStatus.Error => "Danger",
        _ => "Text"
      });

      SatNameLabel.ToolTip = Session.ParamsTooltip;
      StatusLabel.ToolTip = Session.ParamsTooltip;

      // the color of the gear tells whether the parameters are changed and proven
      SettingsButton.Foreground = this.ThemeBrush(Session.ParamsState switch
      {
        TelemetryParamsState.Edited => "Warning",
        TelemetryParamsState.Confirmed => "Success",
        _ => "TextSecondary"
      });
      SettingsButton.Visibility = Session.CanEditParams ? Visibility.Visible : Visibility.Hidden;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
      Session.EditParams(ScreenArea);
    }

    private void Session_ReportOffered(SatnogsDbSatellite satellite)
    {
      AmsatReportDialog.SendReport(ctx, satellite, "SSTV");
    }




    //----------------------------------------------------------------------------------------------
    //                                         layout
    //----------------------------------------------------------------------------------------------
    private double PixelsPerUnit => VisualTreeHelper.GetDpi(this).DpiScaleX;

    // in pixels, the dialogs are centered over it
    private System.Drawing.Rectangle ScreenArea
    {
      get
      {
        var topLeft = PointToScreen(new());
        var bottomRight = PointToScreen(new(ActualWidth, ActualHeight));
        return System.Drawing.Rectangle.FromLTRB((int)topLeft.X, (int)topLeft.Y, (int)bottomRight.X, (int)bottomRight.Y);
      }
    }

    private void Panel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      // both sides stay visible when the panel becomes smaller, and get their sizes back when it is larger again
      TreeColumn.MaxWidth = Math.Max(TreeColumn.MinWidth, ActualWidth - TreeSplitter.Width - 60);
      LimitTextHeight();
    }

    private void LimitTextHeight()
    {
      double height = ActualHeight - Header.ActualHeight - ImageSplitter.Height - ImageRow.MinHeight;
      TextRow.MaxHeight = ImagePane.Visibility == Visibility.Visible ? Math.Max(TextRow.MinHeight, height) : double.PositiveInfinity;
    }

    private void ShowImagePane(bool visible)
    {
      if (visible == (ImagePane.Visibility == Visibility.Visible)) return;

      ImagePane.Visibility = ImageSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
      ImageRow.MinHeight = TextRow.MinHeight = visible ? 40 : 0;
      ImageRow.Height = visible ? new(1, GridUnitType.Star) : new(0);
      // the height of the text is fixed, the image gets the rest
      TextRow.Height = visible ? new(ctx.Settings.Telemetry.ImageTextHeight / PixelsPerUnit) : new(1, GridUnitType.Star);
      LimitTextHeight();
    }

    // only the user changes the saved height, not the size of the panel
    private void ImageSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
      SaveTextHeight();
    }

    private void ImageSplitter_KeyUp(object sender, KeyEventArgs e)
    {
      if (e.Key is Key.Up or Key.Down) SaveTextHeight();
    }

    private void SaveTextHeight()
    {
      // not ActualHeight, that is still the previous one here
      if (TextRow.Height.IsAbsolute)
        ctx.Settings.Telemetry.ImageTextHeight = (int)Math.Round(TextRow.Height.Value * PixelsPerUnit);
    }




    //----------------------------------------------------------------------------------------------
    //                                          tree
    //----------------------------------------------------------------------------------------------
    private void Tree_SelectionChanged()
    {
      var node = Tree.SelectedNode;
      TreeList.SelectedItem = node;
      TreeList.ContextMenu = MenuFor(node);

      if (node != null)
      {
        TreeList.ScrollIntoView(node);

        // the arrow keys start from the focused row
        if (TreeList.IsKeyboardFocusWithin)
          Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
          {
            if (TreeList.IsKeyboardFocusWithin && Tree.SelectedNode is { } selected)
              (TreeList.ItemContainerGenerator.ContainerFromItem(selected) as ListBoxItem)?.Focus();
          });
      }

      ShowContent(node, false);
    }

    private void TreeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (TreeList.SelectedItem is TelemetryNode node) Tree.Select(node);
      // Ctrl+click removes the selection from a list box, a tree always has one
      else if (Tree.SelectedNode is { } selected && Tree.Rows.Contains(selected)) TreeList.SelectedItem = selected;
    }

    private void Chevron_Click(object sender, RoutedEventArgs e)
    {
      if (((FrameworkElement)sender).DataContext is TelemetryNode node) Tree.SetExpanded(node, !node.IsExpanded);
    }

    private void TreeRow_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
      if (e.ChangedButton != MouseButton.Left || FindParent<ToggleButton>(e.OriginalSource) != null) return;
      if (((FrameworkElement)sender).DataContext is TelemetryNode { HasChildren: true } node) Tree.SetExpanded(node, !node.IsExpanded);
    }

    private void TreeList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (Tree.SelectedNode is not { } node || Keyboard.Modifiers != ModifierKeys.None) return;

      switch (e.Key)
      {
        case Key.Left:
        case Key.Subtract:
          if (node.HasChildren && node.IsExpanded) Tree.SetExpanded(node, false);
          else if (e.Key == Key.Left && node.Parent != null) Tree.Select(node.Parent);
          break;

        case Key.Right:
        case Key.Add:
          if (node.HasChildren && !node.IsExpanded) Tree.SetExpanded(node, true);
          else if (e.Key == Key.Right && node.HasChildren) Tree.Select(node.Children[0]);
          break;

        default:
          return;
      }

      e.Handled = true;
    }

    // the menu is for the row under the cursor, that is selected by the same click, or for the whole tree
    private void TreeList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
      TreeList.ContextMenu = MenuFor(FindParent<ListBoxItem>(e.OriginalSource)?.DataContext as TelemetryNode);
    }

    private ContextMenu MenuFor(TelemetryNode? node)
    {
      return node?.Tag switch
      {
        IImageNodeInfo => ImageMenu,
        VoiceMessageInfo => VoiceMenu,
        _ => TreeMenu
      };
    }

    // the tooltip shows the text that does not fit in the row
    private void Label_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
      var label = (TextBlock)sender;
      var text = label.CreateText(label.Text, label.Foreground, label.FontSize);
      e.Handled = text.WidthIncludingTrailingWhitespace <= label.ActualWidth;
    }

    private void ClearAllMNU_Click(object sender, RoutedEventArgs e)
    {
      Tree.Clear();
    }

    private static T? FindParent<T>(object source) where T : DependencyObject
    {
      var element = source as DependencyObject;
      while (element is Visual and not T) element = VisualTreeHelper.GetParent(element);
      return element as T;
    }




    //----------------------------------------------------------------------------------------------
    //                                         content
    //----------------------------------------------------------------------------------------------
    private void Session_ContentChanged(TelemetryNode node)
    {
      if (node == Tree.SelectedNode) ShowContent(node, true);
    }

    // isUpdate: the same node is shown again because there is more in it
    private void ShowContent(TelemetryNode? node, bool isUpdate)
    {
      // showing non-FM content clears the click-to-play routing; RenderFmTranscript re-arms it for an FM node
      CurrentFmTranscript = null;
      // and the voice routing, which the same click handler serves — only one of the two can be armed
      CurrentVoice = null;

      switch (node?.Tag)
      {
        case IImageNodeInfo info:
          // A transfer that is text has no picture and never will, so the image pane would only be an empty
          // rectangle beside it. Show it the way a decoded frame is shown instead.
          ShowImagePane(info.Text == null);
          ImageBox.Source = info.Bitmap;
          ShowText(info.Describe(), isUpdate);
          return;

        case VoiceMessageInfo info:
          CurrentVoice = info;
          ShowTelemetryText(info.Describe(), isUpdate);
          return;

        case FmTranscriptInfo info:
          RenderFmTranscript(info, isUpdate);
          return;

        case OrbcommInfo info:
          ShowTelemetryText(info.Describe(), isUpdate);
          return;

        case TxPassInfo info:
          ShowTelemetryText(Session.DescribePass(info), isUpdate);
          return;

        default:
          ShowTelemetryText(node?.Tag as string ?? "", isUpdate);
          return;
      }
    }

    private void ShowTelemetryText(string text, bool isUpdate)
    {
      ShowImagePane(false);
      ImageBox.Source = null;
      ShowText(text, isUpdate);
    }

    private void ShowText(string text, bool isUpdate)
    {
      // one kind of line break, so that the positions in the text are those in the text box
      text = text.Replace("\r\n", "\n");
      if (text != DetailsBox.Text)
      {
        // an update must not move the text that the user is reading, nor remove the selection from it
        double offset = DetailsBox.VerticalOffset;
        int start = DetailsBox.SelectionStart, length = DetailsBox.SelectionLength;
        bool keepSelection = isUpdate && length > 0 && start + length <= text.Length
          && string.CompareOrdinal(text, start, DetailsBox.Text, start, length) == 0;

        DetailsBox.Text = text;
        if (keepSelection) DetailsBox.Select(start, length);
        if (isUpdate) DetailsBox.ScrollToVerticalOffset(offset);
      }
      if (!isUpdate) DetailsBox.ScrollToHome();
    }

    // render the transcript into DetailsBox: one "MM:SS  text" line per decoded line, plus the in-progress
    // open line; record each line's character range for click-to-play hit-testing, completed and pending alike
    private void RenderFmTranscript(FmTranscriptInfo info, bool isUpdate)
    {
      CurrentFmTranscript = info;
      info.Spans.Clear();
      info.PendingSpan = null;
      var sb = new StringBuilder();
      foreach (var entry in info.Lines)
      {
        string prefix = $"{FormatMmss(entry.StartSeconds)}  ";
        int textStart = sb.Length + prefix.Length;
        sb.Append(prefix).Append(entry.Text).Append('\n');
        info.Spans.Add((textStart, textStart + entry.Text.Length, entry));
      }
      if (info.Pending != null)
      {
        string prefix = $"{FormatMmss(info.Pending.StartSeconds)}  ";
        int textStart = sb.Length + prefix.Length;
        sb.Append(prefix).Append(info.Pending.Text).Append('\n');
        info.PendingSpan = (textStart, textStart + info.Pending.Text.Length);
      }

      // the last line stays in view while the speech goes on, unless the user has scrolled up
      bool atEnd = isUpdate && DetailsBox.VerticalOffset + DetailsBox.ViewportHeight >= DetailsBox.ExtentHeight - 1;
      ShowTelemetryText(sb.ToString(), isUpdate);
      if (!atEnd) return;
      DetailsBox.ScrollToEnd();
      // the next line may come before the layout is updated
      DetailsBox.UpdateLayout();
    }

    // seconds since decode start (≈ AOS) as MM:SS — the first column of each transcript line (§10.3)
    private static string FormatMmss(double seconds)
    {
      int t = (int)seconds;
      return $"{t / 60:00}:{t % 60:00}";
    }




    //----------------------------------------------------------------------------------------------
    //                                       click to play
    //----------------------------------------------------------------------------------------------
    // the completed line whose text spans the mouse position, or Pending=true when it's over the in-progress
    // open line instead (both are clickable; the timestamp column and gaps are not)
    private (FmLineEntry? Completed, bool Pending) FmLineAt(Point location)
    {
      if (CurrentFmTranscript == null) return (null, false);
      int i = DetailsBox.GetCharacterIndexFromPoint(location, true);

      // GetCharacterIndexFromPoint clamps a click in the empty area below the transcript to the last
      // character, so a raw index match alone can't tell a genuine click from that snap. If the click isn't
      // actually within the row of that character, it landed below (or above) all text
      if (i < 0) return (null, false);
      var row = DetailsBox.GetRectFromCharacterIndex(i);
      if (location.Y < row.Top || location.Y >= row.Bottom) return (null, false);

      // end is the index of the line's trailing newline; include it (i <= end) so a click low on or to the
      // right of a line — which snaps to that newline — still hits the line
      foreach (var (start, end, line) in CurrentFmTranscript.Spans)
        if (i >= start && i <= end) return (line, false);

      if (CurrentFmTranscript.PendingSpan is { } pendingSpan && i >= pendingSpan.Start && i <= pendingSpan.End)
        return (null, true);

      return (null, false);
    }

    private void DetailsBox_MouseMove(object sender, MouseEventArgs e)
    {
      DetailsBox.Cursor = IsPlayable(e) ? Cursors.Hand : null;
    }

    private bool IsPlayable(MouseEventArgs e)
    {
      if (FindParent<ScrollBar>(e.OriginalSource) != null) return false;
      if (CurrentVoice != null) return true;

      var (completed, pending) = FmLineAt(e.GetPosition(DetailsBox));
      return completed != null || pending;
    }

    private bool MouseDownOnClip;

    private void DetailsBox_MouseDown(object sender, MouseButtonEventArgs e)
    {
      MouseDownOnClip = IsPlayable(e);
    }

    private void DetailsBox_MouseUp(object sender, MouseButtonEventArgs e)
    {
      // the mouse also selects the text to copy, that is not a click
      bool isClick = MouseDownOnClip && DetailsBox.SelectionLength == 0 && IsPlayable(e);
      MouseDownOnClip = false;
      if (!isClick) return;

      // the whole pane is the play button for a voice message, so there is no hit-testing to do — unlike
      // a transcript, which is a list of separately playable lines
      if (CurrentVoice != null) { Player.Play(CurrentVoice); return; }

      var (completed, pending) = FmLineAt(e.GetPosition(DetailsBox));
      if (completed != null)
      {
        if (completed.Audio.Length > 0) Player.Play(completed.Audio, CurrentFmTranscript!.SampleRate);
      }
      else if (pending && CurrentFmTranscript!.Pending is { } pendingLine)
      {
        // the open line isn't captured into an FmLineEntry until it closes, so fetch its audio-so-far
        // on demand from the retained decoder rather than pre-capturing it on every LineUpdated tick
        var audio = CurrentFmTranscript.Engine.GetAudio(pendingLine.StartSeconds, pendingLine.EndSeconds);
        if (audio.Length > 0) Player.Play(audio, CurrentFmTranscript.SampleRate);
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                       image menu
    //----------------------------------------------------------------------------------------------
    private void SaveImageMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode?.Tag is not IImageNodeInfo info) return;
      var dlg = new Microsoft.Win32.SaveFileDialog { Filter = info.SaveFilter, FileName = info.SaveFileName };
      if (dlg.ShowDialog(ctx.MainWindow) == true) info.SaveAs(dlg.FileName);
    }

    private void CopyImageMNU_Click(object sender, RoutedEventArgs e)
    {
      if (ImageBox.Source is not BitmapSource image) return;
      try
      {
        Clipboard.SetImage(image);
      }
      catch (Exception ex)
      {
        // another program may be using the clipboard
        Log.Error(ex, "Failed to copy the image");
      }
    }

    // Post-filter a completed image (denoise plan §8). The dialog filters evt.Planes — the raw, unfiltered
    // reconstruction the event carries alongside the picture — so it always starts from the original however
    // many times it is applied, and choosing None is an exact undo rather than an inverse filter.
    private void DenoiseImageMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode is not { Tag: SstvImageInfo info } node || info.Event.Planes is not { } planes) return;

      var dlg = new SstvDenoiseDialog();
      string caption = $"{info.Snapshot.Satellite?.name ?? "Unknown"}  {ClockWidget.Stamp(info.FirstSeen, "HH:mm:ss")}  {info.Event.Mode}";
      if (!dlg.Open(planes, caption, ScreenArea)) return;

      Session.SetRendering(info, dlg.Result, dlg.Options);
      Session_ContentChanged(node);
    }

    // gray the "Open in Viewer" item until the selected image has been auto-saved to a file on disk, and
    // the "Combine with Previous Passes" item until this picture has actually been heard before — the
    // archive is searched here, on demand, rather than kept indexed. "Save As..." is grayed when there is
    // nothing to write at all, which follows the Combine toggle - see CanSave.
    private void ImageMenu_Opened(object sender, RoutedEventArgs e)
    {
      var info = Tree.SelectedNode?.Tag as IImageNodeInfo;
      SaveImageMNU.IsEnabled = info?.CanSave == true;
      CopyImageMNU.IsEnabled = info?.Text == null && info?.Bitmap != null;
      OpenImageMNU.IsEnabled = info?.SavedPath != null && File.Exists(info.SavedPath);

      // denoising needs the raw reconstruction, which rides only on the FINAL image event: a picture still
      // being drawn has no planes to filter, and filtering it would be overwritten by the next line anyway
      DenoiseImageMNU.IsEnabled = info is SstvImageInfo sstv && sstv.Event.Planes != null;

      var ssdv = info as SsdvImageInfo;
      bool canCombine = ssdv != null && TelemetryFiles.CanCombine(ssdv);
      CombineImageMNU.IsEnabled = canCombine;
      CombineImageMNU.IsChecked = ssdv?.Combined == true;
      CombineImageMNU.Header = canCombine
        ? $"Combine with Previous Passes ({ssdv!.Archived!.Count})"
        : "Combine with Previous Passes";

      // offered only where the walker actually found something to put back — a complete file, an SSDV
      // picture and a refusal all have nothing to switch off. Judged on the REPAIRED product, which is the
      // one that carries the finding: reading it off Product would gray the item out as soon as it was
      // unchecked, and leave the operator with no way back.
      RepairImageMNU.IsEnabled = ssdv?.RepairedProduct.Repair != null;
      // and unchecked wherever it is grayed, because a grayed check mark reads as "repaired, and you
      // cannot undo it" on a picture the repair never ran on at all
      RepairImageMNU.IsChecked = RepairImageMNU.IsEnabled && ssdv!.Repaired;
    }

    private void OpenImageMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode?.Tag is not IImageNodeInfo info || info.SavedPath == null) return;
      try
      {
        Process.Start(new ProcessStartInfo(info.SavedPath) { UseShellExecute = true });
      }
      catch (Exception ex)
      {
        Log.Error(ex, "Failed to open the image in viewer");
      }
    }

    private void CombineImageMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode is not { Tag: SsdvImageInfo info } node) return;
      Session.ToggleCombined(info);
      Session_ContentChanged(node);
    }

    private void RepairImageMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode is not { Tag: SsdvImageInfo info } node) return;
      Session.ToggleRepaired(info);
      Session_ContentChanged(node);
    }




    //----------------------------------------------------------------------------------------------
    //                                       voice menu
    //----------------------------------------------------------------------------------------------
    private void VoiceMenu_Opened(object sender, RoutedEventArgs e)
    {
      var info = Tree.SelectedNode?.Tag as VoiceMessageInfo;
      OpenVoiceMNU.IsEnabled = info?.SavedPath != null && File.Exists(info.SavedPath);
    }

    private void PlayVoiceMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode?.Tag is VoiceMessageInfo info) Player.Play(info);
    }

    private void SaveVoiceMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode?.Tag is not VoiceMessageInfo info) return;
      var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "WAV audio|*.wav", FileName = info.SaveFileName };
      if (dlg.ShowDialog(ctx.MainWindow) == true) File.WriteAllBytes(dlg.FileName, info.Product.Wav);
    }

    private void OpenVoiceMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Tree.SelectedNode?.Tag is not VoiceMessageInfo info || info.SavedPath == null) return;
      try
      {
        Process.Start(new ProcessStartInfo(info.SavedPath) { UseShellExecute = true });
      }
      catch (Exception ex)
      {
        Log.Error(ex, "Failed to open the voice message in a player");
      }
    }
  }
}
