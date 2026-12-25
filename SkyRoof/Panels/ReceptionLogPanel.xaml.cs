using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Serilog;
using VE3NEA.Clock;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;

  public partial class ReceptionLogPanel : WpfPanel
  {
    public class ItemData : TableItem
    {
      private string start = "", duration = "", elevation = "", signal = "", received = "";

      public readonly ReceptionLogEntry Entry;

      public string Start { get => start; private set => Set(ref start, value); }
      public string Duration { get => duration; private set => Set(ref duration, value); }
      public string Elevation { get => elevation; private set => Set(ref elevation, value); }
      public string Signal { get => signal; private set => Set(ref signal, value); }
      public string Received { get => received; private set => Set(ref received, value); }
      public string Satellite => Entry.Target.Satellite;
      public string Transmitter => Entry.Target.Transmitter;
      public string Downlink => $"{Entry.Target.DownlinkHz / 1e6:F4}";

      public ItemData(ReceptionLogEntry entry)
      {
        Entry = entry;
        Update();
      }

      public void Update()
      {
        Start = ClockWidget.Stamp(Entry.StartUtc, "yyyy-MM-dd HH:mm:ss");
        var time = Entry.EndUtc - Entry.StartUtc;
        Duration = $"{(int)time.TotalMinutes}:{time.Seconds:D2}";
        Elevation = Entry.MaxElevation == null ? "" : $"{Entry.MaxElevation:F0}°";
        Signal = Entry.SignalDb == null ? "" : $"{Entry.SignalDb:F0} dB";
        Received = Entry.Received;
      }

      public override string GetToolTipText() =>
        $"{Satellite}  {Transmitter}\n" +
        $"NORAD: {Entry.Target.NoradId}\n" +
        $"Orbit: #{Entry.Target.Orbit}\n" +
        $"Downlink: {Downlink} MHz  {Entry.Target.Mode}\n" +
        $"First received: {ClockWidget.Stamp(Entry.StartUtc, "yyyy-MM-dd HH:mm:ss")}\n" +
        $"Last received: {ClockWidget.Stamp(Entry.EndUtc, "yyyy-MM-dd HH:mm:ss")}\n" +
        (Entry.MaxElevation == null ? "" : $"Highest elevation: {Entry.MaxElevation:F0}°\n") +
        (Entry.SignalDb == null ? "" : $"Best signal: {Entry.SignalDb:F1} dB above the noise\nSignal present: {Entry.SignalSeconds} s\n") +
        $"Received: {Received}";

      // for screen readers
      public override string ToString() => $"{Satellite}, {Start}, {Received}";
    }

    private const string ALL_SATELLITES = "All satellites";

    private readonly Context ctx;
    private readonly ReceptionLog ReceptionLog;
    private ObservableCollection<ItemData> Items = new();
    private bool Updating;

    public ReceptionLogPanel(Context ctx)
    {
      Log.Information("Creating ReceptionLogPanel");
      this.ctx = ctx;
      ReceptionLog = ctx.ReceptionMonitor.Log;

      InitializeComponent();

      ctx.ReceptionLogPanel = this;
      ctx.Settings.Ui.RestoreColumnWidths("ReceptionLogPanel", Table);
      ReceptionLog.Changed += Log_Changed;
      ShowAll();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing ReceptionLogPanel");
      ReceptionLog.Changed -= Log_Changed;
      ctx.ReceptionLogPanel = null;
      ctx.Settings.Ui.SaveColumnWidths("ReceptionLogPanel", Table);
    }




    //----------------------------------------------------------------------------------------------
    //                                          show
    //----------------------------------------------------------------------------------------------
    private string? SelectedSatellite => SatelliteComboBox.SelectedIndex <= 0 ? null : (string)SatelliteComboBox.SelectedItem;

    private void ShowAll()
    {
      ShowSatellites();
      ShowEntries();
    }

    private void ShowSatellites()
    {
      string selected = SelectedSatellite ?? ALL_SATELLITES;
      var names = ReceptionLog.Entries.Select(entry => entry.Target.Satellite).Distinct().Order().Prepend(ALL_SATELLITES).ToArray();

      Updating = true;
      SatelliteComboBox.ItemsSource = names;
      SatelliteComboBox.SelectedItem = names.Contains(selected) ? selected : ALL_SATELLITES;
      Updating = false;
    }

    // the latest on top
    private void ShowEntries()
    {
      Items = new(ReceptionLog.Entries.Where(IsShown).Reverse().Select(entry => new ItemData(entry)));
      Table.ItemsSource = Items;
      ShowSummary();
    }

    private bool IsShown(ReceptionLogEntry entry) => SelectedSatellite == null || entry.Target.Satellite == SelectedSatellite;

    private void ShowSummary()
    {
      int satelliteCount = Items.Select(item => item.Satellite).Distinct().Count();
      SummaryLabel.Text = Items.Count == 0
        ? (ctx.Settings.ReceptionLog.Enabled ? "Nothing received yet" : "The log is disabled in Settings")
        : $"Receptions: {Items.Count}" + (SelectedSatellite == null ? $", satellites: {satelliteCount}" : "");
    }

    private void Log_Changed(ReceptionLogChange change, ReceptionLogEntry? entry)
    {
      if (change == ReceptionLogChange.Loaded) { ShowAll(); return; }

      var item = Items.FirstOrDefault(item => item.Entry == entry);
      if (change == ReceptionLogChange.Updated) { item?.Update(); return; }

      if (change == ReceptionLogChange.Added && IsShown(entry!)) Items.Insert(0, new(entry!));
      if (change == ReceptionLogChange.Removed && item != null) Items.Remove(item);

      // the satellite may be new, or the last entry of the selected one has been removed
      bool wasFiltered = SelectedSatellite != null;
      ShowSatellites();
      if (wasFiltered && SelectedSatellite == null) ShowEntries();
      else ShowSummary();
    }

    // UTC or local time
    internal void RefreshTimes()
    {
      foreach (var item in Items) item.Update();
    }

    internal void ApplySettings()
    {
      ShowSummary();
    }




    //----------------------------------------------------------------------------------------------
    //                                         commands
    //----------------------------------------------------------------------------------------------
    private void SatelliteComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      if (!Updating) ShowEntries();
    }

    private void DeleteMNU_Click(object sender, RoutedEventArgs e)
    {
      Delete(Table.ContextItem as ItemData);
    }

    private void Table_KeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key != Key.Delete) return;
      e.Handled = true;
      Delete(Table.SelectedItem as ItemData);
    }

    private void Delete(ItemData? item)
    {
      if (item == null) return;

      var answer = MessageBox.Show($"Delete this entry from the reception log?\n\n{item.Satellite}, {item.Start}", "SkyRoof FF",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
      if (answer == MessageBoxResult.Yes) ReceptionLog.Remove(item.Entry);
    }

    private void OpenFileBtn_Click(object sender, RoutedEventArgs e)
    {
      // the file is saved once a minute
      ReceptionLog.Save();

      string fileName = ReceptionMonitor.GetFileName();
      string argument = File.Exists(fileName) ? $"/select,\"{fileName}\"" : $"\"{Path.GetDirectoryName(fileName)}\"";
      Process.Start("explorer.exe", argument);
    }
  }
}
