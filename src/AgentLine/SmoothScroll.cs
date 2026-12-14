using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AgentLine;

/// <summary>
/// Mouse-wheel scrolling that glides the way Windows 11's own Settings app does.
///
/// Measured by recording every frame Windows showed while Settings was scrolled by hand
/// (2026-12-10, 165 Hz screen, 100%): one notch moves the page ~280 px in ~235 ms, and the step
/// per frame shrinks evenly to nothing, i.e. a constant deceleration. More notches during a
/// glide make it go further at much the same speed, rather than kicking it again. Settings
/// was maximised then; in this smaller window 280 felt too far, so a notch is 180.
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

        // An open dropdown holds the mouse capture, so the wheel reaches us even from outside
        // it. Its list is a separate pop-up window that doesn't move with the page, so
        // scrolling left the list floating away from its box. Over the list: do nothing (our
        // lists are short and never scroll). Anywhere else: close it, as a click would, and scroll.
        if (Mouse.Captured is ComboBox { IsDropDownOpen: true } combo)
        {
            bool overList = e.OriginalSource is Visual source
                && PresentationSource.FromVisual(source) != PresentationSource.FromVisual(_viewer);
            if (overList)
                return;
            combo.IsDropDownOpen = false;
        }

        double now = Now();
        double position = _running ? PositionAt(now) : _viewer.VerticalOffset;
        double target = _running ? _from + _distance : _viewer.VerticalOffset;
        GlideTo(position, target - e.Delta / 120.0 * NotchDistance);
    }

    /// <summary>
    /// Glides the page just far enough to show all of `element` (e.g. a card that is opening),
    /// at the same constant deceleration as the wheel. `growBy`: how much taller the element is
    /// about to get (the page grows with it, so the glide may go past today's end). Never
    /// pushes its top out of sight; does nothing if it will be fully shown anyway.
    /// </summary>
    public void Reveal(FrameworkElement element, double growBy = 0, double gap = 8)
    {
        double top = element.TranslatePoint(new Point(0, 0), _viewer).Y;   // in the visible area
        double below = top + element.ActualHeight + growBy + gap - _viewer.ViewportHeight;
        if (below <= 0.5)
            return;
        double by = Math.Min(below, Math.Max(0, top - gap));
        double position = _running ? PositionAt(Now()) : _viewer.VerticalOffset;
        GlideTo(position, position + by, extraRoom: growBy);
    }

    private double Now()
    {
        if (!_running)
            _useRefresh = FrameClock.AppliesTo(_viewer);
        return FrameClock.NextFrameMs(_useRefresh);
    }

    private void GlideTo(double position, double target, double extraRoom = 0)
    {
        target = Math.Clamp(target, 0, _viewer.ScrollableHeight + extraRoom);
        if (Math.Abs(target - position) < 0.5)
            return;   // already there (e.g. at the top or bottom)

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
