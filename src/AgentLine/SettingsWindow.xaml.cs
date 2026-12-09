using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;   // WPF-UI has its own; use WPF's

namespace AgentLine;

/// <summary>
/// The settings window: one page of setting cards in sections, with a search box that hides
/// the cards (and sections) that don't match. Each change is saved at once (Settings.Save);
/// there is no OK button, as in Windows' own Settings app. Opened by a left-click on the tray
/// icon or the menu's "Settings"; App keeps at most one open.
/// </summary>
public partial class SettingsWindow : FluentWindow
{
    // Icons are characters of Segoe Fluent Icons, the icon font Windows 11 itself uses, as in
    // the menu. Codes: Microsoft's "Segoe Fluent Icons font" page.
    private const string ViewIcon = "";       // an eye
    private const string PowerIcon = "";      // a power button
    private const string ColorIcon = "";      // a palette
    private const string MouseIcon = "";      // a mouse
    private const string FolderIcon = "";     // a folder
    private const string RobotIcon = "";      // a robot
    private const string TimerIcon = "";      // a stopwatch
    private const string ListIcon = "";       // a bulleted list
    private const string MoonIcon = "";       // a crescent moon (quiet hours)
    private const string TabsIcon = "";       // task view (windows side by side)

    private const string BellIcon = "\uEA8F";     // a bell
    private const string DoneIcon = "\uE930";     // a tick in a circle
    private const string SoundIcon = "\uE767";    // a speaker

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    // One section heading and the cards under it, for the search.
    private sealed record Section(FrameworkElement Heading, List<Card> Cards);
    private sealed record Card(CardControl Control, string SearchText);

    private readonly List<Section> _sections = new();

    // Controls whose value can change from outside this window (the menu, Task Manager).
    private readonly ToggleSwitch _showWidget;
    private readonly ToggleSwitch _startAtLogin;
    private readonly ComboBox _theme;
    private readonly ComboBox _trayClick;
    private readonly ToggleSwitch _showProject, _showModel, _showTime, _showOtherCount;
    private readonly ComboBox _quietAfter;
    private readonly ToggleSwitch _showReady;
    private readonly ToggleSwitch _notifyNeedsYou, _notifyFinished, _notifySound;

    // True while the controls are being filled in from the settings, so that doesn't count
    // as the user changing them.
    private bool _filling;

    public SettingsWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {ErrorLog.Version}";

        // ---- General ----
        AddSection("General");
        _showWidget = AddToggle(ViewIcon, "Show the widget",
            "The box on the taskbar. AgentLine keeps running in the tray while it's off.",
            on => ((App)Application.Current).SetBoxShown(on), "box hide pause");
        _startAtLogin = AddToggle(PowerIcon, "Start at login",
            "Start AgentLine when you sign in to Windows. Also in Settings > Apps > Startup.",
            StartAtLogin.Set, "startup boot sign in windows");
        _theme = AddChoice(ColorIcon, "Theme",
            "Colours of the widget, its list, the menu and this window. Follow Windows uses the taskbar's light or dark mode.",
            new[] { "Follow Windows", "Dark", "Light" },
            i => Settings.Current.Theme = (ThemeChoice)i, "dark light mode colour color appearance");
        _trayClick = AddChoice(MouseIcon, "Clicking the tray icon",
            "What a left-click on AgentLine's tray icon does. A right-click always opens the menu.",
            new[] { "Opens settings", "Shows or hides the widget" },
            i => Settings.Current.TrayClick = (TrayClickAction)i, "notification area");

        // ---- Widget ----
        AddSection("Widget", "These choose what the box on the taskbar shows. Hovering it lists every session in full.");
        _showProject = AddToggle(FolderIcon, "Project name",
            "The project's folder name, on the second line.",
            on => Settings.Current.ShowProject = on, "folder directory");
        _showModel = AddToggle(RobotIcon, "Model",
            "The model the session uses, such as Opus 5.5.",
            on => Settings.Current.ShowModel = on, "opus sonnet haiku");
        _showTime = AddToggle(TimerIcon, "Elapsed time",
            "How long the session has been working, waiting for you, or idle.",
            on => Settings.Current.ShowTime = on, "timer clock duration");
        _showOtherCount = AddToggle(ListIcon, "Count of other sessions",
            "The +N on the right: how many other sessions are open.",
            on => Settings.Current.ShowOtherCount = on, "number more plus");

        // ---- Sessions ----
        AddSection("Sessions");
        _quietAfter = AddChoice(MoonIcon, "Mark as quiet after",
            "A session that still says working or waiting but has had no news for this long turns grey: "
            + "it may be out of date, for example after pressing Esc.",
            Settings.QuietChoices.Select(m => m == 0 ? "Never" : $"{m} minutes").ToArray(),
            i => Settings.Current.QuietAfterMinutes = Settings.QuietChoices[i], "stale grey gray idle timeout");
        _showReady = AddToggle(TabsIcon, "Show unused sessions",
            "Sessions opened but not prompted yet, such as tabs VS Code restores when it starts.",
            on => Settings.Current.ShowReadySessions = on, "ready new vs code empty");

        // ---- Notifications ----
        AddSection("Notifications", "Sent only while the session's window isn't in front. Click one to go to the session. "
            + "Windows' Do not disturb holds them back.");
        _notifyNeedsYou = AddToggle(BellIcon, "When a session needs you",
            "It asks for permission, has a question or a plan for you to review.",
            on => Settings.Current.NotifyNeedsYou = on, "notify alert toast permission question waiting");
        _notifyFinished = AddToggle(DoneIcon, "When a session finishes",
            "Claude Code has finished working on your prompt.",
            on => Settings.Current.NotifyFinished = on, "notify alert toast done complete stop");
        _notifySound = AddToggle(SoundIcon, "Play a sound",
            "Windows' notification sound, with each notification.",
            on => Settings.Current.NotifySound = on, "audio chime ding mute");

        Fill();
        ApplyTheme();
        LogoImage.Source = LargestIcon();
        Settings.Changed += Fill;         // e.g. "Show the widget" changed in the menu
        Theme.Changed += ApplyTheme;      // light/dark: the window follows the box
        Activated += (_, _) => Fill();    // Task Manager may have changed "Start at login"
        Closed += (_, _) =>
        {
            BeginAnimation(ScrollOffsetProperty, null);   // stop any scroll animation
            Settings.Changed -= Fill;
            Theme.Changed -= ApplyTheme;
        };
    }

    // ---- Building the page ----

    // A section heading, with an optional line of explanation under it.
    private void AddSection(string title, string? note = null)
    {
        var heading = new StackPanel { Margin = new Thickness(0, _sections.Count == 0 ? 4 : 24, 0, 8) };
        heading.Children.Add(Text(title, 14, FontWeights.SemiBold, "TextFillColorPrimaryBrush"));
        if (note != null)
            heading.Children.Add(Text(note, 12, FontWeights.Normal, "TextFillColorSecondaryBrush"));
        Cards.Children.Add(heading);
        _sections.Add(new Section(heading, new List<Card>()));
    }

    private ToggleSwitch AddToggle(string icon, string title, string description, Action<bool> changed,
        string keywords = "")
    {
        var toggle = new ToggleSwitch();
        // Checked/Unchecked also fire when Fill sets the value; _filling tells them apart.
        // (Not Click: accessibility tools such as screen readers flip a toggle without one.)
        RoutedEventHandler handler = (_, _) =>
        {
            if (_filling)
                return;
            changed(toggle.IsChecked == true);
            Settings.Save();   // writes the file and lets the box follow
        };
        toggle.Checked += handler;
        toggle.Unchecked += handler;
        AddCard(icon, title, description, toggle, keywords);
        return toggle;
    }

    private ComboBox AddChoice(string icon, string title, string description, string[] choices,
        Action<int> changed, string keywords = "")
    {
        var combo = new ComboBox { ItemsSource = choices, MinWidth = 200 };
        combo.SelectionChanged += (_, _) =>
        {
            if (_filling || combo.SelectedIndex < 0)
                return;
            changed(combo.SelectedIndex);
            Settings.Save();
        };
        AddCard(icon, title, description, combo, keywords + " " + string.Join(" ", choices));
        return combo;
    }

    private void AddCard(string icon, string title, string description, FrameworkElement control, string keywords)
    {
        var header = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(Text(title, 14, FontWeights.Normal, "TextFillColorPrimaryBrush"));
        header.Children.Add(Text(description, 12, FontWeights.Normal, "TextFillColorSecondaryBrush"));

        var card = new CardControl
        {
            Icon = new FontIcon { Glyph = icon, FontFamily = IconFont, FontSize = 20 },
            Header = header,
            Content = control,
            Margin = new Thickness(0, 0, 0, 4),
        };
        Cards.Children.Add(card);
        _sections[^1].Cards.Add(new Card(card, $"{title} {description} {keywords}"));
    }

    private static TextBlock Text(string text, double size, FontWeight weight, string brushKey)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return block;
    }

    // ---- Keeping it up to date ----

    // Sets every control from the current settings.
    private void Fill()
    {
        _filling = true;
        try
        {
            Settings s = Settings.Current;
            _showWidget.IsChecked = s.ShowWidget;
            _startAtLogin.IsChecked = StartAtLogin.IsOn;
            _theme.SelectedIndex = (int)s.Theme;
            _trayClick.SelectedIndex = (int)s.TrayClick;
            _showProject.IsChecked = s.ShowProject;
            _showModel.IsChecked = s.ShowModel;
            _showTime.IsChecked = s.ShowTime;
            _showOtherCount.IsChecked = s.ShowOtherCount;
            _quietAfter.SelectedIndex = Array.IndexOf(Settings.QuietChoices, s.QuietAfterMinutes);
            _showReady.IsChecked = s.ShowReadySessions;
            _notifyNeedsYou.IsChecked = s.NotifyNeedsYou;
            _notifyFinished.IsChecked = s.NotifyFinished;
            _notifySound.IsChecked = s.NotifySound;
        }
        finally
        {
            _filling = false;
        }
    }

    // WPF-UI's light or dark colours to match the box (Theme.IsLight), with AgentLine's orange
    // as the accent (toggles, focus lines) instead of Windows' accent colour.
    private void ApplyTheme()
    {
        ApplicationTheme theme = Theme.IsLight ? ApplicationTheme.Light : ApplicationTheme.Dark;

        // Swap WPF-UI's colour dictionary in this window's resources.
        var dictionaries = Resources.MergedDictionaries;
        for (int i = 0; i < dictionaries.Count; i++)
        {
            if (dictionaries[i] is Wpf.Ui.Markup.ThemesDictionary)
                dictionaries[i] = new Wpf.Ui.Markup.ThemesDictionary { Theme = theme };
        }

        // The accent: WPF-UI's own resource keys, set in this window's resources (they come
        // before the theme's defaults). Every shade is the palette's orange, which is already
        // chosen to read well on its light or dark background; hover/pressed shades fade it.
        Color accent = ((SolidColorBrush)FindResource("WorkingBrush")).Color;
        foreach (string key in new[] { "SystemAccentColor", "SystemAccentColorPrimary",
                     "SystemAccentColorSecondary", "SystemAccentColorTertiary" })
            Resources[key] = accent;
        Brush Shade(double opacity)
        {
            var brush = new SolidColorBrush(accent) { Opacity = opacity };
            brush.Freeze();
            return brush;
        }
        foreach (string key in new[] { "SystemAccentColorPrimaryBrush", "SystemAccentColorSecondaryBrush",
                     "SystemAccentColorTertiaryBrush", "AccentFillColorDefaultBrush",
                     "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush",
                     "AccentTextFillColorTertiaryBrush", "SystemFillColorAttentionBrush" })
            Resources[key] = Shade(1);
        Resources["AccentFillColorSecondaryBrush"] = Shade(0.9);
        Resources["AccentFillColorTertiaryBrush"] = Shade(0.8);
        Resources["AccentFillColorSelectedTextBackgroundBrush"] = Shade(1);

        // The toggle switch has brushes of its own for "on", including under the mouse and
        // while pressed; left to WPF-UI they went near-invisible on hover. The knob is dark on
        // the orange in the dark theme and white in the light one, as in Windows' Settings.
        Resources["ToggleSwitchFillOn"] = Shade(1);
        Resources["ToggleSwitchFillOnPointerOver"] = Shade(0.9);
        Resources["ToggleSwitchFillOnPressed"] = Shade(0.8);
        var knob = new SolidColorBrush(Theme.IsLight ? Colors.White : Color.FromRgb(0x1f, 0x1e, 0x1d));
        knob.Freeze();
        foreach (string key in new[] { "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver",
                     "ToggleSwitchKnobFillOnPressed" })
            Resources[key] = knob;

        // Mica and the title bar's dark or light mode. Needs the native window, so before it
        // exists this waits for SourceInitialized.
        if (IsLoaded || new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero)
            WindowBackgroundManager.UpdateBackground(this, theme, WindowBackdropType.Mica);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTheme();   // now that the window exists: Mica and title bar in the right mode
    }

    // The app icon holds the logo at several sizes; WPF would pick a small one and blur it
    // when scaled up, so take the largest.
    private static ImageSource LargestIcon()
    {
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            new Uri("pack://application:,,,/Assets/Icons/AgentLine.ico"),
            System.Windows.Media.Imaging.BitmapCreateOptions.None,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        return decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
    }

    // ---- Smooth scrolling ----

    // WPF jumps the page on each mouse-wheel notch. Instead each notch starts a short
    // animation to the new position, fast at first and easing to a stop, the way FluentFlyout
    // does it (SmoothScrollBehavior in its fork of WPF-UI, MIT): 120 DIPs a notch, 250 ms,
    // exponential ease-out. A notch during an animation starts a new one from where the page
    // is, towards a target one notch further on.
    private static readonly Duration ScrollDuration = TimeSpan.FromMilliseconds(250);
    private const double WheelStep = 1.0;   // DIPs per unit of wheel delta (a notch is 120)
    private double _scrollTarget;
    private bool _scrolling;   // an animation is running; _scrollTarget is where it's heading

    // WPF animates properties, not method calls, so the animation runs on this one, and each
    // new value is handed to the ScrollViewer.
    private static readonly DependencyProperty ScrollOffsetProperty = DependencyProperty.Register(
        nameof(ScrollOffset), typeof(double), typeof(SettingsWindow),
        new PropertyMetadata(0.0, (d, e) => ((SettingsWindow)d).Scroller.ScrollToVerticalOffset((double)e.NewValue)));

    private double ScrollOffset => (double)GetValue(ScrollOffsetProperty);

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.StylusDevice != null || Scroller.ScrollableHeight <= 0)
            return;   // touch, or nothing to scroll: leave it to WPF
        e.Handled = true;   // don't let WPF jump as well

        double from = _scrolling ? ScrollOffset : Scroller.VerticalOffset;
        double start = _scrolling ? _scrollTarget : Scroller.VerticalOffset;
        double to = Math.Clamp(start - e.Delta * WheelStep, 0, Scroller.ScrollableHeight);
        if (Math.Abs(to - from) < 0.1)
            return;   // already at the top or bottom

        _scrollTarget = to;
        _scrolling = true;
        var animation = new DoubleAnimation(from, to, ScrollDuration)
        {
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 2.5 },
        };
        animation.Completed += (_, _) =>
        {
            if (_scrollTarget == to)   // not replaced by a newer notch
                _scrolling = false;
        };
        BeginAnimation(ScrollOffsetProperty, animation);
    }

    // ---- Search ----

    // Hides the cards that don't contain every typed word, and sections left empty.
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string[] words = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool any = false;
        foreach (Section section in _sections)
        {
            bool sectionShown = false;
            foreach (Card card in section.Cards)
            {
                bool match = words.All(w => card.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase));
                card.Control.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                sectionShown |= match;
            }
            section.Heading.Visibility = sectionShown ? Visibility.Visible : Visibility.Collapsed;
            any |= sectionShown;
        }
        NoMatches.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }
}
