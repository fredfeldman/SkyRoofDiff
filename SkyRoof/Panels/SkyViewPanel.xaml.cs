using Serilog;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;

  public partial class SkyViewPanel : WpfPanel
  {
    public record SatelliteLabel(string Name, string Time, string Position, bool IsSelected);

    private readonly Context ctx;
    private SatellitePass? Pass;
    private SatelliteLabel[] Satellites = [];


    public SkyViewPanel(Context ctx)
    {
      Log.Information("Creating SkyViewPanel");
      this.ctx = ctx;
      InitializeComponent();
      for (int i = 0; i < PASS_LABEL_COUNT; i++) PassLabels.Children.Add(new TextBlock() { Margin = new(0, 0, 14, 2) });

      ctx.SkyViewPanel = this;

      SkyPlot.ctx = ctx;
      Refresh();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing SkyViewPanel");
      ctx.SkyViewPanel = null;
    }

    // the labels take up to a quarter of the panel, and only whole lines
    private void Panel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
      var label = new TextBlock() { Text = "0", Margin = new(0, 0, 0, 2), FontFamily = FontFamily, FontSize = FontSize };
      label.Measure(new(double.PositiveInfinity, double.PositiveInfinity));

      int lineCount = Math.Max(1, (int)(ActualHeight / 4 / label.DesiredSize.Height));
      LabelScroller.MaxHeight = lineCount * label.DesiredSize.Height;
    }

    private bool IsOrbit => OrbitRadioBtn.IsChecked == true;

    private void RadioButton_Checked(object sender, RoutedEventArgs e)
    {
      // the first event comes from InitializeComponent
      if (SkyPlot?.ctx == null) return;

      Refresh();
    }




    //----------------------------------------------------------------------------------------------
    //                                  public interface
    //----------------------------------------------------------------------------------------------
    internal void SetPass(SatellitePass? pass)
    {
      if (pass == null) return;

      Pass = pass;
      OrbitLabel.Text = $"Orbit #{Pass.OrbitNumber} of {Pass.Satellite.name}";
      OrbitRadioBtn.IsEnabled = true;

      if (ctx.SatelliteSelector.GroupSatellites.Contains(pass.Satellite) && pass.IsActive())
        RealTimeRadioBtn.IsChecked = true;
      else
        OrbitRadioBtn.IsChecked = true;

      Refresh();
    }

    internal void ClearPass()
    {
      Pass = null;
      RealTimeRadioBtn.IsChecked = true;
      OrbitRadioBtn.IsEnabled = false;
      OrbitLabel.Text = "Selected Orbit";
      Refresh();
    }

    public void Advance() // on timer tick
    {
      if (IsOrbit && ctx.SatelliteSelector.GroupSatellites.Contains(Pass!.Satellite) && Pass.IsActive())
        RealTimeRadioBtn.IsChecked = true;

      Refresh();
    }

    public void Refresh()
    {
      OrbitLabel.FontWeight = IsOrbit ? FontWeights.Bold : FontWeights.Normal;
      SetLabels();
      SkyPlot.Show(IsOrbit, Pass);
    }




    //----------------------------------------------------------------------------------------------
    //                                        labels
    //----------------------------------------------------------------------------------------------
    private void SetLabels()
    {
      PassLabels.Visibility = IsOrbit ? Visibility.Visible : Visibility.Collapsed;
      SatelliteLabels.Visibility = IsOrbit ? Visibility.Collapsed : Visibility.Visible;

      if (!IsOrbit) ShowSatLabels();
      else if (Pass != null) ShowPassLabels();
    }

    private const int PASS_LABEL_COUNT = 5;
    private void ShowPassLabels()
    {
      var tooltip = Pass!.GetTooltipText();
      for (int i = 0; i < PASS_LABEL_COUNT; i++) ((TextBlock)PassLabels.Children[i]).Text = tooltip[i];
    }

    private void ShowSatLabels()
    {
      var now = DateTime.UtcNow;
      var labels = new List<SatelliteLabel>();

      foreach (var pass in ctx.GroupPasses.Passes.Where(p => p.IsActive()))
      {
        var observation = pass.GetObservationAt(now);
        if (observation == null) continue;

        labels.Add(new(pass.Satellite.name, pass.GetTooltipText()[0],
          $"Az. {observation.Azimuth.Degrees:F1}°  El. {observation.Elevation.Degrees:F1}°",
          pass.Satellite == ctx.SatelliteSelector.SelectedSatellite));
      }

      if (labels.SequenceEqual(Satellites)) return;
      Satellites = labels.ToArray();
      SatelliteLabels.ItemsSource = Satellites;
    }
  }
}
