using System.Collections.ObjectModel;
using System.ComponentModel;
using Serilog;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;

  public partial class GroupViewPanel : WpfPanel
  {
    public enum AmsatStatus { Disabled, Unknown, Active, Inactive }

    public class ItemData : TableItem
    {
      private string nextPass = "", maxElevation = "";
      private AmsatStatus amsatStatus;

      public readonly SatnogsDbSatellite Sat;
      public SatellitePass? Pass;

      public string Name => Sat.name;
      public string NoradId => Sat.norad_cat_id?.ToString() ?? "";
      public string NextPass { get => nextPass; set => Set(ref nextPass, value); }
      public string MaxElevation { get => maxElevation; set => Set(ref maxElevation, value); }
      public AmsatStatus AmsatStatus { get => amsatStatus; set => Set(ref amsatStatus, value); }

      public ItemData(SatnogsDbSatellite sat)
      {
        Sat = sat;

        if (sat.Transmitters.Any(t => t.IsUhf() && t.HasUplink())) Tint = WpfBrushes.UhfTint;
        else if (sat.Transmitters.Any(t => t.IsVhf() && t.HasUplink())) Tint = WpfBrushes.VhfTint;

        IsInactive = !sat.IsAlive();
        IsStruckOut = sat.IsAlive() && sat.Tle == null;
        IsBold = sat.Flags.HasFlag(SatelliteFlags.Ham) && !IsStruckOut;
      }

      public override string GetToolTipText()
      {
        string text = Sat.GetTooltipText();
        if (Pass != null) text += $"\n\n{string.Join("\n", Pass.GetTooltipText(false)).TrimEnd()}";
        return text;
      }
    }

    private readonly Context ctx;
    private int SortColumn = 2;
    private ObservableCollection<ItemData> Items = new();



    public GroupViewPanel(Context ctx)
    {
      Log.Information("Creating GroupViewPanel");
      this.ctx = ctx;
      InitializeComponent();

      ctx.GroupViewPanel = this;
      ctx.Settings.Ui.RestoreColumnWidths("GroupViewPanel", Table);
      ShowSortColumn();
      LoadGroup();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing GroupViewPanel");
      ctx.GroupViewPanel = null;
      ctx.Settings.Ui.SaveColumnWidths("GroupViewPanel", Table);
    }

    public void LoadGroup()
    {
      // select group or default
      var sett = ctx.Settings.Satellites;
      var group = sett.SatelliteGroups.First(g => g.Id == sett.SelectedGroupId);
      Items = new(group.SatelliteIds.Select(id => new ItemData(ctx.SatnogsDb.GetSatellite(id)!)));
      ShowAmsatStatuses();
      ShowSelectedSat();

      Table.ChangeRows(() => Table.ItemsSource = Items);
      GroupNameLabel.Text = $"Group:   {group.Name}";
    }

    public void ShowSelectedSat()
    {
      var selectedSat = ctx.SatelliteSelector.SelectedSatellite;
      foreach (var item in Items) item.IsCurrent = item.Sat == selectedSat;
    }

    public void ShowAmsatStatuses()
    {
      foreach (var item in Items) item.AmsatStatus = GetAmsatStatus(item.Sat);
    }

    private AmsatStatus GetAmsatStatus(SatnogsDbSatellite sat)
    {
      if (!ctx.Settings.Amsat.Enabled) return AmsatStatus.Disabled;

      bool? active = sat.norad_cat_id == null ? null : ctx.AmsatStatusLoader.IsActive(sat.norad_cat_id.Value);
      if (active == null) return AmsatStatus.Unknown;
      return active.Value ? AmsatStatus.Active : AmsatStatus.Inactive;
    }

    private string MakeAmsatTooltip(SatnogsDbSatellite sat)
    {
      if (sat.norad_cat_id == null ||
        !ctx.AmsatStatusLoader.Statuses.TryGetValue(sat.norad_cat_id.Value, out var statuses)) return "";

      var active = statuses.Where(s => s.Active).OrderByDescending(s => s.LatestTime).ToArray();
      if (active.Length == 0) return "No transmitters reported active";

      var now = DateTime.UtcNow;
      var lines = active.Select(s =>
        $"{s.Mode}:  {Utils.TimespanToString(now - s.LatestTime, false)} ago,  " +
        $"{s.ActiveCount} report{(s.ActiveCount == 1 ? "" : "s")}");

      return $"Reported active:\n{string.Join("\n", lines)}";
    }

    public void UpdatePassTimes()
    {
      var now = DateTime.UtcNow;
      bool changed = false;

      foreach (var item in Items)
      {
        if (item.Pass == null || item.Pass.EndTime < now)
        {
          // re-sort only when the next-pass orbit number actually changes,
          // so satellites with no upcoming pass (Pass stays null) don't force a sort every second
          int? oldOrbit = item.Pass?.OrbitNumber;
          item.Pass = ctx.HamPasses.GetNextPass(item.Sat);
          if (item.Pass?.OrbitNumber != oldOrbit) changed = true;
        }

        if (item.Pass == null) item.NextPass = "n/a";
        else if (item.Pass.StartTime < now) item.NextPass = "Now";
        else item.NextPass = $"{Utils.TimespanToString(item.Pass.StartTime - now)}";

        item.MaxElevation = item.Pass == null ? "" : $"{Math.Round(item.Pass.MaxElevation)}°";
      }

      // only auto-sort while the list is ordered by the Next Pass column
      if (changed && SortColumn == 2) SortItems();
    }

    private void SortItems()
    {
      IEnumerable<ItemData> sorted = SortColumn switch
      {
        0 => Items.OrderBy(item => item.Name),
        1 => Items.OrderBy(item => item.Sat.norad_cat_id),
        2 => Items.OrderBy(item => item.Pass?.StartTime ?? DateTime.MaxValue),
        _ => Items.OrderBy(item => item.Pass?.MaxElevation)
      };

      Table.ChangeRows(() =>
      {
        // the rows are moved, not replaced, so that the table stays where the user has scrolled it
        int index = 0;
        foreach (var item in sorted.ToArray())
        {
          int oldIndex = Items.IndexOf(item);
          if (oldIndex != index) Items.Move(oldIndex, index);
          index++;
        }
      });
    }

    private void ShowSortColumn()
    {
      for (int i = 0; i < Table.Columns.Count; i++)
        Table.Columns[i].SortDirection = i == SortColumn ? ListSortDirection.Ascending : null;
    }




    //----------------------------------------------------------------------------------------------
    //                                        events
    //----------------------------------------------------------------------------------------------
    private void Table_Sorting(object sender, DataGridSortingEventArgs e)
    {
      e.Handled = true;
      SortColumn = Table.Columns.IndexOf(e.Column);
      ShowSortColumn();
      SortItems();
    }

    private void Table_ItemPicked(object? sender, TableItem e)
    {
      var item = (ItemData)e;

      ctx.SatelliteSelector.SetSelectedSatellite(item.Sat);
      ctx.PassesPanel?.ShowPasses();
      if (item.Pass != null) ctx.SatelliteSelector.SetSelectedPass(item.Pass);
    }

    private void SatelliteDetailsMNU_Click(object sender, RoutedEventArgs e)
    {
      if (Table.ContextItem is not ItemData item) return;
      SatelliteDetailsForm.ShowSatellite(item.Sat, ctx);
    }

    private void Amsat_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
      var icon = (FrameworkElement)sender;
      string text = icon.DataContext is ItemData item ? MakeAmsatTooltip(item.Sat) : "";
      if (text == "") e.Handled = true;
      else icon.ToolTip = text;
    }
  }
}
