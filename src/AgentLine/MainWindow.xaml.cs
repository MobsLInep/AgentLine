using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    private static readonly Brush WorkingBrush = Frozen("#d97757");
    private static readonly Brush NeedsYouBrush = Frozen("#e5a54b");
    private static readonly Brush IdleBrush = Frozen("#6b6a66");
    private static readonly Brush PrimaryTextBrush = Frozen("#e8e6e1");

    private IntPtr _hwnd;
    private readonly SessionStore _store = new();
    private bool _pulsing;
    private bool _hasSession;   // the box only shows while a Claude Code session is open
    private bool _menuOpen;   // while the right-click menu is open, don't push the box above it
    private int _ticks;
    private double _boxWidth = MinBoxWidth;
    private string _widthKey = "";   // which session and state the current width was worked out for

    // Once a second: re-place the box (the tray's width changes as icons come and go, and it's
    // the backup for staying on top), redraw so elapsed time ticks, and now and then re-scan.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    // The taskbar is itself a topmost window, so clicking it can cover the box. Windows calls
    // this whenever another window comes to the front, and we put the box back on top at once.
    // The delegate is kept in a field so the garbage collector doesn't free it while Windows
    // still holds a pointer to it.
    private readonly WinEventProc _foregroundChanged;
    private IntPtr _winEventHook;

    public MainWindow()
    {
        InitializeComponent();
        AlignBaseline(TimeText, ProjectText);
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
    }

    // Called once the native window exists, before it is shown.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // NOACTIVATE: clicking the box never steals focus from the app you're typing in.
        // TOOLWINDOW: keeps it out of Alt+Tab.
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
        if (_winEventHook != IntPtr.Zero)
            UnhookWinEvent(_winEventHook);
        _store.Dispose();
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
    }

    /// <summary>
    /// Fills in the box for the session it should show. Returns a key naming that session
    /// and its state, so the width can tell when what's shown has really changed.
    /// </summary>
    private string ShowCurrentSession()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        SessionState? session = SessionState.PickCurrent(_store.Sessions, now);

        // Sessions besides the one shown, as a "+2" on the right. They'll be listed in the flyout.
        int others = _store.Sessions.Count(s => s != session && !s.IsStale(now));
        OthersPanel.Visibility = others > 0 ? Visibility.Visible : Visibility.Collapsed;
        OthersText.Text = $"+{others}";

        _hasSession = session != null;
        if (session == null)
        {
            // No Claude Code session open: the box is hidden (see PlaceOnTaskbar).
            SetPulse(false);
            return "none";
        }

        DisplayState state = session.GetDisplayState(now);

        StateIcon.Fill = state switch
        {
            DisplayState.Working => WorkingBrush,
            DisplayState.NeedsYou => NeedsYouBrush,
            _ => IdleBrush,
        };
        SetPulse(state == DisplayState.NeedsYou);
        ActionText.Text = session.Action;
        // When it needs you, the action itself ("Needs permission") turns amber too.
        ActionText.Foreground = state == DisplayState.NeedsYou ? NeedsYouBrush : PrimaryTextBrush;

        // Working / needs you: time since the prompt, ticking.
        // Quiet: how long nothing has happened, so it's clear the line may be out of date.
        // Idle: how long ago it finished.
        string time = state switch
        {
            DisplayState.Working or DisplayState.NeedsYou =>
                FormatElapsed(now - (session.TurnStartedAt ?? now)),
            DisplayState.Quiet => "no update for " + FormatRough(session.SinceUpdate(now)),
            _ => session.SinceUpdate(now) < TimeSpan.FromMinutes(1)
                ? "Just now"
                : FormatRough(session.SinceUpdate(now)) + " ago",
        };
        ProjectText.Text = session.Project;
        // Sessions started before the hook knew about models have none until /model or a restart.
        string model = ModelName.Shorten(session.Model);
        ModelText.Text = model;
        ModelPanel.Visibility = model.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TimeText.Text = time;
        return $"{session.SessionId}|{state}";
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
            + NaturalWidth(StateIcon)
            + NaturalWidth(ProjectText) + NaturalWidth(ModelPanel) + NaturalWidth(TimeText)
            + NaturalWidth(OthersPanel);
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

    // How wide an element would like to be with unlimited room, margins included
    // (0 when it's collapsed). WPF measures it again with the real room when it lays out.
    /// <summary>
    /// Moves <paramref name="text"/> down (or up) so its baseline lines up with
    /// <paramref name="reference"/>'s. Needed when the two use different fonts: WPF places each
    /// TextBlock by its line box, and fonts put the baseline at different heights inside it
    /// (Segoe UI about 0.6 px lower than JetBrains Mono at 11 px). Both must be top-aligned.
    /// </summary>
    private static void AlignBaseline(TextBlock text, TextBlock reference)
    {
        static double Baseline(TextBlock t) => new FormattedText("0", CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch),
            t.FontSize, Brushes.Black, 1.0).Baseline;

        var m = text.Margin;
        text.Margin = new Thickness(m.Left, Baseline(reference) - Baseline(text), m.Right, m.Bottom);
    }

    private static double NaturalWidth(UIElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    /// <summary>Fades the logo in and out while a session needs you. Calm, about one beat a second.</summary>
    private void SetPulse(bool on)
    {
        if (on == _pulsing)
            return;   // don't restart the animation on every redraw
        _pulsing = on;

        if (on)
        {
            var fade = new DoubleAnimation(1.0, 0.35, TimeSpan.FromSeconds(0.9))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            StateIcon.BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            StateIcon.BeginAnimation(OpacityProperty, null);   // null removes the animation
        }
    }

    // Exact, for a running turn: "45s", "2m 04s", "1h 05m". The second unit is padded to
    // two digits so the text keeps its length while it ticks.
    private static string FormatElapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }

    // Rough, for things in the past: "12m", "3h", "2d". Doesn't tick every second.
    private static string FormatRough(TimeSpan t)
    {
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h";
        return $"{Math.Max(1, (int)t.TotalMinutes)}m";
    }

    /// <summary>
    /// Puts the box just left of the tray's ^ button, centred vertically on the taskbar.
    /// Works in physical pixels, because that's what the Win32 positions are in.
    /// </summary>
    private void PlaceOnTaskbar()
    {
        // Hidden while no Claude Code session is open, and while there's no taskbar to sit on
        // (e.g. while Explorer restarts).
        Taskbar.Info? found = Taskbar.Find();
        if (!_hasSession || found is not Taskbar.Info tb)
        {
            if (_menuOpen)
                Box.ContextMenu.IsOpen = false;
            Visibility = Visibility.Hidden;
            return;
        }
        Visibility = Visibility.Visible;

        int width = (int)Math.Round(_boxWidth * tb.Scale);
        int height = (int)Math.Round(BoxHeight * tb.Scale);
        int x = tb.Tray.Left - (int)Math.Round(GapToTray * tb.Scale) - width;
        int y = tb.Bounds.Top + (tb.Bounds.Height - height) / 2;

        if (_menuOpen)
            SetWindowPos(_hwnd, IntPtr.Zero, x, y, width, height, SWP_NOACTIVATE | SWP_NOZORDER);
        else
            SetWindowPos(_hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
    }

    private void OnForegroundChanged(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild,
        uint thread, uint time)
    {
        // Another app came to the front (our own windows are skipped), so the user has moved on.
        if (_menuOpen)
        {
            Box.ContextMenu.IsOpen = false;
            return;
        }
        BringToTop();
        // The taskbar can raise itself just after this event; do it once more when that's settled.
        Dispatcher.BeginInvoke(BringToTop, DispatcherPriority.Background);
    }

    // Top of the topmost windows, without moving, resizing or activating.
    private void BringToTop()
    {
        if (!_menuOpen)
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    // The box never takes focus, and a menu opened from an app without focus doesn't hear
    // about clicks elsewhere, so it would stay open. So just before the menu opens, give the
    // box focus (Windows allows it because the user has just clicked us). A click anywhere
    // else then takes focus away and WPF closes the menu, and Esc works too.
    // This runs before the menu exists; focusing after it opens would close it straight away.
    private void Box_ContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        _menuOpen = true;
        SetForegroundWindow(_hwnd);
    }

    private void Menu_Opened(object sender, RoutedEventArgs e) => _menuOpen = true;

    private void Menu_Closed(object sender, RoutedEventArgs e)
    {
        _menuOpen = false;
        BringToTop();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();   // frozen brushes are read-only and cheaper for WPF
        return brush;
    }

    // ---- Win32 ----

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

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

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module,
        WinEventProc proc, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
