using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;
using Serilog;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using UILibrary.Wpf.Controls;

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
        Group = tx.IsUserAdded ? "Added by User" : "SatNOGS";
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
        return sat.Transmitters.OrderBy(tx => tx.IsUserAdded).ThenBy(tx => tx.description).Select(tx => new ItemData(tx))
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
      EditBtn.IsEnabled = selectedTransmitter?.IsUserAdded == true;
    }

    private void Table_ItemPicked(object? sender, TableItem e)
    {
      if (((ItemData)e).Transmitter is SatnogsDbTransmitter tx) ctx.SatelliteSelector.SetSelectedTransmitter(tx);
    }

    private void AddBtn_Click(object sender, RoutedEventArgs e)
    {
      // the user may have tuned to the signal already
      var link = ctx.FrequencyControl.RadioLink;
      AddTransmitterDialog.Show(ctx, link.IsTerrestrial && link.DownlinkFrequency > 0 ? link.CorrectedDownlinkFrequency : null);
    }

    private void Menu_Opened(object sender, RoutedEventArgs e)
    {
      EditMNU.IsEnabled = DeleteMNU.IsEnabled = (Table.ContextItem as ItemData)?.Transmitter?.IsUserAdded == true;
    }

    private void EditBtn_Click(object sender, RoutedEventArgs e)
    {
      if (ctx.SatelliteSelector.SelectedTransmitter is { IsUserAdded: true } tx) AddTransmitterDialog.Edit(ctx, tx);
    }

    private void EditMNU_Click(object sender, RoutedEventArgs e)
    {
      if ((Table.ContextItem as ItemData)?.Transmitter is { IsUserAdded: true } tx) AddTransmitterDialog.Edit(ctx, tx);
    }

    private void DeleteMNU_Click(object sender, RoutedEventArgs e)
    {
      if ((Table.ContextItem as ItemData)?.Transmitter is not { IsUserAdded: true } tx) return;
      string text = $"Delete this transmitter?\n\n{tx.Satellite.name}, {tx.description}, {SatnogsDbTransmitter.FormatFrequencyRange(tx.downlink_low, null)}";
      if (UiMessage.Confirm(ctx.MainWindow, text, "SkyRoof FF", "Delete", "Cancel")) Delete(tx);
    }

    private void Delete(SatnogsDbTransmitter tx)
    {
      bool isSelected = tx == ctx.SatelliteSelector.SelectedTransmitter;
      try
      {
        UserTransmitters.Delete(tx);
      }
      catch (Exception ex)
      {
        Log.Error(ex, "Failed to delete a transmitter");
        UiMessage.Show(ctx.MainWindow, $"The transmitter was not deleted.\n\n{ex.Message}", "SkyRoof FF", Tone.Danger);
        return;
      }
      ctx.MainWindow.TransmittersChanged(tx.Satellite, isSelected ? null : ctx.SatelliteSelector.SelectedTransmitter);
    }
  }
}
