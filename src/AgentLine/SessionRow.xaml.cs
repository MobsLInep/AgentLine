using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AgentLine;

/// <summary>
/// Draws one session: the logo in the state colour, the action, and "project | model" with
/// the elapsed time. The box and the flyout rows are both made of this.
/// </summary>
public partial class SessionRow : UserControl
{
    private static readonly Brush WorkingBrush = Frozen("#d97757");
    private static readonly Brush NeedsYouBrush = Frozen("#e5a54b");
    private static readonly Brush IdleBrush = Frozen("#6b6a66");
    private static readonly Brush PrimaryTextBrush = Frozen("#e8e6e1");

    private bool _pulsing;

    /// <summary>The session shown, or null before the first Show.</summary>
    public SessionState? Session { get; private set; }

    public SessionRow()
    {
        InitializeComponent();
        AlignBaseline(TimeText, ProjectText);
    }

    /// <summary>
    /// Fills in the row for <paramref name="session"/>. Returns a key naming the session and
    /// its state, so the box can tell when what it shows has really changed.
    /// </summary>
    public string Show(SessionState session, DateTimeOffset now)
    {
        Session = session;
        DisplayState state = session.GetDisplayState(now);

        StateIcon.Fill = state switch
        {
            DisplayState.Working => WorkingBrush,
            DisplayState.NeedsYou => NeedsYouBrush,
            _ => IdleBrush,
        };
        SetPulse(state == DisplayState.NeedsYou);
        ActionText.Text = session.Action;
        // When it needs you, the action itself ("Needs permission") turns amber too.
        ActionText.Foreground = state == DisplayState.NeedsYou ? NeedsYouBrush : PrimaryTextBrush;

        // Working / needs you: time since the prompt, ticking.
        // Quiet: how long nothing has happened, so it's clear the line may be out of date.
        // Idle: how long ago it finished.
        string time = state switch
        {
            DisplayState.Working or DisplayState.NeedsYou =>
                FormatElapsed(now - (session.TurnStartedAt ?? now)),
            DisplayState.Quiet => "no update for " + FormatRough(session.SinceUpdate(now)),
            _ => session.SinceUpdate(now) < TimeSpan.FromMinutes(1)
                ? "Just now"
                : FormatRough(session.SinceUpdate(now)) + " ago",
        };
        ProjectText.Text = session.Project;
        // Sessions started before the hook knew about models have none until /model or a restart.
        string model = ModelName.Shorten(session.Model);
        ModelText.Text = model;
        ModelPanel.Visibility = model.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TimeText.Text = time;
        return $"{session.SessionId}|{state}";
    }

    /// <summary>Stops the pulse, e.g. when the box hides.</summary>
    public void StopPulse() => SetPulse(false);

    /// <summary>
    /// How wide the icon and line 2 (project, model, time) would like to be with unlimited
    /// room. Line 1 doesn't count: the action changes on every tool call and is simply cut short.
    /// </summary>
    public double LineTwoWidth() =>
        NaturalWidth(StateIcon) + NaturalWidth(ProjectText) + NaturalWidth(ModelPanel) + NaturalWidth(TimeText);

    // How wide an element would like to be with unlimited room, margins included
    // (0 when it's collapsed). WPF measures it again with the real room when it lays out.
    public static double NaturalWidth(UIElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    /// <summary>
    /// Moves <paramref name="text"/> down (or up) so its baseline lines up with
    /// <paramref name="reference"/>'s. Needed when the two use different fonts: WPF places each
    /// TextBlock by its line box, and fonts put the baseline at different heights inside it
    /// (Segoe UI about 0.6 px lower than JetBrains Mono at 11 px). Both must be top-aligned.
    /// </summary>
    private static void AlignBaseline(TextBlock text, TextBlock reference)
    {
        static double Baseline(TextBlock t) => new FormattedText("0", CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch),
            t.FontSize, Brushes.Black, 1.0).Baseline;

        var m = text.Margin;
        text.Margin = new Thickness(m.Left, Baseline(reference) - Baseline(text), m.Right, m.Bottom);
    }

    /// <summary>Fades the logo in and out while a session needs you. Calm, about one beat a second.</summary>
    private void SetPulse(bool on)
    {
        if (on == _pulsing)
            return;   // don't restart the animation on every redraw
        _pulsing = on;

        if (on)
        {
            var fade = new DoubleAnimation(1.0, 0.35, TimeSpan.FromSeconds(0.9))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            StateIcon.BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            StateIcon.BeginAnimation(OpacityProperty, null);   // null removes the animation
        }
    }

    // Exact, for a running turn: "45s", "2m 04s", "1h 05m". The second unit is padded to
    // two digits so the text keeps its length while it ticks.
    private static string FormatElapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }

    // Rough, for things in the past: "12m", "3h", "2d". Doesn't tick every second.
    private static string FormatRough(TimeSpan t)
    {
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h";
        return $"{Math.Max(1, (int)t.TotalMinutes)}m";
    }

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();   // frozen brushes are read-only and cheaper for WPF
        return brush;
    }
}
