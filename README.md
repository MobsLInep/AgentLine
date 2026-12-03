# agentline

A small box on the Windows taskbar that shows what Claude Code is doing,
so you can tell its state while you're working in another app.

Status: **planning**. No code has been written yet.

## Goals

- Sits on the taskbar like FluentFlyout: a small rounded box, not a tray icon or a floating window.
- Shows at a glance whether Claude is **working**, **waiting for you** or **idle**, and what it's doing right now.
- Minimal look in Claude-inspired greys with one orange accent. No icon packs, gradients or animation clutter.
- Safe by design: no login token, no cookies, no network access. It only reads a local state file.

## UI

A rounded box with a dark grey fill, placed on the empty part of the taskbar:

```
┌──────────────────────────────┐
│ ●  Editing auth.ts           │   ● orange = working
│    my-project · 2m 14s       │   ● amber/pulsing = needs you
└──────────────────────────────┘   ● grey = idle / done
```

- **Line 1:** what Claude is doing (`Editing auth.ts`, `Running npm test`, `Needs permission`, `Done`).
- **Line 2:** project folder name and elapsed time, in dim grey.
- **Click:** brings the terminal running that session to the front.
- **Hover:** a flyout listing all active sessions, if there is more than one.

Palette (draft):

| Role            | Color     |
|-----------------|-----------|
| Box background  | `#262624` |
| Border          | `#3a3a37` |
| Primary text    | `#e8e6e1` |
| Secondary text  | `#8f8d87` |
| Accent (working)| `#d97757` |
| Needs you       | `#e5a54b` |
| Idle            | `#6b6a66` |

## How it works

```
Claude Code ──hooks──▶ %LOCALAPPDATA%\agentline\state\<session>.json ──watch──▶ taskbar box
```

1. **Hooks** in `~/.claude/settings.json` run a tiny script on these events:
   - `UserPromptSubmit` → working
   - `PreToolUse` → working + current tool and target (file or command)
   - `Notification` → needs you
   - `Stop` → done
   - `SessionEnd` → remove the session
2. The script writes one small JSON file per session. That's the only shared data.
3. The app watches that folder and redraws the box. It has no network access, and it never reads credentials or transcripts.

## Taskbar placement

Windows 11 has no official way to embed things inside the taskbar (deskbands were removed).
So, like FluentFlyout, the app uses a borderless, always-on-top, non-activating window
placed over the empty area of the taskbar. It has to:

- find the taskbar's position and size, including auto-hide, multiple monitors and DPI scaling
- stay on top of the taskbar when it's clicked
- hide while a fullscreen app is running

## Decisions

- **Language:** C# / WPF on .NET, built as one small exe.
- **Sessions:** the box shows the latest/current session, and a hover flyout lists the others.
- **Position:** right side of the taskbar, just left of the tray overflow (^) button.

## Milestones

1. Hook script and state file format, tested by hand.
2. A static box drawn on the taskbar that reads one state file.
3. Live updates, the three states and elapsed time.
4. Click to focus the terminal, hover flyout for multiple sessions.
5. Edge cases (DPI, multiple monitors, auto-hide taskbar, fullscreen apps) and starting with Windows.
