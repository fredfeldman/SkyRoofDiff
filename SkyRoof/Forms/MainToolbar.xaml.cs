namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;

  // the widgets at the top of the main window
  public partial class MainToolbar : UserControl
  {
    public MainToolbar()
    {
      InitializeComponent();
    }

    protected override Size MeasureOverride(Size constraint)
    {
      // show photo only if the toolbar can fit every widget; include the photo's own width
      // unconditionally so the test answers "would it fit if shown", not "does it fit hidden"
      double required = WidgetsPanel.Children.Cast<FrameworkElement>().Sum(w => w.Margin.Left + w.Width + w.Margin.Right);
      SatellitePhotoWidget.Visibility = constraint.Width >= required ? Visibility.Visible : Visibility.Collapsed;

      return base.MeasureOverride(constraint);
    }
  }
}
