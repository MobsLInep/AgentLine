using System.Runtime.InteropServices;

namespace AgentLine;

/// <summary>
/// Finds the Windows taskbar and its tray area using Win32 calls (P/Invoke = calling
/// functions in Windows' own DLLs from C#). All values are in physical screen pixels.
/// </summary>
public static class Taskbar
{
    /// <param name="Monitor">The whole screen the taskbar is on (not just its work area).</param>
    public readonly record struct Info(IntPtr Handle, Rect Bounds, Rect Tray, Rect Monitor, double Scale)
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

    /// <summary>
    /// Returns the primary taskbar's bounds, the tray area's bounds, its screen and the DPI scale
    /// (1.0 at 100%, 1.5 at 150%), or null if the taskbar can't be found
    /// (e.g. Explorer is restarting).
    /// </summary>
    public static Info? Find()
    {
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out Rect bounds))
            return null;

        // On Windows 11, "TrayNotifyWnd" starts exactly at the "Show hidden icons" (^) button
        // and runs to the right edge, so its left edge is where the box should end.
        IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray == IntPtr.Zero || !GetWindowRect(tray, out Rect trayBounds))
            return null;
        // A tray area with no size: the taskbar isn't laid out (yet). Seen after an Explorer
        // restart that went wrong (taskbar there but drawing nothing); placing the box against
        // it put the box off the screen. Treat it as no taskbar, so the box waits.
        if (trayBounds.Width <= 0 || trayBounds.Height <= 0)
            return null;

        // Only the primary screen's taskbar has the tray, so that's the one the box sits on,
        // even when the taskbar is shown on every screen. Its screen is needed to tell whether
        // an auto-hide taskbar is showing, and which way the flyout should open.
        var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST), ref monitorInfo))
            return null;

        // The taskbar's own DPI, so the box scales with it (each screen can have its own).
        uint dpi = GetDpiForWindow(taskbar);
        double scale = dpi == 0 ? 1.0 : dpi / 96.0;
        return new Info(taskbar, bounds, trayBounds, monitorInfo.Monitor, scale);
    }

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
