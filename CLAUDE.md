# CLAUDE.md

Context for Claude Code sessions working on AgentLine. Read README.md for the full plan and design.

## What this is

A Windows 11 taskbar widget (FluentFlyout-style rounded box) that shows the live state of
Claude Code sessions: working / needs you / idle, the current action, project and elapsed time.

## About the owner

- Not experienced in C#. Explain C#/WPF/Win32 choices briefly when they're not obvious, and
  prefer simple, readable code over clever patterns.
- Wants a minimal UI with Claude-inspired greys and one orange accent. Nothing flashy or
  "AI-generated looking": no gradients, glow, emoji or icon packs.

## Architecture (agreed)

- **Data:** Claude Code hooks → a small script writes `%LOCALAPPDATA%\AgentLine\state\<session_id>.json`
  → the app watches that folder.
- **Hooks used:** UserPromptSubmit, PreToolUse, PermissionRequest, Notification, Stop, SessionEnd.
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
  src/            C# app (not created yet)
  hooks/          hook program (C#), build/install/test scripts, state format docs
```

## Environment notes

- A .NET 9 runtime is installed but the **.NET SDK is not**. Install it before building
  the app (e.g. `winget install Microsoft.DotNet.SDK.9`).
- The hook (`hooks/AgentLineHook.cs`) is deliberately built with the C# compiler that
  ships in Windows (`csc.exe`, .NET Framework 4.x), so it needs no SDK. That compiler only
  supports C# 5: no `$"..."`, `?.`, `nameof`, etc. Keep that file plain ASCII.
- The hook runs before every tool call, so speed matters: ~100 ms as an exe vs ~450 ms
  as a Windows PowerShell script (measured). Don't move it back to PowerShell.
- Shell is PowerShell or Git Bash on Windows 11.

## Current status

Milestone 1 is done: `hooks/` has the hook exe source, install/uninstall script, tests
(`hooks/test-hook.ps1`, all passing) and the state file format in `hooks/README.md`.
Checked live with real sessions (thinking, tool actions, permission prompt, done, session
end). The owner has the hooks installed via `install.ps1`. Next: milestone 2,
a static box on the taskbar that reads one state file (needs the .NET SDK).
Update this section at the end of each working session.
