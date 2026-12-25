using System.ComponentModel;
using Serilog;
using SGPdotNET.Observation;
using SGPdotNET.CoordinateSystem;
using SGPdotNET.Util;
using VE3NEA;
using VE3NEA.Clock;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media;

  public partial class QsoSchedulerPanel : WpfPanel
  {
    internal class OverlapPass
    {
      public SatnogsDbSatellite Satellite = null!;
      public SatellitePass MyPass = null!;
      public SatellitePass DxPass = null!;
      public string MySquare = "";
      public string DxSquare = "";
      public DateTime CommonStart;
      public DateTime CommonEnd;
      public double MyMaxElevation;
      public double DxMaxElevation;
      public System.Drawing.PointF[] MyMiniPath = Array.Empty<System.Drawing.PointF>();
      public System.Drawing.PointF[] DxMiniPath = Array.Empty<System.Drawing.PointF>();
      public bool Geostationary;
      public int OrbitNumber;
    }

    public class ItemData : INotifyPropertyChanged
    {
      public event PropertyChangedEventHandler? PropertyChanged;

      internal OverlapPass Overlap { get; }
      public Brush? Tint { get; }

      public string Name => Overlap.Satellite.name;
      public string Orbit => $"#{Overlap.OrbitNumber}";
      public System.Drawing.PointF[] MyPath => Overlap.MyMiniPath;
      public System.Drawing.PointF[] DxPath => Overlap.DxMiniPath;

      // wait time to start of common segment
      public bool IsNow => Overlap.CommonStart < DateTime.UtcNow;
      public string WaitTime => IsNow ? "Now" : $"in {Utils.TimespanToString(Overlap.CommonStart - DateTime.UtcNow)}";

      // start/end time for the common segment
      public string Times => Overlap.Geostationary ? "Geostationary" :
        $"{ClockWidget.FromUtc(Overlap.CommonStart):yyyy-MM-dd  HH:mm:ss}  to  " +
        $"{ClockWidget.FromUtc(Overlap.CommonEnd):HH:mm:ss} {ClockWidget.Suffix}";

      // duration of common segment + max elevation per station
      private string Elevation => $"Me: {Overlap.MyMaxElevation:F0}°, DX: {Overlap.DxMaxElevation:F0}°";
      public string Duration => Overlap.Geostationary ?
        Elevation : $"{Utils.TimespanToString(Overlap.CommonEnd - Overlap.CommonStart, false)}   {Elevation}";

      internal ItemData(OverlapPass overlap)
      {
        Overlap = overlap;
        if (overlap.Satellite.Flags.HasFlag(SatelliteFlags.Uhf)) Tint = WpfBrushes.UhfTint;
        else if (overlap.Satellite.Flags.HasFlag(SatelliteFlags.Vhf)) Tint = WpfBrushes.VhfTint;
      }

      // for screen readers
      public override string ToString() => $"{Name} {Orbit}, {Times}, {Duration}";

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
    private List<ItemData> Items = new();


    public QsoSchedulerPanel(Context ctx)
    {
      Log.Information("Creating QsoScheduler");
      this.ctx = ctx;
      InitializeComponent();

      ctx.QsoSchedulerPanel = this;

      SetSatelliteList();
    }

    protected override void OnClosing()
    {
      Log.Information("Closing QsoScheduler");
      ctx.QsoSchedulerPanel = null;
    }

    private void DxSquareEdit_TextChanged(object sender, TextChangedEventArgs e)
    {
      string square = DxSquareEdit.Text.Trim();
      if (square == "" || GridSquare.IsValid(square)) DxSquareEdit.ClearValue(BackgroundProperty);
      else DxSquareEdit.SetResourceReference(BackgroundProperty, "Ui.Brush.DangerSubtle");

      UpdatePredictions();
    }

    // entered with the Tab key: the new text replaces the old one
    private void DxSquareEdit_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
      if (Mouse.LeftButton == MouseButtonState.Released) DxSquareEdit.SelectAll();
    }

    private void SatelliteComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
      UpdatePredictions();
    }

    private void Row_MouseDown(object sender, MouseButtonEventArgs e)
    {
      if (((FrameworkElement)sender).DataContext is not ItemData item) return;

      e.Handled = true;
      new QsoScheduleForm(item.Overlap).ShowDialog();
    }

    public void SetSatelliteList()
    {
      SatelliteComboBox.ItemsSource = ctx.SatelliteSelector.GroupSatellites.ToArray();
      SatelliteComboBox.SelectedIndex = -1;
      UpdatePredictions();
    }

    public void UpdatePredictions()
    {
      Items = new();

      bool ok = GridSquare.IsValid(DxSquareEdit.Text.Trim()) && SatelliteComboBox.SelectedIndex >= 0;

      if (ok) ComputePredictions();

      PredictionList.ItemsSource = Items;
    }

    // once a second
    internal void UpdateWaitTimes()
    {
      foreach (var item in Items) item.UpdateWaitTime();
    }

    // UTC or local time
    internal void RefreshTimes()
    {
      foreach (var item in Items) item.UpdateTimes();
    }

    private void ComputePredictions()
    {
      var satellite = SatelliteComboBox.SelectedItem as SatnogsDbSatellite;
      if (satellite == null || satellite.Tracker == null || !satellite.Tracker.Enabled) return;

      var now = DateTime.UtcNow;
      var endTime = now + TimeSpan.FromDays(14);

      // ground stations: me uses configured altitude, DX at sea level
      var mySquare = ctx.Settings.User.Square;
      var dxSquare = DxSquareEdit.Text.Trim();
      var myStation = MakeStation(mySquare, ctx.Settings.User.Altitude);
      var dxStation = MakeStation(dxSquare, 0);

      // raw passes for both stations
      bool geo = satellite.Tracker.IsGeoStationary();
      List<SatelliteVisibilityPeriod> myVis, dxVis;
      if (geo)
      {
        myVis = satellite.Tracker.ComputeGeostationaryPasses(myStation);
        dxVis = satellite.Tracker.ComputeGeostationaryPasses(dxStation);
      }
      else
      {
        myVis = satellite.Tracker.ComputePasses(myStation, now, endTime);
        dxVis = satellite.Tracker.ComputePasses(dxStation, now, endTime);
      }

      var myPasses = myVis.Select(p => new SatellitePass(myStation, satellite, p)).ToList();
      var dxPasses = dxVis.Select(p => new SatellitePass(dxStation, satellite, p)).ToList();

      // build overlapping passes
      var minOverlap = TimeSpan.FromSeconds(30);
      var overlaps = new List<OverlapPass>();

      foreach (var my in myPasses)
        foreach (var dx in dxPasses)
        {
          var start = my.StartTime > dx.StartTime ? my.StartTime : dx.StartTime;
          var end = my.EndTime < dx.EndTime ? my.EndTime : dx.EndTime;
          if (end - start < minOverlap) continue;

          var overlap = new OverlapPass
          {
            Satellite = satellite,
            MyPass = my,
            DxPass = dx,
            MySquare = mySquare,
            DxSquare = dxSquare,
            CommonStart = start,
            CommonEnd = end,
            Geostationary = geo,
            OrbitNumber = my.OrbitNumber
          };
          overlap.MyMiniPath = ComputeMiniPath(my, start, end);
          overlap.DxMiniPath = ComputeMiniPath(dx, start, end);
          overlap.MyMaxElevation = MaxElevationInRange(my, start, end);
          overlap.DxMaxElevation = MaxElevationInRange(dx, start, end);

          overlaps.Add(overlap);
        }

      Items = overlaps
        .OrderBy(o => o.CommonStart)
        .Select(o => new ItemData(o))
        .ToList();
    }

    private static GroundStation MakeStation(string square, double altitudeMeters)
    {
      var pos = GridSquare.ToGeoPoint(square);
      var location = new GeodeticCoordinate(
        Angle.FromRadians(pos.LatitudeRad),
        Angle.FromRadians(pos.LongitudeRad),
        altitudeMeters / 1000d);
      return new GroundStation(location);
    }

    private const int MiniPathSteps = 10;
    private static System.Drawing.PointF[] ComputeMiniPath(SatellitePass pass, DateTime start, DateTime end)
    {
      var duration = end - start;
      if (duration <= TimeSpan.Zero) return Array.Empty<System.Drawing.PointF>();
      var step = duration / MiniPathSteps;
      var path = new System.Drawing.PointF[MiniPathSteps + 1];

      for (int i = 0; i <= MiniPathSteps; i++)
      {
        var utc = start + step * i;
        var observation = pass.GetObservationAt(utc);
        if (observation == null) continue;
        double ro = 1 - observation.Elevation.Radians / Utils.HalfPi;
        double phi = Utils.HalfPi - observation.Azimuth.Radians;
        path[i] = new System.Drawing.PointF((float)(ro * Math.Cos(phi)), (float)(ro * Math.Sin(phi)));
      }
      return path;
    }

    private static double MaxElevationInRange(SatellitePass pass, DateTime start, DateTime end)
    {
      if (pass.Geostationary) return pass.MaxElevation;

      const int Steps = 30;
      var duration = end - start;
      if (duration <= TimeSpan.Zero) return 0;
      var step = duration / Steps;
      double max = 0;

      for (int i = 0; i <= Steps; i++)
      {
        var utc = start + step * i;
        var observation = pass.GetObservationAt(utc);
        if (observation == null) continue;
        double el = observation.Elevation.Degrees;
        if (el > max) max = el;
      }
      return max;
    }
  }
}
