using FluentAssertions;
using SkyRoof;
using Xunit;

namespace VE3NEA.Dsp.Tests
{
  // What keeps SkyRoof FF separate from the original SkyRoof: the update check and the data folder
  public class ForkTests : IDisposable
  {
    private const string Releases = "https://github.com/fredfeldman/SkyRoofFF/releases/";
    private readonly string Root = Path.Combine(Path.GetTempPath(), "SkyRoofFFTest_" + Guid.NewGuid().ToString("N"));
    private string Original => Path.Combine(Root, "SkyRoof");
    private string Fork => Path.Combine(Root, "SkyRoofFF");

    public ForkTests() => Directory.CreateDirectory(Root);
    public void Dispose() => Directory.Delete(Root, true);

    private static string Release(string tag, string url = Releases) => $"{{\"tag_name\":\"{tag}\",\"html_url\":\"{url}tag/{tag}\"}}";

    [Theory]
    [InlineData("v.1.60.3", true)]
    [InlineData("v.1.61.1", true)]
    [InlineData("v.2.0.0", true)]
    [InlineData("v.1.60.2", false)]
    [InlineData("v.1.60.1", false)]
    [InlineData("v.1.59.9", false)]
    public void Release_IsCompared(string tag, bool isNewer)
    {
      var info = new LatestVersionInfo();
      info.ParseRelease(Release(tag)).Should().BeTrue();
      info.IsNewerThan(new Version(1, 60, 2, 0)).Should().Be(isNewer);
      info.Name.Should().Be("SkyRoof FF " + tag);
    }

    [Theory]
    [InlineData("v.1.60-fork.1", Releases)]
    [InlineData("v.1.99", Releases)]
    [InlineData("v.1.99.1", "https://github.com/VE3NEA/SkyRoof/releases/")]
    public void OtherRelease_IsIgnored(string tag, string url)
    {
      var info = new LatestVersionInfo();
      info.ParseRelease(Release(tag, url)).Should().BeFalse();
      info.IsNewerThan(new Version(1, 60, 2, 0)).Should().BeFalse();
    }

    [Fact]
    public void VersionOfOriginal_IsForgotten()
    {
      var info = new LatestVersionInfo { Known = true, Major = 1, Minor = 99, Url = "https://github.com/VE3NEA/SkyRoof/releases/download/x.exe" };
      info.ForgetOriginal();
      info.IsNewerThan(new Version(1, 60, 2, 0)).Should().BeFalse();
    }

    private void CreateOriginal()
    {
      foreach (string name in new[] { "Settings.json", "ReceptionLog.csv", "Adif/2026.adi", "sat_images/a/b.png", "Logs/log.txt", "Recordings/x.wav" })
      {
        string path = Path.Combine(Original, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name);
      }
    }

    private static string[] List(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
      .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Data_IsCopiedOnce()
    {
      CreateOriginal();
      var before = List(Original);

      OriginalDataImporter.Import(Original, Fork).Should().BeTrue();
      List(Fork).Should().Equal("Adif/2026.adi", "ReceptionLog.csv", "Settings.json", "sat_images/a/b.png");
      List(Original).Should().Equal(before);

      File.WriteAllText(Path.Combine(Fork, "Settings.json"), "changed");
      OriginalDataImporter.Import(Original, Fork).Should().BeFalse();
      File.ReadAllText(Path.Combine(Fork, "Settings.json")).Should().Be("changed");
    }

    [Fact]
    public void NoOriginal_NothingIsCreated()
    {
      OriginalDataImporter.Import(Original, Fork).Should().BeFalse();
      Directory.Exists(Fork).Should().BeFalse();
    }

    [Fact]
    public void LockedFile_LeavesNothingAndCanBeRetried()
    {
      CreateOriginal();
      using (new FileStream(Path.Combine(Original, "Settings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        FluentActions.Invoking(() => OriginalDataImporter.Import(Original, Fork)).Should().Throw<IOException>();
      Directory.GetDirectories(Root).Should().ContainSingle();
      OriginalDataImporter.Import(Original, Fork).Should().BeTrue();
    }
  }
}
