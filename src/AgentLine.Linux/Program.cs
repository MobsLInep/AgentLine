using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AgentLine;

/// <summary>
/// AgentLine on Linux, for now without a window. Reads the same state files as the Windows app
/// (~/.local/share/AgentLine/state, AGENTLINE_STATE_DIR to override) and sets up the same hooks.
///   agentline --install-hooks | --remove-hooks
///       Adds or removes AgentLine's entries in ~/.claude/settings.json and, when Codex is
///       installed, ~/.codex/hooks.json (HookSetup: backups, other hooks kept, a file that isn't
///       valid JSON left alone). Exit code 0, or 1 with the reason in error.log.
///   agentline status [--json]
///       The sessions in the widget's order (SessionState.Ordered) with what the widget shows,
///       for status bars. Plain: the first session's line. --json: an object a Waybar custom
///       module reads as it is (text, tooltip, class, alt), plus every session in "sessions".
///   agentline process-check &lt;pid&gt; [&lt;agent_started_at&gt;]
///       For tests: the process's start time as the hook writes it, or with a start time,
///       "running" / "not running" as the app decides it (ProcessCheck).
///   agentline process-check &lt;pid&gt; --ticks [&lt;agent_start_ticks&gt; &lt;agent_boot_id&gt;]
///       The same with the start in clock ticks and the boot id, which the app compares when
///       a state file has them: without them, prints both for the process.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            if (HookSetup.RunFromCommandLine(args) is int exitCode)
            {
                if (args.Contains("--install-hooks") && !File.Exists(HookSetup.HookExe))
                    Console.Error.WriteLine($"Note: the hooks run {HookSetup.HookExe}, which isn't there yet.");
                if (exitCode != 0)
                    Console.Error.WriteLine($"Some hook settings were left as they were; the reason is in {ErrorLog.Path}.");
                return exitCode;
            }
            if (args.Length >= 1 && args[0] == "status")
                return Status(json: args.Contains("--json"));
            if (args.Length >= 3 && args[0] == "process-check" && args[2] == "--ticks" && int.TryParse(args[1], out int ticksPid))
                return ProcessCheckTicksCommand(ticksPid, args.Length >= 5 ? args[3] : null, args.Length >= 5 ? args[4] : null);
            if (args.Length >= 2 && args[0] == "process-check" && int.TryParse(args[1], out int pid))
                return ProcessCheckCommand(pid, args.Length >= 3 ? args[2] : null);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("agentline " + string.Join(' ', args), ex);
            Console.Error.WriteLine($"Failed: {ex.Message}");
            return 1;
        }

        Console.Error.WriteLine("Usage: agentline --install-hooks | --remove-hooks | status [--json]");
        return 2;
    }

    // ---- status ----

    private static int Status(bool json)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var sessions = new List<SessionState>();
        try
        {
            if (Directory.Exists(SessionState.FolderPath))
            {
                foreach (string file in Directory.EnumerateFiles(SessionState.FolderPath, "*.json"))
                {
                    // A session whose agent has gone is left out. The file stays: clearing it
                    // away is the app's job (SessionStore), and this command only reads.
                    if (SessionState.TryLoad(file) is SessionState s && !s.IsDead())
                        sessions.Add(s);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder went away mid-listing: show what was read.
        }

        // As the widget does: Ready sessions only if the user wants them, then its order.
        List<SessionState> ordered = SessionState.Ordered(
            sessions.Where(s => Settings.Current.ShowReadySessions || !s.IsReady), now);
        int others = ordered.Skip(1).Count(s => !s.IsReady);

        if (!json)
        {
            if (ordered.Count > 0)
                Console.WriteLine(Line(ordered[0], now) + (others > 0 ? $"  +{others}" : ""));
            return 0;
        }

        var options = new JsonWriterOptions { Indented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, options))
        {
            w.WriteStartObject();
            SessionState? first = ordered.FirstOrDefault();
            string firstState = first == null ? "none" : StateName(first.GetDisplayState(now));
            w.WriteString("text", first == null ? "" : Line(first, now) + (others > 0 ? $" +{others}" : ""));
            w.WriteString("tooltip", string.Join("\n", ordered.Select(s => s.AgentName + ": " + Line(s, now))));
            w.WriteString("class", firstState);
            w.WriteString("alt", firstState);
            w.WriteNumber("others", others);
            w.WriteStartArray("sessions");
            foreach (SessionState s in ordered)
            {
                DisplayState state = s.GetDisplayState(now);
                w.WriteStartObject();
                w.WriteString("agent", s.Agent);
                w.WriteString("agent_name", s.AgentName);
                w.WriteString("session_id", s.SessionId);
                w.WriteString("state", StateName(state));
                w.WriteString("action", s.ActionWithSummary());
                w.WriteString("project", s.Project);
                w.WriteString("model", ModelName.Shorten(s.Model));
                w.WriteString("model_id", s.Model);
                w.WriteString("time", TimeFor(s, state, now));
                w.WriteBoolean("ready", s.IsReady);
                w.WriteString("cwd", s.Cwd);
                w.WriteString("mode", s.Mode ?? "");
                if (s.TurnToolCalls is int calls) w.WriteNumber("turn_tool_calls", calls);
                if (s.TurnFiles is { } files) w.WriteNumber("turn_files", files.Count);
                if (s.AgentPid is int pid) w.WriteNumber("agent_pid", pid);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
        return 0;
    }

    // The widget's two lines in one, parts joined by a middle dot (\u00b7):
    // "Editing auth.ts . my-project . Opus 5.5 . 2m 04s".
    private static string Line(SessionState s, DateTimeOffset now)
    {
        DisplayState state = s.GetDisplayState(now);
        var parts = new List<string> { s.ActionWithSummary() };
        if (s.Project.Length > 0) parts.Add(s.Project);
        string model = ModelName.Shorten(s.Model);
        if (model.Length > 0) parts.Add(model);
        parts.Add(TimeFor(s, state, now));
        return string.Join(" \u00b7 ", parts);
    }

    private static string StateName(DisplayState state) => state switch
    {
        DisplayState.Working => "working",
        DisplayState.NeedsYou => "needs_you",
        DisplayState.Quiet => "quiet",
        _ => "idle",
    };

    // TimeFor, FormatElapsed and FormatRough are copied from SessionRow.xaml.cs (not brief),
    // which can't be linked here because it is a WPF control. Keep them the same.
    private static string TimeFor(SessionState session, DisplayState state, DateTimeOffset now) => state switch
    {
        DisplayState.Working => FormatElapsed(now - (session.TurnStartedAt ?? now)),
        DisplayState.NeedsYou => FormatElapsed(now - (session.NeedsYouSince ?? session.UpdatedAt ?? now)),
        DisplayState.Quiet => "no update for " + FormatRough(session.SinceUpdate(now)),
        _ => session.SinceUpdate(now) < TimeSpan.FromMinutes(1)
            ? "Just now"
            : FormatRough(session.SinceUpdate(now)) + " ago",
    };

    private static string FormatElapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }

    private static string FormatRough(TimeSpan t)
    {
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h";
        return $"{Math.Max(1, (int)t.TotalMinutes)}m";
    }

    // ---- process-check (tests) ----

    private static int ProcessCheckCommand(int pid, string? startedAt)
    {
        if (startedAt == null)
        {
            string? text = ProcessCheck.StartTimeText(pid);
            Console.WriteLine(text ?? "none");
            return text != null ? 0 : 1;
        }
        DateTimeOffset started = DateTimeOffset.Parse(startedAt, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        bool running = ProcessCheck.IsRunning(pid, started);
        Console.WriteLine(running ? "running" : "not running");
        return running ? 0 : 1;
    }

    private static int ProcessCheckTicksCommand(int pid, string? startTicks, string? bootId)
    {
        if (startTicks == null || bootId == null)
        {
            long? ticks = ProcessCheck.StartTicks(pid);
            Console.WriteLine(ticks is long t ? $"{t} {ProcessCheck.BootId()}" : "none");
            return ticks != null ? 0 : 1;
        }
        bool running = ProcessCheck.IsRunning(pid, long.Parse(startTicks, CultureInfo.InvariantCulture), bootId);
        Console.WriteLine(running ? "running" : "not running");
        return running ? 0 : 1;
    }
}
