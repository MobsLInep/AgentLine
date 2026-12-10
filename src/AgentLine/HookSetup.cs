using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentLine;

/// <summary>
/// Adds AgentLine's hook entries to Claude Code's settings file (~/.claude/settings.json), or
/// removes them, leaving every other setting and every other hook as it is. Run by the
/// installer and install.ps1 as `AgentLine.exe --install-hooks` / `--remove-hooks` (see App);
/// that run shows no window and exits with 0 (done, or nothing to change) or 1 (failed, and
/// the reason is in error.log).
///
/// The file is only rewritten when the result differs from what is there, and then the
/// original is first copied to settings.json.agentline-backup-&lt;time&gt; next to it. A file
/// that isn't valid JSON is never touched.
/// </summary>
public static class HookSetup
{
    // The events the hook program handles (hooks/README.md).
    private static readonly string[] Events =
    [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PermissionRequest", "Notification",
        "Stop", "StopFailure", "PostModelSwitch", "SessionEnd",
    ];

    // These events take a tool-name matcher; "*" means every tool.
    private static readonly string[] ToolEvents = ["PreToolUse", "PermissionRequest"];

    // How our own entries are recognised: their command names the hook program.
    private const string Marker = "agentline-hook";

    /// <summary>Where the installer puts the hook program (the About section checks it too).</summary>
    public static readonly string HookExe = Path.Combine(ErrorLog.Folder, "agentline-hook.exe");

    public static readonly string DefaultSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    // Claude Code may run hook commands through Git Bash on Windows, so forward slashes and a
    // quoted path: that form works in bash, cmd and PowerShell alike.
    private static string HookCommand => "\"" + HookExe.Replace('\\', '/') + "\"";

    /// <summary>
    /// Handles `--install-hooks` / `--remove-hooks` (optionally `--settings-path &lt;file&gt;`, for
    /// tests). Returns the exit code, or null when the arguments ask for neither.
    /// </summary>
    public static int? RunFromCommandLine(string[] args)
    {
        bool install = args.Contains("--install-hooks");
        bool remove = args.Contains("--remove-hooks");
        if (!install && !remove)
            return null;

        string path = DefaultSettingsPath;
        int at = Array.IndexOf(args, "--settings-path");
        if (at >= 0 && at + 1 < args.Length)
            path = args[at + 1];

        try
        {
            Change(path, install);
            return 0;
        }
        catch (Exception ex)
        {
            ErrorLog.Write(install ? "Adding the Claude Code hooks" : "Removing the Claude Code hooks", ex);
            return 1;
        }
    }

    /// <summary>Adds (install true) or removes AgentLine's hooks in the given settings file.</summary>
    public static void Change(string path, bool install)
    {
        string text = File.Exists(path) ? File.ReadAllText(path) : "";
        JsonObject settings;
        if (string.IsNullOrWhiteSpace(text))
        {
            settings = new JsonObject();
        }
        else
        {
            // Throws on anything that isn't a plain JSON object, so such a file is left alone.
            settings = JsonNode.Parse(text) as JsonObject
                ?? throw new InvalidDataException($"{path} does not hold a JSON object; left untouched.");
        }
        JsonNode? before = settings.DeepClone();

        JsonObject hooks;
        if (settings["hooks"] is JsonObject existing)
            hooks = existing;
        else if (settings["hooks"] is null)
            settings["hooks"] = hooks = new JsonObject();
        else
            throw new InvalidDataException($"\"hooks\" in {path} is not an object; left untouched.");

        RemoveOurs(hooks);
        if (install)
        {
            foreach (string evt in Events)
                AddOurs(hooks, evt);
        }
        if (hooks.Count == 0)
            settings.Remove("hooks");

        // Nothing to change (already installed, or nothing to remove): don't rewrite the file,
        // or every reinstall would leave another identical backup behind.
        bool unchanged = text.Trim().Length == 0
            ? settings.Count == 0
            : JsonNode.DeepEquals(before, settings);
        if (unchanged)
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path))
            File.Copy(path, $"{path}.agentline-backup-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            // Keep characters such as < > & ' and non-English text readable rather than \u-escaped.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        // Written to a temporary file first, then swapped in, so the settings file is never
        // left half-written.
        string temp = path + ".agentline-tmp";
        File.WriteAllText(temp, settings.ToJsonString(options) + Environment.NewLine, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    // Removes every AgentLine entry. A group left with no hooks goes, and an event left with
    // no groups goes too. Anything not shaped like a hook list is left as it is.
    private static void RemoveOurs(JsonObject hooks)
    {
        foreach (string evt in hooks.Select(p => p.Key).ToList())
        {
            if (hooks[evt] is not JsonArray groups)
                continue;
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                if (groups[i] is not JsonObject group || group["hooks"] is not JsonArray inner)
                    continue;
                for (int j = inner.Count - 1; j >= 0; j--)
                {
                    if (IsOurs(inner[j]))
                        inner.RemoveAt(j);
                }
                if (inner.Count == 0)
                    groups.RemoveAt(i);
            }
            if (groups.Count == 0)
                hooks.Remove(evt);
        }
    }

    private static bool IsOurs(JsonNode? hook) =>
        hook is JsonObject o
        && o["command"] is JsonValue v
        && v.TryGetValue(out string? command)
        && command.Contains(Marker, StringComparison.OrdinalIgnoreCase);

    // Appends our entry to the event's list, after any hooks the user already has there.
    private static void AddOurs(JsonObject hooks, string evt)
    {
        var entry = new JsonObject();
        if (ToolEvents.Contains(evt))
            entry["matcher"] = "*";
        entry["hooks"] = new JsonArray(new JsonObject
        {
            ["type"] = "command",
            ["command"] = HookCommand,
            ["timeout"] = 10,
        });

        if (hooks[evt] is JsonArray groups)
            groups.Add(entry);
        else if (hooks[evt] is null)
            hooks[evt] = new JsonArray(entry);
        else
            throw new InvalidDataException($"\"hooks.{evt}\" is not a list; left untouched.");
    }
}
