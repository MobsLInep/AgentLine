# AgentLine hooks

Claude Code hooks that record what each session is doing, for the taskbar app to show.

| File | What it is |
|---|---|
| `AgentLineHook.cs` | The hook program. Reads one event on stdin, writes one state file. |
| `build.ps1` | Compiles it to `bin\agentline-hook.exe` with the C# compiler built into Windows. No SDK needed. |
| `install.ps1` | Builds it, copies it to `%LOCALAPPDATA%\AgentLine\`, adds the hooks to `~/.claude/settings.json`. |
| `test-hook.ps1` | Builds it and checks it against sample events in a temporary folder. |
| `settings-snippet.json` | The hook entries `install.ps1` adds, for reference or manual setup. |

## Install

```powershell
powershell -ExecutionPolicy Bypass -File hooks\install.ps1
```

It shows what it will change and asks first. It backs up `settings.json` and keeps
your other settings and hooks. Running it again updates AgentLine's entries in place.
Restart any open Claude Code sessions afterwards.

To remove everything (the hook entries, the copied exe and the state folder):

```powershell
powershell -ExecutionPolicy Bypass -File hooks\install.ps1 -Uninstall
```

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
  "updated_at": "2026-12-03T12:02:14.512Z"
}
```

| Field | Meaning |
|---|---|
| `version` | Format version. Bumped if fields change meaning. |
| `state` | `working`, `needs_you` or `idle`. |
| `action` | Display text, one line, at most 60 characters. |
| `project` | Folder name of the project (not the full path). |
| `model` | Model id, e.g. `claude-opus-5-5`, as Claude Code reports it. `""` until known. The app shortens it to `Opus 5.5`. |
| `cwd` | Full working directory. Stays on this machine; for the app's own use. |
| `event` | Last hook event, for debugging. |
| `session_started_at` | When this file was first written. UTC, ISO 8601. |
| `turn_started_at` | When the current prompt was sent. The app shows elapsed time from here. |
| `updated_at` | When the file was last written. |

### Events and what they set

| Event | `state` | `action` |
|---|---|---|
| `SessionStart` | `idle` for a new file, else unchanged | `Ready` for a new file, else unchanged. Sets `model` when the event has one |
| `UserPromptSubmit` | `working` | `Thinking` (restarts `turn_started_at`) |
| `PreToolUse` | `working` | Tool summary, e.g. `Editing auth.ts`, `Run unit tests`, `Searching for TODO` |
| `PreToolUse` (AskUserQuestion) | `needs_you` | `Has a question` |
| `PreToolUse` (ExitPlanMode) | `needs_you` | `Plan ready for review` |
| `PermissionRequest` | `needs_you` | `Needs permission` (as the prompt appears) |
| `Notification` (`permission_prompt`) | `needs_you` | `Needs permission` (backup; arrives ~6 s after the prompt) |
| `Notification` (`elicitation_dialog`, `elicitation_url_dialog`, `agent_needs_input`) | `needs_you` | `Needs your input` |
| `Notification` (anything else, e.g. `idle_prompt`, `auth_success`) | unchanged | unchanged |
| `Stop` | `idle` | `Done` |
| `PostModelSwitch` | unchanged | unchanged. Sets `model` from `to_model` |
| `SessionEnd` | file deleted | |

For shell commands the action is Claude's own description of the command when it
gives one, otherwise `Running <first line of the command>`.

### Where the model comes from

No hook carries the model except two: `SessionStart` has `model` (Claude Code can
leave it out, for example after `/clear`), and `PostModelSwitch` (Claude Code
2.1.251 or later) has `to_model` after `/model`, an automatic fallback, opusplan
switching, or a resume. Every other event keeps the last value. The hook never
reads the transcript to find it. A session that was already running when the hooks
were installed has no model until it is restarted or you run `/model`.

### Notes for the app

- If Claude Code crashes, `SessionEnd` never fires and the file stays. Treat a file
  whose `updated_at` is very old (and whose state isn't `working`) as stale.
- **No hook fires when you deny a permission prompt or press Esc**, and `Stop` doesn't
  run for an interrupted turn (both confirmed in the Claude Code hooks docs and in a
  live test). The file then keeps its last state, `needs_you` or `working`, until your
  next prompt. The app should not treat such a file as proof that Claude is still busy.
  For example, it could show a long-unchanged `working` or `needs_you` as quiet.
- **After you approve a permission prompt**, the state stays `needs_you` while that tool
  runs, until the next tool call or `Stop`. No hook fires on approval. `PostToolUse`
  would only help after the tool has finished, so it isn't used.

What the app does with this today: a `working` or `needs_you` file with no update for
10 minutes is shown grey as "no update for ...", and a file with no update for 24 hours
is ignored. The app never deletes or changes state files.

## Privacy

The hook never reads the transcript, credentials or any file outside the state folder.
It never stores the prompt text, and it makes no network calls. Commands and file names
appear in `action` only as a short one-line summary.
