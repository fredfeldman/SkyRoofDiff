using Serilog;
using SharpGL;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Media;

  // Base class of the WPF elements that draw with OpenGL. OpenGL draws to a framebuffer, see OpenglSurface, and
  // the framebuffer is shown as an image. The element has no window of its own, so other elements can be on top of it,
  // and its OpenGL context lives until Dispose, no matter where the element is moved
  public abstract class OpenglView : FrameworkElement, IDisposable
  {
    // the shared surface cannot be used on some computers. When this is known, the next views do not try it
    internal static bool UseSharedSurface = true;

    protected readonly OpenGL gl = new();
    private OpenglSurface? Surface;

    protected bool IsDisposed { get; private set; }

    // the size of the picture, in the pixels of the display
    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }

    protected OpenglView()
    {
      SnapsToDevicePixels = true;
      UseLayoutRounding = true;

      // the picture has the size of the element, it is never stretched
      RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);

      if (!gl.Create(SharpGL.Version.OpenGLVersion.OpenGL3_3, RenderContextType.HiddenWindow, 1, 1, 32, null))
        throw new InvalidOperationException("Unable to create an OpenGL context.");

      gl.MakeCurrent();
    }

    public virtual void Dispose()
    {
      if (IsDisposed) return;
      IsDisposed = true;

      gl.MakeCurrent();
      Surface?.Dispose();
      Surface = null;

      // this also deletes the textures, buffers and shaders
      gl.RenderContextProvider.Destroy();
    }

    // the context is current, the viewport is set
    protected abstract void DrawScene();

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
      UpdatePixelSize();
      base.OnRenderSizeChanged(sizeInfo);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
      base.OnDpiChanged(oldDpi, newDpi);
      InvalidateVisual();
    }

    private void UpdatePixelSize()
    {
      var dpi = VisualTreeHelper.GetDpi(this);
      PixelWidth = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
      PixelHeight = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
    }




    //----------------------------------------------------------------------------------------------
    //                                        draw
    //----------------------------------------------------------------------------------------------
    protected override void OnRender(DrawingContext dc)
    {
      UpdatePixelSize();
      if (IsDisposed || PixelWidth == 0 || PixelHeight == 0) return;

      gl.MakeCurrent();
      if (!TryDraw())
      {
        // the graphics device may have been reset, a new surface helps then
        Surface?.Dispose();
        Surface = null;
        if (!TryDraw()) return;
      }

      // the first row of the picture is at the bottom in OpenGL
      var dpi = VisualTreeHelper.GetDpi(this);
      double width = PixelWidth / dpi.DpiScaleX, height = PixelHeight / dpi.DpiScaleY;
      dc.PushTransform(new ScaleTransform(1, -1, 0, height / 2));
      dc.DrawImage(Surface!.Image, new(0, 0, width, height));
      dc.Pop();
    }

    private bool TryDraw()
    {
      Surface ??= CreateSurface();
      if (!Surface.BeginDraw(PixelWidth, PixelHeight))
      {
        if (Surface is not SharedSurface) return false;

        Log.Warning("The shared OpenGL surface has failed, copying the pictures instead");
        Surface.Dispose();
        Surface = new BitmapSurface(gl);
        if (!Surface.BeginDraw(PixelWidth, PixelHeight)) return false;
      }

      gl.Viewport(0, 0, PixelWidth, PixelHeight);
      try { DrawScene(); } finally { Surface.EndDraw(); }
      return true;
    }

    private OpenglSurface CreateSurface()
    {
      if (UseSharedSurface)
        try
        {
          return new SharedSurface(gl);
        }
        catch (Exception ex)
        {
          UseSharedSurface = false;
          Log.Warning(ex, "OpenGL cannot share a surface with WPF, copying the pictures instead");
        }

      return new BitmapSurface(gl);
    }
  }
}
