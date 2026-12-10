using System.Windows;
using System.Windows.Automation;

namespace AgentLine;

/// <summary>
/// Finds where the taskbar's own buttons (Start, Task View, Widgets, the app buttons) end, so the
/// box can stay clear of them: the taskbar doesn't know the box is there and won't make room.
///
/// Uses UI Automation, Windows' accessibility interface (what screen readers use): the taskbar
/// lists its buttons there with their positions. It reads positions only. The check runs every
/// couple of seconds on a background thread, never on the UI thread: the box is a child of the
/// taskbar and shares its input queue, so waiting on Explorer there could freeze both.
/// </summary>
public sealed class TaskbarRoom : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The free stretch for the box, in screen pixels along the taskbar: from where the app
    /// buttons end (<see cref="ButtonsEnd"/>) up to <see cref="Before"/>, the start of the
    /// Widgets button when it sits between them and the tray, or null when the tray is next.
    /// </summary>
    public sealed record Space(int ButtonsEnd, int? Before);

    // One measurement: for which taskbar, and the free stretch on it.
    private sealed record Result(IntPtr Taskbar, bool Vertical, Space Space);

    private readonly Timer _timer;
    private volatile Result? _latest;   // written by the background thread, read by the UI thread
    private AutomationElement? _frame;   // the taskbar's button container, found once and reused
    private IntPtr _frameTaskbar;
    private bool _disposed;

    public TaskbarRoom()
    {
        // A one-shot timer, re-armed after each check, so two checks never overlap.
        // A check takes about 20 ms, so running it all the time costs next to nothing.
        _timer = new Timer(_ => Check(), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// The free stretch before the tray (see <see cref="Space"/>): right edges on a horizontal
    /// taskbar, bottom edges on a vertical one. Null if not known (yet), and then the box
    /// assumes it has room.
    /// </summary>
    public Space? FreeSpace(Taskbar.Info tb)
    {
        Result? r = _latest;
        return r != null && r.Taskbar == tb.Handle && r.Vertical == tb.IsVertical ? r.Space : null;
    }

    private void Check()
    {
        try
        {
            _latest = Measure();
        }
        catch (Exception)
        {
            // Explorer restarting, a button vanishing mid-read, UI Automation timing out:
            // forget the container and find it again next time.
            _latest = null;
            _frame = null;
        }

        lock (_timer)
        {
            if (!_disposed)
                _timer.Change(Every, Timeout.InfiniteTimeSpan);
        }
    }

    private Result? Measure()
    {
        if (Taskbar.Find() is not Taskbar.Info tb)
            return null;

        // "TaskbarFrame" holds the taskbar's buttons, the tray's included.
        if (_frame == null || _frameTaskbar != tb.Handle)
        {
            _frame = AutomationElement.FromHandle(tb.Handle).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "TaskbarFrame"));
            _frameTaskbar = tb.Handle;
            if (_frame == null)
                return null;
        }

        // Ask for every button's class and position in one go (a cache request), instead of
        // one call into Explorer per value.
        var request = new CacheRequest();
        request.Add(AutomationElement.ClassNameProperty);
        request.Add(AutomationElement.AutomationIdProperty);
        request.Add(AutomationElement.BoundingRectangleProperty);
        AutomationElementCollection buttons;
        using (request.Activate())
            buttons = _frame.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);

        // The furthest edge of any button that starts before the tray. The tray's own icons
        // ("SystemTray.*") don't count. Positions are in screen pixels, as this app is DPI aware.
        int trayStart = tb.IsVertical ? tb.Tray.Top : tb.Tray.Left;
        int end = tb.IsVertical ? tb.Bounds.Top : tb.Bounds.Left;
        (int Start, int Stop)? widgets = null;
        foreach (AutomationElement button in buttons)
        {
            if (((string)button.GetCachedPropertyValue(AutomationElement.ClassNameProperty)).StartsWith("SystemTray."))
                continue;
            var r = (Rect)button.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty);
            if (r.IsEmpty || r.Width <= 0 || r.Height <= 0)
                continue;   // hidden buttons have no size
            double start = tb.IsVertical ? r.Top : r.Left;
            double stop = tb.IsVertical ? r.Bottom : r.Right;
            if (start >= trayStart)
                continue;
            if ((string)button.GetCachedPropertyValue(AutomationElement.AutomationIdProperty) == "WidgetsButton")
                widgets = ((int)Math.Floor(start), (int)Math.Ceiling(stop));
            else
                end = Math.Max(end, (int)Math.Ceiling(stop));
        }

        // The Widgets button (the weather) sits at the far end of the taskbar, next to the tray,
        // when the app buttons are left-aligned. Then the box goes between the app buttons and
        // it, rather than being squeezed out by it. Anywhere else it counts as a button.
        if (widgets is (int wStart, int wStop))
        {
            if (wStart >= end)
                return new Result(tb.Handle, tb.IsVertical, new Space(end, wStart));
            end = Math.Max(end, wStop);
        }
        return new Result(tb.Handle, tb.IsVertical, new Space(end, null));
    }

    public void Dispose()
    {
        lock (_timer)
        {
            _disposed = true;
            _timer.Dispose();
        }
    }
}
