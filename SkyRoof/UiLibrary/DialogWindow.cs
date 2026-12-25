namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Input;
  using System.Windows.Media;
  using UILibrary.Wpf.Controls;

  // Base class of the dialogs. The styles in PanelStyles.xaml and DialogStyles.xaml are available in the XAML of a dialog,
  // that is why it must not replace Window.Resources
  public class DialogWindow : UiWindow
  {
    private static readonly string[] StyleFiles = ["PanelStyles", "DialogStyles"];

    // the places on the screen, in pixels. With one of these set, the owner does not affect the location of the dialog
    internal System.Drawing.Point? TopLeft { get; set; }
    internal System.Drawing.Rectangle? CenterOver { get; set; }

    // for the dialogs without a Cancel button
    protected bool ClosesOnEscape { get; init; }

    public DialogWindow()
    {
      foreach (string name in StyleFiles)
        Resources.MergedDictionaries.Add(new() { Source = new($"/SkyRoofFF;component/UiLibrary/{name}.xaml", UriKind.Relative) });

      ShowInTaskbar = false;
    }

    // over the window that the user is working in, and with that window disabled until the dialog is closed
    public new bool ShowDialog()
    {
      SetOwner();
      return base.ShowDialog() == true;
    }

    private void SetOwner()
    {
      // a closed window may still be on the list
      var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w != this && w.IsActive && w.IsVisible)
        ?? Application.Current.MainWindow;

      // the first dialogs are shown before the main window is
      if (owner != this && owner?.IsVisible == true) Owner = owner;
      if (TopLeft != null || CenterOver != null) WindowStartupLocation = WindowStartupLocation.Manual;
      else WindowStartupLocation = Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
      // must fit in the screen, same as the forms do
      if (Height > SystemParameters.WorkArea.Height) Height = SystemParameters.WorkArea.Height;
      if (Width > SystemParameters.WorkArea.Width) Width = SystemParameters.WorkArea.Width;

      base.OnSourceInitialized(e);

      // without a second measurement, a window that is not moved by WPF is larger than its content by the size of the system frame
      if (SizeToContent == SizeToContent.Manual) MoveToPlace(new(Width, Height));
      else InvalidateMeasure();
    }

    // the first call comes before the window appears
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
      base.OnRenderSizeChanged(sizeInfo);
      MoveToPlace(sizeInfo.NewSize);
    }

    private void MoveToPlace(Size size)
    {
      if ((TopLeft == null && CenterOver == null) || size.Width <= 0 || size.Height <= 0) return;

      double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
      double x, y;
      ScreenInfo screen;

      if (TopLeft is { } point)
      {
        screen = ScreenInfo.FromRectangle(new(point, new(1, 1)));
        (x, y) = (point.X / scale, point.Y / scale);
      }
      else
      {
        var area = CenterOver!.Value;
        screen = ScreenInfo.FromRectangle(area);
        (x, y) = ((area.Left + area.Width / 2d) / scale - size.Width / 2, (area.Top + area.Height / 2d) / scale - size.Height / 2);
      }

      var bounds = screen.WorkingArea;
      Left = Math.Max(bounds.Left / scale, Math.Min(x, bounds.Right / scale - size.Width));
      Top = Math.Max(bounds.Top / scale, Math.Min(y, bounds.Bottom / scale - size.Height));

      // the user moves it from now on
      TopLeft = null;
      CenterOver = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
      base.OnKeyDown(e);
      if (e.Handled || !ClosesOnEscape || e.Key != Key.Escape) return;

      e.Handled = true;
      Close();
    }
  }
}
