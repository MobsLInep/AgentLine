# AgentLine

A small box on the Windows taskbar that shows what Claude Code is doing,
so you can tell its state while you're working in another app.

Status: **milestone 3 done** (hooks, state file, and a live box on the taskbar).
Click-to-focus and the multi-session flyout are next.

## Build and run

Needs the .NET 9 SDK.

```powershell
dotnet build src/AgentLine -c Release
src/AgentLine/bin/Release/net9.0-windows/AgentLine.exe
```

Right-click the box to exit.

To try it with made-up state files instead of your real sessions, point it at another
folder first: `$env:AGENTLINE_STATE_DIR = "C:\temp\agentline-test"`.

## Goals

- Sits on the taskbar like FluentFlyout: a small rounded box, not a tray icon or a floating window.
- Shows at a glance whether Claude is **working**, **waiting for you** or **idle**, and what it's doing right now.
- Minimal look in Claude-inspired greys with one orange accent. No icon packs, gradients or
  animation clutter. The one image is the Claude logo, in a single colour (see Trademarks).
- Safe by design: no login token, no cookies, no network access. It only reads a local state file.

## UI

A rounded box with a dark grey fill, placed on the empty part of the taskbar:

```
╭──────────────────────────────────╮
│ ✱ Editing auth.ts           │    │   ✱ orange = working
│   my-project        2m 14s  │ +2 │   ✱ amber/pulsing = needs you
╰──────────────────────────────────╯   ✱ grey = idle / done
```

- **Logo:** the Claude logo, tinted with the state colour. It pulses while a session needs you.
- **Line 1:** what Claude is doing (`Editing auth.ts`, `Running npm test`, `Needs permission`),
  in semi-bold. It turns amber too when the session needs you.
- **Line 2:** project folder name on the left, elapsed time on the right, in dim grey. When
  idle, how long ago it finished (`5m ago`). If a working/needs-you session hasn't changed for
  10 minutes, the logo goes grey and the time says `no update for 12m`.
- **+N:** how many other sessions there are, shown only when there are any.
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
Claude Code ──hooks──▶ %LOCALAPPDATA%\AgentLine\state\<session>.json ──watch──▶ taskbar box
```

1. **Hooks** in `~/.claude/settings.json` run a tiny program (`hooks/`) on these events:
   - `UserPromptSubmit` → working
   - `PreToolUse` → working + current tool and target (file or command)
   - `PermissionRequest` → needs you (as a permission prompt appears)
   - `Notification` → needs you, for input requests only
   - `Stop` → done
   - `SessionEnd` → remove the session
2. It writes one small JSON file per session. That's the only shared data.
   Format and install steps: [hooks/README.md](hooks/README.md).
3. The app watches that folder and redraws the box. With several sessions it shows one
   that needs you first, then one that's working (the most recently prompted), then the
   most recently finished. A working/needs-you file with no update for 10 minutes is shown
   grey as "no update for 12m", since no hook fires on a denied prompt, Esc or a crash;
   files with no update for 24 hours are ignored. It has no network access, and it never reads credentials or transcripts.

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

1. ~~Hook script and state file format, tested by hand.~~ Done: `hooks/`.
2. ~~A static box drawn on the taskbar that reads one state file.~~ Done: `src/AgentLine/`.
3. ~~Live updates, the three states and elapsed time.~~ Done.
4. Click to focus the terminal, hover flyout for multiple sessions.
5. Edge cases (DPI, multiple monitors, auto-hide taskbar, fullscreen apps) and starting with Windows.
   Also clean up state files left behind by crashes (SessionEnd never ran): the hook deletes
   files untouched for 7 days when a session ends. The app stays read-only.

## Trademarks

The Claude logo shown in the box (`src/AgentLine/Assets/ClaudeLogo.xaml`) is a trademark of
Anthropic and is not covered by this project's license. AgentLine is an independent project,
not made or endorsed by Anthropic. The shape data comes from [Simple Icons](https://simpleicons.org) (CC0).
