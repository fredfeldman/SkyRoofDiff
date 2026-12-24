using Newtonsoft.Json.Linq;
using Serilog;

namespace SkyRoof
{
  public enum ThemeMode { System, Light, Dark }

  // The application theme. UILibrary has the neutral and accent colors and the styles of all controls,
  // this class only has to answer for the colors that carry a meaning of their own.
  public static class Theme
  {
    public static bool IsDark { get; private set; }

    // The theme is a startup setting. Called from Program.Main, before the settings are loaded into Settings.Ui, so the
    // mode is read straight from the settings file.
    public static void Initialize()
    {
      var mode = ReadModeFromSettingsFile();
      IsDark = mode == ThemeMode.Dark || (mode == ThemeMode.System && IsSystemDark());
    }

    private static bool IsSystemDark()
    {
      try
      {
        // the colors of the contrast themes are not a dark mode
        if (System.Windows.SystemParameters.HighContrast) return false;

        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        return Microsoft.Win32.Registry.GetValue(key, "AppsUseLightTheme", 1) is 0;
      }
      catch (Exception ex)
      {
        Log.Warning(ex, "Failed to read the color mode of Windows");
        return false;
      }
    }

    private static ThemeMode ReadModeFromSettingsFile()
    {
      try
      {
        string fileName = Settings.GetFileName();
        if (!File.Exists(fileName)) return ThemeMode.Light;

        var token = JObject.Parse(File.ReadAllText(fileName)).SelectToken("Ui.Theme");
        if (token == null) return ThemeMode.Light;

        // Newtonsoft writes the enum as a number, Enum.TryParse accepts both forms
        return Enum.TryParse(token.ToString(), out ThemeMode mode) ? mode : ThemeMode.Light;
      }
      catch (Exception ex)
      {
        Log.Warning(ex, "Failed to read the theme setting");
        return ThemeMode.Light;
      }
    }




    // ----------------------------------------------------------------------------------------------
    //                                        themed colors
    // ----------------------------------------------------------------------------------------------
    // Each entry names a role and gives its value in both themes. Colors that are the same in both
    // themes do not belong here: the frequency and az/el readouts, the QSO entry field rings, the
    // status LEDs, the FT4 message colors and the waterfall palette are all deliberately fixed.
    private static Color Pick(Color light, Color dark) { return IsDark ? dark : light; }

    // Sky view. The plot surface itself is a neutral color and needs no entry here. In the
    // dark theme the disks on it are pulled between two constraints: light enough for the
    // satellite icon (a #0041AC body) to read against them, dark enough for the satellite names,
    // which are in the text color. The values below are the lightest that keep the names at 3:1;
    // going lighter means painting the names dark instead.
    public static Color SkyRealTimeDisk => Pick(Color.FromArgb(230, 249, 255), Color.FromArgb(120, 138, 155));
    public static Color SkyOrbitDisk => Pick(Color.FromArgb(242, 242, 242), Color.FromArgb(125, 125, 125));

    // Band tints, marking the downlink band of a satellite or a transmitter. Dark but still
    // tinted in the dark theme, and dark enough for the text color to clear 4.5:1 on them - which is
    // why text on a tinted row is simply the system text color in both themes.
    public static Color VhfTint => Pick(Color.LightGoldenrodYellow, Color.FromArgb(86, 74, 30));
    public static Color UhfTint => Pick(Color.LightCyan, Color.FromArgb(30, 80, 92));

    // "now" marker on a pass row, and the pass path in the mini sky views, which the marker sits
    // on: green is too dark to read on the dark row surface
    public static Color Now => Pick(Color.Green, Color.Lime);

    // timeline chart: a sky gradient behind the passes, deeper overhead than at the horizon. In
    // the dark theme both ends move down the same scale, keeping that relationship - and the top
    // is a muted MidnightBlue rather than a saturated Navy, so the labels on it stay legible
    public static Color TimelineTop => Pick(Color.SkyBlue, Color.Black);
    public static Color TimelineBottom => Pick(Color.White, Color.RoyalBlue);

    // Earth view: the space around the globe. The light value is the 0.7 gray the panel always
    // cleared to - darker than the panel around it, and the dark value is lighter than its panel,
    // so the surround stays distinct from the chrome in both themes
    public static Color EarthSpace => Pick(Color.FromArgb(179, 179, 179), Color.FromArgb(64, 64, 64));

    // the DXCC world map is a light bitmap and stays content, not chrome: the fragment shader
    // dims it as a whole in the dark theme rather than recoloring it
    public static float EarthMapBrightness => IsDark ? 0.7f : 1;

    // the transponder span is a wash over the scale. A 20/255 tint that reads on #F0F0F0
    // disappears on #202020, so the dark alpha is doubled
    public static Color ScaleActiveSpan => Pick(Color.FromArgb(20, Color.Blue), Color.FromArgb(40, Color.Aqua));
    public static Color ScaleIdleSpan => Pick(Color.FromArgb(20, Color.Gray), Color.FromArgb(40, Color.Gray));

    // receiver passband: green and lime trade places, since each is invisible against the
    // other theme's background - lime on #F0F0F0 and green on #202020 are both about 1.5:1
    public static Color PassbandFill => Pick(Color.FromArgb(200, Color.Lime), Color.FromArgb(200, Color.Green));
    public static Color PassbandFrame => Pick(Color.Green, Color.Lime);

    // Signal Details provenance: the color of a value a decoded frame has confirmed - the field dots, the
    // gear glyph and the dialog's status line. The text is what sets the requirement: LimeGreen carries a
    // dot on either ground but washes out as text on #F0F0F0, the same 1.5:1 the passband above trades
    // places over, so the light theme gets a dark green. The edited color stays Color.Orange in both
    // themes and is not an entry here, by the rule at the top of this section.
    public static Color ParamsConfirmed => Pick(Color.FromArgb(0x15, 0x70, 0x3F), Color.FromArgb(0x5C, 0xC7, 0x92));

    // status bar lamps without a status color: turned off, and running with nothing to do. The same as TextMuted and
    // Text of UILibrary
    public static Color LampOff => Pick(Color.FromArgb(0x59, 0x61, 0x70), Color.FromArgb(0x8D, 0x95, 0xA3));
    public static Color LampIdle => Pick(Color.FromArgb(0x1B, 0x1E, 0x24), Color.FromArgb(0xE9, 0xEB, 0xEF));
  }
}
