using System.Runtime.InteropServices;
using SharpGL;

namespace SkyRoof
{
  // these namespaces have many names in common with System.Drawing, inside the braces they come first
  using System.Windows;
  using System.Windows.Interop;
  using System.Windows.Media;
  using System.Windows.Media.Imaging;

  // A framebuffer of OpenGL and the WPF image that shows it. The OpenGL context must be current in all calls
  internal abstract class OpenglSurface : IDisposable
  {
    protected readonly OpenGL gl;
    protected readonly uint[] FramebufferIds = new uint[1];
    protected readonly uint[] RenderbufferIds = new uint[1];
    protected int Width, Height;

    public abstract ImageSource Image { get; }

    protected OpenglSurface(OpenGL gl)
    {
      this.gl = gl;
      gl.GenFramebuffersEXT(1, FramebufferIds);
    }

    // false if the surface cannot be used
    public abstract bool BeginDraw(int width, int height);
    public abstract void EndDraw();

    public virtual void Dispose()
    {
      gl.BindFramebufferEXT(OpenGL.GL_FRAMEBUFFER_EXT, 0);
      gl.DeleteFramebuffersEXT(1, FramebufferIds);
      DeleteRenderbuffer();
    }

    protected void CreateRenderbuffer()
    {
      gl.GenRenderbuffersEXT(1, RenderbufferIds);
      gl.BindRenderbufferEXT(OpenGL.GL_RENDERBUFFER_EXT, RenderbufferIds[0]);
    }

    protected void DeleteRenderbuffer()
    {
      if (RenderbufferIds[0] != 0) gl.DeleteRenderbuffersEXT(1, RenderbufferIds);
      RenderbufferIds[0] = 0;
    }

    protected bool BindFramebuffer()
    {
      gl.BindFramebufferEXT(OpenGL.GL_FRAMEBUFFER_EXT, FramebufferIds[0]);
      gl.FramebufferRenderbufferEXT(OpenGL.GL_FRAMEBUFFER_EXT, OpenGL.GL_COLOR_ATTACHMENT0_EXT,
        OpenGL.GL_RENDERBUFFER_EXT, RenderbufferIds[0]);
      return gl.CheckFramebufferStatusEXT(OpenGL.GL_FRAMEBUFFER_EXT) == OpenGL.GL_FRAMEBUFFER_COMPLETE_EXT;
    }
  }




  // The picture is copied from the graphics card and back. Slow, but works everywhere
  internal class BitmapSurface : OpenglSurface
  {
    private WriteableBitmap? Bitmap;

    public override ImageSource Image => Bitmap!;

    public BitmapSurface(OpenGL gl) : base(gl) { }

    public override bool BeginDraw(int width, int height)
    {
      if (width != Width || height != Height)
      {
        DeleteRenderbuffer();
        CreateRenderbuffer();
        gl.RenderbufferStorageEXT(OpenGL.GL_RENDERBUFFER_EXT, OpenGL.GL_RGBA8, width, height);
        Bitmap = new(width, height, 96, 96, PixelFormats.Bgr32, null);
        (Width, Height) = (width, height);
      }

      return BindFramebuffer();
    }

    public override void EndDraw()
    {
      Bitmap!.Lock();
      gl.ReadPixels(0, 0, Width, Height, OpenGL.GL_BGRA, OpenGL.GL_UNSIGNED_BYTE, Bitmap.BackBuffer);
      Bitmap.AddDirtyRect(new(0, 0, Width, Height));
      Bitmap.Unlock();
      gl.BindFramebufferEXT(OpenGL.GL_FRAMEBUFFER_EXT, 0);
    }
  }




  // OpenGL draws to a Direct3D surface that WPF uses as an image, the picture never leaves the graphics card.
  // Needs the WGL_NV_DX_interop extension, all current drivers for Windows have it. SharpGL has no functions for
  // it, and there is no Direct3D 9 in .NET, so the few functions that are needed are called directly
  internal unsafe class SharedSurface : OpenglSurface
  {
    private const uint D3D_SDK_VERSION = 32;
    private const uint D3DDEVTYPE_HAL = 1;
    private const uint D3DFMT_X8R8G8B8 = 22;
    private const uint D3DSWAPEFFECT_DISCARD = 1;
    private const uint D3DCREATE_FPU_PRESERVE = 2;
    private const uint D3DCREATE_MULTITHREADED = 4;
    private const uint D3DCREATE_HARDWARE_VERTEXPROCESSING = 0x40;
    private const uint WGL_ACCESS_WRITE_DISCARD_NV = 2;

    // the positions of the methods in the tables of the COM interfaces
    private const int IUnknown_Release = 2;
    private const int IDirect3D9Ex_CreateDeviceEx = 20;
    private const int IDirect3DDevice9_CreateRenderTarget = 28;

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DPRESENT_PARAMETERS
    {
      public uint BackBufferWidth, BackBufferHeight, BackBufferFormat, BackBufferCount;
      public uint MultiSampleType, MultiSampleQuality;
      public uint SwapEffect;
      public IntPtr DeviceWindow;
      public int Windowed, EnableAutoDepthStencil;
      public uint AutoDepthStencilFormat, Flags, FullScreenRefreshRateInHz, PresentationInterval;
    }

    [DllImport("d3d9.dll")]
    private static extern int Direct3DCreate9Ex(uint sdkVersion, out IntPtr direct3D);

    [DllImport("opengl32.dll")]
    private static extern IntPtr wglGetProcAddress([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    private readonly delegate* unmanaged[Stdcall]<IntPtr, IntPtr> wglDXOpenDevice;
    private readonly delegate* unmanaged[Stdcall]<IntPtr, int> wglDXCloseDevice;
    private readonly delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int> wglDXSetResourceShareHandle;
    private readonly delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, IntPtr> wglDXRegisterObject;
    private readonly delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int> wglDXUnregisterObject;
    private readonly delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int> wglDXLockObjects;
    private readonly delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int> wglDXUnlockObjects;

    private readonly D3DImage D3dImage = new();
    private IntPtr Direct3D, Device, RenderTarget; // COM objects
    private IntPtr InteropDevice, InteropObject;   // handles of WGL_NV_DX_interop
    private bool BackBufferNeeded;

    public override ImageSource Image => D3dImage;

    public SharedSurface(OpenGL gl) : base(gl)
    {
      try
      {
        wglDXOpenDevice = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)GetFunction("wglDXOpenDeviceNV");
        wglDXCloseDevice = (delegate* unmanaged[Stdcall]<IntPtr, int>)GetFunction("wglDXCloseDeviceNV");
        wglDXSetResourceShareHandle = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)GetFunction("wglDXSetResourceShareHandleNV");
        wglDXRegisterObject = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, IntPtr>)GetFunction("wglDXRegisterObjectNV");
        wglDXUnregisterObject = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)GetFunction("wglDXUnregisterObjectNV");
        wglDXLockObjects = (delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)GetFunction("wglDXLockObjectsNV");
        wglDXUnlockObjects = (delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)GetFunction("wglDXUnlockObjectsNV");

        CreateDevice();

        // the image loses the surface when the screen is locked or a remote session begins
        D3dImage.IsFrontBufferAvailableChanged += D3dImage_IsFrontBufferAvailableChanged;
      }
      catch
      {
        Dispose();
        throw;
      }
    }

    private static IntPtr GetFunction(string name)
    {
      var address = wglGetProcAddress(name);
      return address != 0 ? address : throw new NotSupportedException($"{name} is not available");
    }

    private void CreateDevice()
    {
      Marshal.ThrowExceptionForHR(Direct3DCreate9Ex(D3D_SDK_VERSION, out Direct3D));

      var parameters = new D3DPRESENT_PARAMETERS()
      {
        BackBufferWidth = 1,
        BackBufferHeight = 1,
        SwapEffect = D3DSWAPEFFECT_DISCARD,
        DeviceWindow = GetDesktopWindow(),
        Windowed = 1,
      };

      IntPtr device;
      var createDevice = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr, uint, D3DPRESENT_PARAMETERS*, void*, IntPtr*, int>)
        GetMethod(Direct3D, IDirect3D9Ex_CreateDeviceEx);
      Marshal.ThrowExceptionForHR(createDevice(Direct3D, 0, D3DDEVTYPE_HAL, parameters.DeviceWindow,
        D3DCREATE_HARDWARE_VERTEXPROCESSING | D3DCREATE_MULTITHREADED | D3DCREATE_FPU_PRESERVE, &parameters, null, &device));
      Device = device;

      // fails if OpenGL and Direct3D use different graphics cards
      InteropDevice = wglDXOpenDevice(Device);
      if (InteropDevice == 0) throw new NotSupportedException("wglDXOpenDeviceNV has failed");
    }

    private static IntPtr GetMethod(IntPtr comObject, int index)
    {
      return (*(IntPtr**)comObject)[index];
    }

    private static void Release(ref IntPtr comObject)
    {
      if (comObject != 0) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)GetMethod(comObject, IUnknown_Release))(comObject);
      comObject = 0;
    }

    private void D3dImage_IsFrontBufferAvailableChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
      BackBufferNeeded = true;
    }

    private bool CreateRenderTarget(int width, int height)
    {
      ReleaseRenderTarget();

      IntPtr target, shareHandle = 0;
      var createRenderTarget = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, uint, int, IntPtr*, IntPtr*, int>)
        GetMethod(Device, IDirect3DDevice9_CreateRenderTarget);
      if (createRenderTarget(Device, (uint)width, (uint)height, D3DFMT_X8R8G8B8, 0, 0, 0, &target, &shareHandle) < 0) return false;
      RenderTarget = target;

      wglDXSetResourceShareHandle(RenderTarget, shareHandle);
      CreateRenderbuffer();
      InteropObject = wglDXRegisterObject(InteropDevice, RenderTarget, RenderbufferIds[0], OpenGL.GL_RENDERBUFFER_EXT,
        WGL_ACCESS_WRITE_DISCARD_NV);
      if (InteropObject == 0) return false;

      (Width, Height) = (width, height);
      BackBufferNeeded = true;
      return true;
    }

    private void ReleaseRenderTarget()
    {
      if (InteropObject != 0) wglDXUnregisterObject(InteropDevice, InteropObject);
      InteropObject = 0;
      DeleteRenderbuffer();

      // the image has its own reference to the old surface until it gets a new one
      Release(ref RenderTarget);
      (Width, Height) = (0, 0);
    }

    public override bool BeginDraw(int width, int height)
    {
      if ((width != Width || height != Height) && !CreateRenderTarget(width, height)) return false;

      // from here to EndDraw WPF does not read the surface
      D3dImage.Lock();
      if (LockObject() && BindFramebuffer()) return true;

      UnlockObject();
      D3dImage.Unlock();
      return false;
    }

    public override void EndDraw()
    {
      gl.BindFramebufferEXT(OpenGL.GL_FRAMEBUFFER_EXT, 0);
      gl.Flush();
      UnlockObject();

      if (BackBufferNeeded) D3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, RenderTarget, true);
      BackBufferNeeded = false;
      D3dImage.AddDirtyRect(new(0, 0, Width, Height));
      D3dImage.Unlock();
    }

    private bool LockObject()
    {
      var handle = InteropObject;
      return wglDXLockObjects(InteropDevice, 1, &handle) != 0;
    }

    private void UnlockObject()
    {
      var handle = InteropObject;
      wglDXUnlockObjects(InteropDevice, 1, &handle);
    }

    public override void Dispose()
    {
      D3dImage.IsFrontBufferAvailableChanged -= D3dImage_IsFrontBufferAvailableChanged;
      D3dImage.Lock();
      D3dImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9, 0);
      D3dImage.Unlock();

      ReleaseRenderTarget();
      if (InteropDevice != 0) wglDXCloseDevice(InteropDevice);
      InteropDevice = 0;
      Release(ref Device);
      Release(ref Direct3D);

      base.Dispose();
    }
  }
}
