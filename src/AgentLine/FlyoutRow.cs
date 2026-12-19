using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgentLine;

/// <summary>
/// One of the hover panel's rows below the divider. Normally a compact SessionRow (40 DIP);
/// when the mouse rests on it, it opens to show the same full details as the panel's top block
/// (SessionDetails), and closes again when the mouse leaves the rows (moving to another row
/// keeps it open until that one opens, then the two swap in one movement). The height
/// moves frame by frame on FrameClock, like the panel's own slide, while the compact and the
/// full view cross-fade. FlyoutWindow decides when a row opens.
/// </summary>
public sealed class FlyoutRow
{
    public const double CollapsedHeight = 40;
    private const double Padding = 8;      // left and right; the open details also get it top and bottom
    private const double OpenMs = 250;
    private const double CloseMs = 150;

    private readonly SessionRow _compact = new();
    private readonly SessionDetails _full = new();
    private readonly double _contentWidth;   // the width the details lay out in, for measuring them
    private double _from, _to;
    private double _openHeight = CollapsedHeight;   // as last measured
    private double _startMs = double.NaN;    // NaN until the first frame of a movement
    private double _durationMs;              // of the movement under way
    private bool _animating;
    private bool _useRefresh;

    /// <summary>The row itself: hover colour, clicks and the opening height apply to this.</summary>
    public Border Root { get; }

    /// <summary>
    /// What goes in the panel's list: a divider (see DividerAbove), then the row. The divider's
    /// strip counts as part of the row for hovering (FlyoutWindow checks Entry.IsMouseOver), so
    /// crossing it to the next row isn't "leaving the rows" and doesn't close the open one.
    /// </summary>
    public FrameworkElement Entry { get; }

    private readonly Border _divider;

    /// <summary>Open, or opening.</summary>
    public bool IsOpen { get; private set; }

    public SessionState? Session => _compact.Session;

    /// <param name="width">The row's width in DIPs (the panel's inner width).</param>
    public FlyoutRow(double width)
    {
        _contentWidth = width - 2 * Padding;
        // Both views sit in the same cell, top-aligned; the row's height and ClipToBounds decide
        // how much shows. The details stay laid out (just see-through) so they can be measured.
        _compact.Height = CollapsedHeight;
        _compact.MonospaceLineTwo();                       // line 2 as on the widget
        _compact.SetTextSizes(action: 14, lineTwo: 13);   // as the panel's top block (SessionDetails)
        _compact.PutLogoByAction();                        // so does its logo
        _compact.VerticalAlignment = VerticalAlignment.Top;
        _full.VerticalAlignment = VerticalAlignment.Top;
        _full.Margin = new Thickness(0, Padding, 0, Padding);
        _full.Opacity = 0;
        var cell = new Grid();
        cell.Children.Add(_compact);
        cell.Children.Add(_full);

        Root = new Border
        {
            Child = cell,
            Height = CollapsedHeight,
            Padding = new Thickness(Padding, 0, Padding, 0),
            CornerRadius = new CornerRadius(4),
            ClipToBounds = true,
        };

        // Like the divider under the panel's top block (FlyoutWindow.xaml).
        _divider = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
        _divider.SetResourceReference(Border.BackgroundProperty, "DividerBrush");
        var entry = new StackPanel { Background = Brushes.Transparent };   // painted, so it can be hovered
        entry.Children.Add(_divider);
        entry.Children.Add(Root);
        Entry = entry;
    }

    /// <summary>Whether a divider separates this row from the one above it (not for the first row).</summary>
    public bool DividerAbove
    {
        set => _divider.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>How much taller than a closed row it is right now (0 when closed).</summary>
    public double ExtraHeight => Root.Height - CollapsedHeight;

    /// <summary>How tall the row is when open, in DIPs.</summary>
    public double OpenHeight
    {
        get
        {
            _full.Measure(new Size(_contentWidth, double.PositiveInfinity));
            _openHeight = Math.Max(CollapsedHeight, _full.DesiredSize.Height);
            return _openHeight;
        }
    }

    public void Show(SessionState session, DateTimeOffset now)
    {
        // A different session in this place (the order changed): don't show it opened.
        if (IsOpen && _compact.Session?.SessionId != session.SessionId)
            Close(instantly: true);
        _compact.Show(session, now);
        _full.Show(session, now);
        // The action may have wrapped onto another line while open.
        if (IsOpen && !_animating)
            SetHeight(OpenHeight);
    }

    public void Open() => Move(open: true, instantly: false, OpenMs);

    public void Close(bool instantly = false) => Move(open: false, instantly, CloseMs);

    /// <summary>
    /// Closes at the same speed and curve as a row opens, for handing over to the row that's
    /// opening now: as one shrinks the other grows, so the panel's height barely changes and
    /// the rows above don't bob down and up again.
    /// </summary>
    public void CloseAlongside() => Move(open: false, instantly: false, OpenMs);

    public void StopPulse()
    {
        _compact.StopPulse();
        _full.StopPulse();
    }

    private void Move(bool open, bool instantly, double durationMs)
    {
        if (open == IsOpen && !instantly)
            return;
        IsOpen = open;
        _durationMs = durationMs;
        _from = Root.Height;
        _to = open ? OpenHeight : CollapsedHeight;
        _startMs = double.NaN;
        if (instantly)
        {
            Stop();
            SetHeight(_to);
            return;
        }
        if (!_animating)
        {
            _useRefresh = FrameClock.AppliesTo(Root);
            CompositionTarget.Rendering += OnFrame;
            _animating = true;
        }
        OnFrame(null, EventArgs.Empty);   // the first step now, so the first frame drawn shows it
    }

    private void Stop()
    {
        if (!_animating)
            return;
        CompositionTarget.Rendering -= OnFrame;
        _animating = false;
    }

    // Called by WPF before it draws each frame. Position for the refresh the frame will be shown
    // at (FrameClock), as the panel's slide and the settings cards do.
    private void OnFrame(object? sender, EventArgs e)
    {
        double now = FrameClock.NextFrameMs(_useRefresh);
        if (double.IsNaN(_startMs))
            _startMs = now - FrameClock.PeriodMs;   // the first frame already shows some movement
        double t = Math.Clamp((now - _startMs) / _durationMs, 0, 1);
        // Decelerating, like the panel's slide (WinUI's popup curve).
        double p = SmoothExpander.KeySpline(0.1, 0.9, 0.2, 1, t);
        SetHeight(_from + (_to - _from) * p);
        if (t >= 1)
            Stop();
    }

    // Sets the height and cross-fades the two views by how far open the row is.
    private void SetHeight(double height)
    {
        Root.Height = height;
        double open = _openHeight - CollapsedHeight;   // measured by Move or Show just before
        double f = open > 0 ? Math.Clamp((height - CollapsedHeight) / open, 0, 1) : 0;
        _full.Opacity = f;
        _compact.Opacity = 1 - f;
    }
}
