using System.Runtime.InteropServices;

namespace AgentLine;

/// <summary>
/// Finds the Windows taskbar and its tray area using Win32 calls (P/Invoke = calling
/// functions in Windows' own DLLs from C#). All values are in physical screen pixels.
/// </summary>
public static class Taskbar
{
    public readonly record struct Info(IntPtr Handle, Rect Bounds, Rect Tray, double Scale);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    /// <summary>
    /// Returns the primary taskbar's bounds, the tray area's bounds and the DPI scale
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

        uint dpi = GetDpiForWindow(taskbar);
        double scale = dpi == 0 ? 1.0 : dpi / 96.0;
        return new Info(taskbar, bounds, trayBounds, scale);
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
}
