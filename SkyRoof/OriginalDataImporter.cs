using VE3NEA;

namespace SkyRoof
{
  // SkyRoof FF has its own data folder, so that it can be used side by side with the original SkyRoof. When it is
  // started for the first time, the settings, the logs of the user and the downloaded data are copied from the folder
  // of the original. That folder is only read.
  public static class OriginalDataImporter
  {
    private const string AppName = "SkyRoofFF";
    private const string OriginalAppName = "SkyRoof";

    // The recordings, images and system logs may be large and are not needed to continue, they are not copied
    private static readonly string[] Folders = ["Adif", "Palettes", "Downloads", "TelemetryRegistry", "sat_images"];

    internal static bool ImportOnFirstRun()
    {
      // a renamed copy of the exe file is a separate instance with its own settings, it starts with the defaults
      if (!Utils.GetAppName().Equals(AppName, StringComparison.OrdinalIgnoreCase)) return false;

      string products = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Afreet", "Products");

      try
      {
        return Import(Path.Combine(products, OriginalAppName), Path.Combine(products, AppName));
      }
      catch (Exception ex)
      {
        var answer = MessageBox.Show($"Could not copy the settings of the original SkyRoof.\n\n{ex.Message}\n\n" +
          "Start with the default settings? Click on No to exit and try again later.",
          Utils.GetProductName(), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) Environment.Exit(1);
        return false;
      }
    }

    // Returns false if there is nothing to copy, or if the destination folder exists already
    public static bool Import(string source, string destination)
    {
      if (Directory.Exists(destination) || !File.Exists(Path.Combine(source, "Settings.json"))) return false;

      // the folder gets its name when it is complete, a copy that was interrupted is made again
      string temp = destination + ".tmp";
      if (Directory.Exists(temp)) Directory.Delete(temp, true);

      try
      {
        CopyFiles(source, temp);
        foreach (string folder in Folders) CopyTree(Path.Combine(source, folder), Path.Combine(temp, folder));
        Directory.Move(temp, destination);
        return true;
      }
      catch
      {
        try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
        throw;
      }
    }

    private static void CopyTree(string source, string destination)
    {
      if (!Directory.Exists(source)) return;
      CopyFiles(source, destination);
      foreach (string folder in Directory.GetDirectories(source))
        CopyTree(folder, Path.Combine(destination, Path.GetFileName(folder)));
    }

    private static void CopyFiles(string source, string destination)
    {
      Directory.CreateDirectory(destination);
      foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
    }
  }
}
