namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Media;

  public partial class LoqFt4QsoDialog : DialogWindow
  {
    private readonly Context ctx;
    private readonly QsoInfo qso;

    // in pixels
    private static System.Drawing.Point LastLocation = System.Drawing.Point.Empty;

    private LoqFt4QsoDialog(Context ctx, QsoInfo qso)
    {
      InitializeComponent();

      this.ctx = ctx;
      this.qso = qso;
      Picture.Source = WpfDrawing.LoadImage(Properties.Resources.database_plus_48);
      QuestionLabel.Text = $"Save FT4 QSO with {qso.Call}?";
      SetRandomLocation();
    }

    // the dialog does not block the main window, the next QSO may be already in progress
    internal static void PopUp(Context ctx, QsoInfo qso)
    {
      var dialog = new LoqFt4QsoDialog(ctx, qso) { Owner = ctx.MainWindow };
      dialog.Show();
      dialog.SaveBtn.Focus();
    }

    private void SetRandomLocation()
    {
      if (LastLocation == System.Drawing.Point.Empty)
      {
        var area = ScreenInfo.Primary.WorkingArea;
        LastLocation = new(area.Left + area.Width / 2 - 200, area.Top + area.Height / 2 - 80);
      }

      Random rand = new Random();
      TopLeft = new(LastLocation.X + rand.Next(-50, 50), LastLocation.Y + rand.Next(-50, 50));
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
      ctx.Ft4ConsolePanel?.WsjtxUdpSender?.SendLogQsoMessage(qso);
      ctx.LoggerInterface.SaveQso(qso);
      Close();
    }

    private void EditBtn_Click(object sender, RoutedEventArgs e)
    {
      if (ctx.QsoEntryPanel == null)
      {
        ctx.MainWindow.OpenPanel("QsoEntryPanel");
        ctx.QsoEntryPanel!.ShouldClose = true;
      }
      Close();
      ctx.QsoEntryPanel!.SetQsoInfo(qso);
      ctx.QsoEntryPanel!.Focus();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
      Close();
    }

    private void LoqFt4QsoDialog_LocationChanged(object? sender, EventArgs e)
    {
      double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
      LastLocation = new((int)(Left * scale), (int)(Top * scale));
    }
  }
}
