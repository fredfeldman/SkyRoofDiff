using System.Diagnostics;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;

  public partial class AboutBox : DialogWindow
  {
    public AboutBox()
    {
      InitializeComponent();
      Title = $"About {Utils.GetAppName()}";
      VersionLabel.Text = Utils.GetVersionString();
      CopyrightLabel.Text = Utils.GetCopyrightString();
    }

    private void WebsiteLabel_Click(object sender, RoutedEventArgs e)
    {
      Process.Start(new ProcessStartInfo("https://ve3nea.github.io/SkyRoof") { UseShellExecute = true });
    }
  }
}
