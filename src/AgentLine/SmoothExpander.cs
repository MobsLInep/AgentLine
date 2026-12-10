using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AgentLine;

/// <summary>
/// Makes a WPF-UI CardExpander open and close as evenly as Windows' own expanders.
///
/// WPF-UI's template already uses WinUI's exact motion (checked against microsoft-ui-xaml's
/// Expander.xaml): opening slides the content down from behind the header in 333 ms
/// (KeySpline 0,0,0,1), closing slides it back up in 167 ms (KeySpline 1,1,0,1), and the
/// chevron turns 180 degrees in 167 ms. But those run on WPF's animation clock, which works out
/// a position when WPF ticks rather than for when the frame is shown, so the steps came out
/// uneven (recorded: 42, 51, 18, 41, 22 px; and the first frame of opening was already 40% of
/// the way). Here the same curves are applied frame by frame for the display refresh each
/// frame is shown at (FrameClock), as SmoothScroll does for the wheel.
///
/// Only the movement is taken over: the template's own storyboards still show and hide the
/// content (Visibility) and change the header's corners. Setting RenderTransform here replaces
/// the template's (a value set on the element beats one from its template), so the template's
/// slide no longer moves anything; the chevron's storyboard is cleared each frame (OnFrame).
///
/// Scrolling (owner's choice, 2026-12-10): when a card opens and doesn't fit below, the page
/// glides up to show it (SmoothScroll.Reveal), along with the slide. Without this, WPF jumped
/// the page instead, but only sometimes: a control that gets focus is scrolled into view, and
/// a click focuses the card's header button, which in WPF-UI's template also spans the
/// content; by the time WPF scrolled, the card had grown, so the whole card jumped into view,
/// and only when the click moved focus to it. That request is ignored for mouse clicks; for
/// keyboard focus (Tab) WPF still brings the card into view, so it stays reachable.
///
/// Making way (owner's request, beyond Windows, whose expanders also jump the page below):
/// the template shows the content at once at full height and hides it 200 ms into closing,
/// so the cards below jumped down on opening and up after closing. The box holding the
/// content (the template's clipping Grid) now gets a bottom margin equal to the slide's
/// offset: a negative margin takes that much off the room it asks for, so the cards below
/// move with the edge of the sliding content, both ways.
/// </summary>
internal sealed class SmoothExpander
{
    private const double OpenMs = 333, CloseMs = 167, ChevronMs = 167;

    private readonly Border _content;   // WPF-UI's "ContentPresenterBorder"
    private readonly FrameworkElement? _holder;   // its clipping parent, which takes up the room
    private readonly TranslateTransform _slide = new();
    private readonly RotateTransform? _chevronTurn;   // null if the chevron wasn't found
    private bool _opening;
    private double _fromY, _fromAngle;
    private double _startMs = double.NaN;   // NaN until the first frame of a movement
    private bool _running;
    private bool _useRefresh;
    private readonly Wpf.Ui.Controls.CardExpander _expander;
    private readonly SmoothScroll? _scroll;   // the page's scrolling, to reveal an opened card

    // Hooks up `expander` if its template has the parts this relies on; otherwise leaves it to
    // WPF-UI's own animation (e.g. after a WPF-UI update renames them).
    public static void Attach(Wpf.Ui.Controls.CardExpander expander, SmoothScroll? scroll)
    {
        bool attached = false;
        expander.Loaded += (_, _) =>   // Loaded can come again (e.g. after a theme change)
        {
            if (attached)
                return;
            attached = true;
            expander.ApplyTemplate();
            if (expander.Template.FindName("ContentPresenterBorder", expander) is Border content)
                _ = new SmoothExpander(expander, content, scroll);
        };
    }

    private SmoothExpander(Wpf.Ui.Controls.CardExpander expander, Border content, SmoothScroll? scroll)
    {
        _expander = expander;
        _scroll = scroll;
        _content = content;
        expander.RequestBringIntoView += (_, e) =>
        {
            if (InputManager.Current.MostRecentInputDevice is MouseDevice)
                e.Handled = true;   // a click focused the header: Reveal scrolls instead
        };
        _content.RenderTransform = _slide;
        _holder = VisualTreeHelper.GetParent(content) as FrameworkElement;
        if (FindByName(expander, "ChevronGrid") is FrameworkElement chevron)
        {
            _chevronTurn = new RotateTransform(expander.IsExpanded ? 180 : 0);
            chevron.RenderTransform = _chevronTurn;
        }
        expander.Expanded += (_, _) => Start(opening: true);
        expander.Collapsed += (_, _) => Start(opening: false);
        expander.Unloaded += (_, _) => Stop();
    }

    private void Start(bool opening)
    {
        if (!_running && opening)
            SetSlide(-100_000);   // out of sight, taking no room, until its height is known
        _opening = opening;
        _fromY = _slide.Y;
        _fromAngle = _chevronTurn?.Angle ?? 0;
        _startMs = double.NaN;
        if (!_running)
        {
            _useRefresh = FrameClock.AppliesTo(_content);
            CompositionTarget.Rendering += OnFrame;
            _running = true;
        }
        // Take the first step now: with nothing changed on screen, WPF's next frame comes at
        // its slow idle pace (recorded: closing started ~60 ms late). Opening can't, as the
        // content's height is only known after the next layout.
        OnFrame(null, EventArgs.Empty);
    }

    private void Stop()
    {
        if (!_running)
            return;
        CompositionTarget.Rendering -= OnFrame;
        _running = false;
    }

    // Called by WPF before it draws each frame.
    private void OnFrame(object? sender, EventArgs e)
    {
        // Its natural height (the margin in SetSlide stretches its laid-out box, so not that).
        double height = _content.DesiredSize.Height;
        if (height <= 0)
        {
            if (_opening)
                return;   // just made visible: its height comes with the next layout
            Stop();       // already hidden
            return;
        }

        double now = FrameClock.NextFrameMs(_useRefresh);
        if (double.IsNaN(_startMs))
        {
            _startMs = now - FrameClock.PeriodMs;   // the first frame already shows some movement
            if (_opening && _fromY < -height)
                _fromY = -height;   // starts just above, hidden behind the header
            if (_opening)
                _scroll?.Reveal(_expander, growBy: -_fromY);   // it will grow by what's hidden
        }
        double elapsed = now - _startMs;

        double slideMs = _opening ? OpenMs : CloseMs;
        double p = _opening ? KeySpline(0, 0, 0, 1, elapsed / slideMs) : KeySpline(1, 1, 0, 1, elapsed / slideMs);
        double toY = _opening ? 0 : -height;
        SetSlide(_fromY + (toY - _fromY) * p);

        if (_chevronTurn != null)
        {
            // The template's own chevron storyboard targets this transform too (through the
            // RenderTransform path), and an animation beats a set value: drop it.
            if (_chevronTurn.HasAnimatedProperties)
                _chevronTurn.BeginAnimation(RotateTransform.AngleProperty, null);
            double toAngle = _opening ? 180 : 0;
            _chevronTurn.Angle = _fromAngle + (toAngle - _fromAngle) * Math.Clamp(elapsed / ChevronMs, 0, 1);
        }

        if (elapsed >= Math.Max(slideMs, ChevronMs))
            Stop();
    }

    // Moves the content up by -y (0 = fully shown) and takes as much off the room it uses,
    // so what's below follows its edge. The clipping box keeps its full height, as its content
    // is measured whole, which is how the height is known before it is shown.
    private void SetSlide(double y)
    {
        _slide.Y = y;
        if (_holder != null)
            _holder.Margin = new Thickness(0, 0, 0, y);
    }

    // The easing XAML's KeySpline describes: a cubic Bezier from (0,0) to (1,1) with control
    // points (x1,y1) and (x2,y2), read as progress y at time x. Found by halving the interval.
    private static double KeySpline(double x1, double y1, double x2, double y2, double t)
    {
        t = Math.Clamp(t, 0, 1);
        static double Bezier(double a, double b, double s) =>
            3 * (1 - s) * (1 - s) * s * a + 3 * (1 - s) * s * s * b + s * s * s;
        double lo = 0, hi = 1;
        for (int i = 0; i < 30; i++)
        {
            double mid = (lo + hi) / 2;
            if (Bezier(x1, x2, mid) < t)
                lo = mid;
            else
                hi = mid;
        }
        return Bezier(y1, y2, (lo + hi) / 2);
    }

    private static DependencyObject? FindByName(DependencyObject parent, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement { Name: var n } && n == name)
                return child;
            if (FindByName(child, name) is { } found)
                return found;
        }
        return null;
    }
}
