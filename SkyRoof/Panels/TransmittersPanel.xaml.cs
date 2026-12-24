using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;
using Serilog;

namespace SkyRoof
{
  public partial class TransmittersPanel : WpfPanel
  {
    public class ItemData : TableItem
    {
      // null if the transmitter is from the JE9PEL list, such a transmitter cannot be selected
      public readonly SatnogsDbTransmitter? Transmitter;
      private readonly string ToolTipText;

      public string Group { get; }
      public string Name { get; }
      public string Downlink { get; }
      public string Uplink { get; }

      public ItemData(SatnogsDbTransmitter tx)
      {
        Transmitter = tx;
        ToolTipText = tx.GetTooltipText();
        Group = "SatNOGS";
        Name = tx.description;
        Downlink = SatnogsDbTransmitter.FormatFrequencyRange(tx.downlink_low, tx.downlink_high, tx.invert);
        Uplink = SatnogsDbTransmitter.FormatFrequencyRange(tx.uplink_low, tx.uplink_high);

        // highlighting
        if (tx.IsUhf()) Tint = WpfBrushes.UhfTint;
        else if (tx.IsVhf()) Tint = WpfBrushes.VhfTint;
        IsBold = tx.service == "Amateur";
        IsInactive = !tx.alive || tx.status != "active";
      }

      public ItemData(JE9PELtransmitter tx)
      {
        ToolTipText = tx.GetTooltipText();
        Group = "JE9PEL";
        Name = tx.Mode;
        Downlink = tx.Downlink;
        Uplink = tx.Uplink;

        // band color
        var match = Regex.Match(tx.Downlink, "^[0-9.]+");
        if (match.Success && float.TryParse(match.Groups[0].Value, CultureInfo.InvariantCulture, out float freq))
          if (freq >= 144 && freq <= 148) Tint = WpfBrushes.VhfTint;
          else if (freq >= 430 && freq <= 440) Tint = WpfBrushes.UhfTint;

        IsInactive = tx.Status != "active";
      }

      public override string GetToolTipText() => ToolTipText;

      public static ItemData[] FromSatellite(SatnogsDbSatellite sat)
      {
        return sat.Transmitters.OrderBy(tx => tx.description).Select(tx => new ItemData(tx))
          .Concat(sat.JE9PELtransmitters.OrderBy(tx => tx.Mode).Select(tx => new ItemData(tx)))
          .ToArray();
      }
    }

    private readonly Context ctx;
    private ItemData[] Items = [];

    public TransmittersPanel(Context ctx)
    {
      Log.Information("Creating TransmittersPanel");
      this.ctx = ctx;

      InitializeComponent();

      ctx.TransmittersPanel = this;
      ctx.Settings.Ui.RestoreColumnWidths("TransmittersPanel", Table);
      SetSatellite();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing TransmittersPanel");
      ctx.TransmittersPanel = null;
      ctx.Settings.Ui.SaveColumnWidths("TransmittersPanel", Table);
    }

    internal void SetSatellite(SatnogsDbSatellite? sat = null)
    {
      sat ??= ctx.SatelliteSelector.SelectedSatellite;
      sat.ComputeOrbitDetails();

      Items = ItemData.FromSatellite(sat);
      ShowSelectedTransmitter();

      var view = new ListCollectionView(Items);
      view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ItemData.Group)));
      Table.ItemsSource = view;

      SatNameLabel.Text = sat.name;
    }

    public void ShowSelectedTransmitter()
    {
      var selectedTransmitter = ctx.SatelliteSelector.SelectedTransmitter;
      foreach (var item in Items)
        item.IsCurrent = item.Transmitter != null && item.Transmitter == selectedTransmitter;
    }

    private void Table_ItemPicked(object? sender, TableItem e)
    {
      if (((ItemData)e).Transmitter is SatnogsDbTransmitter tx) ctx.SatelliteSelector.SetSelectedTransmitter(tx);
    }
  }
}
