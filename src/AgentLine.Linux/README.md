# AgentLine on Linux (console, no window yet)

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
[hooks/linux](../../hooks/linux/README.md)); `--install-hooks` says so when it isn't there yet.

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
    "interval": 2
}
```

`class` is `working`, `needs_you`, `idle`, `quiet` or `none`, for styling.

## Build and test

```sh
dotnet build src/AgentLine.Linux -c Release -o src/AgentLine.Linux/bin/out
src/AgentLine.Linux/test.sh    # builds the app and the hook, then tests (needs python3)
```

It runs on the .NET 10 runtime (set `DOTNET_ROOT` for a user-local install). The tests give
every run a temporary `HOME`, so they never touch the real `~/.claude` or `~/.codex`.
