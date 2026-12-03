using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace AgentLine;

public partial class MainWindow : Window
{
    // Box size and gap to the tray, in DIPs. Converted to pixels with the taskbar's DPI scale.
    private const double BoxWidth = 240;
    private const double BoxHeight = 40;
    private const double GapToTray = 8;

    private static readonly Brush WorkingBrush = Frozen("#d97757");
    private static readonly Brush NeedsYouBrush = Frozen("#e5a54b");
    private static readonly Brush IdleBrush = Frozen("#6b6a66");

    private IntPtr _hwnd;

    // The taskbar is itself a topmost window, so clicking it can cover the box.
    // This timer puts the box back on top (and re-measures the tray, whose width
    // changes as icons come and go).
    private readonly DispatcherTimer _placementTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public MainWindow()
    {
        InitializeComponent();
        ShowSession(SessionState.LoadLatest());
        _placementTimer.Tick += (_, _) => PlaceOnTaskbar();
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
        _placementTimer.Start();
    }

    private void ShowSession(SessionState? session)
    {
        if (session == null)
        {
            StateDot.Fill = IdleBrush;
            ActionText.Text = "No sessions";
            DetailText.Text = "Claude Code";
            return;
        }

        StateDot.Fill = session.State switch
        {
            "working" => WorkingBrush,
            "needs_you" => NeedsYouBrush,
            _ => IdleBrush,
        };
        ActionText.Text = session.Action;

        // Elapsed time only means something while a turn is running.
        bool active = session.State is "working" or "needs_you";
        if (active && session.TurnStartedAt is DateTimeOffset started)
            DetailText.Text = $"{session.Project} · {FormatElapsed(DateTimeOffset.UtcNow - started)}";
        else
            DetailText.Text = session.Project;
    }

    private static string FormatElapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes}m";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds}s";
        return $"{t.Seconds}s";
    }

    /// <summary>
    /// Puts the box just left of the tray's ^ button, centred vertically on the taskbar.
    /// Works in physical pixels, because that's what the Win32 positions are in.
    /// </summary>
    private void PlaceOnTaskbar()
    {
        Taskbar.Info? found = Taskbar.Find();
        if (found is not Taskbar.Info tb)
        {
            Visibility = Visibility.Hidden;   // e.g. while Explorer restarts
            return;
        }
        Visibility = Visibility.Visible;

        int width = (int)Math.Round(BoxWidth * tb.Scale);
        int height = (int)Math.Round(BoxHeight * tb.Scale);
        int x = tb.Tray.Left - (int)Math.Round(GapToTray * tb.Scale) - width;
        int y = tb.Bounds.Top + (tb.Bounds.Height - height) / 2;

        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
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
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
