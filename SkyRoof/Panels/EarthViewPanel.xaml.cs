using Serilog;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;

  public partial class EarthViewPanel : WpfPanel
  {
    private readonly Context ctx;
    private SatellitePass? Pass;

    public SatnogsDbSatellite Satellite = null!;

    private bool IsPassMode => PassRadioBtn.IsChecked == true;

    public EarthViewPanel(Context ctx)
    {
      this.ctx = ctx;
      Log.Information("Creating EarthViewPanel");
      InitializeComponent();

      ctx.EarthViewPanel = this;

      SetGridSquare();
      SetSatellite();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing EarthViewPanel");
      ctx.EarthViewPanel = null;
      EarthControl.Dispose();
    }

    public void SetGridSquare()
    {
      EarthControl.Home = GridSquare.ToGeoPoint(ctx.Settings.User.Square);
    }

    internal void SetSatellite(SatnogsDbSatellite? satellite = null)
    {
      Satellite = satellite ?? ctx.SatelliteSelector.SelectedSatellite;
      SatelliteLabel.Text = Satellite.name;

      ComputeSatLocation();
      EarthControl.ZoomToFootprint();
    }

    public void Advance()
    {
      if (Satellite == null) return;

      // on AOS, switch from pass mode to real time
      if (IsPassMode && Pass != null && Pass.IsActive())
        RealTimeRadioBtn.IsChecked = true;

      ComputeSatLocation();
    }

    internal void SetPass(SatellitePass? pass)
    {
      Pass = pass;
      EarthControl.CoveragePolygon = pass?.GetCoveragePolygon();

      PassRadioBtn.IsEnabled = pass != null;
      PassLabel.Text = pass == null ? "Selected Pass" : $"Orbit #{pass.OrbitNumber} of {pass.Satellite.name}";

      // real time mode if the pass is currently active, otherwise pass mode for the upcoming pass
      if (pass != null && !pass.IsActive())
        PassRadioBtn.IsChecked = true;
      else
        RealTimeRadioBtn.IsChecked = true;

      ComputeSatLocation();

      // zoom so the whole coverage polygon fits the rectangular panel
      EarthControl.ZoomToFitPolygon();
    }

    private void RadioButton_Checked(object sender, RoutedEventArgs e)
    {
      // the first event comes from InitializeComponent
      if (Satellite == null) return;

      ComputeSatLocation();
    }

    private void ComputeSatLocation()
    {
      var p = Satellite.Tracker.Predict();
      var nextP = Satellite.Tracker.Predict(DateTime.UtcNow.AddSeconds(10));
      bool known = p != null && nextP != null;

      if (known)
      {
        EarthControl.SatGeoPoint = new(p!.Latitude.Degrees, p.Longitude.Degrees);
        var nextCenter = new GeoPoint(nextP!.Latitude.Degrees, nextP.Longitude.Degrees);
        EarthControl.SatFootprint = p.GetFootprintAngle().Radians;
        EarthControl.Azimuth = (nextCenter - EarthControl.SatGeoPoint).AzimuthRad;
      }
      else
      {
        EarthControl.SatGeoPoint = EarthControl.Home;
        EarthControl.SatFootprint = Math.PI;
        EarthControl.Azimuth = 0;
      }

      // in pass mode, center on the user, do not show the satellite footprint circle or the satellite.
      // in real time mode, center on the satellite, show its footprint circle
      EarthControl.Center = IsPassMode ? EarthControl.Home : EarthControl.SatGeoPoint;
      EarthControl.DimmingRadius = IsPassMode ? Math.PI : EarthControl.SatFootprint;
      EarthControl.SatelliteVisible = known && !IsPassMode;

      // in real time mode, only show the polygon while the pass is in progress
      EarthControl.PolygonVisible = IsPassMode || Pass?.IsActive() == true;

      EarthControl.InvalidateVisual();
    }
  }
}
