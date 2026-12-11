using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace AgentLine;

/// <summary>
/// The hover flyout: every open session as a row, in the same order the box picks from
/// (needs you, working, the rest). Clicking a row brings that session's window to the front.
/// MainWindow decides when it opens and closes.
/// </summary>
public partial class FlyoutWindow : Window
{
    // Sizes in DIPs, like the box.
    private const double FlyoutWidth = 300;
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
    private Vector _slideFrom;              // where the panel starts, in DIPs (towards the taskbar)
    private double _fromOpacity;
    private bool _closing;                  // fading out; hidden at the end
    private bool _animating;
    private bool _useRefresh;
    private double _startMs = double.NaN;   // NaN until the first frame of a movement

    /// <summary>Raised when a row is clicked, with that row's session.</summary>
    public event Action<SessionState>? SessionClicked;

    public FlyoutWindow()
    {
        InitializeComponent();
        // Create the native window now (still hidden), so it can be placed before it shows.
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        Panel.RenderTransform = _slide;
        Closed += (_, _) => StopAnimation();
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
        Update(sessions, now);
        foreach (Border row in Rows.Children)
            row.Background = Brushes.Transparent;   // no hover left over from last time

        // How tall the rows need to be, then convert to pixels for Win32.
        Panel.Margin = new Thickness(0);   // the slide's room is added below, once placed
        Panel.Measure(new Size(FlyoutWidth, double.PositiveInfinity));
        int width = (int)Math.Round(FlyoutWidth * tb.Scale);
        int height = (int)Math.Ceiling(Panel.DesiredSize.Height * tb.Scale);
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
        bool wasOpen = IsVisible;   // reopened while fading out: carry on from where it is
        if (tb.IsVertical && x > tb.Bounds.Left)   // taskbar on the left: slides in from the left
        {
            x -= slide;
            Panel.Margin = new Thickness(SlideDistance, 0, 0, 0);
            _slideStrip = (slide, 0, 0, 0);
            _slideFrom = new Vector(-SlideDistance, 0);
        }
        else if (tb.IsVertical)                    // on the right: from the right
        {
            Panel.Margin = new Thickness(0, 0, SlideDistance, 0);
            _slideStrip = (0, 0, slide, 0);
            _slideFrom = new Vector(SlideDistance, 0);
        }
        else if (y < tb.Bounds.Top)                // above the taskbar: rises from below
        {
            Panel.Margin = new Thickness(0, 0, 0, SlideDistance);
            _slideStrip = (0, 0, 0, slide);
            _slideFrom = new Vector(0, SlideDistance);
        }
        else                                       // below a top taskbar: drops from above
        {
            y -= slide;
            Panel.Margin = new Thickness(0, SlideDistance, 0, 0);
            _slideStrip = (0, slide, 0, 0);
            _slideFrom = new Vector(0, -SlideDistance);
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

        if (wasOpen)
            _slideFrom = new Vector(_slide.X, _slide.Y);   // no jump back to the start
        else
            Panel.Opacity = 0;   // the first frame drawn must not show it whole
        StartAnimation(closing: false);
        Show();   // ShowActivated=False, so it shows without taking focus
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

    /// <summary>Redraws the rows, reusing the ones there are so hover and pulse don't restart.</summary>
    public void Update(IReadOnlyList<SessionState> sessions, DateTimeOffset now)
    {
        while (Rows.Children.Count > sessions.Count)
            Rows.Children.RemoveAt(Rows.Children.Count - 1);
        while (Rows.Children.Count < sessions.Count)
            Rows.Children.Add(MakeRow());

        for (int i = 0; i < sessions.Count; i++)
            ((SessionRow)((Border)Rows.Children[i]).Child).Show(sessions[i], now);
    }

    private Border MakeRow()
    {
        var content = new SessionRow();
        // Transparent, not null: WPF only sees the mouse over parts that are painted.
        var row = new Border
        {
            Child = content,
            Height = RowHeight,
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
        };
        // The hover colour by name, from the light or dark palette (see Theme).
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (content.Session != null)
                SessionClicked?.Invoke(content.Session);
            e.Handled = true;
        };
        return row;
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
