using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AgentLine;

/// <summary>
/// The hover panel (FlyoutWindow on Windows), opened from the panel widget or the tray icon: a
/// borderless window that stays on top, by the pointer (above it when the pointer is low on the
/// screen, below it when high) and kept on screen. At the top, the session the widget shows, in
/// full; below a divider, the other sessions as rows, in the widget's order. Resting the pointer
/// on a row for 300 ms opens it to the same details. Clicking the top block or a row brings that
/// session's window to the front, and the panel stays open. It closes on Esc and when it loses
/// focus; after a click it has handed the focus to the session's window itself, so then it
/// closes once the pointer has been away from it for a moment instead. A right-click anywhere in
/// it opens the app's menu, as a right-click on the Windows widget does.
/// </summary>
public sealed class FlyoutWindow : Window
{
    private const double FlyoutWidth = 360;
    private const double Gap = 8;
    private static readonly TimeSpan RowOpenDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan AwayBeforeClosing = TimeSpan.FromSeconds(1.5);

    private readonly Action<SessionState> _onClick;
    private readonly DispatcherTimer _rowTimer = new() { Interval = RowOpenDelay };
    private readonly DispatcherTimer _awayTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string? _openRow;      // session id of the row opened by resting on it
    private string? _pendingRow;   // the row the pointer rests on, opening when the timer fires
    private bool _handedFocusAway; // a click gave the focus to a session's window
    private DateTimeOffset _awaySince = DateTimeOffset.MaxValue;
    private List<SessionState> _sessions = new();

    private bool _menuOpen;

    public FlyoutWindow(Action<SessionState> onClick, Func<ContextMenu> menu)
    {
        _onClick = onClick;
        // Built afresh as it opens, so its ticks are current.
        ContextRequested += (_, e) =>
        {
            ContextMenu m = menu();
            m.Opened += (_, _) => _menuOpen = true;
            m.Closed += (_, _) =>
            {
                _menuOpen = false;
                Activate();
            };
            ContextMenu = m;
            m.Open(this);
            e.Handled = true;
        };
        Title = "AgentLine sessions";
        Width = FlyoutWidth;
        SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        _rowTimer.Tick += (_, _) =>
        {
            _rowTimer.Stop();
            _openRow = _pendingRow;
            Rebuild(DateTimeOffset.UtcNow);
        };
        _awayTimer.Tick += (_, _) => CheckPointerAway();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
        Activated += (_, _) => _handedFocusAway = false;
        Deactivated += (_, _) =>
        {
            if (!_handedFocusAway && !_menuOpen)
                Close();
        };
        Closed += (_, _) =>
        {
            _rowTimer.Stop();
            _awayTimer.Stop();
        };
    }

    /// <summary>Shows the sessions (in the widget's order); called again on every change and tick.</summary>
    public void Update(List<SessionState> sessions, DateTimeOffset now)
    {
        _sessions = sessions;
        if (sessions.Count == 0)
        {
            Close();   // the last session ended
            return;
        }
        Rebuild(now);
    }

    /// <summary>Opens by the pointer (or the given point), on the screen it's on, and takes the focus.</summary>
    public void ShowNear((int X, int Y)? pointer)
    {
        Rebuild(DateTimeOffset.UtcNow);
        Opacity = 0;   // placed first, then shown, so it doesn't appear in a corner
        Show();
        Dispatcher.UIThread.Post(() =>
        {
            Place(pointer);
            Opacity = 1;
            Activate();
            // Window managers can refuse an app focusing its own new window; asking as a pager
            // does (source 2) is honoured, so Esc and clicking elsewhere work at once.
            if (TryGetPlatformHandle()?.Handle is IntPtr handle && handle != IntPtr.Zero)
                new X11Windows().Activate((ulong)handle);
        }, DispatcherPriority.Loaded);
    }

    private void Place((int X, int Y)? pointer)
    {
        Screen? screen = pointer is { } p ? Screens.ScreenFromPoint(new PixelPoint(p.X, p.Y)) : null;
        screen ??= Screens.Primary;
        if (screen == null)
            return;
        PixelRect area = screen.WorkingArea;
        double scale = screen.Scaling;
        int width = (int)Math.Ceiling(Bounds.Width * scale);
        int height = (int)Math.Ceiling(Bounds.Height * scale);
        int gap = (int)(Gap * scale);
        (int x, int y) = pointer ?? (area.Right - width - gap, area.Bottom - height - gap);
        int left = Math.Clamp(x - width / 2, area.X + gap, Math.Max(area.X + gap, area.Right - width - gap));
        // Low on the screen (a bottom panel): above the pointer; high (a top panel): below it.
        int top = y > area.Y + area.Height / 2 ? y - height - gap : y + gap;
        top = Math.Clamp(top, area.Y + gap, Math.Max(area.Y + gap, area.Bottom - height - gap));
        Position = new PixelPoint(left, top);
    }

    private void Rebuild(DateTimeOffset now)
    {
        if (_sessions.Count == 0)
            return;
        Palette palette = Palette.Current;
        SessionState top = _sessions[0];

        var stack = new StackPanel();
        Border details = Clickable(palette, Views.Details(palette, top, now), top, restingKey: "RaisedBrush", padding: new Thickness(8));
        stack.Children.Add(details);

        if (_sessions.Count > 1)
        {
            stack.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 4), Background = Views.Brush(palette, "DividerBrush") });
            var rows = new StackPanel();
            rows.PointerExited += (_, _) =>
            {
                _rowTimer.Stop();
                _pendingRow = null;
                if (_openRow != null)
                {
                    _openRow = null;
                    Rebuild(DateTimeOffset.UtcNow);
                }
            };
            bool firstRow = true;
            foreach (SessionState s in _sessions.Skip(1))
            {
                if (!firstRow)
                    rows.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 4), Background = Views.Brush(palette, "DividerBrush") });
                firstRow = false;
                bool open = string.Equals(s.SessionId, _openRow, StringComparison.Ordinal);
                Control content = open ? Views.Details(palette, s, now) : Views.Compact(palette, s, now);
                Border row = Clickable(palette, content, s, restingKey: null,
                    padding: open ? new Thickness(8) : new Thickness(8, 0));
                if (!open)
                    row.Height = 40;
                string id = s.SessionId;
                row.PointerEntered += (_, _) =>
                {
                    if (id == _openRow) return;
                    _pendingRow = id;
                    _rowTimer.Stop();
                    _rowTimer.Start();
                };
                rows.Children.Add(row);
            }
            stack.Children.Add(rows);
        }

        Content = new Border
        {
            Background = Views.Brush(palette, "BoxBrush"),
            BorderBrush = Views.Brush(palette, "DividerBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4),
            Child = stack,
        };
    }

    // A block that shows the hover colour under the pointer and brings its session up on a click.
    private Border Clickable(Palette palette, Control content, SessionState s, string? restingKey, Thickness padding)
    {
        IBrush resting = restingKey != null ? Views.Brush(palette, restingKey) : Brushes.Transparent;
        var border = new Border
        {
            Child = content,
            Padding = padding,
            CornerRadius = new CornerRadius(4),
            Background = resting,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        border.PointerEntered += (_, _) => border.Background = Views.Brush(palette, "HoverBrush");
        border.PointerExited += (_, _) => border.Background = resting;
        border.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left)
                return;
            _handedFocusAway = true;
            _awaySince = DateTimeOffset.MaxValue;
            _awayTimer.Start();
            _onClick(s);
        };
        return border;
    }

    // After a click: close once the pointer has been off the panel for AwayBeforeClosing.
    private void CheckPointerAway()
    {
        if (!_handedFocusAway)
        {
            _awayTimer.Stop();
            return;
        }
        var pointer = X11Windows.Pointer();
        var rect = new PixelRect(Position, PixelSize.FromSize(Bounds.Size, RenderScaling));
        bool inside = pointer is { } p && rect.Contains(new PixelPoint(p.X, p.Y));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (inside)
            _awaySince = DateTimeOffset.MaxValue;
        else if (_awaySince == DateTimeOffset.MaxValue)
            _awaySince = now;
        else if (now - _awaySince > AwayBeforeClosing)
            Close();
    }
}
