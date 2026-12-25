using System.Collections.ObjectModel;
using System.ComponentModel;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media;
  using UILibrary.Wpf.Controls;

  public partial class SatelliteGroupsForm : DialogWindow
  {
    // a row of the satellite list
    public class ItemData : TableItem
    {
      private string name;

      public readonly SatnogsDbSatellite Sat;
      public string Name { get => name; set => Set(ref name, value); }
      public string NoradId { get; }
      public string Launched { get; }
      public string Service { get; }

      public ItemData(SatnogsDbSatellite sat)
      {
        Sat = sat;
        name = sat.name;
        NoradId = $"{sat.norad_cat_id}";
        Launched = $"{sat.launched:yyyy-MM-dd}";
        Service = string.Join(", ", sat.Transmitters.Select(t => t.service).Where(s => s != "Unknown").Distinct().Order());

        // highlighting
        Tint = GetTint(sat);
        IsBold = sat.Flags.HasFlag(SatelliteFlags.Ham);
        IsInactive = !sat.IsAlive();
        IsStruckOut = sat.IsAlive() && sat.Tle == null;
      }

      public override string GetToolTipText() => Sat.GetTooltipText();
    }

    // a node of the group tree: a group, or a satellite in it
    public class NodeData : TreeItem
    {
      // null in the nodes of the groups
      public SatnogsDbSatellite? Sat { get; }

      public Brush Tint { get; } = Brushes.Transparent;
      public bool IsRegular { get; }
      public bool IsInactive { get; }
      public bool IsStruckOut { get; }
      public string? ToolTipText => Sat?.GetTooltipText();

      public NodeData(string name) : base(name) { }

      public NodeData(SatnogsDbSatellite sat) : base(sat.name)
      {
        Sat = sat;

        // highlighting
        Tint = GetTint(sat) ?? Brushes.Transparent;
        IsRegular = !sat.Flags.HasFlag(SatelliteFlags.Ham);
        IsInactive = !sat.IsAlive();
        IsStruckOut = sat.IsAlive() && sat.Tle == null;
      }
    }

    private readonly Context ctx;
    private readonly List<ItemData> AllItems = new();
    private readonly ObservableCollection<TreeItem> Groups = new();
    private string TextToSearch = "";
    private int SortColumn;
    private bool Changed;

    public SatelliteGroupsForm(Context ctx)
    {
      this.ctx = ctx;
      InitializeComponent();

      VhfBox.Background = WpfBrushes.VhfTint;
      UhfBox.Background = WpfBrushes.UhfTint;
      CommandBindings.Add(new(ApplicationCommands.Find, (s, e) => FilterTextbox.Focus()));

      SetList();
    }

    private static Brush? GetTint(SatnogsDbSatellite sat)
    {
      if (sat.Flags.HasFlag(SatelliteFlags.Uhf)) return WpfBrushes.UhfTint;
      if (sat.Flags.HasFlag(SatelliteFlags.Vhf)) return WpfBrushes.VhfTint;
      return null;
    }


    //----------------------------------------------------------------------------------------------
    //                                 sat list and groups
    //----------------------------------------------------------------------------------------------
    private void SetList()
    {
      ctx.Settings.Ui.RestoreColumnWidths("SatelliteGroupsForm", SatelliteTable);
      var updateTime = ctx.Settings.Satellites.LastDownloadTime;

      // satellites to listview
      foreach (var sat in ctx.SatnogsDb.Satellites) AllItems.Add(new(sat));
      ApplyFilter();
      UpdatedDateLabel.Text = $"Updated {updateTime:yyyy-MM-dd}";

      // groups to treeview, sorted alphabetically and collapsed
      foreach (var group in ctx.Settings.Satellites.SatelliteGroups)
      {
        var node = new NodeData(group.Name);
        InsertSorted(Groups, node);
        foreach (var satId in group.SatelliteIds)
        {
          var sat = ctx.SatnogsDb.GetSatellite(satId);
          if (sat != null) InsertSorted(node.Children, new NodeData(sat));
        }
      }
      GroupTree.ItemsSource = Groups;
    }

    private IEnumerable<ItemData> SortSatellites(IEnumerable<ItemData> items)
    {
      return SortColumn switch
      {
        0 => items.OrderBy(s => s.Sat.name),
        1 => items.OrderBy(s => s.Sat.norad_cat_id),
        2 => items.OrderBy(s => s.Sat.launched),
        _ => items.OrderBy(s => s.Service),
      };
    }

    private void SaveGroups()
    {
      ctx.Settings.Satellites.SatelliteGroups.Clear();

      foreach (var groupNode in Groups)
      {
        var group = new SatelliteGroup();
        group.Name = groupNode.Text;
        group.SatelliteIds = groupNode.Children.Select(n => ((NodeData)n).Sat!.sat_id).ToList();
        if (group.SatelliteIds.Count > 0) ctx.Settings.Satellites.SatelliteGroups.Add(group);
      }

      ctx.Settings.Satellites.Sanitize();

      Changed = false;

      DialogResult = true;
    }




    //----------------------------------------------------------------------------------------------
    //                                     filter
    //----------------------------------------------------------------------------------------------
    private void ApplyFilter()
    {
      var selected = SelectedItems;

      var items = SortSatellites(AllItems.Where(IsItemVisible)).ToArray();
      SatelliteTable.ItemsSource = items;
      CountLabel.Text = $"{items.Length} of {AllItems.Count}";

      for (int i = 0; i < SatelliteTable.Columns.Count; i++)
        SatelliteTable.Columns[i].SortDirection = i == SortColumn ? ListSortDirection.Ascending : null;

      foreach (var item in selected.Intersect(items)) SatelliteTable.SelectedItems.Add(item);
    }

    private bool IsItemVisible(ItemData item)
    {
      var sat = item.Sat;

      bool statusOk =
        (AliveCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Alive)) ||
        (FutureCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Future)) ||
        (ReEnteredCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.ReEntered));

      bool hamOk =
      (HamCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Ham)) ||
      (NonHamCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.NonHam));

      bool bandOk =
        (VhfCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Vhf)) ||
        (UhfCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Uhf)) ||
        (OtherBandsCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.OtherBands));

      bool txOk =
      (TransponderCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Transponder)) ||
      (TransceiverCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Transceiver)) ||
      (TransmitterCheckbox.IsChecked == true && sat.Flags.HasFlag(SatelliteFlags.Transmitter));


      bool filterOk = (TextToSearch == "") || (sat.SearchText.Contains(TextToSearch));

      return statusOk && hamOk && bandOk && txOk && filterOk;
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
      TextToSearch = SatnogsDbSatellite.MakeSearchText(FilterTextbox.Text);
      ApplyFilter();
    }




    //----------------------------------------------------------------------------------------------
    //                                     listview
    //----------------------------------------------------------------------------------------------
    // the row that was clicked, null if the mouse button is up
    private DataGridRow? PressedRow;
    private Point PressedPoint;
    private bool SelectOnMouseUp;

    private List<ItemData> SelectedItems => SatelliteTable.SelectedItems.OfType<ItemData>().ToList();

    // the first one in the order of the rows, if several are selected
    private ItemData? SelectedItem => SatelliteTable.SelectedItem as ItemData;

    private void SatelliteTable_Sorting(object sender, DataGridSortingEventArgs e)
    {
      e.Handled = true;
      SortColumn = SatelliteTable.Columns.IndexOf(e.Column);
      ApplyFilter();
    }

    // keyboard shortcuts for menu items
    private void SatelliteTable_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      e.Handled = true;

      switch (e.Key, Keyboard.Modifiers)
      {
        case (Key.Right or Key.Insert, ModifierKeys.None): AddSatBtn_Click(sender, e); break;
        case (Key.F2, ModifierKeys.None): RenameSatMNU_Click(sender, e); break;
        case (Key.D, ModifierKeys.Control): DetailsMNU_Click(sender, e); break;
        case (Key.C, ModifierKeys.Control): CopyNoradIdMNU_Click(sender, e); break;
        // the table would move to the next row
        case (Key.Enter, ModifierKeys.None): SaveGroups(); break;
        default: e.Handled = false; break;
      }
    }

    private void SatelliteTable_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
      if (SelectedItem == null) e.Handled = true;
    }

    private void SatelliteTable_PreviewMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
      if (e.ChangedButton != MouseButton.Left || FindParent<DataGridRow>(e.OriginalSource) == null) return;

      e.Handled = true;
      PressedRow = null;
      AddSatBtn_Click(sender, e);
    }

    private void SatelliteTable_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
      PressedRow = FindParent<DataGridRow>(e.OriginalSource);
      PressedPoint = e.GetPosition(this);

      // the click on a selected row may be the start of dragging, then all selected rows must stay selected
      SelectOnMouseUp = PressedRow?.IsSelected == true && SatelliteTable.SelectedItems.Count > 1 &&
        Keyboard.Modifiers == ModifierKeys.None && e.ClickCount == 1;
      if (!SelectOnMouseUp) return;

      SatelliteTable.Focus();
      e.Handled = true;
    }

    private void SatelliteTable_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
      if (SelectOnMouseUp && PressedRow != null) SatelliteTable.SelectedItem = PressedRow.Item;
      PressedRow = null;
    }

    // aloow dragging from sat list
    private void SatelliteTable_PreviewMouseMove(object sender, MouseEventArgs e)
    {
      if (PressedRow == null || e.LeftButton != MouseButtonState.Pressed) return;

      // otherwise the table selects the rows that the pointer moves over
      e.Handled = true;
      if (!IsDragged(e)) return;

      PressedRow = null;
      Mouse.Capture(null);
      var data = new DataObject(typeof(List<SatnogsDbSatellite>), SelectedItems.Select(item => item.Sat).ToList());
      DragDrop.DoDragDrop(SatelliteTable, data, DragDropEffects.All);
    }

    private bool IsDragged(MouseEventArgs e)
    {
      var shift = e.GetPosition(this) - PressedPoint;
      return Math.Abs(shift.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(shift.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    private static T? FindParent<T>(object source) where T : DependencyObject
    {
      var element = source as DependencyObject;
      while (element != null && element is not T)
        element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);

      return element as T;
    }




    //----------------------------------------------------------------------------------------------
    //                                     treeview
    //----------------------------------------------------------------------------------------------
    // the node that was clicked and may be dragged
    private NodeData? PressedNode;

    private NodeData? SelectedNode => GroupTree.SelectedItem as NodeData;

    private static NodeData? FindNode(object source)
    {
      return FindParent<TreeViewItem>(source)?.DataContext as NodeData;
    }

    private void GroupTree_PreviewMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
      if (e.ChangedButton != MouseButton.Left || FindNode(e.OriginalSource) is not { Sat: not null } node) return;

      e.Handled = true;
      PressedNode = null;
      node.Parent!.Children.Remove(node);
      Changed = true;
    }

    private void GroupTree_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
      if (FindParent<System.Windows.Controls.Primitives.ScrollBar>(e.OriginalSource) != null) return;

      // if right-clicked on an unselected node, select it
      var node = FindNode(e.OriginalSource);
      if (node == null && SelectedNode is NodeData selected) selected.IsSelected = false;
      else if (node != null && e.RightButton == MouseButtonState.Pressed) node.IsSelected = true;

      // groups are sorted alphabetically, they cannot be re-ordered
      PressedNode = e.ChangedButton == MouseButton.Left && node?.Sat != null ? node : null;
      PressedPoint = e.GetPosition(this);
    }

    // insert node keeping the groups, or the sats in a group, sorted alphabetically
    private static void InsertSorted(ObservableCollection<TreeItem> nodes, TreeItem node)
    {
      int index = 0;
      while (index < nodes.Count && string.Compare(nodes[index].Text, node.Text, StringComparison.CurrentCultureIgnoreCase) <= 0) index++;
      nodes.Insert(index, node);
    }

    // move a renamed node to its sorted position
    private void ResortNode(TreeItem node)
    {
      var nodes = node.Parent?.Children ?? Groups;
      bool wasSelected = node.IsSelected;

      nodes.Remove(node);
      InsertSorted(nodes, node);

      if (wasSelected) node.IsSelected = true;
    }

    private void GroupTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
      if (SelectedNode == null) e.Handled = true;
      ClearGroupMNU.Visibility = SelectedNode?.Sat == null ? Visibility.Visible : Visibility.Collapsed;
      DetailsMNU2.Visibility = SelectedNode?.Sat != null ? Visibility.Visible : Visibility.Collapsed;
    }

    // keyboard shortcuts for menu items
    private void GroupTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      e.Handled = true;

      switch (e.Key, Keyboard.Modifiers)
      {
        case (Key.Space, ModifierKeys.None): AddSatBtn_Click(sender, e); break;
        case (Key.F2, ModifierKeys.None): RenameMNU2_Click(sender, e); break;
        case (Key.Delete, ModifierKeys.None): DeleteMNU2_Click(sender, e); break;
        case (Key.D, ModifierKeys.Control): DetailsMNU2_Click(sender, e); break;
        case (Key.W, ModifierKeys.Control): ClearGroupMNU_Click(sender, e); break;
        default: e.Handled = false; break;
      }
    }




    //----------------------------------------------------------------------------------------------
    //                                     buttons
    //----------------------------------------------------------------------------------------------
    private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
    {
      FilterTextbox.Text = "";
      FilterTextbox.Focus();
    }

    private void AddGroupBtn_Click(object sender, RoutedEventArgs e)
    {
      string? name = TextInputForm.PromptForText("New Group", "Group name:", "New Group");
      if (string.IsNullOrWhiteSpace(name)) return;

      var node = new NodeData(name);
      InsertSorted(Groups, node);
      node.IsSelected = true;
      TreeItem.FocusSelected(GroupTree);

      Changed = true;
    }

    private void AddSatBtn_Click(object sender, RoutedEventArgs e)
    {
      AddSatellitesToTree(SelectedItems.Select(item => item.Sat).ToList(), SelectedNode);
    }

    private void DeleteSatBtn_Click(object sender, RoutedEventArgs e)
    {
      if (SelectedNode?.Sat == null) { Console.Beep(); return; }
      DeleteNode(SelectedNode);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      SaveGroups();
    }




    //----------------------------------------------------------------------------------------------
    //                                        menu
    //----------------------------------------------------------------------------------------------
    private void RenameSatMNU_Click(object sender, RoutedEventArgs e)
    {
      if (SelectedItem == null) return;
      var sat = SelectedItem.Sat;

      string? name = TextInputForm.PromptForText("Rename Satellite", "Satellite name:", sat.name);
      if (string.IsNullOrWhiteSpace(name)) return;

      RenameSat(sat, name);
    }

    private void DetailsMNU_Click(object sender, RoutedEventArgs e)
    {
      SatelliteDetailsForm.ShowSatellite(SelectedItem?.Sat, ctx);
    }

    private void DetailsMNU2_Click(object sender, RoutedEventArgs e)
    {
      SatelliteDetailsForm.ShowSatellite(SelectedNode?.Sat, ctx);
    }

    private void ClearGroupMNU_Click(object sender, RoutedEventArgs e)
    {
      if (SelectedNode is not { Sat: null } group) return;

      group.Children.Clear();
      Changed = true;
    }

    private void RenameMNU2_Click(object sender, RoutedEventArgs e)
    {
      var sel = SelectedNode;
      if (sel == null) return;

      bool isGroup = sel.Sat == null;
      string? name = TextInputForm.PromptForText("Rename", isGroup ? "Group name:" : "Satellite name:", sel.Text);
      if (string.IsNullOrWhiteSpace(name)) return;

      if (isGroup)
      {
        sel.Text = name;
        ResortNode(sel);
      }
      else
        RenameSat(sel.Sat!, name);

      TreeItem.FocusSelected(GroupTree);
      Changed = true;
    }

    private void DeleteMNU2_Click(object sender, RoutedEventArgs e)
    {
      if (SelectedNode != null) DeleteNode(SelectedNode);
    }

    private void CopyNoradIdMNU_Click(object sender, RoutedEventArgs e)
    {
      if (SelectedItem != null) Clipboard.SetText($"{SelectedItem.Sat.norad_cat_id}");
    }




    //----------------------------------------------------------------------------------------------
    //                                    commands       
    //----------------------------------------------------------------------------------------------
    private void RenameSat(SatnogsDbSatellite sat, string name)
    {
      sat.name = name;
      sat.BuildAllNames();

      // to customization storage
      var casts = ctx.Settings.Satellites.SatelliteCustomizations;
      casts.TryAdd(sat.sat_id, new());
      casts[sat.sat_id].sat_id = sat.sat_id;
      casts[sat.sat_id].Name = name;

      // update name in the satellite list
      foreach (var item in AllItems.Where(item => item.Sat == sat)) item.Name = name;

      // update name in the treeview, the sat may be in several groups
      foreach (var node in Groups.SelectMany(g => g.Children).Where(n => ((NodeData)n).Sat == sat).ToArray())
      {
        node.Text = name;
        ResortNode(node);
      }
    }

    // the next node becomes selected, so that several nodes can be deleted one after another
    private void DeleteNode(NodeData node)
    {
      var nodes = node.Parent?.Children ?? Groups;
      int index = nodes.IndexOf(node);
      nodes.RemoveAt(index);

      var next = index < nodes.Count ? nodes[index] : nodes.LastOrDefault() ?? node.Parent;
      if (next != null) next.IsSelected = true;
      TreeItem.FocusSelected(GroupTree);

      Changed = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
      base.OnClosing(e);
      ctx.Settings.Ui.SaveColumnWidths("SatelliteGroupsForm", SatelliteTable);

      if (Changed && UiMessage.Confirm(this, "Save changes?", "SkyRoof FF", "Yes", "No"))
        SaveGroups();
    }


    //----------------------------------------------------------------------------------------------
    //                                    drg and drop
    //----------------------------------------------------------------------------------------------
    private void GroupTree_PreviewMouseMove(object sender, MouseEventArgs e)
    {
      if (PressedNode == null || e.LeftButton != MouseButtonState.Pressed || !IsDragged(e)) return;

      var data = new DataObject(typeof(NodeData), PressedNode);
      PressedNode = null;
      DragDrop.DoDragDrop(GroupTree, data, DragDropEffects.All);
    }

    private void GroupTree_DragOver(object sender, DragEventArgs e)
    {
      e.Handled = true;
      ScrollNearEdge(e.GetPosition(GroupTree).Y);

      var dst = FindNode(e.OriginalSource);
      if (dst != null) dst.IsSelected = true;

      if (CanDrop(e.Data, dst))
        e.Effects = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move;
      else
        e.Effects = DragDropEffects.None;
    }

    // the event comes all the time while something is dragged over the tree
    private void ScrollNearEdge(double y)
    {
      const double EdgeHeight = 16;
      var viewer = GroupTree.Template.FindName("_tv_scrollviewer_", GroupTree) as ScrollViewer;

      if (y < EdgeHeight) viewer?.LineUp();
      else if (y > GroupTree.ActualHeight - EdgeHeight) viewer?.LineDown();
    }

    private void GroupTree_Drop(object sender, DragEventArgs e)
    {
      e.Handled = true;
      var dst = FindNode(e.OriginalSource);
      if (dst == null || !CanDrop(e.Data, dst)) return;

      if (e.Data.GetData(typeof(NodeData)) is NodeData node)
        MoveOrCopyNode(node, dst, e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
      else if (e.Data.GetData(typeof(List<SatnogsDbSatellite>)) is List<SatnogsDbSatellite> sats)
        // the message must not keep the drag and drop operation waiting
        Dispatcher.BeginInvoke(() => AddSatellitesToTree(sats, dst));
    }

    private void AddSatellitesToTree(List<SatnogsDbSatellite> sats, NodeData? dst)
    {
      if (sats.Any(sat => !sat.Flags.HasFlag(SatelliteFlags.Alive)))
      {
        UiMessage.Show(this, "You can only add alive satellites to groups.", "SkyRoof FF", Tone.Warning);
        return;
      }

      // default to first group
      dst ??= Groups.FirstOrDefault() as NodeData;
      if (dst == null || sats.Count == 0) { Console.Beep(); return; }

      var group = dst.Parent ?? dst;
      var newSats = sats.Except(group.Children.Select(n => ((NodeData)n).Sat!)).ToList();
      foreach (var sat in newSats) InsertSorted(group.Children, new NodeData(sat));

      group.IsExpanded = true;
      if (newSats.Count > 0) Changed = true;
    }

    // move or copy sat to another group
    private void MoveOrCopyNode(NodeData src, NodeData dst, bool copy)
    {
      if (!copy) src.Parent!.Children.Remove(src);
      InsertSorted((dst.Parent ?? dst).Children, new NodeData(src.Sat!));

      Changed = true;
    }

    private static bool CanDrop(IDataObject data, NodeData? dst)
    {
      if (dst == null) return false;
      var dstSats = (dst.Parent ?? dst).Children.Select(n => ((NodeData)n).Sat!);

      // dragging treeview node
      // groups, and sats within a group, are sorted alphabetically and cannot be re-ordered
      // dropping sat on another group that does not have it yet
      if (data.GetData(typeof(NodeData)) is NodeData src) return !dstSats.Contains(src.Sat);

      // dragging multiple listview items
      return data.GetData(typeof(List<SatnogsDbSatellite>)) is List<SatnogsDbSatellite> srcSats && srcSats.Except(dstSats).Any();
    }
  }
}
