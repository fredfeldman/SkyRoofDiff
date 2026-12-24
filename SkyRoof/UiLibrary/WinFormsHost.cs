using System.Windows.Forms.Integration;

namespace SkyRoof
{
  // Shows Windows Forms controls in a WPF window. By default the host passes the WPF font and colors to
  // the hosted control, which would rescale the forms and override the colors set by UiStyle
  public class WinFormsHost : WindowsFormsHost
  {
    private static readonly string[] UnwantedMappings =
      { "Background", "Foreground", "FontFamily", "FontSize", "FontStyle", "FontWeight", "Cursor", "ForceCursor" };

    public WinFormsHost()
    {
      foreach (string name in UnwantedMappings) PropertyMap.Remove(name);
    }
  }
}