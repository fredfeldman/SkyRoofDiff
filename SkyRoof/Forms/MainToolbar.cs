namespace SkyRoof
{
  // the widgets at the top of the main window
  public partial class MainToolbar : UserControl
  {
    public MainToolbar()
    {
      InitializeComponent();
      UiStyle.Apply(this);
    }

    protected override void OnResize(EventArgs e)
    {
      base.OnResize(e);
      UpdateSatellitePhotoVisibility();
    }

    internal void UpdateSatellitePhotoVisibility()
    {
      // the control is resized for the first time while it is being created
      if (SatelliteSelecionWidget == null) return;

      // show photo only if the toolbar can fit every widget; include the photo's own width
      // unconditionally so the test answers "would it fit if shown", not "does it fit hidden"
      int required =
        panel2.Width +
        SatellitePhotoWidget.Width +
        SatelliteSelecionWidget.Width +
        panel1.Width +
        FrequencyWidget.Width +
        panel3.Width +
        GainWidget.Width +
        panel7.Width +
        RotatorWidget.Width +
        panel5.Width +
        ClockPanel.Width;

      SatellitePhotoWidget.Visible = ClientSize.Width >= required + 10;
      SatellitePhotoSeparator.Visible = SatellitePhotoWidget.Visible;
    }
  }
}