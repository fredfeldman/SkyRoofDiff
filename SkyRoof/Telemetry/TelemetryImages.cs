using System.Drawing.Imaging;
using Serilog;
using VE3NEA.SkySSTV;

namespace SkyRoof
{
  using System.Windows.Media.Imaging;
  using WpfPixelFormats = System.Windows.Media.PixelFormats;

  // The received pictures in the form that WPF can show
  internal static class TelemetryImages
  {
    internal static BitmapSource ToBitmapSource(this RgbImage image)
    {
      using var bitmap = image.ToBitmap();
      return ToBitmapSource(bitmap);
    }

    // The received JPEG as an image, or null when the file cannot be decoded at all. GDI+ is used on purpose: such
    // files are often damaged, and the decoder of WPF refuses more of them.
    internal static BitmapSource? DecodeJpeg(byte[] jpeg)
    {
      try
      {
        using var stream = new MemoryStream(jpeg);
        using var decoded = Image.FromStream(stream);
        using var bitmap = new Bitmap(decoded);
        return ToBitmapSource(bitmap);
      }
      catch (Exception e)
      {
        Log.Debug(e, "Failed to decode a received JPEG image");
        return null;
      }
    }

    private static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
      var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
      var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
      try
      {
        var source = BitmapSource.Create(data.Width, data.Height, 96, 96, WpfPixelFormats.Bgr24, null, data.Scan0,
          data.Stride * data.Height, data.Stride);
        source.Freeze();
        return source;
      }
      finally
      {
        bitmap.UnlockBits(data);
      }
    }
  }
}
