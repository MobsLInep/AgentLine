using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace AgentLine;

/// <summary>
/// The app with no arguments: one copy per user (a second start takes over, Instance.cs). It
/// reads the state folder once a second and whenever it changes, clears away the files of
/// sessions whose agent has gone (as SessionStore does), and keeps up to date:
///   - the tray icon (StatusNotifierItem, which XFCE's tray shows): the logo of the session that
///     most needs attention in its state colour (grey when idle or quiet), lines 1 and 2 as its
///     tooltip; a left click opens the hover panel, a right click the menu (AppMenu's items);
///   - the hover panel while it's open;
///   - notifications (Notifier).
/// The panel widget itself is drawn by XFCE's Generic Monitor running `agentline status
/// --genmon`; clicking it runs `agentline flyout`, which reaches this app through the socket.
/// </summary>
public static class Gui
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("DISPLAY") is not { Length: > 0 }
            && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is not { Length: > 0 })
        {
            Console.Error.WriteLine("No display to show AgentLine on. For the console commands, see: agentline --help");
            return 1;
        }
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(Array.Empty<string>(), ShutdownMode.OnExplicitShutdown);
    }

    public sealed class App : Application
    {
        // The project's page, for Repository and Report a bug (AppMenu.RepositoryUrl).
        public const string RepositoryUrl = "https://github.com/exorev07/AgentLine";

        private readonly SessionWindows _windows = SessionWindows.Default();
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private IDisposable? _instance;
        private FileSystemWatcher? _watcher;
        private Notifier? _notifier;
        private TrayIcon? _tray;
        private NativeMenuItem? _showWidget, _startAtLogin;
        private FlyoutWindow? _flyout;
        private SettingsWindow? _settings;
        private List<SessionState> _all = new();
        private List<SessionState> _ordered = new();
        private string _trayIconFile = "";

        public override void Initialize()
        {
            // The controls' accent (switches, focus) in AgentLine's own lavender, each palette's.
            var fluent = new FluentTheme();
            fluent.Palettes[Avalonia.Styling.ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse(Palette.For(true).Hex("AccentBrush")) };
            fluent.Palettes[Avalonia.Styling.ThemeVariant.Light] = new ColorPaletteResources { Accent = Color.Parse(Palette.For(false).Hex("AccentBrush")) };
            Styles.Add(fluent);
            Name = "AgentLine";
        }

        public override void OnFrameworkInitializationCompleted()
        {
            _instance = Instance.Listen(command => Dispatcher.UIThread.Post(() => OnCommand(command)));
            _notifier = new Notifier(_windows, id => Dispatcher.UIThread.Post(() => FocusSession(id)));
            BuildTray();
            _tick.Tick += (_, _) => Refresh();
            _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
            _tick.Start();
            Settings.Changed += Refresh;
            Refresh();
            base.OnFrameworkInitializationCompleted();
        }

        private void OnCommand(string command)
        {
            switch (command)
            {
                case "flyout": ToggleFlyout(); break;
                case "settings": OpenSettings(); break;
                case "quit": Exit(); break;
            }
        }

        // ---- the sessions

        private void Refresh()
        {
            EnsureWatcher();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            _all = Sessions.Load(clearDead: true);
            _ordered = Sessions.Ordered(_all, now);
            _notifier?.Update(_all, now);
            UpdateTray(now);
            _flyout?.Update(_ordered, now);
            Genmon.WriteCache(Genmon.Output(now, Palette.Current, Genmon.PanelSize(), _ordered) + "\n");
        }

        // A watcher makes changes show at once; the tick catches anything it misses.
        private void EnsureWatcher()
        {
            if (_watcher != null || !Directory.Exists(SessionState.FolderPath))
                return;
            try
            {
                var w = new FileSystemWatcher(SessionState.FolderPath, "*.json")
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                };
                FileSystemEventHandler changed = (_, _) => Dispatcher.UIThread.Post(() => { _debounce.Stop(); _debounce.Start(); });
                w.Created += changed;
                w.Changed += changed;
                w.Deleted += changed;
                w.Renamed += (_, _) => Dispatcher.UIThread.Post(() => { _debounce.Stop(); _debounce.Start(); });
                w.Error += (_, _) => Dispatcher.UIThread.Post(() => { _watcher?.Dispose(); _watcher = null; });
                w.EnableRaisingEvents = true;
                _watcher = w;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // Can't watch now; the next tick tries again.
            }
        }

        private void FocusSession(string sessionId)
        {
            SessionState? s = _all.FirstOrDefault(x => string.Equals(x.SessionId, sessionId, StringComparison.OrdinalIgnoreCase));
            if (s != null)
                _windows.Focus(s);
        }

        // ---- the tray icon and its menu (AppMenu's items)

        private void BuildTray()
        {
            var menu = new NativeMenu();
            menu.Items.Add(new NativeMenuItem($"AgentLine {ErrorLog.Version}") { IsEnabled = false });
            menu.Items.Add(new NativeMenuItemSeparator());
            _showWidget = Item(menu, "Show the widget", () =>
            {
                Settings.Current.ShowWidget = !Settings.Current.ShowWidget;
                Settings.Save();
            });
            _showWidget.ToggleType = MenuItemToggleType.CheckBox;
            _startAtLogin = Item(menu, "Start at login", () => { Autostart.Set(!Autostart.IsOn); RefreshMenu(); });
            _startAtLogin.ToggleType = MenuItemToggleType.CheckBox;
            menu.Items.Add(new NativeMenuItemSeparator());
            Item(menu, "Settings", OpenSettings);
            Item(menu, "Repository", () => Open(RepositoryUrl));
            Item(menu, "Report a bug", () => Open(BugReportUrl()));
            Item(menu, "View logs", ViewLogs);
            menu.Items.Add(new NativeMenuItemSeparator());
            Item(menu, "Exit AgentLine", Exit);

            _tray = new TrayIcon { Menu = menu, ToolTipText = "AgentLine" };
            _tray.Clicked += (_, _) => ToggleFlyout();
            TrayIcon.SetIcons(this, new TrayIcons { _tray });
            RefreshMenu();
        }

        private static NativeMenuItem Item(NativeMenu menu, string text, Action onClick)
        {
            var item = new NativeMenuItem(text);
            item.Click += (_, _) => onClick();
            menu.Items.Add(item);
            return item;
        }

        public void RefreshMenu()
        {
            if (_showWidget != null) _showWidget.IsChecked = Settings.Current.ShowWidget;
            if (_startAtLogin != null) _startAtLogin.IsChecked = Autostart.IsOn;
        }

        private void UpdateTray(DateTimeOffset now)
        {
            if (_tray == null)
                return;
            RefreshMenu();
            Palette palette = Palette.Current;
            SessionState? first = _ordered.FirstOrDefault();
            // The session that most needs attention is the widget's first; grey when it's idle or
            // quiet, and Claude's logo in grey with no session at all.
            string agent = first?.Agent ?? Agents.ClaudeCode;
            string key = first == null ? "IdleBrush" : Display.StateBrushKey(first.GetDisplayState(now), first.Agent);
            string file = Logos.Png(agent, palette.Rgb(key), 64);
            if (file != _trayIconFile)
            {
                _trayIconFile = file;
                _tray.Icon = new WindowIcon(file);
            }
            if (first == null)
            {
                _tray.ToolTipText = "AgentLine: no Claude Code or Codex session is open";
                return;
            }
            DisplayState state = first.GetDisplayState(now);
            int others = Sessions.Others(_ordered);
            string two = Display.ProjectAndModel(first);
            _tray.ToolTipText = first.ActionWithSummary() + "\n"
                + (two.Length > 0 ? two + "  " : "") + Display.TimeFor(first, state, now, brief: true)
                + (others > 0 ? $"  +{others}" : "");
        }

        // ---- windows

        private void ToggleFlyout()
        {
            if (_flyout != null)
            {
                _flyout.Close();
                return;
            }
            if (_ordered.Count == 0)
                return;
            var flyout = new FlyoutWindow(s => _windows.Focus(s));
            flyout.Closed += (_, _) => { if (_flyout == flyout) _flyout = null; };
            _flyout = flyout;
            flyout.Update(_ordered, DateTimeOffset.UtcNow);
            flyout.ShowNear(X11Windows.Pointer());
        }

        public void OpenSettings()
        {
            if (_settings != null)
            {
                _settings.Activate();
                return;
            }
            _settings = new SettingsWindow(this);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }

        // The error log in the user's program for text files; with nothing logged, a
        // notification says so, and clicking it opens AgentLine's folder (AppMenu.ViewLogsFromMenu).
        public void ViewLogs()
        {
            if (ErrorLog.HasEntries)
            {
                Open(ErrorLog.Path);
                return;
            }
            Directory.CreateDirectory(ErrorLog.Folder);
            _ = ShowNoErrors();

            async Task ShowNoErrors()
            {
                bool shown = _notifier != null && await _notifier.Message("No errors logged",
                    "AgentLine hasn't run into any problems. Click to open its folder.", () => Open(ErrorLog.Folder));
                if (!shown)
                    Open(ErrorLog.Folder);
            }
        }

        // The bug form with the versions filled in (AppMenu.BugReportUrl); the form's system
        // field is named for Windows, and gets the Linux distribution and desktop here.
        private static string BugReportUrl() =>
            RepositoryUrl + "/issues/new?template=bug_report.yml"
            + "&agentline-version=" + Uri.EscapeDataString(ErrorLog.Version)
            + "&windows-version=" + Uri.EscapeDataString(SystemDescription());

        private static string SystemDescription()
        {
            string distro = "Linux";
            try
            {
                foreach (string line in File.ReadLines("/etc/os-release"))
                    if (line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
                        distro = line[12..].Trim('"');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            string desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
            string session = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "";
            return $"{distro} ({string.Join(", ", new[] { desktop, session }.Where(x => x.Length > 0))})";
        }

        /// <summary>Opens a file, folder or web page the way the desktop does (xdg-open).</summary>
        public static void Open(string target)
        {
            try
            {
                Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { target }, UseShellExecute = false });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
            {
                ErrorLog.Write("Opening " + target, ex);
            }
        }

        private void Exit()
        {
            _tick.Stop();
            _instance?.Dispose();
            try { File.Delete(Genmon.CachePath); } catch (IOException) { }
            _watcher?.Dispose();
            _notifier?.Dispose();
            _tray?.Dispose();
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown();
        }
    }
}
