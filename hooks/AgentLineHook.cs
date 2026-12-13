// AgentLine hook.
//
// Claude Code runs this on SessionStart, UserPromptSubmit, PreToolUse, PermissionRequest,
// Notification, Stop, StopFailure, PostModelSwitch and SessionEnd, passing the event as JSON on stdin. It turns that event into one small
// state file per session, which the AgentLine taskbar app watches:
//
//     %LOCALAPPDATA%\AgentLine\state\<session_id>.json
//
// See hooks/README.md for the file format.
//
// Rules this program keeps:
//   - It never reads the transcript, credentials or anything outside the state folder,
//     and never stores the prompt text. No network access.
//   - It never blocks Claude: it prints nothing and always exits 0, even on errors.
//     (Exit code 2 from a PreToolUse hook would block the tool.) Printing nothing also
//     matters because SessionStart and PostModelSwitch output is added to Claude's context.
//
// Why C# and not a PowerShell script: this runs before every single tool call, so
// speed matters. Windows PowerShell took ~450 ms per call; this takes ~100 ms.
//
// Built with the C# compiler that ships inside Windows (.NET Framework 4.x), so no
// SDK is needed - see build.ps1. That compiler only knows C# 5, which is why this
// file avoids newer syntax such as $"..." strings and ?. operators.
//
// Set AGENTLINE_STATE_DIR to write somewhere else (used by the tests).
// AGENTLINE_PROCESS_NAMES (comma-separated, e.g. "pwsh.exe") changes which process counts
// as Claude Code when looking for it (also only for the tests).

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;   // JSON reader/writer built into .NET Framework

static class AgentLineHook
{
    const int StateVersion = 1;
    const int MaxActionLength = 120;   // the hover panel shows up to 3 lines of it
    const int MaxModelLength = 60;
    const int MaxTurnFiles = 200;      // edited files remembered per turn (only their count is shown)
    // The "..." character as one symbol. Written as a code so this file stays plain
    // ASCII, which the built-in compiler reads the same way on every system.
    const char Ellipsis = (char)0x2026;

    static int Main()
    {
        try
        {
            Run();
        }
        catch
        {
            // Never let a failure reach Claude Code.
        }
        return 0;
    }

    static void Run()
    {
        var json = new JavaScriptSerializer();
        json.MaxJsonLength = int.MaxValue;   // tool input can include whole file contents

        // Read the event as UTF-8 (file names and commands can be non-English).
        string raw;
        using (var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
        {
            raw = reader.ReadToEnd();
        }
        if (raw.Trim().Length == 0) return;

        var evt = json.DeserializeObject(raw) as Dictionary<string, object>;
        if (evt == null) return;

        string sessionId = GetString(evt, "session_id");
        string eventName = GetString(evt, "hook_event_name");

        // Session ids are UUIDs; refuse anything that could escape the state folder.
        if (!Regex.IsMatch(sessionId, "^[A-Za-z0-9_-]{1,128}$")) return;

        string stateDir = Environment.GetEnvironmentVariable("AGENTLINE_STATE_DIR");
        if (string.IsNullOrEmpty(stateDir))
        {
            stateDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AgentLine", "state");
        }
        string path = Path.Combine(stateDir, sessionId + ".json");

        // Claude can run tools in parallel, so several copies of this program may run
        // at once for the same session. A named mutex makes them take turns.
        using (var mutex = new Mutex(false, @"Local\AgentLine-" + sessionId))
        {
            bool locked;
            try { locked = mutex.WaitOne(2000); }
            catch (AbandonedMutexException) { locked = true; }   // previous holder crashed

            try
            {
                HandleEvent(json, evt, eventName, sessionId, stateDir, path);
            }
            finally
            {
                if (locked) mutex.ReleaseMutex();
            }
        }
    }

    static void HandleEvent(JavaScriptSerializer json, Dictionary<string, object> evt,
                            string eventName, string sessionId, string stateDir, string path)
    {
        if (eventName == "SessionEnd")
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        Directory.CreateDirectory(stateDir);   // does nothing if it already exists

        string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

        Dictionary<string, object> old = null;
        if (File.Exists(path))
        {
            try { old = json.DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>; }
            catch { }   // unreadable old file: start fresh
        }

        string cwd = GetString(evt, "cwd");
        string projectDir = Environment.GetEnvironmentVariable("CLAUDE_PROJECT_DIR");
        if (string.IsNullOrEmpty(projectDir)) projectDir = cwd;

        // Start from the previous state, so whatever this event doesn't change carries over.
        string oldState = Carry(old, "state", "idle");
        string state = oldState;
        string action = Carry(old, "action", "");
        string sessionStartedAt = Carry(old, "session_started_at", now);
        string turnStartedAt = Carry(old, "turn_started_at", now);
        // The model id, e.g. "claude-opus-5-5". Only SessionStart and PostModelSwitch carry
        // it, so every other event keeps the last value.
        string model = Carry(old, "model", "");
        // Which prompt the session is working on. Every event carries it, and a message
        // sent while Claude is still working keeps the id of the prompt it joins.
        string oldPromptId = Carry(old, "prompt_id", "");
        string promptId = GetString(evt, "prompt_id");
        if (promptId.Length == 0) promptId = oldPromptId;
        // The Claude Code process this session runs in, so the app can tell when it has
        // gone (terminal closed with X, crash: SessionEnd never runs then). Looked up on every
        // event because a resumed session runs in a new process; kept if the lookup fails.
        object claudePid = old != null && old.ContainsKey("claude_pid") ? old["claude_pid"] : null;
        object claudeStartedAt = old != null && old.ContainsKey("claude_started_at") ? old["claude_started_at"] : null;
        int foundPid;
        DateTime foundStart;
        if (FindClaudeProcess(out foundPid, out foundStart))
        {
            claudePid = foundPid;
            claudeStartedAt = foundStart.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");
        }
        // Stats for the hover panel, counted from the events alone (never the transcript):
        // tool calls this turn, and the distinct files edited this turn.
        int turnToolCalls = CarryInt(old, "turn_tool_calls");
        List<string> turnFiles = CarryList(old, "turn_files");
        // The permission mode as display text ("Accept edits"; "" for the default). Every
        // event should carry it; when one doesn't, the last value is kept.
        string mode = GetString(old, "mode");
        if (evt.ContainsKey("permission_mode")) mode = ModeLabel(GetString(evt, "permission_mode"));

        switch (eventName)
        {
            case "SessionStart":
                // Fires on startup, resume, /clear, compaction and fork. "model" can be missing
                // (e.g. after /clear); then the last known value is kept. Only a brand-new file
                // gets a state: compaction can happen mid-turn and must not change it.
                string startModel = GetString(evt, "model");
                if (startModel.Length > 0) model = startModel;
                if (old == null) action = "Ready";
                break;

            case "PostModelSwitch":
                // After /model, an automatic fallback, opusplan switching, or a resume.
                // (Claude Code 2.1.251 or later.) Changes the model only.
                string toModel = GetString(evt, "to_model");
                if (toModel.Length == 0) return;
                model = toModel;
                if (old == null) action = "Ready";
                break;

            case "UserPromptSubmit":
                // Also fires for a message typed while Claude is working, and for reports
                // from background agents. Those join the running turn and keep its
                // prompt_id, so they leave the clock and the state alone (as Claude Code's own
                // timer does). A new prompt gets a new id: new turn, the clock restarts.
                // After an API error (StopFailure) the turn is over, so even a resend that kept
                // the id starts a new one.
                if ((state == "working" || state == "needs_you")
                    && promptId.Length > 0 && promptId == oldPromptId
                    && Carry(old, "event", "") != "StopFailure")
                    return;
                state = "working";
                action = "Thinking";
                turnStartedAt = now;
                turnToolCalls = 0;
                turnFiles.Clear();
                break;

            case "PreToolUse":
                string tool = GetString(evt, "tool_name");
                Dictionary<string, object> toolInput = evt.ContainsKey("tool_input")
                    ? evt["tool_input"] as Dictionary<string, object> : null;
                // Counted before the permission prompt (if any), so a call that is then
                // denied still counts: no hook fires on a denial.
                turnToolCalls++;
                AddEditedFile(turnFiles, tool, toolInput);
                if (tool == "AskUserQuestion")
                {
                    state = "needs_you";
                    action = "Has a question";
                }
                else if (tool == "ExitPlanMode")
                {
                    state = "needs_you";
                    action = "Plan ready for review";
                }
                else
                {
                    state = "working";
                    action = FormatToolAction(tool, toolInput);
                }
                break;

            case "PermissionRequest":
                // Fires as Claude Code is about to show a permission prompt. This hook
                // prints nothing, so the prompt itself is left alone.
                state = "needs_you";
                action = "Needs permission";
                break;

            case "Notification":
                // Only some notifications mean "Claude is waiting for you". Others (sign-in,
                // plugins, the "still idle" reminder after Claude has finished) must not
                // change the state. Permission prompts are also caught earlier by
                // PermissionRequest; this notification only arrives ~6 s after the prompt.
                string type = GetString(evt, "notification_type");
                string message = GetString(evt, "message");
                if (type == "permission_prompt"
                    || (type.Length == 0 && message.IndexOf("permission", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    state = "needs_you";
                    action = "Needs permission";
                }
                else if (type == "elicitation_dialog" || type == "elicitation_url_dialog"
                         || type == "agent_needs_input")
                {
                    state = "needs_you";
                    action = "Needs your input";
                }
                else
                {
                    return;   // nothing to change
                }
                break;

            case "Stop":
                state = "idle";
                action = "Done";
                break;

            case "StopFailure":
                // Fires instead of Stop when the turn ends on an API error (connection lost,
                // rate limit, server overloaded...). Claude has stopped and the user has to
                // resend, so it counts as waiting for them.
                state = "needs_you";
                action = ErrorAction(evt);
                break;

            default:
                return;   // an event we weren't set up for: leave the file alone
        }

        // Dictionary keeps insertion order when nothing is removed, so this is the
        // field order in the file.
        var output = new Dictionary<string, object>();
        output["version"] = StateVersion;
        output["session_id"] = sessionId;
        output["state"] = state;
        output["action"] = LimitText(action, MaxActionLength);
        output["project"] = Leaf(projectDir);
        output["model"] = LimitText(model, MaxModelLength);
        output["cwd"] = cwd;
        output["event"] = eventName;
        output["session_started_at"] = sessionStartedAt;
        output["turn_started_at"] = turnStartedAt;
        output["updated_at"] = now;
        // When the session started waiting for the user. Kept while it goes on waiting
        // (the permission Notification arrives ~6 s after PermissionRequest), so the app can
        // show how long it has been waiting.
        if (state == "needs_you")
            output["needs_you_since"] = oldState == "needs_you" ? Carry(old, "needs_you_since", now) : now;
        if (promptId.Length > 0) output["prompt_id"] = promptId;
        if (claudePid != null && claudeStartedAt != null)
        {
            output["claude_pid"] = claudePid;
            output["claude_started_at"] = claudeStartedAt;
        }
        output["mode"] = mode;
        output["turn_tool_calls"] = turnToolCalls;
        output["turn_files"] = turnFiles;

        WriteAtomically(path, json.Serialize(output));
    }

    // Turns a tool call into short display text, e.g. "Editing auth.ts".
    static string FormatToolAction(string tool, Dictionary<string, object> input)
    {
        string file = Leaf(GetString(input, "file_path"));

        switch (tool)
        {
            case "Edit":
            case "MultiEdit":    return "Editing " + file;
            case "Write":        return "Writing " + file;
            case "Read":         return "Reading " + file;
            case "NotebookEdit": return "Editing " + Leaf(GetString(input, "notebook_path"));
            case "Bash":
            case "PowerShell":
                // Prefer Claude's own one-line summary of the command, when given.
                string desc = GetString(input, "description");
                return desc.Length > 0 ? desc : "Running " + GetString(input, "command");
            case "Grep":         return "Searching for " + GetString(input, "pattern");
            case "Glob":         return "Finding " + GetString(input, "pattern");
            case "WebFetch":
                Uri uri;
                if (Uri.TryCreate(GetString(input, "url"), UriKind.Absolute, out uri))
                    return "Fetching " + uri.Host;
                return "Fetching a web page";
            case "WebSearch":    return "Searching the web";
            case "Task":
            case "Agent":
                string agentDesc = GetString(input, "description");
                return agentDesc.Length > 0 ? "Agent: " + agentDesc : "Running an agent";
            case "TodoWrite":    return "Updating the plan";
            case "Skill":        return "Using skill " + GetString(input, "skill");
        }

        if (tool.StartsWith("mcp__"))
        {
            // MCP tools are named mcp__<server>__<tool>.
            string[] parts = tool.Split(new[] { "__" }, StringSplitOptions.None);
            if (parts.Length >= 3) return "Using " + parts[1] + ": " + parts[2];
        }
        return "Using " + tool;
    }

    // Remembers the file an editing tool works on, once per turn (paths compared ignoring
    // case and slash style, as Windows does). Only the count is shown.
    static void AddEditedFile(List<string> files, string tool, Dictionary<string, object> input)
    {
        string file;
        if (tool == "Edit" || tool == "MultiEdit" || tool == "Write") file = GetString(input, "file_path");
        else if (tool == "NotebookEdit") file = GetString(input, "notebook_path");
        else return;
        if (file.Length == 0 || files.Count >= MaxTurnFiles) return;
        string key = file.Replace('/', '\\');
        foreach (string f in files)
        {
            if (string.Equals(f.Replace('/', '\\'), key, StringComparison.OrdinalIgnoreCase)) return;
        }
        files.Add(file);
    }

    // Claude Code's permission mode as the text the panel shows. The default mode shows
    // nothing; a mode added later shows its own name with spaces ("fooBar" -> "Foo bar").
    static string ModeLabel(string mode)
    {
        switch (mode)
        {
            case "":
            case "default":           return "";
            case "acceptEdits":       return "Accept edits";
            case "plan":              return "Plan mode";
            case "bypassPermissions": return "Bypass permissions";
            case "dontAsk":           return "Don't ask";
            case "auto":              return "Auto mode";
        }
        string spaced = Regex.Replace(mode, "([a-z])([A-Z])", "$1 $2").ToLowerInvariant();
        return LimitText(char.ToUpperInvariant(spaced[0]) + spaced.Substring(1), 30);
    }

    // Writes the file in one step: write a temp file, then swap it in, so the app can
    // never see a half-written file. Retries briefly in case the app has it open.
    static void WriteAtomically(string path, string text)
    {
        string tmp = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        for (int i = 0; i < 10; i++)
        {
            try
            {
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                return;
            }
            catch (IOException) { Thread.Sleep(20); }
            catch (UnauthorizedAccessException) { Thread.Sleep(20); }
        }
        try { File.Delete(tmp); } catch { }
    }

    // ------------------------------------------------------------ finding Claude Code

    // Claude Code doesn't run hooks directly but through a shell (cmd or bash), so walk up
    // the chain of parent processes to the first one named claude.exe (the native install)
    // or node.exe (an npm install).
    // Returns its process id and start time; the app needs both, as Windows reuses ids.
    static bool FindClaudeProcess(out int pid, out DateTime startedUtc)
    {
        pid = 0;
        startedUtc = DateTime.MinValue;

        string namesSetting = Environment.GetEnvironmentVariable("AGENTLINE_PROCESS_NAMES");
        if (string.IsNullOrEmpty(namesSetting)) namesSetting = "claude.exe,node.exe";
        var names = new HashSet<string>(namesSetting.Split(','), StringComparer.OrdinalIgnoreCase);

        // One snapshot of every process: id -> (parent id, exe name).
        var parents = new Dictionary<int, int>();
        var exeNames = new Dictionary<int, string>();
        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == INVALID_HANDLE_VALUE) return false;
        try
        {
            var entry = new PROCESSENTRY32W();
            entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
            bool more = Process32FirstW(snapshot, ref entry);
            while (more)
            {
                parents[(int)entry.th32ProcessID] = (int)entry.th32ParentProcessID;
                exeNames[(int)entry.th32ProcessID] = entry.szExeFile;
                more = Process32NextW(snapshot, ref entry);
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        int current = System.Diagnostics.Process.GetCurrentProcess().Id;
        for (int depth = 0; depth < 10; depth++)
        {
            int parent;
            if (!parents.TryGetValue(current, out parent) || parent == 0) return false;
            string name;
            if (exeNames.TryGetValue(parent, out name) && names.Contains(name))
            {
                if (!TryGetStartTime(parent, out startedUtc)) return false;
                pid = parent;
                return true;
            }
            current = parent;
        }
        return false;
    }

    static bool TryGetStartTime(int pid, out DateTime startedUtc)
    {
        startedUtc = DateTime.MinValue;
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return false;
        try
        {
            long created, exited, kernel, user;
            if (!GetProcessTimes(handle, out created, out exited, out kernel, out user)) return false;
            startedUtc = DateTime.FromFileTimeUtc(created);
            return true;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    const uint TH32CS_SNAPPROCESS = 0x2;
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit,
                                       out long kernel, out long user);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    // The action for StopFailure. Claude Code's own error text when it gives one
    // (last_assistant_message, e.g. "API Error: Connection lost mid-response..."), as
    // "API error: ..."; otherwise a short text for the error type. This is Claude Code's error
    // message, not the transcript or a prompt.
    static string ErrorAction(Dictionary<string, object> evt)
    {
        string text = LimitText(GetString(evt, "last_assistant_message"), 200);
        const string prefix = "API Error:";
        if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            text = text.Substring(prefix.Length).Trim();
        if (text.Length > 0)
            return "API error: " + text;

        switch (GetString(evt, "error"))
        {
            case "rate_limit":            return "API error: rate limit reached";
            case "server_error":          return "API error: server overloaded";
            case "max_output_tokens":     return "API error: response too long";
            case "authentication_failed":
            case "oauth_org_not_allowed":
            case "account_on_hold":
            case "billing_error":
            case "cloud_credential_error": return "API error: account or sign-in problem";
            default:                      return "API error";
        }
    }

    // ------------------------------------------------------------ small helpers

    // Safe read of a text field from parsed JSON: "" when missing or not text.
    static string GetString(Dictionary<string, object> dict, string key)
    {
        object value;
        if (dict != null && dict.TryGetValue(key, out value) && value is string) return (string)value;
        return "";
    }

    // A whole number from the old file, 0 when missing or not a number.
    static int CarryInt(Dictionary<string, object> old, string key)
    {
        object value;
        if (old == null || !old.TryGetValue(key, out value) || value == null) return 0;
        try { return Math.Max(0, Convert.ToInt32(value)); }
        catch { return 0; }
    }

    // A list of texts from the old file (JSON arrays arrive as object[]), empty when missing.
    static List<string> CarryList(Dictionary<string, object> old, string key)
    {
        var list = new List<string>();
        object value;
        if (old == null || !old.TryGetValue(key, out value)) return list;
        var items = value as System.Collections.IEnumerable;
        if (items == null || value is string) return list;
        foreach (object item in items)
        {
            string text = item as string;
            if (text != null && list.Count < MaxTurnFiles) list.Add(text);
        }
        return list;
    }

    static string Carry(Dictionary<string, object> old, string key, string fallback)
    {
        string value = GetString(old, key);
        return value.Length > 0 ? value : fallback;
    }

    // Last part of a file or folder path, for either slash style.
    static string Leaf(string path)
    {
        string trimmed = path.TrimEnd('\\', '/');
        int i = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return i >= 0 ? trimmed.Substring(i + 1) : trimmed;
    }

    // First non-empty line, whitespace collapsed, cut with an ellipsis if too long.
    static string LimitText(string text, int max)
    {
        string line = "";
        foreach (string l in text.Split('\n'))
        {
            if (l.Trim().Length > 0) { line = l; break; }
        }
        line = Regex.Replace(line, @"\s+", " ").Trim();
        if (line.Length > max) line = line.Substring(0, max - 1).TrimEnd() + Ellipsis;
        return line;
    }
}
