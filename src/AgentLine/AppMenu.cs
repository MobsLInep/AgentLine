using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace AgentLine;

/// <summary>
/// The app's menu, the same whether it's opened by right-clicking the box or the tray icon.
/// Each of the two gets its own copy (a WPF menu can only belong to one place at a time);
/// what the items do lives in App, so the copies can't drift apart.
/// Its look (colours, rounded corners, where the icon and tick go) is in Themes/Menu.xaml.
/// </summary>
public sealed class AppMenu
{
    // The project's page, for "Repository" and "Report a bug". Empty while the repo is
    // private: both items stay hidden until it is filled in (milestone 10, open-source prep).
    private static readonly string RepositoryUrl = "";

    // Icons are characters of Segoe Fluent Icons, the icon font Windows 11 itself uses
    // (Themes/Menu.xaml picks the font). Codes: Microsoft's "Segoe Fluent Icons font" page.
    private const string SettingsIcon = "\uE713";  // a gear
    private const string ViewIcon = "";        // an eye
    private const string PowerIcon = "";       // a power button
    private const string CodeIcon = "";        // </>
    private const string BugIcon = "";         // a bug
    private const string DocumentIcon = "";    // a page
    private const string SignOutIcon = "";     // an arrow leaving a box

    private readonly MenuItem _showBox;
    private readonly MenuItem _startAtLogin;

    public ContextMenu Menu { get; } = new();

    public AppMenu()
    {
        var app = (App)Application.Current;

        // The version, greyed out: something to quote in a bug report.
        Menu.Items.Add(new MenuItem { Header = $"AgentLine {ErrorLog.Version}", IsEnabled = false });
        Menu.Items.Add(new Separator());

        // Checkable items show a tick on the right while on. Refresh sets the ticks before the
        // menu opens.
        _showBox = Add("Show the widget", ViewIcon, item => app.SetBoxShown(item.IsChecked));
        _showBox.IsCheckable = true;
        _startAtLogin = Add("Start at login", PowerIcon, item => StartAtLogin.Set(item.IsChecked));
        _startAtLogin.IsCheckable = true;
        Menu.Items.Add(new Separator());

        Add("Settings", SettingsIcon, _ => app.OpenSettings());
        if (RepositoryUrl != "")
        {
            Add("Repository", CodeIcon, _ => OpenInShell(RepositoryUrl));
            Add("Report a bug", BugIcon, _ => OpenInShell(RepositoryUrl + "/issues/new"));
        }
        Add("View logs", DocumentIcon, _ => ViewLogsFromMenu());
        Menu.Items.Add(new Separator());

        Add("Exit AgentLine", SignOutIcon, _ => app.ExitApp());
    }

    /// <summary>Brings the ticks up to date. Call just before opening.</summary>
    public void Refresh()
    {
        _showBox.IsChecked = ((App)Application.Current).BoxShown;
        _startAtLogin.IsChecked = StartAtLogin.IsOn;
    }

    // Adds a row; onClick gets the row itself (a checkable row's tick has flipped by then).
    private MenuItem Add(string text, string icon, Action<MenuItem> onClick)
    {
        var item = new MenuItem { Header = text, Icon = icon };
        item.Click += (_, _) => onClick(item);
        Menu.Items.Add(item);
        return item;
    }

    // The error log, in the program Windows uses for .log files (Notepad unless changed).
    // Returns false, opening nothing, while nothing has been logged.
    internal static bool ViewLogs()
    {
        if (!ErrorLog.HasEntries)
            return false;
        OpenInShell(ErrorLog.Path);
        return true;
    }

    // From the menu there is no window to say "nothing logged" in, so a notification says it.
    // Clicking it opens the AgentLine folder. If it can't be shown, the folder opens at once.
    private static void ViewLogsFromMenu()
    {
        if (ViewLogs())
            return;
        if (!((App)Application.Current).Notify("No errors logged",
                "AgentLine hasn't run into any problems. Click to open its folder.",
                () => OpenInShell(ErrorLog.Folder)))
            OpenInShell(ErrorLog.Folder);
    }

    // Opens a file, folder or web page the way double-clicking it would (the browser for a link).
    internal static void OpenInShell(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.FileNotFoundException)
        {
            // Deleted since the menu opened, or nothing set up to open it: nothing to do.
        }
    }
}
