using System.Windows;

namespace AgentLine;

public partial class App : Application
{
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

        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
