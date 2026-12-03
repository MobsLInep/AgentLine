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
- **Hooks used:** UserPromptSubmit, PreToolUse, Notification, Stop, SessionEnd.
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
  hooks/          hook script + settings snippet (not created yet)
```

## Environment notes

- A .NET 9 runtime is installed but the **.NET SDK is not**. Install it before building
  (e.g. `winget install Microsoft.DotNet.SDK.9`).
- Shell is PowerShell or Git Bash on Windows 11.

## Current status

Planning is done and the repo is set up. Next: milestone 1 (hook script and state file format).
Update this section at the end of each working session.
