using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using VE3NEA;

namespace SkyRoof
{
  public class LatestVersionInfo
  {
    public bool Known { get; set; }
    public string? Name { get; set; }
    public string? Url { get; set; }
    public int Major { get; set; }
    public int Minor { get; set; }
    public int Build { get; set; }

    // The settings copied from the original SkyRoof have the download address of the original
    public void ForgetOriginal()
    {
      if (!IsForkUrl(Url)) Known = false;
    }

    // Reads the response of GitHub about the latest release, the tag is like v.1.60.2
    public bool ParseRelease(string json)
    {
      var release = JObject.Parse(json);
      string? url = (string?)release["html_url"];
      if (!IsForkUrl(url)) return false;

      var match = Regex.Match((string?)release["tag_name"] ?? "", @"^v\.(\d{1,5})\.(\d{1,5})\.(\d{1,5})$");
      if (!match.Success) return false;

      Major = int.Parse(match.Groups[1].Value);
      Minor = int.Parse(match.Groups[2].Value);
      Build = int.Parse(match.Groups[3].Value);
      Name = $"SkyRoof FF {match.Value}";
      Url = url;
      Known = true;
      return true;
    }

    public bool IsNewerThan(Version version)
    {
      return Known && new Version(Major, Minor, Build) > new Version(version.Major, version.Minor, version.Build);
    }

    // the address is opened in the browser, so it must be that of the fork
    private static bool IsForkUrl(string? url)
    {
      return url != null && url.StartsWith(Utils.RepositoryUrl + "/", StringComparison.OrdinalIgnoreCase);
    }
  }
}
