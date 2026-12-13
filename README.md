<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/logo-dark.svg">
    <img src="docs/images/logo-light.svg" width="96" height="96" alt="AgentLine logo">
  </picture>
  <br>
  AgentLine
</h1>

<p align="center">
  <a href="https://github.com/exorev07/AgentLine/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/exorev07/AgentLine?color=d97757&labelColor=262624"></a>
  <a href="https://github.com/exorev07/AgentLine/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/exorev07/AgentLine/total?color=d97757&labelColor=262624"></a>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-8f8d87?labelColor=262624">
  <img alt=".NET 9" src="https://img.shields.io/badge/.NET-9-8f8d87?labelColor=262624">
  <a href="#supported-agents"><img alt="Works with Claude Code" src="https://img.shields.io/badge/works%20with-Claude%20Code-8f8d87?labelColor=262624"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-8f8d87?labelColor=262624"></a>
</p>

<h3 align="center">
  Your coding agents' status, live on the Windows 11 taskbar.
</h3>

<p align="center">
  <a href="https://github.com/exorev07/AgentLine/releases/latest"><b>Download</b></a>
  &nbsp;·&nbsp;
  <a href="#supported-agents">Supported agents</a>
  &nbsp;·&nbsp;
  <a href="#settings">Settings</a>
  &nbsp;·&nbsp;
  <a href="https://github.com/exorev07/AgentLine/issues/new">Report a bug</a>
</p>

A small widget on the Windows 11 taskbar that shows what your AI coding agents are doing,
so you can see whether they're working, waiting for you or done while you're in another app.
It supports [Claude Code](https://docs.claude.com/en/docs/claude-code/overview) today; other
agents are planned (see [Supported agents](#supported-agents)).

![Claude Code working in VS Code while the AgentLine widget on the taskbar shows its state: working, needs permission, done. An enlarged copy of the widget, with an arrow from the real one, makes it easier to read](docs/images/demo.gif)

- **Live state at a glance:** working (orange), needs you (amber, pulsing) or idle (grey),
  with the current action (`Editing auth.ts`, `Running npm test`, `Needs permission`).
- **Project, model and time:** which project, which model, and how long the turn has been
  running, or how long the session has been waiting for you.
- **Every session:** the widget shows the one that most needs your attention; hover it for
  the full details and the rest of your sessions. Click a session to bring its terminal or
  VS Code window to the front.
- **Notifications:** an optional Windows notification when a session needs you or finishes,
  sent only while its window isn't already in front.
- **Part of the taskbar:** stays visible over the Start menu, hides under fullscreen apps,
  follows light and dark mode, display scaling, auto-hide, small and side taskbars, and
  keeps clear of your app icons.
- **Private by design:** no network access, no login, no reading of your conversations.
  It only reads small status files that its own hook writes.

## Contents

- [Supported agents](#supported-agents)
- [Requirements](#requirements)
- [Install](#install)
- [Using AgentLine](#using-agentline)
- [Settings](#settings)
- [Privacy](#privacy)
- [How it works](#how-it-works)
- [Known limitations](#known-limitations)
- [Troubleshooting](#troubleshooting)
- [Uninstall](#uninstall)
- [Build from source](#build-from-source)
- [Contributing](#contributing)
- [Licence and credits](#licence-and-credits)

## Supported agents

| Agent | Status |
|---|---|
| Claude Code, in any terminal or the VS Code extension | Supported |
| Other coding agents (for example Codex, Gemini CLI, Antigravity) | Planned |

Each tool needs its own way of reporting what it's doing, so support comes one tool at a
time, as each one's hooks or events allow. If there's one you'd like to see, please
[open an issue](https://github.com/exorev07/AgentLine/issues) saying which.

## Requirements

- Windows 11, 64-bit.
- A [supported agent](#supported-agents): Claude Code, for now.

The installer carries its own copy of .NET, so nothing else is needed.

## Install

1. Download `AgentLine-Setup-<version>.exe` from the
   [latest release](https://github.com/exorev07/AgentLine/releases/latest).
2. Run it. It installs for your Windows account only, so it needs no admin rights.
   The installer isn't code-signed yet, so Windows SmartScreen may warn about an
   unrecognised app: choose **More info**, then **Run anyway**.
3. Restart any Claude Code sessions that were already open, so they pick up the hooks.

The installer shows everything it will change before it starts:

- the app, in `%LOCALAPPDATA%\Programs\AgentLine\`
- the AgentLine hooks, added to `~/.claude/settings.json` (backed up first; your other
  settings and hooks are kept), and the small hook program they run, in
  `%LOCALAPPDATA%\AgentLine\`
- start at login (an option, on by default; change it later in AgentLine's settings or
  in Task Manager > Startup apps)
- an "AgentLine" Start menu shortcut

To update, run a newer installer over the old one. Your settings are kept.

## Using AgentLine

The widget sits on the taskbar just left of the tray, and only while a Claude Code session
is open. It follows the taskbar's light or dark mode.

<!-- align="center" on a div is the only way to centre a table on GitHub. -->
<div align="center">

| | Working | Needs you | Done |
|---|:---:|:---:|:---:|
| **Dark** | ![Working, dark](docs/images/state-working-dark.png) | ![Needs you, dark](docs/images/state-needs-dark.png) | ![Done, dark](docs/images/state-done-dark.png) |
| **Light** | ![Working, light](docs/images/state-working-light.png) | ![Needs you, light](docs/images/state-needs-light.png) | ![Done, light](docs/images/state-done-light.png) |

</div>

| Logo | State | Line 1 | Time |
|---|---|---|---|
| Orange | Working | What Claude is doing now | Since you sent the prompt |
| Amber, pulsing | Needs you | `Needs permission`, `Needs your input`, or an API error | How long it has waited |
| Grey | Done | `Done` | How long ago it finished |

- **Line 2** shows the project folder and model on the left, the time on the right.
- **+N** on the right counts your other sessions. Sessions that haven't had a prompt yet
  aren't counted, but they're still listed when you hover.
- **Hover** the widget for a panel with more room. At the top, the session the widget shows,
  in full: the whole action, project, model and time, its folder, and a line of stats such as
  `12 Tool calls · 3 Files edited · Accept edits · Open 1h 05m` (tool calls and edited files
  count the current turn; the default permission mode isn't shown). Below it, your other
  sessions, ordered as the widget picks them: needs you first, then working, then the most
  recently finished. Rest the pointer on one of them for a moment and it opens to the same
  details; move to another and that one opens instead.
- **Click** the widget, or a session in the panel, to bring that session's window to the
  front (Windows Terminal, the classic console or VS Code), restoring it if minimised.
- **Right-click** the widget, or the tray icon, for the menu: show or hide the widget,
  start at login, settings, view logs and exit.
- **Quiet:** if a working session hasn't changed for 10 minutes, the logo turns grey and the
  time reads `no update for 12m` (see [Known limitations](#known-limitations)).

<p align="center">
  <img src="docs/images/flyout-dark.png" width="384" alt="The widget and its hover panel: the session it shows in full, then two more sessions">
</p>

When the taskbar is crowded, the widget makes room: it drops the model, shortens the project
name, then shows the logo alone. Whatever it leaves out is still in the hover panel. On a
small taskbar it shows one line; on a left or
right taskbar, the logo alone.

The tray icon starts in Windows' **^** overflow area. Drag it onto the taskbar to keep it in
view. Left-click it to open the settings.

## Settings

<p align="center">
  <img src="docs/images/settings-dark.png" width="600" alt="The settings window">
</p>

- **General:** show the widget, start at login, theme (follow Windows, dark or light), and
  what a left-click on the tray icon does.
- **Widget:** show or hide the project name, model, elapsed time and the `+N` count.
- **Sessions:** when a session goes quiet (5, 10, 15 or 30 minutes, or never), and whether
  to list sessions that haven't had a prompt yet.
- **Notifications:** when a session needs you (on by default), when one finishes (off by
  default), and whether to play Windows' notification sound. Clicking a notification brings
  the session's window to the front. Windows holds them back under Do not disturb.
- **About:** checks that the hook is working, exports, imports or resets your settings,
  opens the logs, lists licences and credits, and can uninstall AgentLine.

Settings are saved as soon as you change them, in `%LOCALAPPDATA%\AgentLine\settings.json`.

## Privacy

AgentLine is built to know as little as possible:

- **No network access.** It never connects to anything, including for updates or usage data.
- **No credentials or conversations.** It never reads Claude's login tokens, cookies or
  transcripts. The hook stores the event, the tool name and its target (a file name or the
  command), the project folder, the model and timestamps. Never your prompts or Claude's replies.
- **Nothing leaves your computer.** The hook and the app share one folder,
  `%LOCALAPPDATA%\AgentLine\state\`, and a session's file is deleted when the session ends.
- **Your settings.json is edited carefully.** The installer only adds or removes its own
  hooks, backs the file up first, and leaves the file untouched if it can't parse it.

## How it works

```text
Claude Code ──hooks──▶ %LOCALAPPDATA%\AgentLine\state\<session>.json ──watch──▶ taskbar widget
```

1. **Hooks.** Claude Code runs a small program (`agentline-hook.exe`) on these events:
   `SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PermissionRequest`, `Notification`,
   `Stop`, `StopFailure`, `PostModelSwitch` and `SessionEnd`. It takes about 100 ms, so it
   doesn't slow Claude Code down.
2. **State files.** It writes one small JSON file per session, including which Claude Code
   process the session runs in. The format is in [hooks/README.md](hooks/README.md).
3. **The app** watches that folder and redraws the widget. If a session's Claude Code
   process has gone without saying so (terminal closed with X, a crash), it removes that
   session within seconds.

The app itself knows nothing about Claude Code: it only reads those state files. That's
what makes other agents possible. Supporting another tool means a small adapter that writes
the same files from that tool's own hooks or events, and the widget would then show that
tool's logo instead of Claude's.

**Taskbar placement.** Windows 11 has no supported way to add things to the taskbar
(deskbands are gone). So, like [FluentFlyout](https://github.com/unchihugo/FluentFlyout),
AgentLine makes its window a child window of the taskbar, over its empty area. Windows then
treats it as part of the taskbar. Every 2 seconds it checks where the taskbar's app buttons
end, using UI Automation on a background thread, and keeps clear of them, since the taskbar
doesn't know the widget is there. If Explorer restarts, the widget comes back by itself.

## Known limitations

- **Esc and denied permissions aren't seen.** Claude Code fires no hook when you press Esc
  or deny a permission prompt, so the session keeps its last state until the next event.
  This is why a session goes "quiet" (grey) after 10 minutes without an update.
- **Stats are approximate.** In the hover panel, "Files edited" counts files changed with
  Claude Code's own editing tools; files changed by a shell command or script aren't
  included, so the count can be missing even after edits. A tool call counts as it starts,
  so one you then deny still counts. Hooks report no token or cost figures, so there are none.
- **Windows, not tabs.** Clicking a session brings the right window to the front, but
  can't switch to its tab in Windows Terminal.
- **Model after install.** Sessions already open when you install show no model until
  they're restarted or you run `/model`. The VS Code extension doesn't report the model at
  start either; it appears once you pick one.
- **Main taskbar only.** The widget sits on the main screen's taskbar, the one with the tray.
- **Taskbar space.** On a busy taskbar with centred icons, the widget may shrink to the logo
  or hide. Left-aligned icons (Settings > Personalization > Taskbar > Taskbar behaviors)
  leave it more room.

## Troubleshooting

- **The widget doesn't appear.** It only shows while a Claude Code session is open. Restart
  sessions that were open before you installed. Settings > About > **Hook check** shows the
  last event AgentLine received. Also check that **Show the widget** is on.
- **The widget appears only after a click elsewhere.** While the taskbar itself is the active
  window, or Start or Search is open, Windows doesn't let other apps place anything on it.
  AgentLine keeps trying every 2 seconds and appears once you click into another window; the
  error log notes it once ("Attaching the widget to the taskbar").
- **No model on line 2.** When the taskbar is crowded the widget leaves the model out first;
  hover it to see the model in the panel.
- **Something went wrong.** Right-click the widget or tray icon > **View logs**. Errors are
  written to `%LOCALAPPDATA%\AgentLine\error.log` (time, error and stack trace only; your
  user folder appears as `~`). Please attach it to a [bug report](https://github.com/exorev07/AgentLine/issues/new).
- **The pinned icon shows an old picture after an update.** That's Windows' icon cache. It
  refreshes when Explorer restarts, or after signing out and back in.

## Uninstall

Uninstall AgentLine in Settings > Apps > Installed apps, or with the **Uninstall** button at
the bottom of AgentLine's settings. It removes everything: the app, its hooks in
`~/.claude/settings.json` (your own hooks stay), the login entry, the shortcut, and its
settings and logs.

## Build from source

Needs the [.NET 9 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build src/AgentLine -c Release
src/AgentLine/bin/Release/net9.0-windows/AgentLine.exe
```

Only one copy runs at a time: starting another one takes over from the running copy. To try
it with made-up state files instead of your real sessions, point it at another folder first:
`$env:AGENTLINE_STATE_DIR = "C:\temp\agentline-test"`.

**Install from source.** `install.ps1` builds and installs the app into
`%LOCALAPPDATA%\AgentLine\app\` with the same hooks, login entry and shortcut. It shows
what it will change and asks first. Use it or the installer, not both.

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1             # install or update
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall  # remove everything
```

**Build the installer.** Install [Inno Setup](https://jrsoftware.org/isinfo.php) 6.7 or later
(`winget install JRSoftware.InnoSetup`), then run
`powershell -ExecutionPolicy Bypass -File installer\build.ps1`. It writes
`installer\out\AgentLine-Setup-<version>.exe`; the version comes from
`src/AgentLine/AgentLine.csproj`.

**Tests.** `hooks/test-hook.ps1` tests the hook program, and `installer/test-hook-setup.ps1`
tests the code that edits `settings.json`.

### Project layout

```text
src/AgentLine/   the app (C# / WPF, .NET 9)
hooks/           the hook program (C# 5, built with the compiler that ships in Windows), its tests and the state file format
installer/       the Inno Setup script, its build script and tests
install.ps1      install or uninstall from source
```

## Contributing

Bug reports, ideas and pull requests are welcome: [CONTRIBUTING.md](CONTRIBUTING.md) has
the issue forms, how to build and test, and the few rules the code follows.

The main plan is support for more coding agents (see [Supported agents](#supported-agents));
a request saying which tool you use helps decide the order. Smaller ideas for later: custom
fonts and colours for the widget, and languages other than English. The look is
deliberately minimal: warm greys with one orange accent, no gradients or icon packs.

## Licence and credits

AgentLine is released under the [MIT License](LICENSE).

- [WPF-UI](https://github.com/lepoco/wpfui) (MIT) for the settings window's Windows 11 controls.
- [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) (SIL Open Font License 1.1) for
  the elapsed time, built into the app.
- [.NET](https://dotnet.microsoft.com) (MIT), included in the installer.
- [Inno Setup](https://jrsoftware.org/isinfo.php) for the installer.
- Segoe Fluent Icons, Windows' own icon font, for the menu and settings icons.

Their licence texts ship with the app in `Assets\Licenses` and are listed in the settings
window's About section.

### Trademarks

AgentLine is an independent project, not made or endorsed by Anthropic. The Claude logo in
the widget (`src/AgentLine/Assets/ClaudeLogo.xaml`) is a trademark of Anthropic and isn't
covered by this project's licence; its shape data comes from
[Simple Icons](https://simpleicons.org) (CC0). AgentLine's own logo (the app and tray icons)
is the project's own design.
