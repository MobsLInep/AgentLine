using System.Windows;
using System.Windows.Threading;

namespace AgentLine;

public partial class App : Application
{
    // The box is a child window of the taskbar, so when Explorer restarts (or crashes) the
    // taskbar takes the box with it. Wait this long, then make a new one; it attaches itself
    // to the new taskbar once that exists.
    private static readonly TimeSpan RecreateDelay = TimeSpan.FromSeconds(2);

    // Started at login (the installer and install.ps1 add --startup to the login entry): wait
    // this long before making the box. Right after a reboot the box once came up attached and
    // "visible" but never drew anything (fully transparent), while the same app started later
    // was fine.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(15);

    // How long a new copy waits for the running one to exit and hand over (see OnStartup).
    private static readonly TimeSpan HandOverWait = TimeSpan.FromSeconds(10);

    // A named mutex lets only one copy of the app run, so two boxes never stack on the taskbar.
    // "Local\" scopes the names to the current Windows login session.
    private const string MutexName = @"Local\AgentLine.SingleInstance";

    // A second copy sets this event to ask the running copy to exit and make way for it.
    private const string ReplaceEventName = @"Local\AgentLine.Replace";

    private Mutex? _singleInstance;
    private bool _ownsMutex;
    private EventWaitHandle? _replaceRequest;
    private RegisteredWaitHandle? _replaceWait;
    private MainWindow? _box;   // the current box; null while waiting to make one
    private DispatcherTimer? _newBoxWait;   // set while waiting to make a new box
    private TrayIcon? _tray;
    private Notifier? _notifier;
    private SettingsWindow? _settingsWindow;   // open, or null

    /// <summary>False while the user has hidden the box (menu or settings: Show the widget).</summary>
    public bool BoxShown => Settings.Current.ShowWidget;

    // Safety net: after an unexpected error the box is thrown away and a new one made, at most
    // this many times within RetryWindow. One more and the app logs it and exits, so a bug
    // that keeps happening can't keep rebuilding the box forever.
    private const int MaxRetries = 3;
    private static readonly TimeSpan RetryWindow = TimeSpan.FromMinutes(1);
    private readonly Queue<DateTime> _recentErrors = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Run by the installer: add or remove the Claude Code hooks, or turn start at login
        // on/off, then exit at once. No window, no tray icon, and the running copy (if any)
        // is left alone.
        if ((HookSetup.RunFromCommandLine(e.Args) ?? StartAtLogin.RunFromCommandLine(e.Args)) is int exitCode)
        {
            Shutdown(exitCode);
            return;
        }

        CatchErrors();

        // The app ends only when the user picks Exit, not whenever its last window closes.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Starting AgentLine while it already runs (e.g. from the Start menu) replaces the
        // running copy rather than doing nothing: a fresh process is the sure way to recover
        // a box that has stopped drawing. Ask the old copy to exit, then wait for its mutex.
        _replaceRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ReplaceEventName);
        _singleInstance = new Mutex(false, MutexName);
        if (!TakeMutex(TimeSpan.Zero))
        {
            _replaceRequest.Set();
            if (!TakeMutex(HandOverWait))
            {
                Shutdown();   // the old copy didn't let go; leave it running
                return;
            }
        }

        // Listen for a later copy asking this one to make way. The callback runs on a
        // thread-pool thread, so it hands over to the UI thread.
        _replaceWait = ThreadPool.RegisterWaitForSingleObject(_replaceRequest,
            (_, _) => Dispatcher.BeginInvoke(MakeWay), null, Timeout.Infinite, executeOnlyOnce: true);

        // Light or dark colours, following Windows' mode (Theme.cs). Before any window exists,
        // so the box never shows in the wrong colours first.
        Theme.Follow();

        // The tray icon shows from the start, also during the login delay below.
        _tray = new TrayIcon();
        _tray.Clicked += () =>   // left-click: what the settings say
        {
            if (Settings.Current.TrayClick == TrayClickAction.OpenSettings)
                OpenSettings();
            else
                SetBoxShown(!BoxShown);
        };

        // Windows notifications when a session needs you or finishes (Notifier.cs).
        _notifier = new Notifier(_tray);

        // "Show the widget" can change in the settings window or the menu; boxes made later
        // read it in ShowBox.
        Settings.Changed += () => _box?.SetPaused(!BoxShown);

        if (e.Args.Contains("--startup"))
        {
            var wait = new DispatcherTimer { Interval = StartupDelay };
            wait.Tick += (_, _) =>
            {
                wait.Stop();
                if (_ownsMutex)   // not already handed over to a newer copy
                    ShowBox();
            };
            wait.Start();
        }
        else
        {
            ShowBox();
        }

        // --settings: open the settings window right away (a shortcut can use this).
        if (e.Args.Contains("--settings"))
            OpenSettings();
    }

    // True if this copy now owns the single-instance mutex. An "abandoned" mutex (the old
    // copy ended without releasing it, e.g. killed) still counts as taken.
    private bool TakeMutex(TimeSpan timeout)
    {
        try
        {
            _ownsMutex = _singleInstance!.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true;
        }
        return _ownsMutex;
    }

    // A newer copy has started: exit so it can take over.
    private void MakeWay() => ExitApp();

    /// <summary>Ends the app (menu: Exit AgentLine).</summary>
    public void ExitApp()
    {
        if (_box != null)
            _box.Exit();   // Gone then calls Shutdown
        else
            Shutdown();    // no box right now (startup delay or between boxes)
    }

    /// <summary>
    /// Shows or hides the box (Show the widget). Hidden, the app keeps running with its tray
    /// icon. Remembered in settings.json, so it stays hidden after a restart.
    /// </summary>
    public void SetBoxShown(bool shown)
    {
        Settings.Current.ShowWidget = shown;
        Settings.Save();   // Changed then shows or hides the box
    }

    /// <summary>
    /// Shows a Windows notification from the tray icon (no sound). Returns false if it
    /// couldn't (no tray icon right now).
    /// </summary>
    public bool Notify(string title, string text, Action? onClick = null) =>
        _tray?.ShowNotification(title, text, sound: false, onClick) == true;

    /// <summary>Opens the settings window, or brings it to the front if it's open already.</summary>
    public void OpenSettings()
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        else if (_settingsWindow.WindowState == WindowState.Minimized)
        {
            _settingsWindow.WindowState = WindowState.Normal;
        }
        _settingsWindow.Activate();
    }

    private void ShowBox()
    {
        // No taskbar yet (Explorer still starting or restarting): try again shortly. The box
        // must be attached to the taskbar before it first shows, or it draws nothing (see
        // MainWindow.PlaceOnTaskbar).
        if (Taskbar.Find() == null)
        {
            ShowBoxLater();
            return;
        }

        var box = new MainWindow();
        _box = box;
        box.SetPaused(!BoxShown);
        box.Gone += () =>
        {
            if (_box != box)
                return;   // a box already thrown away after an error (see OnUiError)
            _box = null;
            if (box.ExitRequested)
                Shutdown();
            else
                ShowBoxLater();
        };
        box.Show();
    }

    // Makes a new box after RecreateDelay, unless one is already on its way.
    private void ShowBoxLater()
    {
        if (_newBoxWait != null)
            return;
        var wait = new DispatcherTimer { Interval = RecreateDelay };
        _newBoxWait = wait;
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            _newBoxWait = null;
            ShowBox();
        };
        wait.Start();
    }

    // ---- Safety net for unexpected errors ----

    private void CatchErrors()
    {
        // Errors on the UI thread (everything the box and flyout do). These can be stopped
        // from ending the app.
        DispatcherUnhandledException += OnUiError;

        // Errors on any other thread. .NET ends the app after these no matter what, so they
        // are only written down. (TaskbarRoom, the one background check, catches its own.)
        // Then end the process at once: left to itself, Windows Error Reporting held it for
        // ~10 s to take a crash dump (measured), and while it is held the box, which shares
        // the taskbar's input queue, could hold up the taskbar too.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            ErrorLog.Write("Background thread, AgentLine closed", e.ExceptionObject as Exception);
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        };

        // A failed background Task nobody waited for. These don't end the app; log them.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Write("Background task", e.Exception);
            e.SetObserved();
        };
    }

    // An error on the UI thread that nothing caught: log it, throw the box away and make a
    // new one (the same path as after an Explorer restart). Too many in a row: exit.
    private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;   // don't let it end the app

        DateTime now = DateTime.UtcNow;
        _recentErrors.Enqueue(now);
        while (now - _recentErrors.Peek() > RetryWindow)
            _recentErrors.Dequeue();

        if (_recentErrors.Count > MaxRetries)
        {
            ErrorLog.Write("UI thread", e.Exception,
                $"{_recentErrors.Count} errors within a minute, so AgentLine closed. Start it again from the Start menu.");
            _box = null;   // so its Gone, as Shutdown closes it, doesn't plan a new box
            Shutdown();
            return;
        }
        ErrorLog.Write("UI thread", e.Exception, "The widget was rebuilt.");

        // Forget the box before closing it, so its Gone doesn't start a second new box.
        MainWindow? box = _box;
        _box = null;
        try
        {
            box?.Abandon();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Closing the widget after an error", ex);
        }
        ShowBoxLater();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _notifier?.Dispose();
        _tray?.Dispose();   // takes the icon off the tray at once
        _replaceWait?.Unregister(null);
        _replaceRequest?.Dispose();
        if (_ownsMutex)
        {
            _singleInstance!.ReleaseMutex();   // lets a waiting new copy start at once
            _ownsMutex = false;
        }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
