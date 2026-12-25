using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.Http;
using VE3NEA;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows.Controls;
  using System.Windows.Input;
  using System.Windows.Media.Imaging;
  using Image = System.Drawing.Image;

  public partial class SatellitePhotoWidget : UserControl
  {
    public Context ctx = null!;

    private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    private CancellationTokenSource? Cts;
    private string? CurrentSatId;
    private string? Url;

    public static readonly System.Drawing.Size CacheImageSize = new(160, 160);
    private const int CacheVersion = 2;

    public SatellitePhotoWidget()
    {
      InitializeComponent();
    }

    public void SetSatellite(SatnogsDbSatellite? sat)
    {
      if (sat == null)
      {
        CancelLoading();
        CurrentSatId = null;
        SetImage(null);
        Url = null;
        return;
      }

      if (sat.sat_id == CurrentSatId) return;
      CurrentSatId = sat.sat_id;
      CancelLoading();

      PictureBox.ToolTip = sat.name;

      if (string.IsNullOrEmpty(sat.image))
      {
        SetImage(null);
        Url = null;
        return;
      }

      Url = $"https://db-satnogs.freetls.fastly.net/media/{sat.image}";
      LoadOrDownloadAsync(sat, Url).DoNotAwait();
    }

    // the photo of the previous satellite must not replace the current one
    private void CancelLoading()
    {
      Cts?.Cancel();
      Cts?.Dispose();
      Cts = null;
    }

    private async Task LoadOrDownloadAsync(SatnogsDbSatellite sat, string url)
    {
      Cts = new CancellationTokenSource();
      var ct = Cts.Token;

      try
      {
        string cacheFile = GetCacheFilePath(sat.sat_id);
        if (File.Exists(cacheFile))
        {
          ct.ThrowIfCancellationRequested();
          SetImage(LoadBitmapNoLock(cacheFile));
          return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);

        byte[] bytes = await Http.GetByteArrayAsync(url, ct);
        ct.ThrowIfCancellationRequested();

        using var ms = new MemoryStream(bytes);
        using var original = Image.FromStream(ms);
        using var resized = ResizeToFit(original, CacheImageSize);

        resized.Save(cacheFile, ImageFormat.Png);
        ct.ThrowIfCancellationRequested();

        SetImage(LoadBitmapNoLock(cacheFile));
      }
      catch (OperationCanceledException)
      {
        // ignore
      }
      catch
      {
        // download or decode failure; just show blank
        if (!ct.IsCancellationRequested) SetImage(null);
      }
    }

    private static string GetCacheFilePath(string satId)
    {
      string dir = Path.Combine(Utils.GetUserDataFolder(), "sat_images");
      string baseName = Utils.SanitizeFileNamePart(satId);
      string file = $"{baseName}_v{CacheVersion}_{CacheImageSize.Width}x{CacheImageSize.Height}.png";
      return Path.Combine(dir, file);
    }

    private static BitmapSource LoadBitmapNoLock(string path)
    {
      using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
      return BitmapFrame.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    private static Bitmap ResizeToFit(Image src, System.Drawing.Size target)
    {
      var dest = new Bitmap(target.Width, target.Height, PixelFormat.Format32bppPArgb);
      dest.SetResolution(96, 96);

      using var g = Graphics.FromImage(dest);
      g.Clear(Color.Transparent);
      g.CompositingQuality = CompositingQuality.HighQuality;
      g.InterpolationMode = InterpolationMode.HighQualityBicubic;
      g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      g.SmoothingMode = SmoothingMode.HighQuality;

      float scale = Math.Min((float)target.Width / src.Width, (float)target.Height / src.Height);
      int w = Math.Max(1, (int)Math.Round(src.Width * scale));
      int h = Math.Max(1, (int)Math.Round(src.Height * scale));
      int x = (target.Width - w) / 2;
      int y = (target.Height - h) / 2;

      g.DrawImage(src, new Rectangle(x, y, w, h));
      return dest;
    }

    private void SetImage(BitmapSource? image)
    {
      Picture.Source = image;
    }

    private void Picture_Click(object sender, MouseButtonEventArgs e)
    {
      if (Url != null)
        Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
    }
  }
}
