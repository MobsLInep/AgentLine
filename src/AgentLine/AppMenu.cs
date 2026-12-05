using System.Windows;
using System.Windows.Controls;

namespace AgentLine;

/// <summary>
/// The app's menu, the same whether it's opened by right-clicking the box or the tray icon.
/// Each of the two gets its own copy (a WPF menu can only belong to one place at a time);
/// what the items do lives in App, so the copies can't drift apart.
/// </summary>
public sealed class AppMenu
{
    private readonly MenuItem _showBox;
    private readonly MenuItem _startAtLogin;
    private readonly MenuItem _errorLog;

    public ContextMenu Menu { get; } = new();

    public AppMenu()
    {
        var app = (App)Application.Current;

        // The version, greyed out: something to quote in a bug report.
        Menu.Items.Add(new MenuItem { Header = $"AgentLine {ErrorLog.Version}", IsEnabled = false });
        Menu.Items.Add(new Separator());

        // Checkable items show a tick while on. Refresh sets the ticks before the menu opens.
        _showBox = new MenuItem { Header = "Show the box", IsCheckable = true };
        _showBox.Click += (_, _) => app.SetBoxShown(_showBox.IsChecked);
        Menu.Items.Add(_showBox);

        _startAtLogin = new MenuItem { Header = "Start at login", IsCheckable = true };
        _startAtLogin.Click += (_, _) => StartAtLogin.Set(_startAtLogin.IsChecked);
        Menu.Items.Add(_startAtLogin);

        // Only shown when something went wrong (see ErrorLog).
        _errorLog = new MenuItem { Header = "Open error log" };
        _errorLog.Click += (_, _) => OpenErrorLog();
        Menu.Items.Add(_errorLog);

        Menu.Items.Add(new Separator());
        var exit = new MenuItem { Header = "Exit AgentLine" };
        exit.Click += (_, _) => app.ExitApp();
        Menu.Items.Add(exit);
    }

    /// <summary>Brings the ticks and the error log item up to date. Call just before opening.</summary>
    public void Refresh()
    {
        _showBox.IsChecked = ((App)Application.Current).BoxShown;
        _startAtLogin.IsChecked = StartAtLogin.IsOn;
        _errorLog.Visibility = ErrorLog.HasEntries ? Visibility.Visible : Visibility.Collapsed;
    }

    // Opens error.log in the program Windows uses for .log files (Notepad unless changed).
    private static void OpenErrorLog()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ErrorLog.Path)
                { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.FileNotFoundException)
        {
            // Deleted since the menu opened, or no program for .log files: nothing to open.
        }
    }
}
