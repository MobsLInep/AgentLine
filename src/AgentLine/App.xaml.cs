using System.Windows;
using System.Windows.Threading;

namespace AgentLine;

public partial class App : Application
{
    // The box is a child window of the taskbar, so when Explorer restarts (or crashes) the
    // taskbar takes the box with it. Wait this long, then make a new one; it attaches itself
    // to the new taskbar once that exists.
    private static readonly TimeSpan RecreateDelay = TimeSpan.FromSeconds(2);

    // Started at login (install.ps1 adds --startup to the login entry): wait this long before
    // making the box. Right after a reboot the box once came up attached and "visible" but
    // never drew anything (fully transparent), while the same app started later was fine.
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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
    private void MakeWay()
    {
        if (_box != null)
            _box.Exit();   // Gone then calls Shutdown
        else
            Shutdown();    // no box right now (startup delay or between boxes)
    }

    private void ShowBox()
    {
        var box = new MainWindow();
        _box = box;
        box.Gone += () =>
        {
            _box = null;
            if (box.ExitRequested)
            {
                Shutdown();
                return;
            }
            var wait = new DispatcherTimer { Interval = RecreateDelay };
            wait.Tick += (_, _) =>
            {
                wait.Stop();
                ShowBox();
            };
            wait.Start();
        };
        box.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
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
