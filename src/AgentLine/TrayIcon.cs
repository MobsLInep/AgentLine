using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace AgentLine;

/// <summary>
/// AgentLine's icon in the notification area (the tray). Clicking it, left or right, opens the
/// app menu (AppMenu), the same one the box has. Windows 11 puts a new tray icon in the ^
/// overflow; the user can drag it onto the taskbar.
/// </summary>
// WPF has no tray icon of its own, so this calls Windows' Shell_NotifyIcon directly. The icon
// needs a window to send its clicks to: a hidden one of its own, as the box (a child of the
// taskbar) can't be used for that.
public sealed class TrayIcon : IDisposable
{
    private const int IconId = 1;
    private const int CallbackMessage = 0x8001;   // WM_APP + 1: "something happened to the icon"
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(2);
    // The menu opens this long after the click, see WndProc.
    private static readonly TimeSpan MenuDelay = TimeSpan.FromMilliseconds(150);

    // Explorer sends this to every top-level window when it (re)creates the taskbar, e.g.
    // after a restart, which wipes all tray icons: the icon then has to be added again.
    private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private readonly HwndSource _window;
    private readonly AppMenu _menu = new();
    private readonly DispatcherTimer _retry = new() { Interval = RetryEvery };
    private readonly DispatcherTimer _menuWait = new() { Interval = MenuDelay };
    private bool _added;

    public TrayIcon()
    {
        // A hidden top-level window (no WS_VISIBLE). Not a "message-only" window: those
        // don't get the TaskbarCreated broadcast.
        _window = new HwndSource(new HwndSourceParameters("AgentLine tray")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW,
            Width = 0,
            Height = 0,
        });
        _window.AddHook(WndProc);

        // Right at login the tray may not be ready yet, and adding fails: try again shortly.
        _retry.Tick += (_, _) => Add();
        _menuWait.Tick += (_, _) =>
        {
            _menuWait.Stop();
            OpenMenu();
        };
        Add();
    }

    private void Add()
    {
        var data = MakeData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = LoadIcon(IntPtr.Zero, IDI_APPLICATION);   // placeholder until AgentLine has its own logo
        data.szTip = "AgentLine";
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
        if (_added)
        {
            // Version 4: clicks arrive as plain events (select, context menu) with the
            // event in the low word of lParam.
            data.uVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIcon(NIM_SETVERSION, ref data);
            _retry.Stop();
        }
        else
        {
            _retry.Start();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            int evt = (int)(lParam.ToInt64() & 0xFFFF);
            if (evt is NIN_SELECT or NIN_KEYSELECT or WM_CONTEXTMENU)
            {
                // Not at once: an icon in the ^ overflow is clicked inside Windows' overflow
                // panel, which closes right after the click and takes focus back, and that
                // would close a menu opened at once. So wait for the panel to go first.
                _menuWait.Stop();
                _menuWait.Start();
                handled = true;
            }
        }
        else if (msg == TaskbarCreated)
        {
            _added = false;
            Add();
        }
        return IntPtr.Zero;
    }

    private void OpenMenu()
    {
        _menu.Refresh();
        // As for the box's menu: without focus, a menu doesn't hear about clicks elsewhere and
        // would stay open. Windows lets us take it, because the user just clicked our icon.
        SetForegroundWindow(_window.Handle);
        _menu.Menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        _menu.Menu.IsOpen = true;
    }

    public void Dispose()
    {
        _retry.Stop();
        _menuWait.Stop();
        _menu.Menu.IsOpen = false;
        if (_added)
        {
            var data = MakeData();
            Shell_NotifyIcon(NIM_DELETE, ref data);   // else it lingers until the mouse passes over it
            _added = false;
        }
        _window.Dispose();
    }

    private NOTIFYICONDATA MakeData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = IconId,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    // ---- Win32 ----

    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int NIM_ADD = 0, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const int NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_SHOWTIP = 0x80;
    private const int NOTIFYICON_VERSION_4 = 4;
    private const int NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401, WM_CONTEXTMENU = 0x007B;
    private static readonly IntPtr IDI_APPLICATION = new(32512);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
