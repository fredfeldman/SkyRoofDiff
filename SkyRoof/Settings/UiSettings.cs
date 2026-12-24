using System.Text;
using System.Xml.Linq;
using Serilog;

namespace SkyRoof
{
  public class UiSettings
  {
    public Size MainWindowSize { get; set; }
    public Point MainWindowLocation { get; set; }

    // the layout saved by the versions with the Windows Forms main window. Read once, to open the same
    // panels, and never changed, so that such a version still finds its layout
    public string? DockingLayoutString { get; set; }

    public string? DockLayout { get; set; }
    public bool WaterfallVisible { get; set; } = true;

    // the panels that already have a place chosen by the user or by the default layout
    public HashSet<string> PlacedPanels { get; set; } = new();

    public bool ClockUtcMode { get; set; }

    // applied on startup, selected in the Tools | Theme menu. Not shown in the settings dialog,
    // so it carries no DisplayName/Description attributes
    public ThemeMode Theme { get; set; } = ThemeMode.Light;
    public SatelliteGroupsFormSettings SatelliteGroupsForm { get; set; } = new();
    public SatelliteDetailsFormSettings SatelliteDetailsForm { get; set; } = new();
    public SatelliteDetailsPanelSettings SatelliteDetailsPanel { get; set; } = new();
    public SatellitePassesPanelSettings SatellitePassesPanel { get; set; } = new();
    public static string DefaultDockLayout => Encoding.UTF8.GetString(Properties.Resources.default_docking);

    // column widths of the tables, keyed by a caller-supplied name so the same
    // control's widths are saved when its panel/form closes and restored when it is recreated
    public Dictionary<string, int[]> ListViewColumnWidths { get; set; } = new();

    // the widths are always saved in pixels, WPF measures in units of 1/96 inch
    public void SaveColumnWidths(string key, System.Windows.Controls.DataGrid table)
    {
      // a table that was never on the screen has no widths yet
      if (table.Columns.Any(c => c.ActualWidth <= 0)) return;

      double scale = System.Windows.Media.VisualTreeHelper.GetDpi(table).DpiScaleX;
      ListViewColumnWidths[key] = table.Columns.Select(c => (int)Math.Round(c.ActualWidth * scale)).ToArray();
    }

    public void RestoreColumnWidths(string key, System.Windows.Controls.DataGrid table)
    {
      if (!ListViewColumnWidths.TryGetValue(key, out var widths)) return;

      double scale = System.Windows.Media.VisualTreeHelper.GetDpi(table).DpiScaleX;
      int count = Math.Min(widths.Length, table.Columns.Count);
      for (int i = 0; i < count; i++) table.Columns[i].Width = new(widths[i] / scale);
    }

    // width of the names in the property tables, in pixels, keyed by a caller-supplied name
    public Dictionary<string, int> PropertyGridLabelWidths { get; set; } = new();

    // null if there is no old layout
    internal HashSet<string>? GetOpenPanelsFromOldLayout()
    {
      if (string.IsNullOrEmpty(DockingLayoutString)) return null;

      try
      {
        // the text may start with a byte order mark
        return XDocument.Parse(DockingLayoutString.TrimStart((char)0xFEFF)).Root!.Element("Contents")!.Elements("Content")
          .Where(c => (string?)c.Attribute("IsHidden") == "False")
          .Select(c => ((string)c.Attribute("PersistString")!).Replace("SkyRoof.", ""))
          .ToHashSet();
      }
      catch (Exception ex)
      {
        Log.Warning(ex, "Failed to read the old docking layout");
        return null;
      }
    }
  }

  public class SatellitePassesPanelSettings
  {
    public int RadioButtoIndex { get; set; }
  }

  public class SatelliteDetailsPanelSettings
  {
    public int SplitterDistance { get; set; } = -1;
  }

  public class SatelliteDetailsFormSettings
  {
    public Size Size { get; set; }
    public int SplitterDistance { get; set; } = -1;
  }

  public class SatelliteGroupsFormSettings
  {
    public Size Size { get; set; }
  }
}
