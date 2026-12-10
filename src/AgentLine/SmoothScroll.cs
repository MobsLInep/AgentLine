using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace AgentLine;

/// <summary>
/// Mouse-wheel scrolling that glides the way Windows 11's own Settings app does.
///
/// Measured by recording every frame Windows showed while the owner scrolled Settings
/// (2026-12-10, 165 Hz screen, 100%): one notch moves the page ~280 px in ~235 ms, and the step
/// per frame shrinks evenly to nothing, i.e. a constant deceleration. More notches during a
/// glide make it go further at much the same speed, rather than kicking it again. Settings
/// was maximised then; in this smaller window 280 felt too far (owner), so a notch is 180.
///
/// The glide is moved frame by frame (CompositionTarget.Rendering), not by a WPF animation:
/// WPF works out an animation's position for the moment it ticks, but the frame reaches the
/// screen at the next display refresh, some variable time later, so a steady motion came out
/// in uneven 1-4-1-3 px steps. Here each frame's position is worked out for the refresh it
/// will be shown at (FrameClock), which made the steps even. Some frames still miss a refresh
/// (WPF redraws the window for every frame; Settings scrolls inside Windows' compositor), but
/// then the next one simply shows a bigger step along the same smooth path, as in Settings.
/// </summary>
internal sealed class SmoothScroll
{
    private const double NotchDistance = 180;   // DIPs per wheel notch (a delta of 120)
    private const double NotchDuration = 235;   // ms for one notch from rest
    // Constant slowing down, in DIPs per ms per ms, so that one notch takes NotchDuration.
    private const double Deceleration = 2 * NotchDistance / (NotchDuration * NotchDuration);

    private readonly ScrollViewer _viewer;
    private bool _running;
    private double _from;          // offset where the current stretch of the glide began
    private double _distance;      // how far it goes (negative = up)
    private double _speed;         // DIPs per ms at its start
    private double _duration;      // ms
    private double _startMs = double.NaN;   // FrameClock time it began; NaN until its first frame
    private bool _useRefresh;

    public SmoothScroll(ScrollViewer viewer)
    {
        _viewer = viewer;
        viewer.PreviewMouseWheel += OnWheel;
        viewer.PreviewMouseDown += (_, e) =>
        {
            if (IsInScrollBar(e.OriginalSource as DependencyObject))
                Stop();   // dragging or clicking the scroll bar takes over
        };
    }

    public void Stop()
    {
        if (!_running)
            return;
        CompositionTarget.Rendering -= OnFrame;
        _running = false;
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.StylusDevice != null || _viewer.ScrollableHeight <= 0)
            return;   // touch, or nothing to scroll: leave it to WPF
        e.Handled = true;   // don't let WPF jump as well

        if (!_running)
            _useRefresh = FrameClock.AppliesTo(_viewer);
        double now = FrameClock.NextFrameMs(_useRefresh);
        double position = _running ? PositionAt(now) : _viewer.VerticalOffset;
        double target = _running ? _from + _distance : _viewer.VerticalOffset;
        target = Math.Clamp(target - e.Delta / 120.0 * NotchDistance, 0, _viewer.ScrollableHeight);
        if (Math.Abs(target - position) < 0.5)
            return;   // already at the top or bottom

        // A new stretch from where the page is now to the new target, slowing down at the
        // same constant rate, so the speed it needs grows only with the square root of the
        // distance: a second notch mid-glide carries on at much the same speed.
        _from = position;
        _distance = target - position;
        _speed = Math.Sqrt(2 * Deceleration * Math.Abs(_distance));
        _duration = _speed / Deceleration;
        _startMs = double.NaN;
        if (!_running)
        {
            CompositionTarget.Rendering += OnFrame;
            _running = true;
        }
    }

    // Called by WPF before it draws each frame.
    private void OnFrame(object? sender, EventArgs e)
    {
        double now = FrameClock.NextFrameMs(_useRefresh);
        if (double.IsNaN(_startMs))
            _startMs = now - FrameClock.PeriodMs;   // the first frame already shows some movement
        _viewer.ScrollToVerticalOffset(PositionAt(now));
        if (now - _startMs >= _duration)
            Stop();
    }

    private static bool IsInScrollBar(DependencyObject? element)
    {
        for (; element != null; element = element is Visual ? VisualTreeHelper.GetParent(element) : null)
        {
            if (element is System.Windows.Controls.Primitives.ScrollBar)
                return true;
        }
        return false;
    }

    private double PositionAt(double ms)
    {
        if (double.IsNaN(_startMs))
            return _from;
        double t = Math.Clamp(ms - _startMs, 0, _duration);
        double travelled = _speed * t - Deceleration * t * t / 2;
        return _from + Math.Sign(_distance) * Math.Min(travelled, Math.Abs(_distance));
    }
}

/// <summary>
/// When the frame WPF is preparing now will be on screen: the next display refresh, from
/// Windows' compositor timing (DwmGetCompositionTimingInfo). Times are in ms on the
/// Stopwatch clock, which is the one Windows uses for that timing too.
/// </summary>
internal static class FrameClock
{
    private const int TimingInfoSize = 292;   // sizeof(DWM_TIMING_INFO)
    private static readonly byte[] TimingInfo = new byte[TimingInfoSize];

    // Length of one display refresh, from the last NextFrameMs call (60 Hz until then).
    public static double PeriodMs { get; private set; } = 1000.0 / 60;

    public static double NowMs => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    // The compositor's timing describes the main screen (on a second screen with another
    // refresh rate it would be wrong), so it's used only for windows on the main screen.
    public static bool AppliesTo(Visual visual)
    {
        if (PresentationSource.FromVisual(visual) is not HwndSource source)
            return false;
        IntPtr monitor = MonitorFromWindow(source.Handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) && (info.Flags & MonitorInfoPrimary) != 0;
    }

    public static double NextFrameMs(bool useRefresh)
    {
        long now = Stopwatch.GetTimestamp();
        if (!useRefresh)
            return now * 1000.0 / Stopwatch.Frequency;
        BitConverter.TryWriteBytes(TimingInfo.AsSpan(0, 4), (uint)TimingInfoSize);
        if (DwmGetCompositionTimingInfo(IntPtr.Zero, TimingInfo) != 0)
            return now * 1000.0 / Stopwatch.Frequency;
        long period = BitConverter.ToInt64(TimingInfo, 12);   // qpcRefreshPeriod
        long lastRefresh = BitConverter.ToInt64(TimingInfo, 28);   // qpcVBlank
        if (period <= 0)
            return now * 1000.0 / Stopwatch.Frequency;
        PeriodMs = period * 1000.0 / Stopwatch.Frequency;
        long next = lastRefresh + ((now - lastRefresh) / period + 1) * period;
        return next * 1000.0 / Stopwatch.Frequency;
    }

    private const uint MonitorDefaultToNearest = 2;
    private const int MonitorInfoPrimary = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public RectInt Monitor, Work;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectInt { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, byte[] info);
}
