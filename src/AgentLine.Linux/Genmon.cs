using System.Text;
using System.Xml.Linq;

namespace AgentLine;

/// <summary>
/// The widget in the XFCE panel: `agentline status --genmon` prints what the Generic Monitor
/// plugin (xfce4-genmon-plugin) shows, and the plugin runs it every second. It reads the state
/// folder only. What it prints, in genmon's tags:
///   img       the session's agent logo in its state colour (a PNG in ~/.cache/AgentLine),
///             fading on every other second while it needs you, as the Windows logo pulses;
///   txt       line 1 (the action) and line 2 (project | model, time, +N) in Pango markup,
///             line 2 in JetBrains Mono; one line on a panel too low for two;
///   tool      the tooltip: the session in full, then the others;
///   click     (and txtclick) opens the hover panel of the running app: agentline flyout.
/// Nothing at all while no session is open or the widget is hidden (Show the widget off).
/// The settings for the widget apply: size (logo only), project, model, time and +N.
/// </summary>
public static class Genmon
{
    private const int MaxActionLength = 40;   // the panel has no room to cut text itself

    /// <summary>
    /// Where the running app keeps the output ready (in $XDG_RUNTIME_DIR, in memory), rewritten
    /// on every refresh. The ~/.local/bin launcher prints it while it is fresh instead of
    /// starting .NET once a second (~3 ms instead of ~130 ms of CPU each time).
    /// </summary>
    public static string CachePath => Path.Combine(Path.GetDirectoryName(Instance.SocketPath)!, "genmon.txt");

    /// <summary>Writes the output for the launcher to print, when it has changed.</summary>
    public static void WriteCache(string output)
    {
        try
        {
            string file = CachePath;
            if (File.Exists(file) && File.ReadAllText(file) == output)
            {
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow);   // still fresh
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", output);
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The launcher then runs the command itself.
        }
    }

    public static string Output(DateTimeOffset now, Palette palette, int panelSize, List<SessionState>? orderedSessions = null)
    {
        Settings settings = Settings.Current;
        List<SessionState> ordered = orderedSessions ?? Sessions.Ordered(Sessions.Load(clearDead: false), now);
        if (!settings.ShowWidget || ordered.Count == 0)
            return "<txt></txt>";

        SessionState s = ordered[0];
        DisplayState state = s.GetDisplayState(now);
        int others = Sessions.Others(ordered);
        var output = new StringBuilder();

        // The logo: about half the panel's height, as the widget's logo is to the taskbar's.
        int iconSize = Math.Clamp(panelSize / 2, 14, 32);
        string colour = palette.Rgb(Display.StateBrushKey(state, s.Agent));
        if (state == DisplayState.NeedsYou && now.ToUnixTimeSeconds() % 2 == 1)
            colour = "#59" + colour[1..];   // 35 %: the Windows pulse fades to 0.35
        output.Append("<img>").Append(Logos.Png(s.Agent, colour, iconSize)).Append("</img>");

        if (settings.WidgetSize != WidgetSize.LogoOnly)
        {
            string primary = palette.Rgb(state == DisplayState.NeedsYou ? "NeedsYouBrush" : "PrimaryTextBrush");
            string secondary = palette.Rgb("SecondaryTextBrush");
            string separator = palette.Rgb("IdleBrush");
            string action = Cut(s.ActionWithSummary(), MaxActionLength);
            string time = settings.ShowTime ? Display.TimeFor(s, state, now, brief: true) : "";
            string count = settings.ShowOtherCount && others > 0 ? $"+{others}" : "";

            var line2 = new StringBuilder();
            string project = settings.ShowProject ? Cut(s.Project, 24) : "";
            string model = settings.ShowModel ? ModelName.Shorten(s.Model) : "";
            if (project.Length > 0) line2.Append(Span(project, secondary));
            if (project.Length > 0 && model.Length > 0) line2.Append(Span(" | ", separator));
            if (model.Length > 0) line2.Append(Span(model, secondary));
            if (time.Length > 0) line2.Append(line2.Length > 0 ? "  " : "").Append(Span(time, secondary, mono: true));
            if (count.Length > 0) line2.Append(line2.Length > 0 ? "  " : "").Append(Span(count, secondary, mono: true));

            output.Append("<txt>");
            if (panelSize >= 30 && line2.Length > 0)
            {
                // Two lines: the action a little larger and bold, as on the widget (12 / 11 DIP).
                output.Append($"<span size='9pt' weight='bold' foreground='{primary}'>{Escape(action)}</span>\n");
                output.Append($"<span size='8pt'>{line2}</span>");
            }
            else
            {
                // A low panel: one line, the action then the time and +N.
                output.Append($"<span weight='bold' foreground='{primary}'>{Escape(action)}</span>");
                if (time.Length > 0) output.Append("  ").Append(Span(time, secondary, mono: true));
                if (count.Length > 0) output.Append("  ").Append(Span(count, secondary, mono: true));
            }
            output.Append("</txt>");
        }

        output.Append("<tool>").Append(Escape(Tooltip(ordered, now))).Append("</tool>");
        string click = SelfLaunch.Command("flyout");
        output.Append("<click>").Append(Escape(click)).Append("</click>");
        output.Append("<txtclick>").Append(Escape(click)).Append("</txtclick>");
        return output.ToString();
    }

    /// <summary>The first session in full, then one line for each of the others.</summary>
    public static string Tooltip(List<SessionState> ordered, DateTimeOffset now)
    {
        if (ordered.Count == 0)
            return "No Claude Code or Codex session is open.";
        var lines = new List<string> { ordered[0].AgentName };
        lines.AddRange(Display.DetailLines(ordered[0], now));
        if (ordered.Count > 1)
        {
            lines.Add("");
            lines.AddRange(ordered.Skip(1).Select(s => s.AgentName + ": " + Display.Line(s, now)));
        }
        return string.Join("\n", lines);
    }

    private static string Span(string text, string colour, bool mono = false) =>
        $"<span foreground='{colour}'{(mono ? " font_family='JetBrains Mono'" : "")}>{Escape(text)}</span>";

    private static string Cut(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "\u2026";

    // Pango markup (and genmon's tags, which it finds by their text) need these escaped.
    private static string Escape(string text) => text
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("'", "&#39;").Replace("\"", "&quot;");

    /// <summary>
    /// The panel's height in pixels, from XFCE's saved panel settings (the first panel with a
    /// Generic Monitor in it, else the first panel); 32 when they can't be read.
    /// </summary>
    public static int PanelSize()
    {
        try
        {
            string file = Path.Combine(SelfLaunch.ConfigHome(), "xfce4", "xfconf", "xfce-perchannel-xml", "xfce4-panel.xml");
            XElement root = XDocument.Load(file).Root!;
            XElement? panels = root.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == "panels");
            var genmonIds = root.Elements("property").Where(p => (string?)p.Attribute("name") == "plugins")
                .SelectMany(p => p.Elements("property"))
                .Where(p => (string?)p.Attribute("value") == "genmon")
                .Select(p => ((string?)p.Attribute("name") ?? "").Replace("plugin-", ""))
                .ToHashSet();
            int? first = null;
            foreach (XElement panel in panels?.Elements("property") ?? Enumerable.Empty<XElement>())
            {
                int size = int.TryParse((string?)panel.Elements("property")
                    .FirstOrDefault(p => (string?)p.Attribute("name") == "size")?.Attribute("value"), out int v) ? v : 0;
                if (size <= 0) continue;
                first ??= size;
                bool hasGenmon = panel.Elements("property").Where(p => (string?)p.Attribute("name") == "plugin-ids")
                    .SelectMany(p => p.Elements("value")).Any(v2 => genmonIds.Contains((string?)v2.Attribute("value") ?? ""));
                if (hasGenmon) return size;
            }
            return first ?? 32;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or NullReferenceException)
        {
            return 32;
        }
    }
}
