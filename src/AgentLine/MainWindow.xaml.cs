using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace AgentLine;

public partial class MainWindow : Window
{
    // Box size and gap to the tray, in DIPs. Converted to pixels with the taskbar's DPI scale.
    // The width follows the second line's text (see UpdateWidth), within these limits.
    private const double MinBoxWidth = 220;
    private const double MaxBoxWidth = 270;
    private const double WidthStep = 10;
    private const double BoxHeight = 40;
    private const double GapToTray = 8;

    // How often the backup re-scan of the state folder runs, in timer ticks (seconds).
    private const int PollEveryTicks = 5;

    // Hover flyout: how long the mouse rests on the box before it opens, and how long it may
    // be away from both box and flyout before it closes (so crossing the gap is fine).
    private static readonly TimeSpan HoverOpenDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan HoverCloseDelay = TimeSpan.FromMilliseconds(300);

    private IntPtr _hwnd;
    private readonly SessionStore _store = new();
    private readonly FlyoutWindow _flyout;   // created after the box, so WPF sees the box as the main window
    private List<SessionState> _sessions = new();   // what's shown, most important first
    private bool _hasSession;   // the box only shows while a Claude Code session is open
    private bool _menuOpen;   // the right-click menu is open
    private int _ticks;
    private double _boxWidth = MinBoxWidth;
    private string _widthKey = "";   // which session and state the current width was worked out for

    // Once a second: re-place the box (the tray's width changes as icons come and go, and the
    // taskbar may have been recreated), redraw so elapsed time ticks, and now and then re-scan.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    // Runs while the mouse is on the box or the flyout is open: opens and closes the flyout.
    // Checking the mouse position is simpler and steadier than juggling enter/leave events
    // across two windows with a gap between them.
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTime _hoverStarted;
    private DateTime? _leftAt;   // when the mouse left the box and the flyout, while it's open

    // Windows calls this whenever another window comes to the front; used to close the
    // right-click menu when the user moves on. The delegate is kept in a field so the garbage
    // collector doesn't free it while Windows still holds a pointer to it.
    private readonly WinEventProc _foregroundChanged;
    private IntPtr _winEventHook;

    /// <summary>
    /// True once the user chose Exit. The box can also close because Explorer restarted and
    /// took the taskbar, and the box with it, down; then App makes a new box.
    /// </summary>
    public bool ExitRequested { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        _flyout = new FlyoutWindow();
        _foregroundChanged = OnForegroundChanged;

        _store.Changed += Render;
        _store.Poll();

        _timer.Tick += (_, _) =>
        {
            PlaceOnTaskbar();
            if (++_ticks % PollEveryTicks == 0)
                _store.Poll();   // also redraws
            else
                Render();
        };

        _hoverTimer.Tick += (_, _) => CheckHover();
        _flyout.SessionClicked += session =>
        {
            CloseFlyout();
            TerminalWindow.Focus(session);
        };
    }

    // Called once the native window exists, before it is shown.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // NOACTIVATE: clicking the box never steals focus from the app you're typing in.
        // TOOLWINDOW: keeps it out of Alt+Tab until it becomes part of the taskbar.
        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

        PlaceOnTaskbar();
        _timer.Start();

        // OUTOFCONTEXT: Windows delivers the event to this thread's message loop, which WPF runs.
        _winEventHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
            _foregroundChanged, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _hoverTimer.Stop();
        if (_winEventHook != IntPtr.Zero)
            UnhookWinEvent(_winEventHook);
        _store.Dispose();
        _flyout.Close();
        base.OnClosed(e);
    }

    private void Render()
    {
        bool hadSession = _hasSession;
        string key = ShowCurrentSession();
        UpdateWidth(key);

        // Show or hide the box at once when the first session opens or the last one ends.
        if (_hasSession != hadSession && _hwnd != IntPtr.Zero)
            PlaceOnTaskbar();

        if (_flyout.IsOpen)
        {
            if (_sessions.Count > 1)
                _flyout.Update(_sessions, DateTimeOffset.UtcNow);
            else
                CloseFlyout();   // down to one session: the box says it all
        }
    }

    /// <summary>
    /// Fills in the box for the session it should show. Returns a key naming that session
    /// and its state, so the width can tell when what's shown has really changed.
    /// </summary>
    private string ShowCurrentSession()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _sessions = SessionState.Ordered(_store.Sessions, now);

        // Sessions besides the one shown, as a "+2" on the right. Hovering lists them all.
        int others = Math.Max(0, _sessions.Count - 1);
        OthersPanel.Visibility = others > 0 ? Visibility.Visible : Visibility.Collapsed;
        OthersText.Text = $"+{others}";

        _hasSession = _sessions.Count > 0;
        if (!_hasSession)
        {
            // No Claude Code session open: the box is hidden (see PlaceOnTaskbar).
            Row.StopPulse();
            return "none";
        }
        return Row.Show(_sessions[0], now);
    }

    /// <summary>
    /// Sizes the box to fit line 2 (project, model, time) and the "+N", between the min and
    /// max widths. Line 1 doesn't count: the action changes on every tool call and is simply
    /// cut short. The width moves in 10 px steps, grows at once, and only shrinks when a
    /// different session or state is shown, so the box doesn't twitch as the clock ticks.
    /// </summary>
    private void UpdateWidth(string key)
    {
        double needed = Box.Padding.Left + Box.Padding.Right
            + Box.BorderThickness.Left + Box.BorderThickness.Right
            + Row.LineTwoWidth() + SessionRow.NaturalWidth(OthersPanel);
        // Round up to the next step; the +1 leaves room for rounding in WPF's own layout.
        double width = Math.Clamp(Math.Ceiling((needed + 1) / WidthStep) * WidthStep, MinBoxWidth, MaxBoxWidth);

        if (width > _boxWidth || key != _widthKey)
        {
            _widthKey = key;
            if (width != _boxWidth)
            {
                _boxWidth = width;
                if (_hwnd != IntPtr.Zero)   // the first render runs before the window exists
                    PlaceOnTaskbar();
            }
        }
    }

    /// <summary>
    /// Puts the box just left of the tray's ^ button, centred vertically on the taskbar.
    /// The box is a child window of the taskbar (like FluentFlyout's widget), so Windows
    /// layers it with the taskbar: it stays on it when the Start menu raises the taskbar, and
    /// a fullscreen app covers both. Works in physical pixels, as Win32 positions are.
    /// </summary>
    private void PlaceOnTaskbar()
    {
        // Hidden while no Claude Code session is open, and while there's no taskbar to sit on
        // (e.g. while Explorer restarts).
        if (!_hasSession || Taskbar.Find() is not Taskbar.Info tb)
        {
            if (_menuOpen)
                Box.ContextMenu.IsOpen = false;
            CloseFlyout();
            Visibility = Visibility.Hidden;
            return;
        }
        AttachTo(tb.Handle);

        int width = (int)Math.Round(_boxWidth * tb.Scale);
        int height = (int)Math.Round(BoxHeight * tb.Scale);
        // A child window is placed relative to its parent's top-left corner.
        var pos = new POINT
        {
            X = tb.Tray.Left - (int)Math.Round(GapToTray * tb.Scale) - width,
            Y = tb.Bounds.Top + (tb.Bounds.Height - height) / 2,
        };
        ScreenToClient(tb.Handle, ref pos);

        // HWND_TOP: above the taskbar's own child windows, which would otherwise cover it.
        // ASYNCWINDOWPOS: the taskbar belongs to Explorer; don't wait on it if it's busy.
        SetWindowPos(_hwnd, HWND_TOP, pos.X, pos.Y, width, height, SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
        Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Makes the box a child window of the taskbar, if it isn't yet. A child window has the
    /// WS_CHILD style instead of WS_POPUP (a free-floating window).
    /// </summary>
    private void AttachTo(IntPtr taskbar)
    {
        if (GetParent(_hwnd) == taskbar)
            return;
        int style = GetWindowLong(_hwnd, GWL_STYLE);
        SetWindowLong(_hwnd, GWL_STYLE, (style & ~WS_POPUP) | WS_CHILD);
        SetParent(_hwnd, taskbar);
    }

    private void OnForegroundChanged(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild,
        uint thread, uint time)
    {
        // Another app came to the front (our own windows are skipped), so the user has moved on.
        if (_menuOpen)
            Box.ContextMenu.IsOpen = false;
    }

    // ---- Click and hover ----

    // Left click: bring the shown session's terminal (or VS Code) to the front. Windows lets
    // us hand over the foreground because the user has just clicked our window.
    private void Box_Click(object sender, MouseButtonEventArgs e)
    {
        CloseFlyout();
        if (_sessions.Count > 0)
            TerminalWindow.Focus(_sessions[0]);
    }

    private void Box_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_hoverTimer.IsEnabled)
            return;
        _hoverStarted = DateTime.UtcNow;
        _hoverTimer.Start();
    }

    private void CheckHover()
    {
        GetCursorPos(out POINT p);

        if (!_flyout.IsOpen)
        {
            if (!Contains(BoxBounds(), p))
            {
                _hoverTimer.Stop();   // left before the delay was up
                return;
            }
            if (DateTime.UtcNow - _hoverStarted >= HoverOpenDelay)
                OpenFlyout();
            return;
        }

        // Open: stays while the mouse is anywhere over the box, the flyout, or between them.
        Taskbar.Rect box = BoxBounds(), fly = _flyout.Bounds;
        var both = new Taskbar.Rect
        {
            Left = Math.Min(box.Left, fly.Left),
            Top = Math.Min(box.Top, fly.Top),
            Right = Math.Max(box.Right, fly.Right),
            Bottom = Math.Max(box.Bottom, fly.Bottom),
        };
        if (Contains(both, p))
            _leftAt = null;
        else if (_leftAt == null)
            _leftAt = DateTime.UtcNow;
        else if (DateTime.UtcNow - _leftAt >= HoverCloseDelay)
            CloseFlyout();
    }

    private void OpenFlyout()
    {
        // Only worth it with more than one session, and not over the right-click menu.
        if (_sessions.Count < 2 || _menuOpen || !IsVisible || Taskbar.Find() is not Taskbar.Info tb)
        {
            _hoverTimer.Stop();
            return;
        }
        _leftAt = null;
        _flyout.Open(_sessions, DateTimeOffset.UtcNow, BoxBounds(), tb);
    }

    private void CloseFlyout()
    {
        _hoverTimer.Stop();
        _leftAt = null;
        if (_flyout.IsOpen)
            _flyout.Dismiss();
    }

    private Taskbar.Rect BoxBounds()
    {
        GetWindowRect(_hwnd, out Taskbar.Rect r);
        return r;
    }

    private static bool Contains(Taskbar.Rect r, POINT p) =>
        p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    // ---- Right-click menu ----

    // The box never takes focus, and a menu opened from an app without focus doesn't hear
    // about clicks elsewhere, so it would stay open. So just before the menu opens, give the
    // box focus (Windows allows it because the user has just clicked us). A click anywhere
    // else then takes focus away and WPF closes the menu, and Esc works too.
    // This runs before the menu exists; focusing after it opens would close it straight away.
    private void Box_ContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        _menuOpen = true;
        CloseFlyout();
        SetForegroundWindow(_hwnd);
    }

    private void Menu_Opened(object sender, RoutedEventArgs e) => _menuOpen = true;

    private void Menu_Closed(object sender, RoutedEventArgs e) => _menuOpen = false;

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        ExitRequested = true;
        Close();
    }

    // ---- Win32 ----

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WS_CHILD = 0x40000000;
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_ASYNCWINDOWPOS = 0x4000;

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild,
        uint thread, uint time);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(IntPtr hwnd, ref POINT point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Taskbar.Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module,
        WinEventProc proc, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
