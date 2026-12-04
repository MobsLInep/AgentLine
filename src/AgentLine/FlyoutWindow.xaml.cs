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

    private static readonly Brush HoverBrush = Frozen("#30302e");

    private readonly IntPtr _hwnd;

    /// <summary>Raised when a row is clicked, with that row's session.</summary>
    public event Action<SessionState>? SessionClicked;

    public FlyoutWindow()
    {
        InitializeComponent();
        // Create the native window now (still hidden), so it can be placed before it shows.
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Same as the box: never takes focus, not in Alt+Tab.
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
    }

    public bool IsOpen => IsVisible;

    /// <summary>The flyout's bounds on screen, in pixels.</summary>
    public Taskbar.Rect Bounds
    {
        get
        {
            GetWindowRect(_hwnd, out Taskbar.Rect r);
            return r;
        }
    }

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

        // Twice on purpose: if the flyout was last on a screen with a different DPI, moving it
        // makes WPF rescale it to that screen's DPI and pick its own size. The second call
        // then sets the exact size, now that it's on the right screen.
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
        Show();   // ShowActivated=False, so it shows without taking focus
    }

    /// <summary>Hides the flyout. The window itself stays, ready for next time.</summary>
    public void Dismiss()
    {
        Hide();
        foreach (Border row in Rows.Children)
            ((SessionRow)row.Child).StopPulse();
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
        row.MouseEnter += (_, _) => row.Background = HoverBrush;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (content.Session != null)
                SessionClicked?.Invoke(content.Session);
            e.Handled = true;
        };
        return row;
    }

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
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
