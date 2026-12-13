# AgentLine hooks

Claude Code hooks that record what each session is doing, for the taskbar app to show.

| File | What it is |
|---|---|
| `AgentLineHook.cs` | The hook program. Reads one event on stdin, writes one state file. |
| `build.ps1` | Compiles it to `bin\agentline-hook.exe` with the C# compiler built into Windows. No SDK needed. |
| `test-hook.ps1` | Builds it and checks it against sample events in a temporary folder. |
| `settings-snippet.json` | The hook entries the installer and `install.ps1` add, for reference or manual setup. |

## Install

The hooks are installed together with the app, by the installer or by `install.ps1` in the
repo root (see [the main README](../README.md#install)). Both put the hook program at
`%LOCALAPPDATA%\AgentLine\agentline-hook.exe` and have the app add the hook entries to
`~/.claude/settings.json` (`AgentLine.exe --install-hooks`, `src/AgentLine/HookSetup.cs`),
after backing it up, keeping your other settings and hooks. Running either again updates
AgentLine's entries in place; uninstalling removes them (`--remove-hooks`). Restart any
open Claude Code sessions afterwards.

For manual setup, build with `build.ps1`, copy `bin\agentline-hook.exe` anywhere, and
merge `settings-snippet.json` into `~/.claude/settings.json` with the real path.

## Test

```powershell
powershell -ExecutionPolicy Bypass -File hooks\test-hook.ps1
```

To watch it live after installing, run a Claude Code session and in another window:

```powershell
while ($true) { Clear-Host; Get-Content "$env:LOCALAPPDATA\AgentLine\state\*.json"; Start-Sleep 1 }
```

## State file format

One file per session: `%LOCALAPPDATA%\AgentLine\state\<session_id>.json`.
It's created when the session starts (or on the first prompt, for sessions started
before the hooks were installed), replaced as a whole on every event (never
half-written), and deleted when the session ends.

```json
{
  "version": 1,
  "session_id": "3f1c...",
  "state": "working",
  "action": "Editing auth.ts",
  "project": "my-project",
  "model": "claude-opus-5-5",
  "cwd": "C:\\code\\my-project",
  "event": "PreToolUse",
  "session_started_at": "2026-12-03T12:00:00.000Z",
  "turn_started_at": "2026-12-03T12:01:10.000Z",
  "updated_at": "2026-12-03T12:02:14.512Z",
  "prompt_id": "9b2e...",
  "claude_pid": 12345,
  "claude_started_at": "2026-12-03T11:58:02.1234567Z",
  "mode": "Accept edits",
  "turn_tool_calls": 12,
  "turn_files": ["C:\\code\\my-project\\src\\auth.ts"]
}
```

| Field | Meaning |
|---|---|
| `version` | Format version. Bumped if fields change meaning. |
| `state` | `working`, `needs_you` or `idle`. |
| `action` | Display text, one line, at most 120 characters. The widget cuts it to fit; the hover panel shows up to three lines. |
| `project` | Folder name of the project (not the full path). |
| `model` | Model id, e.g. `claude-opus-5-5`, as Claude Code reports it. `""` until known. The app shortens it to `Opus 5.5`. |
| `cwd` | Full working directory. Stays on this machine; for the app's own use. |
| `event` | Last hook event, for debugging. |
| `session_started_at` | When this file was first written. UTC, ISO 8601. |
| `turn_started_at` | When the current prompt was sent. The app shows elapsed time from here. |
| `updated_at` | When the file was last written. |
| `needs_you_since` | Only while `state` is `needs_you`: when it started waiting for you. Kept while it goes on waiting (the permission `Notification` comes ~6 s after `PermissionRequest`). The app shows the waiting time from here. |
| `prompt_id` | Claude Code's id for the prompt being worked on. Left out until an event has one. |
| `claude_pid` | Process id of the Claude Code running this session. Left out if the hook couldn't find it. |
| `claude_started_at` | That process's exact start time (UTC, 100 ns precision), since Windows reuses ids. |
| `mode` | The permission mode as display text (`Accept edits`, `Plan mode`, `Bypass permissions`, `Don't ask`, `Auto mode`; a new mode by its own name), `""` for the default mode or when not known. From `permission_mode`, which most events carry; an event without it keeps the last value. |
| `turn_tool_calls` | Tool calls this turn: +1 on every `PreToolUse`, 0 on a new turn, kept by a mid-turn message and after the turn ends. |
| `turn_files` | The distinct files edited this turn (`Edit`, `MultiEdit`, `Write`, `NotebookEdit`; paths compared ignoring case and slash style), at most 200. Reset like `turn_tool_calls`. The app shows only the count. |

`mode`, `turn_tool_calls` and `turn_files` were added in AgentLine 1.1.0 (format version still
1); files from older hooks lack them, and the app then leaves those stats out.

### How the hook finds Claude Code

Claude Code runs hooks through a shell, so the hook walks up its parent processes to
the first `claude.exe` (native install) or `node.exe` (npm install) and records its id
and start time. It looks again on every event, since a resumed session runs in a new
process, and keeps the last values if the lookup fails. This only asks Windows for the
process list; it reads nothing from the process.

### Events and what they set

| Event | `state` | `action` |
|---|---|---|
| `SessionStart` | `idle` for a new file, else unchanged | `Ready` for a new file, else unchanged. Sets `model` when the event has one |
| `UserPromptSubmit` | `working` | `Thinking` (restarts `turn_started_at`). Nothing changes for a mid-turn message, see below |
| `PreToolUse` | `working` | Tool summary, e.g. `Editing auth.ts`, `Run unit tests`, `Searching for TODO` |
| `PreToolUse` (AskUserQuestion) | `needs_you` | `Has a question` |
| `PreToolUse` (ExitPlanMode) | `needs_you` | `Plan ready for review` |
| `PermissionRequest` | `needs_you` | `Needs permission` (as the prompt appears) |
| `Notification` (`permission_prompt`) | `needs_you` | `Needs permission` (backup; arrives ~6 s after the prompt) |
| `Notification` (`elicitation_dialog`, `elicitation_url_dialog`, `agent_needs_input`) | `needs_you` | `Needs your input` |
| `Notification` (anything else, e.g. `idle_prompt`, `auth_success`) | unchanged | unchanged |
| `Stop` | `idle` | `Done` |
| `StopFailure` (the turn ended on an API error; fires instead of `Stop`) | `needs_you` | `API error: ` + Claude Code's error text (`last_assistant_message`, first line), e.g. `API error: Connection lost mid-response.`; without one, a short text for `error` (`rate limit reached`, `server overloaded`, ...) |
| `PostModelSwitch` | `idle` for a new file, else unchanged | `Ready` for a new file, else unchanged. Sets `model` from `to_model` |
| `SessionEnd` | file deleted | |

The app relies on `Ready` being written only for a new file: `idle` + `Ready` means the session
has not been prompted yet (e.g. tabs VS Code restores at startup). Such sessions are listed last
and left out of the widget's `+N`. No other event may set the action `Ready`.

For shell commands the action is Claude's own description of the command when it
gives one, otherwise `Running <first line of the command>`.

### Where the model comes from

No hook carries the model except two: `SessionStart` has `model` (Claude Code can
leave it out, for example after `/clear`), and `PostModelSwitch` (Claude Code
2.1.251 or later) has `to_model` after `/model`, an automatic fallback, opusplan
switching, or a resume. Every other event keeps the last value. The hook never
reads the transcript to find it. A session that was already running when the hooks
were installed has no model until it is restarted or you run `/model`.

The VS Code extension runs Claude Code in SDK mode (`--input-format stream-json`),
and there `SessionStart` never has `model` and no `PostModelSwitch` fires for the
default model (checked live). So a VS Code session shows no model until you pick one in
its model picker or run `/model`; that does fire `PostModelSwitch` (checked live).
Reading `"model"` from settings.json as a fallback was considered and left out: it is only
an alias like `opus`, and is wrong whenever the extension's picker chose another model.

### Messages sent mid-turn

`UserPromptSubmit` also fires for a message you send while Claude is still working, and
for a background agent's report arriving mid-turn. Those join the running turn: the event
carries the same `prompt_id` as the turn's other events (checked live), while a new prompt
gets a new one. So when the file says `working` or `needs_you` and the event's `prompt_id`
matches the stored one, the hook leaves the file alone and the elapsed time keeps counting
from the first prompt, as Claude Code's own timer does. After Esc the file still says
`working`, but the next prompt has a new id, so it starts a new turn.

### Notes for the app

- If Claude Code crashes or its terminal is closed with X, `SessionEnd` may never fire
  and the file stays. `claude_pid` and `claude_started_at` tell the app whether the
  process is still running.
- **A turn that ends on an API error** (connection lost, rate limit, overloaded) fires
  `StopFailure` instead of `Stop`. The file says `needs_you` with the error, since the user
  has to resend. A prompt after it always starts a new turn, even with the same `prompt_id`.
  Before this hook was added (2026-12-10, seen live) such a file stayed `working` until quiet.
  Checked live with Claude Code 2.1.340: a headless run that failed on sign-in fired
  `StopFailure` and the file read `needs_you`, `API error: Failed to authenticate: ...`.
- **No hook fires when you deny a permission prompt or press Esc**, and `Stop` doesn't
  run for an interrupted turn (both confirmed in the Claude Code hooks docs and in a
  live test). The file then keeps its last state, `needs_you` or `working`, until your
  next prompt. The app should not treat such a file as proof that Claude is still busy.
  For example, it could show a long-unchanged `working` or `needs_you` as quiet.
- **The hover panel's counts are approximate.** A tool call counts at `PreToolUse`, before any
  permission prompt, so a denied call still counts (no hook fires on a denial). Files changed
  by a shell command (`sed`, a script, a build) aren't in `turn_files`: only the editing tools'
  own file paths are. Hooks carry no token or cost figures, so the panel has none.
- **After you approve a permission prompt**, the state stays `needs_you` while that tool
  runs, until the next tool call or `Stop`. No hook fires on approval. `PostToolUse`
  would only help after the tool has finished, so it isn't used.

What the app does with this today: a file whose Claude Code process is gone (no process
with that id, or one with a different start time) is deleted. The widget is shown only while
at least one session remains. A `working` or `needs_you` file with no update for
10 minutes is shown grey as "no update for ...", and a file with no update for 24 hours
is ignored (the only limit for files without `claude_pid`). Apart from deleting dead
sessions' files, the app never changes state files.

Its Windows notifications rely on two things here: a wait starts when `state` becomes
`needs_you` or `needs_you_since` changes, and a turn has finished when the state goes from
`working`/`needs_you` to `idle` with the action `Done` (only `Stop` writes that).

## Privacy

The hook never reads the transcript, credentials or any file outside the state folder.
It never stores the prompt text, and it makes no network calls. Commands and file names
appear in `action` only as a short one-line summary; `cwd` and `turn_files` hold full paths,
which stay in the state folder on this machine (the app shows the folder and a count only).
