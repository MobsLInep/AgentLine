# AgentLine on Linux (console, no window yet)

Linux support is experimental: so far it's been tried on Linux Mint 22.3 (XFCE on X11). The
panel app (widget, hover panel, notifications, settings) comes in a follow-up pull request; see
issue #1.

`agentline`, built from the Windows app's portable files (linked from `../AgentLine`, compiled
with `AGENTLINE_LINUX`; nothing here uses WPF). It reads the same state files the hook writes,
in `~/.local/share/AgentLine/state/` (`$XDG_DATA_HOME/AgentLine/state/`; `AGENTLINE_STATE_DIR`
overrides it).

| Command | What it does |
|---|---|
| `agentline --install-hooks` | Adds AgentLine's entries to `~/.claude/settings.json` and, when Codex is installed (`CODEX_HOME` or `~/.codex` exists), `~/.codex/hooks.json`. Same as on Windows: the file is backed up first (`<file>.agentline-backup-<time>`), other settings and hooks are kept, a file that isn't valid JSON is left alone, and a second run changes nothing. |
| `agentline --remove-hooks` | Takes them out again. |
| `agentline status` | The first session as one line, for Polybar and the like. |
| `agentline status --json` | Every session in the widget's order with what the widget shows, as an object a Waybar custom module reads as it is (`text`, `tooltip`, `class`, `alt`), plus `sessions`. Sessions whose agent has gone are left out (their files are left for the app to clear). |

The hook program itself goes to `~/.local/share/AgentLine/agentline-hook` (see
[hooks/linux](../../hooks/linux/README.md) and Install below); `--install-hooks` says so when it
isn't there yet. A settings file that is a symlink (e.g. into a dotfiles folder) stays one: the
file it points to is edited and backed up next to it.

## Install

From a clone of the repo, with the .NET 10 SDK and clang (or gcc):

```sh
./install.sh              # shows what it will change and asks first; -y to skip asking
./install.sh --uninstall  # hooks out, AgentLine's files gone; the settings backups stay
```

It builds the hook and the app, puts the hook at `~/.local/share/AgentLine/agentline-hook` and
the app in `~/.local/share/AgentLine/app/`, adds an `agentline` launcher to `~/.local/bin` when
that folder exists (never over a file that isn't AgentLine's), and runs
`agentline --install-hooks`. Running it again changes nothing that is already in place. Nothing
starts at login: there is no window yet.

**The .NET runtime:** the hook is a native program and needs nothing. The `agentline` command
runs on the .NET 10 runtime, which comes with the SDK that built it; the launcher points at that
runtime (`DOTNET_ROOT`), so keep the SDK installed. (A self-contained build needs no runtime but
is 38 MB instead of 160 KB, and trimming it down breaks its JSON reading, so it isn't used.)

## The hook commands

On Linux both agents get the hook's path in single quotes, with each `'` in it written as `'\''`:

- Claude Code: `'/home/you/.local/share/AgentLine/agentline-hook'`
- Codex: `'/home/you/.local/share/AgentLine/agentline-hook' --agent codex`

Claude Code runs a hook command through `/bin/sh -c`; Codex splits it into arguments itself, the
way a shell would, and runs it without a shell. Inside single quotes nothing is special to
either, so a path with spaces, `$`, `` ` `` or `'` stays one exact argument. Checked live with
such a path (Claude Code 2.1.353, Codex 0.174). These strings must never change: existing
installs would hold two entries, and Codex would ask to trust its hooks again.

## Waybar

```json
"custom/agentline": {
    "exec": "agentline status --json",
    "return-type": "json",
    "escape": true,
    "interval": 2
}
```

`"escape": true` matters: without it Waybar reads the text as markup, so an `&` or `<` in an
action (a command, a file name) would break it.

`class` is `working`, `needs_you`, `idle`, `quiet` or `none`, for styling.

## Build and test

```sh
dotnet build src/AgentLine.Linux -c Release -o src/AgentLine.Linux/bin/out
src/AgentLine.Linux/test.sh          # builds the app and the hook, then tests (needs python3)
src/AgentLine.Linux/test-install.sh  # install.sh end to end, in a temporary HOME
```

It runs on the .NET 10 runtime (set `DOTNET_ROOT` for a user-local install). The tests give
every run a temporary `HOME`, so they never touch the real `~/.claude` or `~/.codex`.
