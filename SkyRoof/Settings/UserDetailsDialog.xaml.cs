using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Controls;
  using UILibrary.Wpf.Controls;

  internal partial class UserDetailsDialog : DialogWindow
  {
    private readonly Context ctx;

    internal UserDetailsDialog(Context ctx)
    {
      this.ctx = ctx;

      InitializeComponent();

      LoadSettings();
      ValidateAll();
    }

    internal static bool UserDetailsAvailable(Context ctx)
    {
      var sett = ctx.Settings.User;
      return !string.IsNullOrEmpty(sett?.Square);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
      SaveSettings();
      DialogResult = true;
    }

    private void LoadSettings()
    {
      CallTextBox.Text = ctx.Settings.User.Call;
      SquareTextBox.Text = ctx.Settings.User.Square;
      AltitudeSpinner.Value = ctx.Settings.User.Altitude;
    }

    private void SaveSettings()
    {
      ctx.Settings.User.Call = CallTextBox.Text.Trim();
      ctx.Settings.User.Square = SquareTextBox.Text.Trim();
      ctx.Settings.User.Altitude = (int)(AltitudeSpinner.Value ?? 0);
    }

    private void SquareTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
      ValidateAll();
    }

    private void ValidateAll()
    {
      bool ok = SquareTextBox.Text.Length == 6 && GridSquare.IsValid(SquareTextBox.Text.Trim());
      Field.SetErrorText(SquareTextBox, ok ? null : "Enter a valid grid square");

      OkBtn.IsEnabled = ok;
    }
  }
}
