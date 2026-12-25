using Serilog;
using VE3NEA;

namespace SkyRoof
{
  internal class VersionChecker
  {
    private LatestVersionInfo LatestVersion;
    public event EventHandler? UpdateAvailable;

    public VersionChecker(LatestVersionInfo latestVersion)
    {
      LatestVersion = latestVersion;
    }


    public async Task CheckVersionAsync()
    {
      var currentVersion = typeof(VersionChecker).Assembly.GetName().Version!;
      await GetAvailableVersion();

      if (!LatestVersion.Known)
      {
        Log.Warning("VersionChecker could not determine the latest version.");
        return;
      }

      if (LatestVersion.IsNewerThan(currentVersion))
      {
        Log.Information($"VersionChecker: update available: {LatestVersion.Name})");
         UpdateAvailable?.Invoke(this, EventArgs.Empty);
      }
      else
        Log.Information("VersionChecker: software is up to date: {Name}", LatestVersion.Name);
    }

    private async Task GetAvailableVersion()
    {
      LatestVersion.ForgetOriginal();

      try
      {
        // GitHub rejects requests without this header
        using var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"SkyRoofFF/{Utils.GetVersionNumber()}");
        string json = await client.GetStringAsync(Utils.LatestReleaseUrl);

        if (!LatestVersion.ParseRelease(json))
          Log.Warning("VersionChecker could not find the version in the latest release.");
      }
      catch (Exception ex)
      {
        Log.Warning(ex, "VersionChecker could not get the latest release.");
      }
    }
  }
}
