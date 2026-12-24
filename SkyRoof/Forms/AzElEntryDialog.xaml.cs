using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;

  public partial class AzElEntryDialog : DialogWindow
  {
    private readonly Context ctx;

    // the dialog opens with the values entered the last time
    private static decimal LastAzimuth, LastElevation;

    private AzElEntryDialog(Context ctx)
    {
      InitializeComponent();
      this.ctx = ctx;
      SetupSpinners();
    }

    public static void Open(Context ctx)
    {
      new AzElEntryDialog(ctx) { TopLeft = ScreenInfo.CursorPosition }.ShowDialog();
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      StartRotation();
      Close();
    }

    private void ParkBtn_Click(object sender, RoutedEventArgs e)
    {
      AzimuthSpinner.Value = ctx.Settings.Rotator.ParkAzimuth;
      ElevationSpinner.Value = ctx.Settings.Rotator.ParkElevation;
      StartRotation();
      Close();
    }

    protected override void OnClosed(EventArgs e)
    {
      LastAzimuth = AzimuthSpinner.Value ?? 0;
      LastElevation = ElevationSpinner.Value ?? 0;
      base.OnClosed(e);
    }

    private void SetupSpinners()
    {
      AzimuthSpinner.Minimum = ctx.Settings.Rotator.MinAzimuth;
      AzimuthSpinner.Maximum = ctx.Settings.Rotator.MaxAzimuth;
      AzimuthSpinner.Value = LastAzimuth;
      ElevationSpinner.Minimum = ctx.Settings.Rotator.MinElevation;
      ElevationSpinner.Maximum = ctx.Settings.Rotator.MaxElevation;
      ElevationSpinner.Value = LastElevation;
    }

    private void StartRotation()
    {
      // an empty field means zero, unless zero is out of the range
      AzimuthSpinner.Value ??= 0;
      ElevationSpinner.Value ??= 0;

      if (ctx.RotatorControl.IsTrackChecked) ctx.RotatorControl.StopRotation();
      var bearing = new Bearing((double)AzimuthSpinner.Value * Trig.RinD, (double)ElevationSpinner.Value * Trig.RinD);
      ctx.RotatorControl.RotateTo(bearing);
    }
  }
}
