using System.Collections.ObjectModel;
using System.ComponentModel;
using Serilog;
using VE3NEA;
using VE3NEA.Clock;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media;

  public partial class PassesPanel : WpfPanel
  {
    public class ItemData : INotifyPropertyChanged
    {
      public event PropertyChangedEventHandler? PropertyChanged;

      public SatellitePass Pass { get; }
      public Brush? Tint { get; }

      public string Name => Pass.Satellite.name;
      public string Orbit => $"#{Pass.OrbitNumber}";
      public bool IsNow => Pass.StartTime < DateTime.UtcNow;
      public string WaitTime => IsNow ? "Now" : $"in {Utils.TimespanToString(Pass.StartTime - DateTime.UtcNow)}";

      public string Times => Pass.Geostationary ? "Geostationary" :
        $"{ClockWidget.FromUtc(Pass.StartTime):yyyy-MM-dd  HH:mm:ss}  to  " +
        $"{ClockWidget.FromUtc(Pass.EndTime):HH:mm:ss} {ClockWidget.Suffix}";

      public string Duration => Pass.Geostationary ?
        $"{Pass.MaxElevation:F0}°" : $"{Utils.TimespanToString(Pass.EndTime - Pass.StartTime, false)}   {Pass.MaxElevation:F0}°";

      public ItemData(SatellitePass pass)
      {
        Pass = pass;
        if (pass.Satellite.Flags.HasFlag(SatelliteFlags.Uhf)) Tint = WpfBrushes.UhfTint;
        else if (pass.Satellite.Flags.HasFlag(SatelliteFlags.Vhf)) Tint = WpfBrushes.VhfTint;
      }

      public string GetToolTipText()
      {
        return $"{Pass.Satellite.GetTooltipText()}\n\n{string.Join("\n", Pass.GetTooltipText(false)).TrimEnd()}";
      }

      // only the rows on the screen listen to the event, so this costs nothing for the others
      public void UpdateWaitTime()
      {
        PropertyChanged?.Invoke(this, new(nameof(WaitTime)));
        PropertyChanged?.Invoke(this, new(nameof(IsNow)));
      }

      public void UpdateTimes()
      {
        PropertyChanged?.Invoke(this, new(nameof(Times)));
      }
    }

    private readonly Context ctx;
    private ObservableCollection<ItemData> Items = new();


    public PassesPanel(Context ctx)
    {
      Log.Information("Creating PassesPanel");
      this.ctx = ctx;
      InitializeComponent();

      ctx.PassesPanel = this;

      // this also shows the passes
      SetRadioButtonIndex(ctx.Settings.Ui.SatellitePassesPanel.RadioButtoIndex);
    }

    protected override void OnClosing()
    {
      Log.Information("Closing PassesPanel");
      ctx.PassesPanel = null;
    }




    //----------------------------------------------------------------------------------------------
    //                                        events
    //----------------------------------------------------------------------------------------------
    private void RadioButton_Checked(object sender, RoutedEventArgs e)
    {
      ctx.Settings.Ui.SatellitePassesPanel.RadioButtoIndex = GetRadioButtonIndex();
      if (Items.Count > 0) PassList.ScrollIntoView(Items[0]);
      ShowPasses();
    }

    private void Row_MouseDown(object sender, MouseButtonEventArgs e)
    {
      if (((FrameworkElement)sender).DataContext is not ItemData item) return;

      e.Handled = true;
      ctx.SatelliteSelector.SetSelectedSatellite(item.Pass.Satellite);
      ctx.SatelliteSelector.SetSelectedPass(item.Pass);
    }

    private void Row_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
      var row = (ListBoxItem)sender;
      if (row.DataContext is ItemData item) row.ToolTip = item.GetToolTipText();
    }



    //----------------------------------------------------------------------------------------------
    //                                      items  
    //----------------------------------------------------------------------------------------------
    internal void ShowPasses()
    {
      IEnumerable<SatellitePass> passes = ctx.GroupPasses.Passes;
      var startTime = DateTime.UtcNow;
      var endTime = startTime + TimeSpan.FromDays(2);

      if (CurrentSatBtn.IsChecked == true)
      {
        var sat = ctx.SatelliteSelector.SelectedSatellite;

        // sat in group, show 3-day prediction
        if (!ctx.SatelliteSelector.GroupSatellites.Contains(sat))
          passes = ctx.HamPasses.Passes;
        // else show 2-hour prediction
        passes = passes.Where(p => p.Satellite == sat);
      }

      else if (GroupBtn.IsChecked == true)
      {
      }

      else
      {
        passes = ctx.HamPasses.Passes;
        endTime = startTime + TimeSpan.FromHours(2);
      }

      passes = passes.Where(pass => pass.EndTime >= startTime && pass.StartTime < endTime);
      Items = new(passes.OrderBy(p => p.StartTime).Select(p => new ItemData(p)));
      PassList.ItemsSource = Items;
    }

    internal void UpdatePassTimes()
    {
      // delete finished passes
      for (int i = Items.Count - 1; i >= 0; i--)
        if (Items[i].Pass.EndTime < DateTime.UtcNow) Items.RemoveAt(i);

      foreach (var item in Items) item.UpdateWaitTime();
    }

    // UTC or local time
    internal void RefreshTimes()
    {
      foreach (var item in Items) item.UpdateTimes();
    }

    private int GetRadioButtonIndex()
    {
      if (CurrentSatBtn.IsChecked == true) return 0;
      if (GroupBtn.IsChecked == true) return 1;
      return 2;
    }

    private void SetRadioButtonIndex(int index)
    {
      var button = index == 0 ? CurrentSatBtn : index == 1 ? GroupBtn : AllBtn;
      button.IsChecked = true;
    }
  }
}
