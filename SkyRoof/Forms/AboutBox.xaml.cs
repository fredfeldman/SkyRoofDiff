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
      Title = $"About {Utils.GetProductName()}";
      VersionLabel.Text = Utils.GetVersionString();
      CopyrightLabel.Text = Utils.GetCopyrightString();
    }

    private void WebsiteLabel_Click(object sender, RoutedEventArgs e)
    {
      Process.Start(new ProcessStartInfo(Utils.RepositoryUrl) { UseShellExecute = true });
    }

    private void OriginalLabel_Click(object sender, RoutedEventArgs e)
    {
      Process.Start(new ProcessStartInfo(Utils.OriginalUrl) { UseShellExecute = true });
    }
  }
}
