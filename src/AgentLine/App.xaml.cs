using System.Windows;
using System.Windows.Threading;

namespace AgentLine;

public partial class App : Application
{
    // The box is a child window of the taskbar, so when Explorer restarts (or crashes) the
    // taskbar takes the box with it. Wait this long, then make a new one; it attaches itself
    // to the new taskbar once that exists.
    private static readonly TimeSpan RecreateDelay = TimeSpan.FromSeconds(2);

    // A named mutex lets only one copy of the app run, so two boxes never stack on the taskbar.
    // "Local\" scopes the name to the current Windows login session.
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\AgentLine.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        // The app ends only when the user picks Exit, not whenever its last window closes.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ShowBox();
    }

    private void ShowBox()
    {
        var box = new MainWindow();
        box.Closed += (_, _) =>
        {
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
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
