using System.Runtime.InteropServices;

namespace AgentLine;

/// <summary>
/// Finds the Windows taskbars and their tray areas using Win32 calls (P/Invoke = calling
/// functions in Windows' own DLLs from C#). All values are in physical screen pixels.
/// There is always the main taskbar ("Shell_TrayWnd", on the main display, with the tray);
/// with "Show my taskbar on all displays" on, every other screen has its own
/// ("Shell_SecondaryTrayWnd"), with the clock but no tray icons.
/// </summary>
public static class Taskbar
{
    /// <param name="Tray">The main taskbar's tray area. On another screen's taskbar, a guess
    /// at where its clock starts; TaskbarRoom measures the real spot.</param>
    /// <param name="Monitor">The whole screen the taskbar is on (not just its work area).</param>
    /// <param name="MonitorHandle">That screen, for <see cref="Displays"/>.</param>
    /// <param name="IsMain">The main display's taskbar, the one with the tray.</param>
    public readonly record struct Info(IntPtr Handle, Rect Bounds, Rect Tray, Rect Monitor, double Scale,
        bool IsMain, IntPtr MonitorHandle)
    {
        /// <summary>
        /// False while an auto-hide taskbar is tucked away (or sliding): it then sits mostly
        /// off the edge of its screen, with only a couple of pixels showing.
        /// </summary>
        public bool IsShown => Bounds.Left >= Monitor.Left && Bounds.Top >= Monitor.Top
            && Bounds.Right <= Monitor.Right && Bounds.Bottom <= Monitor.Bottom;

        /// <summary>True for a taskbar on the left or right of the screen.</summary>
        public bool IsVertical => Bounds.Height > Bounds.Width;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    private const string MainClass = "Shell_TrayWnd";
    private const string OtherClass = "Shell_SecondaryTrayWnd";

    // How much of another screen's taskbar to keep clear for its clock until TaskbarRoom has
    // measured it, in DIPs (the clock with the date is ~70 DIP wide at 100%).
    private const double ClockGuess = 100;

    /// <summary>
    /// Returns the main taskbar (see <see cref="Info"/>), or null if it can't be found
    /// (e.g. Explorer is restarting).
    /// </summary>
    public static Info? Find() => Describe(FindWindow(MainClass, null), main: true);

    /// <summary>
    /// Returns every taskbar, the main one first. Empty while Explorer is restarting (no main
    /// taskbar means no others either, as far as AgentLine is concerned).
    /// </summary>
    public static List<Info> FindAll()
    {
        var all = new List<Info>();
        if (Find() is not Info main)
            return all;
        all.Add(main);
        EnumWindows((hwnd, _) =>
        {
            if (ClassOf(hwnd) == OtherClass && Describe(hwnd, main: false) is Info other)
                all.Add(other);
            return true;   // keep going
        }, IntPtr.Zero);
        return all;
    }

    /// <summary>
    /// Returns the taskbar with this window handle, or null once it's gone. A widget stays on
    /// the taskbar it was made for; App makes a new widget if another taskbar is wanted.
    /// </summary>
    public static Info? FindByHandle(IntPtr handle)
    {
        if (!IsWindow(handle))
            return null;
        return ClassOf(handle) switch
        {
            MainClass => Describe(handle, main: true),
            OtherClass => Describe(handle, main: false),
            _ => null,   // the handle was reused for something else
        };
    }

    private static Info? Describe(IntPtr taskbar, bool main)
    {
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out Rect bounds))
            return null;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return null;

        // Its screen: needed to tell whether an auto-hide taskbar is showing, and which way the
        // flyout should open.
        IntPtr monitor = MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST);
        var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
            return null;

        // The taskbar's own DPI, so the box scales with it (each screen can have its own).
        uint dpi = GetDpiForWindow(taskbar);
        double scale = dpi == 0 ? 1.0 : dpi / 96.0;

        Rect trayBounds;
        if (main)
        {
            // On Windows 11, "TrayNotifyWnd" starts exactly at the "Show hidden icons" (^)
            // button and runs to the right edge, so its left edge is where the box should end.
            IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray == IntPtr.Zero || !GetWindowRect(tray, out trayBounds))
                return null;
            // A tray area with no size: the taskbar isn't laid out (yet). Seen after an Explorer
            // restart that went wrong (taskbar there but drawing nothing); placing the box against
            // it put the box off the screen. Treat it as no taskbar, so the box waits.
            if (trayBounds.Width <= 0 || trayBounds.Height <= 0)
                return null;
        }
        else
        {
            // Another screen's taskbar has its clock where the tray would be, but drawn inside
            // the taskbar with no window of its own, so only UI Automation can say where it is
            // (TaskbarRoom, off the UI thread). Until then, keep a clock's width clear at the end.
            int guess = (int)Math.Round(ClockGuess * scale);
            trayBounds = bounds;
            if (bounds.Height > bounds.Width)
                trayBounds.Top = bounds.Bottom - guess;
            else
                trayBounds.Left = bounds.Right - guess;
        }
        return new Info(taskbar, bounds, trayBounds, monitorInfo.Monitor, scale, main, monitor);
    }

    private static string ClassOf(IntPtr hwnd)
    {
        var name = new System.Text.StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
