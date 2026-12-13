using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace AgentLine;

/// <summary>
/// The hover panel: the session the box shows, in full (SessionDetails), then every other
/// open session as a row, in the same order the box picks from (needs you, working, the rest).
/// Clicking either brings that session's window to the front. MainWindow decides when it
/// opens and closes.
/// </summary>
public partial class FlyoutWindow : Window
{
    // Sizes in DIPs, like the box.
    private const double FlyoutWidth = 360;
    private const double RowHeight = 40;
    private const double GapToTaskbar = 8;

    // Opening and closing, like Windows 11's own taskbar flyouts: the panel slides out of the
    // taskbar's side by a few DIPs while it fades in, and fades out when it closes. Curve and
    // times follow WinUI's popup motion (decelerate 0.1,0.9,0.2,1; quick fades).
    private const double SlideDistance = 12;
    private const double SlideMs = 300;
    private const double FadeInMs = 100;
    private const double FadeOutMs = 100;

    private readonly IntPtr _hwnd;
    private readonly TranslateTransform _slide = new();
    private Vector _slideFrom;              // where this slide starts, in DIPs
    private Vector _slideFull;              // where a fresh slide starts: towards the taskbar (set by Place)
    private double _fromOpacity;
    private bool _closing;                  // fading out; hidden at the end
    private bool _animating;
    private bool _useRefresh;
    private double _startMs = double.NaN;   // NaN until the first frame of a movement

    // Where it was opened, so it can be placed again when its height changes while open.
    private Taskbar.Rect _box;
    private Taskbar.Info? _tb;
    private int _height;   // the panel's height in pixels, as last placed

    /// <summary>Raised when the top block or a row is clicked, with its session.</summary>
    public event Action<SessionState>? SessionClicked;

    public FlyoutWindow()
    {
        InitializeComponent();
        // Create the native window now (still hidden), so it can be placed before it shows.
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        Panel.RenderTransform = _slide;
        Closed += (_, _) => StopAnimation();
        MakeClickable(DetailsHost, () => Details.Session);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Same as the box: never takes focus, not in Alt+Tab.
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
    }

    /// <summary>Shown and not on its way out.</summary>
    public bool IsOpen => IsVisible && !_closing;

    /// <summary>Fading out: still on screen, and Open brings it back from where it is.</summary>
    public bool IsClosing => IsVisible && _closing;

    /// <summary>
    /// The panel's bounds on screen, in pixels: the window without the see-through strip kept
    /// for the slide, which reaches into the taskbar and mustn't count as "over the flyout".
    /// </summary>
    public Taskbar.Rect Bounds
    {
        get
        {
            GetWindowRect(_hwnd, out Taskbar.Rect r);
            r.Left += _slideStrip.Left;
            r.Top += _slideStrip.Top;
            r.Right -= _slideStrip.Right;
            r.Bottom -= _slideStrip.Bottom;
            return r;
        }
    }

    // Which side of the window holds the slide's see-through strip, and how wide it is, in pixels.
    private (int Left, int Top, int Right, int Bottom) _slideStrip;

    /// <summary>
    /// Shows the flyout above the box, right edges lined up. Beside it, bottom edges lined up,
    /// when the taskbar is on the left or right of the screen.
    /// </summary>
    public void Open(IReadOnlyList<SessionState> sessions, DateTimeOffset now, Taskbar.Rect box, Taskbar.Info tb)
    {
        _box = box;
        _tb = tb;
        bool wasOpen = IsVisible;   // reopened while fading out: carry on from where it is
        Update(sessions, now);
        DetailsHost.Background = Brushes.Transparent;   // no hover left over from last time
        foreach (Border row in Rows.Children)
            row.Background = Brushes.Transparent;
        Place();

        if (wasOpen)
            _slideFrom = new Vector(_slide.X, _slide.Y);   // no jump back to the start
        else
        {
            _slideFrom = _slideFull;
            Panel.Opacity = 0;   // the first frame drawn must not show it whole
        }
        StartAnimation(closing: false);
        Show();   // ShowActivated=False, so it shows without taking focus
    }

    // How tall the panel needs to be at this width, in pixels.
    private int MeasureHeight(Taskbar.Info tb)
    {
        Thickness margin = Panel.Margin;
        Panel.Margin = new Thickness(0);   // the slide's room is added in Place
        Panel.Measure(new Size(FlyoutWidth, double.PositiveInfinity));
        Panel.Margin = margin;
        return (int)Math.Ceiling(Panel.DesiredSize.Height * tb.Scale);
    }

    /// <summary>
    /// Sizes and places the window for the panel's current content, next to the box it was
    /// opened from. Also used while open, when the content grows or shrinks (a session comes or
    /// goes, the action wraps onto another line).
    /// </summary>
    private void Place()
    {
        if (_tb is not Taskbar.Info tb)
            return;
        Taskbar.Rect box = _box;
        int width = (int)Math.Round(FlyoutWidth * tb.Scale);
        int height = MeasureHeight(tb);
        _height = height;
        int gap = (int)Math.Round(GapToTaskbar * tb.Scale);
        // Above the taskbar, or below it if the taskbar is at the top of its screen. On a
        // left or right taskbar, beside it. Kept on the taskbar's screen, not spilling onto
        // the one next to it.
        int x, y;
        if (tb.IsVertical)
        {
            x = tb.Bounds.Right + gap;
            if (x + width > tb.Monitor.Right)
                x = tb.Bounds.Left - gap - width;   // taskbar on the right
            y = Math.Max(tb.Monitor.Top, box.Bottom - height);
        }
        else
        {
            x = Math.Max(tb.Monitor.Left, box.Right - width);
            y = tb.Bounds.Top - gap - height;
            if (y < tb.Monitor.Top)
                y = tb.Bounds.Bottom + gap;
        }

        // The window reaches SlideDistance further towards the taskbar than the panel, so the
        // panel can slide out from there without being cut off by the window's edge. That
        // strip is see-through, and Windows lets clicks through see-through parts of a
        // layered window (AllowsTransparency), so it doesn't block the taskbar under it.
        int slide = (int)Math.Round(SlideDistance * tb.Scale);
        if (tb.IsVertical && x > tb.Bounds.Left)   // taskbar on the left: slides in from the left
        {
            x -= slide;
            Panel.Margin = new Thickness(SlideDistance, 0, 0, 0);
            _slideStrip = (slide, 0, 0, 0);
            _slideFull = new Vector(-SlideDistance, 0);
        }
        else if (tb.IsVertical)                    // on the right: from the right
        {
            Panel.Margin = new Thickness(0, 0, SlideDistance, 0);
            _slideStrip = (0, 0, slide, 0);
            _slideFull = new Vector(SlideDistance, 0);
        }
        else if (y < tb.Bounds.Top)                // above the taskbar: rises from below
        {
            Panel.Margin = new Thickness(0, 0, 0, SlideDistance);
            _slideStrip = (0, 0, 0, slide);
            _slideFull = new Vector(0, SlideDistance);
        }
        else                                       // below a top taskbar: drops from above
        {
            y -= slide;
            Panel.Margin = new Thickness(0, SlideDistance, 0, 0);
            _slideStrip = (0, slide, 0, 0);
            _slideFull = new Vector(0, -SlideDistance);
        }
        if (tb.IsVertical)
            width += slide;
        else
            height += slide;

        // Twice on purpose: if the flyout was last on a screen with a different DPI, moving it
        // makes WPF rescale it to that screen's DPI and pick its own size. The second call
        // then sets the exact size, now that it's on the right screen.
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
    }

    /// <summary>Fades the flyout out, then hides it. The window itself stays, ready for next time.</summary>
    public void Dismiss()
    {
        if (!IsVisible || _closing)
            return;
        StartAnimation(closing: true);
    }

    private void FinishClosing()
    {
        Hide();
        Details.StopPulse();
        foreach (Border row in Rows.Children)
            ((SessionRow)row.Child).StopPulse();
    }

    // ---- Opening and closing motion ----
    // Moved frame by frame for the display refresh each frame will be shown at (FrameClock),
    // as SmoothScroll and SmoothExpander do: WPF's own animations work out a position when
    // WPF ticks, not for when the frame is shown, which came out uneven when recorded.

    private void StartAnimation(bool closing)
    {
        _closing = closing;
        _fromOpacity = Panel.Opacity;
        _startMs = double.NaN;
        if (!_animating)
        {
            _useRefresh = FrameClock.AppliesTo(Panel);
            CompositionTarget.Rendering += OnFrame;
            _animating = true;
        }
        // The first step now, so the first frame drawn already shows it (a fade-out would
        // otherwise wait for WPF's slower idle pace to start).
        OnFrame(null, EventArgs.Empty);
    }

    private void StopAnimation()
    {
        if (!_animating)
            return;
        CompositionTarget.Rendering -= OnFrame;
        _animating = false;
    }

    // Called by WPF before it draws each frame.
    private void OnFrame(object? sender, EventArgs e)
    {
        double now = FrameClock.NextFrameMs(_useRefresh);
        if (double.IsNaN(_startMs))
            _startMs = now - FrameClock.PeriodMs;   // the first frame already shows some movement
        double elapsed = now - _startMs;

        if (_closing)
        {
            double t = Math.Clamp(elapsed / FadeOutMs, 0, 1);
            Panel.Opacity = _fromOpacity * (1 - t);
            if (t >= 1)
            {
                StopAnimation();
                _closing = false;
                FinishClosing();
            }
            return;
        }

        Panel.Opacity = _fromOpacity + (1 - _fromOpacity) * Math.Clamp(elapsed / FadeInMs, 0, 1);
        double p = SmoothExpander.KeySpline(0.1, 0.9, 0.2, 1, elapsed / SlideMs);
        _slide.X = _slideFrom.X * (1 - p);
        _slide.Y = _slideFrom.Y * (1 - p);
        if (elapsed >= Math.Max(SlideMs, FadeInMs))
            StopAnimation();
    }

    /// <summary>
    /// Redraws the panel: the first session in full at the top, the rest as rows below. Reuses
    /// the rows there are so hover and pulse don't restart. Resizes the window if open and the
    /// content's height changed. Needs at least one session.
    /// </summary>
    public void Update(IReadOnlyList<SessionState> sessions, DateTimeOffset now)
    {
        if (sessions.Count == 0)
            return;
        Details.Show(sessions[0], now);

        int others = sessions.Count - 1;
        Divider.Visibility = others > 0 ? Visibility.Visible : Visibility.Collapsed;
        while (Rows.Children.Count > others)
            Rows.Children.RemoveAt(Rows.Children.Count - 1);
        while (Rows.Children.Count < others)
            Rows.Children.Add(MakeRow());
        for (int i = 0; i < others; i++)
            ((SessionRow)((Border)Rows.Children[i]).Child).Show(sessions[i + 1], now);

        if (IsVisible && _tb is Taskbar.Info tb && MeasureHeight(tb) != _height)
            Place();
    }

    private Border MakeRow()
    {
        var content = new SessionRow();
        var row = new Border
        {
            Child = content,
            Height = RowHeight,
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(4),
        };
        MakeClickable(row, () => content.Session);
        return row;
    }

    // Hover colour and click for the top block and each row. Transparent, not null: WPF only
    // sees the mouse over parts that are painted.
    private void MakeClickable(Border target, Func<SessionState?> session)
    {
        target.Background = Brushes.Transparent;
        // The hover colour by name, from the light or dark palette (see Theme).
        target.MouseEnter += (_, _) => target.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        target.MouseLeave += (_, _) => target.Background = Brushes.Transparent;
        target.MouseLeftButtonUp += (_, e) =>
        {
            if (session() is SessionState s)
                SessionClicked?.Invoke(s);
            e.Handled = true;
        };
    }

    // ---- Win32 ----

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Taskbar.Rect rect);
}
