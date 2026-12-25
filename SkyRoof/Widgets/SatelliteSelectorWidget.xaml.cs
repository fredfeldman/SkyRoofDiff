using System.Diagnostics;
using SGPdotNET.Observation;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows.Controls;
  using System.Windows.Media;

  public partial class SatelliteSelectorWidget : UserControl
  {
    // an item of the three lists
    private class ListItem
    {
      public readonly object Value;
      private readonly Func<string>? GetToolTipText;

      public string Text { get; }
      public Brush? Tint { get; }
      public bool IsBold { get; }
      public bool IsStruckOut => Value is SatnogsDbSatellite sat && sat.IsAlive() && sat.Tle == null;
      public bool IsInactive { get; }

      // the list asks for it when the item comes into view
      public string? ToolTipText => GetToolTipText?.Invoke();

      public ListItem(SatelliteGroup group)
      {
        Value = group;
        GetToolTipText = () => group.Name;
        Text = group.Name;
      }

      public ListItem(SatnogsDbSatellite sat, bool inGroup)
      {
        Value = sat;
        GetToolTipText = sat.GetTooltipText;
        Text = inGroup ? sat.name : sat.name + " (not in group)";

        if (sat.Flags.HasFlag(SatelliteFlags.Uhf)) Tint = WpfBrushes.UhfTint;
        else if (sat.Flags.HasFlag(SatelliteFlags.Vhf)) Tint = WpfBrushes.VhfTint;

        IsBold = sat.Flags.HasFlag(SatelliteFlags.Ham);
      }

      public ListItem(SatnogsDbTransmitter tx)
      {
        Value = tx;
        GetToolTipText = tx.GetTooltipText;
        Text = tx.description;

        if (tx.IsUhf()) Tint = WpfBrushes.UhfTint;
        else if (tx.IsVhf()) Tint = WpfBrushes.VhfTint;

        IsBold = tx.service == "Amateur";
        IsInactive = !tx.alive || tx.status != "active";
      }

      // for screen readers
      public override string ToString() => Text;
    }

    public Context ctx = null!;
    private bool changing;
    private SatelliteGroup SelectedGroup = null!;

    public SatnogsDbSatellite[] GroupSatellites { get; private set; } = [];
    public SatnogsDbSatellite SelectedSatellite { get; private set; } = null!;
    public SatnogsDbTransmitter SelectedTransmitter { get; private set; } = null!;
    public SatellitePass? SelectedPass { get; private set; }

    public event EventHandler? SelectedGroupChanged;
    public event EventHandler? SelectedSatelliteChanged;
    public event EventHandler? SelectedTransmitterChanged;
    public event EventHandler? SelectedPassChanged;


    public SatelliteSelectorWidget()
    {
      InitializeComponent();
    }

    internal void AddToGroup(SatnogsDbSatellite satellite, SatelliteGroup group)
    {
      group.SatelliteIds.Add(satellite.sat_id);
      if (group == SelectedGroup) SetSelectedGroup(group);
    }




    //----------------------------------------------------------------------------------------------
    //                events fired when dropdown selection is manually changed
    //----------------------------------------------------------------------------------------------
    private void GroupComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (changing) return;

      var group = (SatelliteGroup)GetSelectedValue(GroupComboBox)!;
      SetSelectedGroup(group);
    }

    private void SatelliteComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (changing) return;

      var satellite = (SatnogsDbSatellite)GetSelectedValue(SatelliteComboBox)!;
      SetSelectedSatellite(satellite);
    }

    private void TransmitterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (changing) return;

      var transmitter = (SatnogsDbTransmitter)GetSelectedValue(TransmitterComboBox)!;
      SetSelectedTransmitter(transmitter);
    }




    //----------------------------------------------------------------------------------------------
    //                      write new selection to settings, then show in UI
    //----------------------------------------------------------------------------------------------
    private void SetSelectedGroup(SatelliteGroup group)
    {
      Debug.Assert(group.SelectedSatId != null);

      ctx.Settings.Satellites.SelectedGroupId = group.Id;
      group.SelectedSatId ??= group.SatelliteIds[0];
      ctx.Settings.Satellites.SelectedSatelliteId = group.SelectedSatId;

      ShowSelectedGroup();
    }

    public void SetSelectedSatellite(SatnogsDbSatellite satellite)
    {
      ctx.Settings.Satellites.SelectedSatelliteId = satellite.sat_id;

      if (SelectedGroup.SatelliteIds.Contains(satellite.sat_id))
        SelectedGroup.SelectedSatId = satellite.sat_id;

      ShowSelectedSatellite();
    }

    public void SetSelectedTransmitter(SatnogsDbTransmitter tx)
    {
      ctx.Settings.Satellites.SatelliteCustomizations.GetOrCreate(tx.Satellite.sat_id)
        .SelectedTransmitterId = tx.uuid;

      if (tx.Satellite != SelectedSatellite) 
        SetSelectedSatellite(tx.Satellite);
      ShowSelectedTransmitter();
    }

    // the list of the transmitters of the satellite has changed. A null selects the first one. If the selected transmitter is
    // the same as before, it is not selected again, because that would end the reception of a terrestrial signal
    internal void TransmittersChanged(SatnogsDbSatellite satellite, SatnogsDbTransmitter? selected)
    {
      ctx.Settings.Satellites.SatelliteCustomizations.GetOrCreate(satellite.sat_id).SelectedTransmitterId = selected?.uuid;
      if (satellite != SelectedSatellite) return;
      LoadList(TransmitterComboBox, SelectedSatellite.Transmitters.Select(tx => new ListItem(tx)));
      if (selected != null && selected == SelectedTransmitter) SelectValue(TransmitterComboBox, selected);
      else ShowSelectedTransmitter();
    }

    public void SetSelectedPass(SatellitePass? pass)
    {
      SelectedPass = pass;

      SelectedPassChanged?.Invoke(this, EventArgs.Empty);
    }




    //----------------------------------------------------------------------------------------------
    //                               show current settings
    //----------------------------------------------------------------------------------------------
    private void ShowSelectedGroup()
    {
      // read settings
      var sett = ctx.Settings.Satellites;
      SelectedGroup = sett.SatelliteGroups.First(g => g.Id == sett.SelectedGroupId);
      GroupSatellites = SelectedGroup.SatelliteIds.Select(id => ctx.SatnogsDb.GetSatellite(id)!).ToArray();

      // select item in combobox
      SelectValue(GroupComboBox, SelectedGroup);

      SelectedGroupChanged?.Invoke(this, EventArgs.Empty);

      LoadSatellites();
    }

    private void ShowSelectedSatellite()
    {
      // read settings
      var sett = ctx.Settings.Satellites;
      sett.SelectedSatelliteId ??= SelectedGroup.SelectedSatId;
      SelectedSatellite = ctx.SatnogsDb.GetSatellite(sett.SelectedSatelliteId!)!;
      if (SelectedSatellite == null)
      {
        sett.SelectedSatelliteId = SelectedGroup.SatelliteIds[0];
        SelectedSatellite = ctx.SatnogsDb.GetSatellite(sett.SelectedSatelliteId!)!;
      }

      SetSatelliteInCombobox();

      SelectedSatelliteChanged?.Invoke(this, EventArgs.Empty);

      LoadTransmitters();

      SetSelectedPass(ctx.HamPasses.GetNextPass(SelectedSatellite));
    }

    private void ShowSelectedTransmitter()
    {
      var cust = ctx.Settings.Satellites.SatelliteCustomizations.GetOrCreate(SelectedSatellite.sat_id);
      cust.SelectedTransmitterId ??= SelectedSatellite.Transmitters[0].uuid;
      SelectedTransmitter = SelectedSatellite.Transmitters.FirstOrDefault(t => t.uuid == cust.SelectedTransmitterId)!;
      SelectedTransmitter ??= SelectedSatellite.Transmitters[0];

      SelectValue(TransmitterComboBox, SelectedTransmitter);

      SelectedTransmitterChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetSatelliteInCombobox()
    {
      // if there is a sat not in group from the previous selection, delete it from dropdown
      changing = true;
      while (SatelliteComboBox.Items.Count > GroupSatellites.Length)
        SatelliteComboBox.Items.RemoveAt(SatelliteComboBox.Items.Count - 1);
      changing = false;

      // if sat is not in the group, add it to dropdown with "(not in group)"
      if (!GroupSatellites.Contains(SelectedSatellite))
        SatelliteComboBox.Items.Add(new ListItem(SelectedSatellite, false));

      SelectValue(SatelliteComboBox, SelectedSatellite);
    }




    //----------------------------------------------------------------------------------------------
    //                                    load lists
    //----------------------------------------------------------------------------------------------
    public void LoadSatelliteGroups()
    {
      LoadList(GroupComboBox, ctx.Settings.Satellites.SatelliteGroups.Select(group => new ListItem(group)));
      ShowSelectedGroup();
    }

    private void LoadSatellites()
    {
      LoadList(SatelliteComboBox, GroupSatellites.Select(sat => new ListItem(sat, true)));
      ShowSelectedSatellite();
    }

    // the satellites without orbital elements are struck out
    internal void TleChanged()
    {
      changing = true;
      SatelliteComboBox.Items.Refresh();
      changing = false;
    }

    private void LoadTransmitters()
    {
      LoadList(TransmitterComboBox, SelectedSatellite.Transmitters.Select(tx => new ListItem(tx)));
      ShowSelectedTransmitter();
    }

    private void LoadList(ComboBox comboBox, IEnumerable<ListItem> items)
    {
      changing = true;
      comboBox.Items.Clear();
      foreach (var item in items) comboBox.Items.Add(item);
      changing = false;
    }

    private static object? GetSelectedValue(ComboBox comboBox)
    {
      return (comboBox.SelectedItem as ListItem)?.Value;
    }

    private void SelectValue(ComboBox comboBox, object value)
    {
      var item = comboBox.Items.Cast<ListItem>().FirstOrDefault(i => i.Value == value);

      changing = true;
      comboBox.SelectedItem = item;
      changing = false;

      // the box has the color of the item
      if (item?.Tint == null) comboBox.ClearValue(BackgroundProperty);
      else comboBox.Background = item.Tint;
      comboBox.ToolTip = item?.ToolTipText;
    }
  }
}
