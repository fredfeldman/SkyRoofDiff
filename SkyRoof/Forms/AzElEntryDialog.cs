using VE3NEA;

namespace SkyRoof
{
  public partial class AzElEntryDialog : Form
  {
    private Context ctx;

    public AzElEntryDialog()
    {
      InitializeComponent();
      UiStyle.Apply(this);
    }

    public void Open(Context ctx)
    {
      this.ctx = ctx;
      SetupSpinners();
      Location = Cursor.Position;
      ShowDialog();
    }

    private void OkBtn_Click(object sender, EventArgs e)
    {
      StartRotation();
      Close();
    }

    private void ParkBtn_Click(object sender, EventArgs e)
    {
      AzimuthSpinner.Value = ctx.Settings.Rotator.ParkAzimuth;
      ElevationSpinner.Value = ctx.Settings.Rotator.ParkElevation;
      StartRotation();
      Close();
    }

    private void SetupSpinners()
    {
      AzimuthSpinner.Minimum = ctx.Settings.Rotator.MinAzimuth;
      AzimuthSpinner.Maximum = ctx.Settings.Rotator.MaxAzimuth;
      ElevationSpinner.Minimum = ctx.Settings.Rotator.MinElevation;
      ElevationSpinner.Maximum = ctx.Settings.Rotator.MaxElevation;
    }

    private void StartRotation()
    {
      ctx.RotatorControl.TrackCheckbox.Checked = false;
      var bearing = new Bearing((double)AzimuthSpinner.Value * Trig.RinD, (double)ElevationSpinner.Value * Trig.RinD);
      ctx.RotatorControl.RotateTo(bearing);
    }
  }
}
