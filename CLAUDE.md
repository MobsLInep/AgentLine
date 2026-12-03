# CLAUDE.md

Context for Claude Code sessions working on AgentLine. Read README.md for the full plan and design.

## What this is

A Windows 11 taskbar widget (FluentFlyout-style rounded box) that shows the live state of
Claude Code sessions: working / needs you / idle, the current action, project and elapsed time.

## About the owner

- Not experienced in C#. Explain C#/WPF/Win32 choices briefly when they're not obvious, and
  prefer simple, readable code over clever patterns.
- Wants a minimal UI with Claude-inspired greys and one orange accent. Nothing flashy or
  "AI-generated looking": no gradients, glow, emoji or icon packs. The one agreed exception
  is the single-colour Claude logo in the box (trademark note at the end of README.md).

## Architecture (agreed)

- **Data:** Claude Code hooks → a small script writes `%LOCALAPPDATA%\AgentLine\state\<session_id>.json`
  → the app watches that folder.
- **Hooks used:** SessionStart, UserPromptSubmit, PreToolUse, PermissionRequest, Notification, Stop,
  PostModelSwitch, SessionEnd.
  PermissionRequest was added after a live test: the permission Notification only fires
  ~6 s after the prompt. No hook fires on a denied prompt or Esc (see hooks/README.md).
- **App:** C# / WPF. A borderless, topmost, non-activating window placed over the taskbar, just left
  of the tray overflow (^) button. Windows 11 has no deskband API, so this is the only option.
- **Display:** the latest/current session in the box, other sessions in a hover flyout.
  Clicking focuses that session's terminal.

## Hard rules

- **Safe by design:** never read Claude credentials/OAuth tokens, cookies or transcripts, and make
  no network calls. Only the local state folder is shared between the hook script and the app.
- Don't edit the user's real `~/.claude/settings.json` without asking. Provide the hook config
  as a file in the repo plus install instructions or an install script the user runs.
- The repo is private for now and may be open-sourced later, so commit nothing personal: no
  usernames, absolute home paths, emails, device names or tokens. Use `%LOCALAPPDATA%` / `~`.

## Palette

| Role | Hex |
|---|---|
| Box background | `#262624` |
| Border | `#3a3a37` |
| Primary text | `#e8e6e1` |
| Secondary text | `#8f8d87` |
| Accent / working | `#d97757` |
| Needs you | `#e5a54b` |
| Idle | `#6b6a66` |

## Layout

```
AgentLine/
  README.md       plan, design, milestones
  CLAUDE.md       this file
  src/AgentLine/  C# / WPF app (dotnet build src/AgentLine -c Release)
  hooks/          hook program (C#), build/install/test scripts, state format docs
```

## Environment notes

- The .NET 9 SDK is installed; the app targets `net9.0-windows`.
- The hook (`hooks/AgentLineHook.cs`) is deliberately built with the C# compiler that
  ships in Windows (`csc.exe`, .NET Framework 4.x), so it needs no SDK. That compiler only
  supports C# 5: no `$"..."`, `?.`, `nameof`, etc. Keep that file plain ASCII.
- The hook runs before every tool call, so speed matters: ~100 ms as an exe vs ~450 ms
  as a Windows PowerShell script (measured). Don't move it back to PowerShell.
- Shell is PowerShell or Git Bash on Windows 11.

## Current status

Milestone 1 is done: `hooks/` has the hook exe source, install/uninstall script, tests
(`hooks/test-hook.ps1`, all passing) and the state file format in `hooks/README.md`.
The owner has the hooks installed via `install.ps1`.

Milestone 2 is done: `src/AgentLine/` draws the box left of the tray's ^ button
(`TrayNotifyWnd`'s left edge is exactly that button on Windows 11). Right-click to exit;
a named mutex keeps it single-instance.

Milestone 3 is done: `SessionStore.cs` watches the state folder (FileSystemWatcher, 100 ms
debounce, keeps the last good copy of a file caught mid-swap, full re-scan every 5 s as a
backup and to pick up a folder created later). `SessionState.PickCurrent` chooses the session:
needs-you > working > rest. Working/needs-you unchanged for 10 min shows as grey "quiet";
files untouched for 24 h are ignored. The needs-you state icon pulses (opacity fade). Elapsed time
ticks on the 1 s timer. `AGENTLINE_STATE_DIR` overrides the folder for testing.
The taskbar-click flicker fix is in: SetWinEventHook(EVENT_SYSTEM_FOREGROUND) re-asserts
HWND_TOPMOST on every foreground change (and once more at Background priority), with the
1 s timer as backup. The owner tested it: a very slight blink remains, acceptable for now.
Fallback if it ever matters: make Shell_TrayWnd the owner window (must recreate on Explorer
restart). Right-click menu: topmost re-asserts are paused while it's open (else the box
covers it), and the box is given focus in ContextMenuOpening so clicks elsewhere/Esc close
it. Focusing the menu itself after it opens makes WPF close it at once; don't do that.

UI revamp (before milestone 4, owner approved): corner radius 4 (matches the taskbar's own
buttons). The dot is now `StateIcon`, the Claude logo (`Assets/ClaudeLogo.xaml`, path data
from Simple Icons, merged in `App.xaml`) tinted with the state colour. Semi-bold action line,
amber when needs-you; project left and time right-aligned on line 2; a divider and `+N` count
of other non-stale sessions on the right, hidden when zero (the flyout's entry point).
Only Claude Code is supported, so the logo is always Claude's; other agent CLIs could be
added later via their own hooks, and the icon would then show which tool a session uses.

Model on line 2 (`AgentLine | Opus 5.5`): the hook stores `model` from SessionStart (`model`,
may be omitted, then the last value is kept) and PostModelSwitch (`to_model`, Claude Code
2.1.251+), carried on every other event. SessionStart creates the file as idle "Ready" and
otherwise changes only the model (compaction can fire it mid-turn). `ModelName.Shorten` turns
the id into `Opus 5.5`. When line 2 is too long only the project name is cut short. The box
width follows line 2 and the `+N` (not the action), 220-270 px in 10 px steps; it grows at
once but only shrinks when a different session or state is shown (owner's choice). Sessions
already running at install have no model until restarted or /model. Never read transcripts
for it (hard rule).

Next (owner approved, do first): install the app like a normal app, via `install.ps1`.
1. `dotnet publish` (framework-dependent; .NET 9 runtime is installed) to
   `%LOCALAPPDATA%\AgentLine\app\`, so the running copy never locks the repo's build output.
   Re-running install closes the running copy first and starts the new one after.
2. Start at login via `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (shows in Task
   Manager > Startup apps, where the owner can switch it off).
3. Start menu shortcut "AgentLine".
4. `-Uninstall` removes the app, Run entry and shortcut along with the hooks.
No "Start with Windows" menu toggle and no real installer for now (maybe at open-source time).
Update hooks/README.md and README.md to match.

Then (owner approved): show the box only while a Claude session is open, like FluentFlyout
with media. Visible while at least one non-dead session exists (idle included), hidden when
the last one ends; drop the "No sessions" text. SessionStart now creates the file at launch,
which makes this possible. Leftover files are the risk (closing a terminal with X or a crash
may skip SessionEnd), so first add a liveness check:
- The hook records the PID of the Claude Code process for the session (the hook's parent
  is likely a shell, so walk up to the claude/node process; verify what it actually is).
  Store it plus the process start time, since Windows reuses PIDs.
- The app treats a session whose process is gone as dead: ignored, and its file deleted
  (this is the milestone 5 stale cleanup; the 24 h HideAfter stays as a backup).
- Verify with a real test that the VS Code extension runs the same hooks (expected, since
  it uses the same Claude Code and ~/.claude/settings.json), and closing a terminal with X.
No network and nothing private: only asks Windows whether a process exists.

Then: milestone 4, click to focus the session's terminal and the hover flyout.
Update this section at the end of each working session.
