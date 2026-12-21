using System.Diagnostics;

namespace AgentLine;

/// <summary>
/// Puts the widget into the XFCE panel, or takes it out: a Generic Monitor plugin
/// (xfce4-genmon-plugin) that runs `agentline status --genmon` every second, just left of the
/// tray, as the Windows widget sits just left of the tray. Done through xfconf, the way XFCE's
/// own tools change the panel: the new plugin's id and type under /plugins, its place in the
/// panel's plugin-ids, its settings in ~/.config/xfce4/panel/genmon-N.rc (genmon 4.1 keeps them
/// there), then the panel restarts to load it. The panel's settings file is copied first, to
/// xfce4-panel.xml.agentline-backup-time next to it. Ours is recognised by its command.
///   agentline panel-widget add | remove
/// </summary>
public static class PanelWidget
{
    private const string Channel = "xfce4-panel";

    public static int? RunFromCommandLine(string[] args)
    {
        if (args.Length < 2 || args[0] != "panel-widget" || args[1] is not ("add" or "remove"))
            return null;
        try
        {
            if (!Has("xfconf-query"))
            {
                Console.Error.WriteLine("This isn't an XFCE desktop (no xfconf-query): add the widget to your panel by hand, see src/AgentLine.Linux/README.md.");
                return 1;
            }
            return args[1] == "add" ? Add() : Remove();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ErrorLog.Write("agentline panel-widget " + args[1], ex);
            Console.Error.WriteLine($"Failed: {ex.Message}");
            return 1;
        }
    }

    private static string PanelFolder => Path.Combine(SelfLaunch.ConfigHome(), "xfce4", "panel");

    private static int Add()
    {
        string[] pluginFolders =
        {
            "/usr/lib/x86_64-linux-gnu/xfce4/panel/plugins", "/usr/lib/aarch64-linux-gnu/xfce4/panel/plugins",
            "/usr/lib/xfce4/panel/plugins", "/usr/lib64/xfce4/panel/plugins", "/usr/local/lib/xfce4/panel/plugins",
        };
        if (!pluginFolders.Any(f => File.Exists(Path.Combine(f, "libgenmon.so"))))
        {
            Console.Error.WriteLine("The Generic Monitor plugin (xfce4-genmon-plugin) isn't installed; the tray icon still shows the sessions.");
            return 1;
        }
        if (Ours().Count > 0)
        {
            Console.WriteLine("The widget is already in the panel.");
            return 0;
        }
        Backup();
        List<int> ids = PluginIds();
        int id = Math.Max(ids.DefaultIfEmpty(0).Max(), AllPluginNumbers().DefaultIfEmpty(0).Max()) + 1;
        Directory.CreateDirectory(PanelFolder);
        File.WriteAllText(Path.Combine(PanelFolder, $"genmon-{id}.rc"),
            $"Command={SelfLaunch.Command("status", "--genmon")}\nUseLabel=0\nText=\nUpdatePeriod=1000\nFont=Sans 10\n");
        Xfconf("-p", $"/plugins/plugin-{id}", "-n", "-t", "string", "-s", "genmon");

        // Just left of the tray (systray or the status-notifier plugins), else at the end.
        var trays = new HashSet<string> { "systray", "statusnotifier", "xapp-status-plugin" };
        int at = ids.FindIndex(i => trays.Contains(PluginType(i)));
        ids.Insert(at < 0 ? ids.Count : at, id);
        SetPluginIds(ids);
        RestartPanel();
        Console.WriteLine($"Added the widget to the panel (plugin {id}).");
        return 0;
    }

    private static int Remove()
    {
        List<int> ours = Ours();
        if (ours.Count == 0)
        {
            Console.WriteLine("The widget isn't in the panel.");
            return 0;
        }
        Backup();
        SetPluginIds(PluginIds().Where(i => !ours.Contains(i)).ToList());
        foreach (int id in ours)
        {
            Xfconf("-p", $"/plugins/plugin-{id}", "-r", "-R");
            File.Delete(Path.Combine(PanelFolder, $"genmon-{id}.rc"));
        }
        RestartPanel();
        Console.WriteLine("Removed the widget from the panel.");
        return 0;
    }

    // Our Generic Monitors: genmon plugins whose command runs agentline status --genmon.
    private static List<int> Ours() =>
        AllPluginNumbers().Where(id => PluginType(id) == "genmon" && IsOurRc(Path.Combine(PanelFolder, $"genmon-{id}.rc"))).ToList();

    private static bool IsOurRc(string rc)
    {
        try
        {
            return File.Exists(rc) && File.ReadLines(rc).Any(l => l.StartsWith("Command=", StringComparison.Ordinal)
                && l.Contains("agentline", StringComparison.Ordinal) && l.Contains("status --genmon", StringComparison.Ordinal));
        }
        catch (IOException)
        {
            return false;
        }
    }

    // The first panel's plugins, in order (AgentLine goes in the panel with the tray, or the first).
    private static string PanelProperty()
    {
        foreach (string line in Xfconf("-p", "/panels").Split('\n').Skip(2))
        {
            if (int.TryParse(line.Trim(), out int panel)
                && PluginIdsOf(panel).Any(i => PluginType(i) is "systray" or "statusnotifier" or "xapp-status-plugin"))
                return $"/panels/panel-{panel}/plugin-ids";
        }
        return "/panels/panel-1/plugin-ids";
    }

    private static List<int> PluginIds() => ParseIds(Xfconf("-p", PanelProperty()));
    private static List<int> PluginIdsOf(int panel) => ParseIds(Xfconf(new[] { "-p", $"/panels/panel-{panel}/plugin-ids" }, allowFailure: true));

    private static List<int> ParseIds(string text) =>
        text.Split('\n').Skip(2).Select(l => int.TryParse(l.Trim(), out int v) ? v : -1).Where(v => v >= 0).ToList();

    private static void SetPluginIds(List<int> ids)
    {
        var args = new List<string> { "-p", PanelProperty(), "-n", "-a" };
        foreach (int id in ids)
            args.AddRange(new[] { "-t", "int", "-s", id.ToString() });
        Xfconf(args.ToArray());
    }

    private static IEnumerable<int> AllPluginNumbers() =>
        Xfconf("-l").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("/plugins/plugin-", StringComparison.Ordinal) && l.Count(c => c == '/') == 2)
            .Select(l => int.TryParse(l["/plugins/plugin-".Length..], out int v) ? v : -1)
            .Where(v => v >= 0)
            .Distinct();

    private static string PluginType(int id) => Xfconf(new[] { "-p", $"/plugins/plugin-{id}" }, allowFailure: true).Trim();

    private static void Backup()
    {
        string file = Path.Combine(SelfLaunch.ConfigHome(), "xfce4", "xfconf", "xfce-perchannel-xml", "xfce4-panel.xml");
        if (File.Exists(file))
            File.Copy(file, $"{file}.agentline-backup-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);
    }

    private static void RestartPanel()
    {
        if (Has("xfce4-panel"))
            Run("xfce4-panel", new[] { "-r" }, allowFailure: true);
    }

    private static string Xfconf(params string[] args) => Xfconf(args, allowFailure: false);

    private static string Xfconf(string[] args, bool allowFailure) =>
        Run("xfconf-query", new[] { "-c", Channel }.Concat(args).ToArray(), allowFailure);

    private static string Run(string program, string[] args, bool allowFailure)
    {
        var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string a in args)
            info.ArgumentList.Add(a);
        using Process p = Process.Start(info) ?? throw new InvalidOperationException($"Couldn't run {program}.");
        string output = p.StandardOutput.ReadToEnd();
        string error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 && !allowFailure)
            throw new InvalidOperationException($"{program} {string.Join(' ', args)} failed: {error.Trim()}");
        return output;
    }

    private static bool Has(string program) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(d => d.Length > 0 && File.Exists(Path.Combine(d, program)));
}
