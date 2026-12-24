using System.Collections.ObjectModel;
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
  using UILibrary.Wpf.Controls;

  // Config modal for the current group's auto-selection schedule (design-docs/auto_selection_plan.md §3.2).
  // A rotation tree (satellites as parents in priority order, their passes as leaves) with 3-state
  // checkboxes selects the passes to rotate through; the per-satellite transmitter, the schedule-wide
  // record mode and the overlap mode complete the schedule. OK writes Schedules[SelectedGroupId]
  // (created on first Edit).
  public partial class AutoSelectionConfigForm : DialogWindow
  {
    // a node of the rotation tree: a satellite, or a pass of it
    public class NodeData : TreeItem
    {
      private bool? isChecked = false;

      public SatnogsDbSatellite Sat { get; }

      // null in the nodes of the satellites
      public SatellitePass? Pass { get; }

      // null if only some of the passes are checked
      public bool? IsChecked { get => isChecked; set => Set(ref isChecked, value); }

      public NodeData(SatnogsDbSatellite sat) : base(sat.name)
      {
        Sat = sat;
      }

      public NodeData(SatellitePass pass) : base(PassLabel(pass))
      {
        Sat = pass.Satellite;
        Pass = pass;
      }
    }

    private readonly Context ctx;
    private readonly ObservableCollection<TreeItem> Nodes = new();

    // per-satellite transmitter edits, keyed by sat_id, seeded for every non-geostationary group
    // satellite so the details combo always has a backing store even before a pass is ticked
    private readonly Dictionary<string, ScheduledSat> satEdits = new();

    // set while the form writes control state, so the resulting events are not read as user edits
    private bool updating;

    // the satellite whose details are shown in the right-hand pane
    private SatnogsDbSatellite? currentSat;

    private NodeData? SelectedNode => RotationTree.SelectedItem as NodeData;

    public AutoSelectionConfigForm(Context ctx)
    {
      this.ctx = ctx;
      InitializeComponent();

      RecordCombo.ItemsSource = new[] { "Off", "Audio", "I/Q" };

      // the checkbox is always usable, but warns in red that it does nothing until the rotator is enabled
      if (ctx.Settings.Rotator.Enabled)
        TrackAntennaCheckbox.ToolTip = "Rotate the antenna to point at and follow each selected pass";
      else
      {
        TrackAntennaCheckbox.Foreground = Brushes.Red;
        TrackAntennaCheckbox.ToolTip = "Rotator control is disabled in Settings - antenna tracking will have no effect until you enable it";
      }

      RotationTree.ItemsSource = Nodes;
      LoadSchedule();
      UpdateDetails();

      Loaded += (s, e) => TreeItem.FocusSelected(RotationTree);
    }




    //----------------------------------------------------------------------------------------------
    //                                        load
    //----------------------------------------------------------------------------------------------
    // builds the tree and details state from the current group's schedule (an empty schedule when the
    // group has none yet), listing every non-geostationary group satellite as a parent in priority order
    private void LoadSchedule()
    {
      var schedule = ctx.AutoSelector.CurrentSchedule ?? new GroupSchedule();

      SetOverlapMode(schedule.OverlapMode);
      TrackAntennaCheckbox.IsChecked = schedule.TrackAntenna;
      RecordCombo.SelectedIndex = (int)schedule.Record;

      var now = DateTime.UtcNow;
      var horizon = now.AddHours(48);

      // ticked passes and per-sat settings from the stored schedule
      var tickedKeys = new HashSet<(string, int)>(schedule.Passes.Select(p => (p.SatId, p.OrbitNumber)));

      // non-geostationary group satellites, ordered by schedule priority first, then the rest
      var groupSats = ctx.SatelliteSelector.GroupSatellites
        .Where(sat => !sat.Tracker.IsGeoStationary())
        .ToList();
      // scheduled satellites keep their priority order; the rest (all of them when there is no schedule)
      // are listed alphabetically
      var priority = schedule.Sats.Select((s, i) => (s.SatId, i)).ToDictionary(x => x.SatId, x => x.i);
      var orderedSats = groupSats
        .OrderBy(sat => priority.TryGetValue(sat.sat_id, out int i) ? i : int.MaxValue)
        .ThenBy(sat => sat.name)
        .ToList();

      foreach (var sat in orderedSats)
      {
        // seed the per-sat edit store from the schedule; for a satellite not yet in the schedule default
        // to the transmitter it last used (the same customization the manual selector reads), then its first
        var scheduled = schedule.Sats.FirstOrDefault(s => s.SatId == sat.sat_id);
        ctx.Settings.Satellites.SatelliteCustomizations.TryGetValue(sat.sat_id, out var cust);
        satEdits[sat.sat_id] = new ScheduledSat
        {
          SatId = sat.sat_id,
          TransmitterUuid = scheduled?.TransmitterUuid
            ?? cust?.SelectedTransmitterId
            ?? sat.Transmitters.FirstOrDefault()?.uuid
        };

        var satNode = new NodeData(sat);
        Nodes.Add(satNode);

        var passes = ctx.GroupPasses.Passes
          .Where(p => p.Satellite.sat_id == sat.sat_id && p.StartTime < horizon && p.EndTime > now)
          .OrderBy(p => p.StartTime);

        foreach (var pass in passes)
          satNode.Children.Add(new NodeData(pass) { IsChecked = tickedKeys.Contains((pass.Satellite.sat_id, pass.OrbitNumber)) });

        UpdateParentState(satNode);
      }

      if (Nodes.Count > 0) Nodes[0].IsSelected = true;
    }

    private static string PassLabel(SatellitePass pass)
    {
      return $"{ClockWidget.Stamp(pass.StartTime, "MM-dd HH:mm")}   ·   {Utils.TimespanToString(pass.EndTime - pass.StartTime, false)}   ·   {pass.MaxElevation:F0}°";
    }




    //----------------------------------------------------------------------------------------------
    //                                     tree checkboxes
    //----------------------------------------------------------------------------------------------
    private void NodeCheckbox_Click(object sender, RoutedEventArgs e)
    {
      var checkBox = (CheckBox)sender;
      var node = (NodeData)checkBox.DataContext;

      // clicking the check box does not select the node, so select it here: the details pane
      // always applies to the satellite whose checkbox was just clicked
      node.IsSelected = true;
      ToggleNode(node);

      // the click has changed the state of the check box, show the state of the node again
      checkBox.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
    }

    private void RotationTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key != Key.Space || SelectedNode == null) return;

      e.Handled = true;
      ToggleNode(SelectedNode);
    }

    private static void ToggleNode(NodeData node)
    {
      if (node.Pass == null) ToggleParent(node);
      else ToggleLeaf(node);
    }

    // a parent toggles all its leaves: checked -> clear all, unchecked/indeterminate -> check all
    private static void ToggleParent(NodeData parent)
    {
      bool newState = parent.IsChecked != true;
      foreach (NodeData leaf in parent.Children) leaf.IsChecked = newState;
      UpdateParentState(parent);
    }

    private static void ToggleLeaf(NodeData leaf)
    {
      leaf.IsChecked = leaf.IsChecked != true;
      UpdateParentState((NodeData)leaf.Parent!);
    }

    // recomputes a parent's 3-state checkbox from how many of its leaves are checked
    private static void UpdateParentState(NodeData parent)
    {
      int total = parent.Children.Count;
      int checkedCount = parent.Children.Count(n => ((NodeData)n).IsChecked == true);

      parent.IsChecked = checkedCount == 0 ? false
        : checkedCount == total ? true
        : null;
    }




    //----------------------------------------------------------------------------------------------
    //                                   satellite details
    //----------------------------------------------------------------------------------------------
    private void RotationTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
      UpdateDetails();
    }

    // shows the transmitter of the selected satellite (a leaf selects its parent sat)
    private void UpdateDetails()
    {
      var node = SelectedNode;
      bool isSatNode = node != null && node.Pass == null;
      currentSat = node?.Sat;

      // the satellite-scoped controls apply to a satellite, so they are disabled when a pass is selected
      SatGroupBox.IsEnabled = isSatNode;
      MoveUpBtn.IsEnabled = isSatNode;
      MoveDownBtn.IsEnabled = isSatNode;

      if (currentSat == null) return;

      var edit = satEdits[currentSat.sat_id];

      updating = true;
      TransmitterCombo.ItemsSource = currentSat.Transmitters.ToArray();
      TransmitterCombo.SelectedItem = currentSat.Transmitters.FirstOrDefault(t => t.uuid == edit.TransmitterUuid)
        ?? currentSat.Transmitters.FirstOrDefault();
      updating = false;

      // reconcile the stored uuid with the transmitter actually shown, so a stale/unmatched seed does not
      // survive to the saved schedule (the combo change event is suppressed while updating)
      if (TransmitterCombo.SelectedItem is SatnogsDbTransmitter shownTx)
        edit.TransmitterUuid = shownTx.uuid;
    }

    private void TransmitterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (updating || currentSat == null) return;
      if (TransmitterCombo.SelectedItem is SatnogsDbTransmitter tx)
        satEdits[currentSat.sat_id].TransmitterUuid = tx.uuid;
    }




    //----------------------------------------------------------------------------------------------
    //                                   priority reorder
    //----------------------------------------------------------------------------------------------
    private void MoveUpBtn_Click(object sender, RoutedEventArgs e)
    {
      MoveSelectedSat(-1);
    }

    private void MoveDownBtn_Click(object sender, RoutedEventArgs e)
    {
      MoveSelectedSat(+1);
    }

    // moves the selected satellite (parent) node up or down one position in the priority order
    private void MoveSelectedSat(int delta)
    {
      if (SelectedNode is not { Pass: null } node) return;

      int index = Nodes.IndexOf(node);
      if (index + delta < 0 || index + delta >= Nodes.Count) return;

      Nodes.RemoveAt(index);
      Nodes.Insert(index + delta, node);
      SelectNode(node);
    }

    private void SelectNode(TreeItem node)
    {
      node.IsSelected = true;

      // scroll to it, the keyboard focus stays on the button
      RotationTree.UpdateLayout();
      (RotationTree.ItemContainerGenerator.ContainerFromItem(node) as FrameworkElement)?.BringIntoView();
    }




    //----------------------------------------------------------------------------------------------
    //                              overlap mode and record mode
    //----------------------------------------------------------------------------------------------
    private void SetOverlapMode(OverlapMode mode)
    {
      FinishCurrentRadio.IsChecked = mode == OverlapMode.FinishCurrent;
      HighestElevationRadio.IsChecked = mode == OverlapMode.HighestElevation;
      PriorityRadio.IsChecked = mode == OverlapMode.Priority;
    }

    private OverlapMode GetOverlapMode()
    {
      if (HighestElevationRadio.IsChecked == true) return OverlapMode.HighestElevation;
      if (PriorityRadio.IsChecked == true) return OverlapMode.Priority;
      return OverlapMode.FinishCurrent;
    }

    // the record mode applies to the schedule as a whole, i.e. to every selected pass
    private RecordMode GetRecordMode()
    {
      return RecordCombo.SelectedIndex < 0 ? RecordMode.Off : (RecordMode)RecordCombo.SelectedIndex;
    }




    //----------------------------------------------------------------------------------------------
    //                                        save
    //----------------------------------------------------------------------------------------------
    // checks every pass in the tree, so all of the current group's passes join the rotation
    private void SelectAllBtn_Click(object sender, RoutedEventArgs e)
    {
      SelectAbove(0);
    }

    private void SelectAbove(int minDegrees)
    {
      foreach (NodeData satNode in Nodes)
      {
        foreach (NodeData leaf in satNode.Children)
          if (leaf.Pass!.MaxElevation >= minDegrees)
            leaf.IsChecked = true;

        UpdateParentState(satNode);
      }
    }

    // unchecks every pass in the tree; OK then removes the now-empty schedule for the current group.
    // with no schedule there is no priority, so the satellites are re-listed alphabetically
    private void ClearBtn_Click(object sender, RoutedEventArgs e)
    {
      if (!UiMessage.Confirm(this, "Clear the schedule for the current group?", "Auto Selection", "Yes", "No")) return;

      foreach (NodeData satNode in Nodes)
      {
        foreach (NodeData leaf in satNode.Children) leaf.IsChecked = false;
        satNode.IsChecked = false;
      }

      var sorted = Nodes.OrderBy(n => n.Text).ToArray();
      Nodes.Clear();
      foreach (var node in sorted) Nodes.Add(node);

      if (Nodes.Count > 0) SelectNode(Nodes[0]);
    }

    // writes the tree and details state back into the current group's schedule
    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      var schedule = new GroupSchedule
      {
        OverlapMode = GetOverlapMode(),
        TrackAntenna = TrackAntennaCheckbox.IsChecked == true,
        Record = GetRecordMode()
      };

      foreach (NodeData satNode in Nodes)
      {
        var sat = satNode.Sat;
        var tickedLeaves = satNode.Children.Cast<NodeData>().Where(n => n.IsChecked == true).ToList();

        // a satellite participates in the rotation only if at least one of its passes is ticked
        if (tickedLeaves.Count == 0) continue;

        // persist a transmitter the satellite actually has, so a stale/unset seed cannot be saved
        var edit = satEdits[sat.sat_id];
        if (edit.TransmitterUuid == null || sat.Transmitters.All(t => t.uuid != edit.TransmitterUuid))
          edit.TransmitterUuid = sat.Transmitters.FirstOrDefault()?.uuid;

        schedule.Sats.Add(edit);
        foreach (var leaf in tickedLeaves)
          schedule.Passes.Add(new ScheduledPass { SatId = leaf.Pass!.Satellite.sat_id, OrbitNumber = leaf.Pass.OrbitNumber });
      }

      var groupId = ctx.Settings.Satellites.SelectedGroupId;
      if (schedule.Sats.Count > 0)
        ctx.Settings.Satellites.AutoSelection.Schedules[groupId] = schedule;
      else
        ctx.Settings.Satellites.AutoSelection.Schedules.Remove(groupId);

      DialogResult = true;
    }




    //----------------------------------------------------------------------------------------------
    //                                  select above menu
    //----------------------------------------------------------------------------------------------
    private void DropdownBtn_Click(object sender, RoutedEventArgs e)
    {
      var menu = DropdownBtn.ContextMenu;
      menu.PlacementTarget = DropdownBtn;
      menu.Placement = PlacementMode.Bottom;
      menu.IsOpen = true;
    }

    private void SelectAboveMnu_Click(object sender, RoutedEventArgs e)
    {
      int minDegrees = int.TryParse((sender as MenuItem)?.Tag as string, out int result) ? result : 0;
      SelectAbove(minDegrees);
    }
  }
}
