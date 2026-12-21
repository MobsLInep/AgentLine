#!/usr/bin/env bash
# Installs (or removes) AgentLine on Linux from source: its hooks for Claude Code and Codex and
# the agentline command. The Linux counterpart of install.ps1.
#
#   1. Builds the hook (hooks/linux: the .NET 10 SDK compiles it ahead of time to one native
#      file) and copies it to ~/.local/share/AgentLine/agentline-hook ($XDG_DATA_HOME/AgentLine
#      when that is set), so the hooks keep working even if this repo is moved or deleted.
#   2. Publishes the agentline command (src/AgentLine.Linux) to ~/.local/share/AgentLine/app/
#      and, when ~/.local/bin exists, puts an agentline launcher there. agentline runs on the
#      .NET 10 runtime, which comes with the SDK that builds it; the launcher points at that
#      runtime. (The hook needs no runtime.)
#   3. Adds AgentLine's hook entries to ~/.claude/settings.json and, when Codex is installed
#      (CODEX_HOME or ~/.codex exists), to ~/.codex/hooks.json, leaving every other setting
#      and every other hook as it is. The app does this (agentline --install-hooks, see
#      src/AgentLine/HookSetup.cs), the same code as on Windows. When a file changes, the
#      original is backed up next to it first (<file>.agentline-backup-<time>); when
#      AgentLine's hooks are already in place it is left alone. A settings file that is a
#      symlink stays one. Codex asks once to trust the new hooks: choose Trust all.
#
# There is no window yet, so nothing is set to start at login.
# It shows what it will change and asks before writing.
# Running it again is safe: old AgentLine entries are replaced, never duplicated.
#
# Options:
#   --uninstall              Remove AgentLine's hook entries, the agentline launcher and the
#                            whole AgentLine folder (hook, app, settings and session state).
#                            The .agentline-backup-* copies next to the settings files are kept.
#   -y, --yes                Don't ask for confirmation.
#   --settings-path FILE     Claude Code settings file to edit. Defaults to
#                            ~/.claude/settings.json; mainly for testing.
#   --codex-hooks-path FILE  Codex hooks file to edit. Defaults to hooks.json in CODEX_HOME or
#                            ~/.codex; mainly for testing. Only edited when its folder exists
#                            (install) or the file exists (uninstall).
# Environment: DOTNET=/path/to/dotnet for a dotnet that isn't on PATH.
#
#   ./install.sh
#   ./install.sh --uninstall

set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)

uninstall=0
yes=0
settings_path=$HOME/.claude/settings.json
codex_hooks_path=${CODEX_HOME:-$HOME/.codex}/hooks.json
while [ $# -gt 0 ]; do
    case $1 in
        --uninstall) uninstall=1 ;;
        -y | --yes) yes=1 ;;
        --settings-path) settings_path=${2:?--settings-path needs a file}; shift ;;
        --codex-hooks-path) codex_hooks_path=${2:?--codex-hooks-path needs a file}; shift ;;
        -h | --help) sed -n '2,/^$/s/^# \{0,1\}//p' "$0"; exit 0 ;;
        *) echo "Unknown option: $1 (see the top of install.sh)" >&2; exit 2 ;;
    esac
    shift
done

# Where AgentLine keeps its files: where .NET puts LocalApplicationData on Linux, which is
# where the app and the hook look. XDG_DATA_HOME counts only as an absolute path, as in .NET.
case ${XDG_DATA_HOME:-} in
    /*) data_home=$XDG_DATA_HOME ;;
    *) data_home=$HOME/.local/share ;;
esac
install_dir=$data_home/AgentLine
installed_hook=$install_dir/agentline-hook
app_dir=$install_dir/app
app_exe=$app_dir/agentline
bin_dir=$HOME/.local/bin
launcher=$bin_dir/agentline
# The launcher's second line; how this script knows a launcher is its own.
launcher_mark='# AgentLine launcher, made by install.sh (./install.sh --uninstall removes it).'

case $install_dir in
    /*/AgentLine) ;;
    *) echo "Error: odd install folder '$install_dir' (is HOME set?)." >&2; exit 1 ;;
esac

# ---------------------------------------------------------------- helpers

die() { echo "Error: $*" >&2; exit 1; }

# Whether to edit Codex's hooks file: when Codex is installed (its folder exists), or, to
# remove, when the file is there. The same rule as HookSetup.cs uses on its own.
codex_applies() {
    if [ "$1" = install ]; then [ -d "$(dirname "$codex_hooks_path")" ]; else [ -e "$codex_hooks_path" ]; fi
}

# The hook files this run edits, for the messages.
hook_files() {
    if codex_applies "$1"; then echo "$settings_path and $codex_hooks_path"; else echo "$settings_path"; fi
}

# Runs the app to add or remove the hooks (HookSetup.cs). Naming the files makes the app edit
# only those, so Codex's is passed only when it applies. On failure the reason is in error.log.
hook_setup() {
    local exe=$1 mode=$2
    local args=("--$mode-hooks" --settings-path "$settings_path")
    if codex_applies "$mode"; then args+=(--codex-hooks-path "$codex_hooks_path"); fi
    DOTNET_ROOT=$dotnet_root "$exe" "${args[@]}"
}

launcher_is_ours() { [ -f "$launcher" ] && grep -qxF "$launcher_mark" "$launcher"; }

# A path as one shell word: in single quotes, each ' written as '\''.
quoted() { printf "'%s'" "${1//\'/\'\\\'\'}"; }

confirm() {
    [ $yes -eq 1 ] && return 0
    local answer=''
    read -r -p "$1 [y/N] " answer || true
    [[ $answer =~ ^([yY]|[yY][eE][sS])$ ]]
}

# ---------------------------------------------------------------- uninstall

if [ $uninstall -eq 1 ]; then
    hooks_there=0
    for f in "$settings_path" "$codex_hooks_path"; do
        if [ -f "$f" ] && grep -qF agentline-hook "$f"; then hooks_there=1; fi
    done
    if [ ! -e "$install_dir" ] && ! launcher_is_ours && [ $hooks_there -eq 0 ]; then
        echo 'AgentLine is not installed here; nothing to do.'
        exit 0
    fi

    echo 'AgentLine uninstall'
    echo "  Remove AgentLine's hooks from: $(hook_files remove) (backed up first)"
    if launcher_is_ours; then echo "  Remove the command:            $launcher"; fi
    echo "  Folder to delete:              $install_dir (app, hook, settings and session state)"
    echo "  Kept:                          the .agentline-backup-* copies next to the settings files"
    if ! confirm 'Go ahead?'; then echo 'Nothing changed.'; exit 1; fi

    # The runtime the app was built with (written at install); else whatever dotnet is around.
    dotnet_root=${DOTNET_ROOT:-}
    if [ -f "$app_dir/dotnet-root" ]; then dotnet_root=$(cat "$app_dir/dotnet-root"); fi
    if [ ! -x "$app_exe" ]; then
        if [ $hooks_there -eq 1 ]; then
            echo "Warning: the app isn't at $app_exe, so its hooks were not removed: delete the entries naming agentline-hook from $(hook_files remove) by hand." >&2
        fi
    else
        files=$(hook_files remove)   # before the removal, while Codex's file still counts
        if hook_setup "$app_exe" remove; then
            echo "Removed the hooks from $files (if any were there)."
        else
            die "Could not remove the hooks from $files (reason in $install_dir/error.log). Nothing else was removed."
        fi
    fi
    if launcher_is_ours; then rm -f -- "$launcher"; fi
    rm -rf -- "$install_dir"
    echo 'Done. Restart any running Claude Code or Codex sessions.'
    exit 0
fi

# ---------------------------------------------------------------- install

dotnet=${DOTNET:-dotnet}
command -v "$dotnet" > /dev/null 2>&1 \
    || die 'dotnet was not found. Install the .NET 10 SDK to build AgentLine, then run this again.'
"$dotnet" --list-sdks 2> /dev/null | grep -q '^10\.' \
    || die 'The .NET 10 SDK was not found. Install it to build AgentLine, then run this again.'
dotnet_root=$(dirname "$(readlink -f "$(command -v "$dotnet")")")
case $(uname -m) in
    x86_64) rid=linux-x64 ;;
    aarch64 | arm64) rid=linux-arm64 ;;
    *) die "No build set up for $(uname -m)." ;;
esac
# Compiling the hook ahead of time links it with clang, or gcc when there is no clang.
linker=()
if ! command -v clang > /dev/null 2>&1; then
    command -v gcc > /dev/null 2>&1 || die 'Building the hook needs clang or gcc. Install one, then run this again.'
    linker=(-p:CppCompilerAndLinker=gcc)
fi

make_launcher=0
echo 'AgentLine install'
echo "  Build and copy hook to: $installed_hook"
echo "  Add hooks to:           $(hook_files install) (backed up first; left as is if already there)"
echo "  Build the app to:       $app_dir"
if [ ! -d "$bin_dir" ]; then
    echo "  Command:                none ($bin_dir doesn't exist); run $app_exe"
elif [ -e "$launcher" ] && ! launcher_is_ours; then
    echo "  Command:                none ($launcher is there and isn't AgentLine's; left alone)"
else
    make_launcher=1
    echo "  Command:                $launcher"
fi
echo "  The agentline command runs on the .NET 10 runtime in $dotnet_root"
echo '  (part of the SDK that builds it; keep it installed). The hook needs no runtime.'
echo ''
if ! confirm 'Go ahead?'; then echo 'Nothing changed.'; exit 1; fi

# Build first, into a temporary folder, so a failed build changes nothing.
staging=$(mktemp -d "${TMPDIR:-/tmp}/agentline-publish-XXXXXX")
trap 'rm -rf -- "$staging"' EXIT
echo 'Building the app...'
# BaseOutputPath moves the build's bin folder into the temporary folder too.
"$dotnet" publish "$here/src/AgentLine.Linux" -c Release -o "$staging/app" \
    "-p:BaseOutputPath=$staging/bin/app" --nologo -v quiet \
    || die "dotnet publish failed (exit code $?). Nothing was installed."
echo 'Building the hook...'
"$dotnet" publish "$here/hooks/linux/agentline-hook.csproj" -c Release -r "$rid" ${linker[@]+"${linker[@]}"} \
    -o "$staging/hook" "-p:BaseOutputPath=$staging/bin/hook" --nologo -v quiet \
    || die "dotnet publish failed for the hook (exit code $?). Nothing was installed."

# Copied in under another name, then renamed over the old one: a hook running right now keeps
# its file, and no agent ever finds half a file.
mkdir -p "$install_dir"
cp "$staging/hook/agentline-hook" "$installed_hook.new"
chmod 755 "$installed_hook.new"
mv -f "$installed_hook.new" "$installed_hook"

if ! hook_setup "$staging/app/agentline" install; then
    die "Could not add the hooks to $(hook_files install) (reason in $install_dir/error.log). The app was not replaced."
fi

rm -rf -- "$app_dir"
cp -R "$staging/app" "$app_dir"
# Where the runtime is, for the launcher and for --uninstall.
printf '%s\n' "$dotnet_root" > "$app_dir/dotnet-root"

if [ $make_launcher -eq 1 ]; then
    {
        echo '#!/bin/sh'
        echo "$launcher_mark"
        echo "# Runs agentline from $app_dir on the .NET runtime it was built with."
        echo "DOTNET_ROOT=$(quoted "$dotnet_root") exec $(quoted "$app_exe") \"\$@\""
    } > "$launcher.new"
    chmod 755 "$launcher.new"
    mv -f "$launcher.new" "$launcher"
fi

echo 'Installed AgentLine.'
echo 'New Claude Code and Codex sessions will pick up the hooks (restart running ones).'
if codex_applies install; then echo 'Codex asks once to trust the new hooks: choose Trust all.'; fi
echo "State files appear in: $install_dir/state"
if [ $make_launcher -eq 1 ]; then
    echo 'Try: agentline status   (agentline status --json for Waybar)'
else
    echo "Try: DOTNET_ROOT=$(quoted "$dotnet_root") $(quoted "$app_exe") status"
fi
