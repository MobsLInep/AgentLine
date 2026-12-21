# AgentLine on Linux

The Linux side of AgentLine: the same hooks and state files as on Windows, and an app that shows
them. It is built from the Windows app's portable files (linked from `../AgentLine`, compiled with
`AGENTLINE_LINUX`) plus a window side made with [Avalonia](https://avaloniaui.net) (MIT). It reads
the state files the hook writes, in `~/.local/share/AgentLine/state/` (`$XDG_DATA_HOME/AgentLine/state/`;
`AGENTLINE_STATE_DIR` overrides it), and only reads them, apart from clearing away the files of
sessions whose agent has gone.

Tried on Linux Mint 22.3, XFCE 4.18 on X11, with Claude Code 2.1.353 and Codex 0.174.

## Install

From a clone of the repo, with the .NET 10 SDK and clang (or gcc):

```sh
./install.sh              # shows what it will change and asks first; -y to skip asking
./install.sh --uninstall  # closes it, takes everything out; your settings backups stay
```

It builds the hook and the app and puts them in `~/.local/share/AgentLine/` (`agentline-hook`,
and the app in `app/`), adds an `agentline` launcher to `~/.local/bin` when that folder exists
(never over a file that isn't AgentLine's), installs JetBrains Mono for the panel widget in
`~/.local/share/fonts/AgentLine/`, adds the hooks (`agentline --install-hooks`), adds the login
entry, and starts AgentLine, taking over from one already running. Running it again changes nothing
that is already in place, and keeps the login entry off if you turned it off.

Then restart any open Claude Code or Codex sessions. Codex asks once to trust the new hooks:
choose Trust all (or review them in `/hooks`).

**The .NET runtime:** the hook is a native program and needs nothing. The app runs on the .NET 10
runtime that comes with the SDK that built it; the launcher points at it (`DOTNET_ROOT`), so keep
the SDK installed. It is published for your machine's architecture only (24 MB).

## Using it

- **The widget in the panel** (XFCE, with the Generic Monitor plugin, `xfce4-genmon-plugin`):
  `agentline panel-widget add` puts it in the panel, just left of the tray, as on the Windows
  taskbar. It shows the session that most needs you: the agent's logo in its state colour (coral
  for Claude Code, periwinkle for Codex while working, amber and fading while it needs you, grey
  when done or quiet), the action on line 1, and project | model, the time and `+N` on line 2
  (one line on a low panel). Its tooltip shows the session in full and the others. Click it for
  the hover panel. `agentline panel-widget remove` takes it out (so does `--uninstall`); both copy
  the panel's settings first, to `~/.config/xfce4/xfconf/xfce-perchannel-xml/xfce4-panel.xml.agentline-backup-<time>`.
  Under the hood the plugin runs `agentline status --genmon` every second; while AgentLine runs it
  keeps the answer ready, so that costs almost nothing.
- **The tray icon**: the same logo in the same colour. Left-click it for the hover panel,
  right-click it for the menu: show or hide the widget, start at login, settings, the repository,
  report a bug, view logs and exit. Its tooltip says "AgentLine", as on Windows.
- **The hover panel** (`agentline flyout` opens or closes it): the session the widget shows, in
  full (the whole action, project, model, time, folder and a line of stats such as
  `12 Tool calls · 3 Files edited · Accept edits · Open 1h 05m`), then the other sessions in the
  widget's order. Rest the pointer on one to open it. Esc, or clicking elsewhere, closes it.
- **Click a session** (in the hover panel) to bring its window to the front: the terminal or
  VS Code it runs in, restored if minimised, on its workspace. **X11 only for now**: on Wayland
  nothing happens. A terminal with several windows in one process (xfce4-terminal) gets the
  window whose title names the project, else the one nearest the front; tabs are not chosen.
- **Notifications**, through the desktop's notification service: when a session needs you (on by
  default) and when one finishes (off by default), not while its window is in front, naming the
  agent while sessions of both are open (`Codex · weather-cli needs you`). Clicking one brings the
  session to the front.
- **Start at login**: `~/.config/autostart/agentline.desktop`, on by default, switched from the
  menu or the settings (off marks it `Hidden=true`).
- **Status bars** (Waybar, Polybar): `agentline status --json` / `agentline status`, see below.

## Settings

Saved as soon as you change them, in `~/.local/share/AgentLine/settings.json`, with the same names
as on Windows: show the widget, start at login, theme (follow the desktop's GTK theme, dark or
light), the widget's size and parts (project, model, time, `+N`), when a session goes quiet, whether
to list sessions that haven't had a prompt yet, notifications (needs you, finished, sound), and an
About section that shows each agent's last event, adds or removes the hooks, opens the logs and
lists the licences.

**Not on Linux yet:** which taskbar the widget is on (it's wherever you put the plugin), the
see-through background, what a left-click on the tray icon does (it opens the hover panel), the
update check, export / import / reset of the settings, and uninstalling from the settings
(use `./install.sh --uninstall`). Bringing a window up on Wayland, or a terminal's own tab
(tmux, kitty, wezterm), isn't done yet either.

## Commands

| Command | What it does |
|---|---|
| `agentline` | Runs AgentLine (one per user: a second start takes over). |
| `agentline --install-hooks` / `--remove-hooks` | Adds or removes the hook entries in `~/.claude/settings.json` and, when Codex is installed (`CODEX_HOME` or `~/.codex` exists), `~/.codex/hooks.json`. As on Windows: backed up first (`<file>.agentline-backup-<time>`), other settings and hooks kept, a file that isn't valid JSON left alone, a second run changes nothing. A settings file that is a symlink stays one: the file it points to is edited and backed up next to it. |
| `agentline status` | The first session as one line. |
| `agentline status --json` | Every session in the widget's order with what the widget shows, as an object a Waybar custom module reads as it is (`text`, `tooltip`, `class`, `alt`), plus `sessions`. `class` is `working`, `needs_you`, `idle`, `quiet` or `none`. |
| `agentline status --genmon` | What the panel widget shows (Generic Monitor's tags). |
| `agentline flyout` / `settings` / `--exit` | Opens or closes the hover panel, shows the settings, quits the running AgentLine. |
| `agentline panel-widget add` / `remove` | Puts the widget in the XFCE panel, or takes it out. |
| `agentline --start-at-login on` / `off` | The login entry. |
| `agentline focus <pid> [--dry-run]` | Brings up the window of that process, or the nearest one above it with a window. For tests. |

Waybar:

```json
"custom/agentline": {
    "exec": "agentline status --json",
    "return-type": "json",
    "interval": 2
}
```

## The hook commands

On Linux both agents get the hook's path in single quotes, with each `'` in it written as `'\''`:

- Claude Code: `'/home/you/.local/share/AgentLine/agentline-hook'`
- Codex: `'/home/you/.local/share/AgentLine/agentline-hook' --agent codex`

Claude Code runs a hook command through `/bin/sh -c`; Codex splits it into arguments itself, the
way a shell would, and runs it without a shell. Inside single quotes nothing is special to
either, so a path with spaces, `$`, `` ` `` or `'` stays one exact argument. Checked live with
such a path. These strings must never change: existing installs would hold two entries, and Codex
would ask to trust its hooks again.

## Build and test

```sh
dotnet build src/AgentLine.Linux -c Release -o src/AgentLine.Linux/bin/out
src/AgentLine.Linux/test.sh          # builds the app and the hook, then tests (needs python3)
src/AgentLine.Linux/test-install.sh  # install.sh end to end, in a temporary HOME
```

The tests give every run a temporary `HOME` (and their own XDG folders and runtime folder), so
they never touch the real `~/.claude`, `~/.codex`, settings or running AgentLine. Nothing in them
needs a display: bringing a window up is tested against a made-up window list
(`AGENTLINE_FAKE_WINDOWS`). The window side was tried by hand on XFCE.
