using System.Runtime.InteropServices;

namespace SkyRoof
{
  // The monitors and the mouse pointer, in pixels. WPF knows only the size of the primary screen
  internal class ScreenInfo
  {
    public Rectangle Bounds { get; private init; }
    public Rectangle WorkingArea { get; private init; }
    public bool IsPrimary { get; private init; }

    public static ScreenInfo Primary => All.FirstOrDefault(s => s.IsPrimary) ?? All[0];

    public static List<ScreenInfo> All
    {
      get
      {
        var screens = new List<ScreenInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
          screens.Add(FromMonitor(monitor));
          return true;
        }, IntPtr.Zero);

        // no monitors are listed while the desktop is not available
        if (screens.Count == 0) screens.Add(FromRectangle(Rectangle.Empty));

        return screens;
      }
    }

    // the screen with the largest part of the area, or the nearest one
    public static ScreenInfo FromRectangle(Rectangle area)
    {
      var rect = new RECT { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
      return FromMonitor(MonitorFromRect(ref rect, MONITOR_DEFAULTTONEAREST));
    }

    public static Point CursorPosition => GetCursorPos(out Point point) ? point : Point.Empty;

    private static ScreenInfo FromMonitor(IntPtr monitor)
    {
      var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };

      if (!GetMonitorInfo(monitor, ref info))
      {
        // the monitor has just been disconnected
        var size = new Rectangle(0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN));
        return new ScreenInfo { Bounds = size, WorkingArea = size };
      }

      return new ScreenInfo
      {
        Bounds = info.Monitor.ToRectangle(),
        WorkingArea = info.Work.ToRectangle(),
        IsPrimary = (info.Flags & MONITORINFOF_PRIMARY) != 0
      };
    }




    // ----------------------------------------------------------------------------------------------------
    //                                              Windows API
    // ----------------------------------------------------------------------------------------------------
    private const int MONITOR_DEFAULTTONEAREST = 2;
    private const int MONITORINFOF_PRIMARY = 1;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
      public int Left, Top, Right, Bottom;
      public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
      public int Size;
      public RECT Monitor;
      public RECT Work;
      public int Flags;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT rect, int flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
  }
}
