<#
.SYNOPSIS
    Installs (or removes) the AgentLine hooks for Claude Code.

.DESCRIPTION
    1. Builds agentline-hook.exe from AgentLineHook.cs (see build.ps1; no SDK needed).
    2. Copies it to %LOCALAPPDATA%\AgentLine\ so the hooks keep working even if this
       repo is moved or deleted.
    3. Adds AgentLine's hook entries to ~/.claude/settings.json, leaving every
       other setting and every other hook as it is.

    It shows what it will change and asks before writing. The original
    settings.json is backed up next to it first (settings.json.agentline-backup-<time>).

    Running it again is safe: old AgentLine entries are replaced, never duplicated.

.PARAMETER Uninstall
    Remove AgentLine's hook entries, the copied script and the state folder.

.PARAMETER Yes
    Don't ask for confirmation.

.PARAMETER SettingsPath
    Settings file to edit. Defaults to ~/.claude/settings.json; mainly for testing.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File hooks\install.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File hooks\install.ps1 -Uninstall
#>
param(
    [switch]$Uninstall,
    [switch]$Yes,
    [string]$SettingsPath = (Join-Path $HOME '.claude\settings.json')
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 writes valid but oddly indented JSON. If PowerShell 7 is
# installed, re-run this script there so settings.json stays nicely formatted.
if ($PSVersionTable.PSVersion.Major -lt 6 -and (Get-Command pwsh -ErrorAction SilentlyContinue)) {
    $forward = @('-NoProfile', '-File', $PSCommandPath, '-SettingsPath', $SettingsPath)
    if ($Uninstall) { $forward += '-Uninstall' }
    if ($Yes) { $forward += '-Yes' }
    & pwsh @forward
    exit $LASTEXITCODE
}

$Events        = 'SessionStart', 'UserPromptSubmit', 'PreToolUse', 'PermissionRequest', 'Notification',
                 'Stop', 'PostModelSwitch', 'SessionEnd'
$ToolEvents    = 'PreToolUse', 'PermissionRequest'   # these take a tool-name matcher
$Marker        = 'agentline-hook'   # how we recognise our own entries
$InstallDir    = Join-Path $env:LOCALAPPDATA 'AgentLine'
$InstalledHook = Join-Path $InstallDir 'agentline-hook.exe'
$BuiltHook     = Join-Path $PSScriptRoot 'bin\agentline-hook.exe'

# Claude Code may run hook commands through Git Bash on Windows, so use forward
# slashes and a quoted path: that form works in bash, cmd and PowerShell alike.
$HookCommand = '"{0}"' -f ($InstalledHook -replace '\\', '/')

# ---------------------------------------------------------------- helpers

function Test-IsOurs($hook) {
    $cmd = $hook.PSObject.Properties['command']
    return [bool]($cmd -and ([string]$cmd.Value).Contains($Marker))
}

# Removes AgentLine entries from the hooks object. Returns how many were removed.
function Remove-OurHooks($hooksObj) {
    $removed = 0
    if (-not $hooksObj) { return 0 }
    foreach ($evtProp in @($hooksObj.PSObject.Properties)) {
        $keptGroups = @()
        foreach ($group in @($evtProp.Value)) {
            $inner = $group.PSObject.Properties['hooks']
            if (-not $inner) { $keptGroups += $group; continue }
            $keptHooks = @(@($inner.Value) | Where-Object { -not (Test-IsOurs $_) })
            $removed += @($inner.Value).Count - $keptHooks.Count
            if ($keptHooks.Count -gt 0) {
                $group.hooks = $keptHooks
                $keptGroups += $group
            }
        }
        if ($keptGroups.Count -gt 0) { $hooksObj.($evtProp.Name) = $keptGroups }
        else { $hooksObj.PSObject.Properties.Remove($evtProp.Name) }
    }
    return $removed
}

function ConvertTo-PrettyJson($obj) {
    $json = $obj | ConvertTo-Json -Depth 64
    # Windows PowerShell 5.1 escapes these characters needlessly; undo that so the
    # file stays readable. (They are plain characters, valid unescaped in JSON.)
    # The escapes are built from their hex codes so the source stays unambiguous.
    foreach ($ch in "'", '<', '>', '&') {
        $escape = '\u{0:x4}' -f [int][char]$ch
        $json = $json.Replace($escape, $ch)
    }
    return $json
}

function Confirm-Step([string]$question) {
    if ($Yes) { return $true }
    $answer = Read-Host "$question [y/N]"
    return $answer -match '^(y|yes)$'
}

# ---------------------------------------------------------------- load settings

if (Test-Path -LiteralPath $SettingsPath) {
    $text = [IO.File]::ReadAllText($SettingsPath)
    if ($text.Trim()) {
        try { $settings = $text | ConvertFrom-Json }
        catch { throw "Could not parse $SettingsPath as JSON, so it was left untouched. ($_)" }
    } else {
        $settings = New-Object PSObject
    }
} else {
    $settings = New-Object PSObject
}

if (-not $settings.PSObject.Properties['hooks']) {
    $settings | Add-Member -NotePropertyName hooks -NotePropertyValue (New-Object PSObject)
}

$removed = Remove-OurHooks $settings.hooks

# ---------------------------------------------------------------- uninstall

if ($Uninstall) {
    Write-Host "AgentLine uninstall"
    Write-Host "  Hook entries to remove from settings.json: $removed"
    Write-Host "  Folder to delete: $InstallDir (hook script and session state)"
    if (-not (Confirm-Step 'Go ahead?')) { Write-Host 'Nothing changed.'; exit 1 }

    if ($removed -gt 0) {
        if (@($settings.hooks.PSObject.Properties).Count -eq 0) {
            $settings.PSObject.Properties.Remove('hooks')
        }
        $backup = "$SettingsPath.agentline-backup-$(Get-Date -Format yyyyMMdd-HHmmss)"
        Copy-Item -LiteralPath $SettingsPath -Destination $backup
        [IO.File]::WriteAllText($SettingsPath, (ConvertTo-PrettyJson $settings), (New-Object Text.UTF8Encoding $false))
        Write-Host "Removed hooks. Backup: $backup"
    }
    if (Test-Path -LiteralPath $InstallDir) { Remove-Item -LiteralPath $InstallDir -Recurse -Force }
    Write-Host 'Done. Restart any running Claude Code sessions.'
    exit 0
}

# ---------------------------------------------------------------- install

foreach ($evt in $Events) {
    $entry = [ordered]@{
        hooks = @([ordered]@{ type = 'command'; command = $HookCommand; timeout = 10 })
    }
    # Only tool events take a matcher; '*' means every tool.
    if ($ToolEvents -contains $evt) { $entry = [ordered]@{ matcher = '*'; hooks = $entry.hooks } }
    $entry = [PSCustomObject]$entry

    $existing = $settings.hooks.PSObject.Properties[$evt]
    if ($existing) { $settings.hooks.$evt = @(@($existing.Value) + $entry) }
    else { $settings.hooks | Add-Member -NotePropertyName $evt -NotePropertyValue @($entry) }
}

Write-Host 'AgentLine install'
Write-Host "  Build and copy hook to: $InstalledHook"
Write-Host "  Update settings file:   $SettingsPath"
if ($removed -gt 0) { Write-Host "  Replace $removed existing AgentLine hook entries" }
Write-Host "  Add a hook on: $($Events -join ', ')"
Write-Host "  Hook command:  $HookCommand"
Write-Host ''
if (-not (Confirm-Step 'Go ahead?')) { Write-Host 'Nothing changed.'; exit 1 }

& (Join-Path $PSScriptRoot 'build.ps1')
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -LiteralPath $BuiltHook -Destination $InstalledHook -Force

New-Item -ItemType Directory -Path (Split-Path $SettingsPath) -Force | Out-Null
if (Test-Path -LiteralPath $SettingsPath) {
    $backup = "$SettingsPath.agentline-backup-$(Get-Date -Format yyyyMMdd-HHmmss)"
    Copy-Item -LiteralPath $SettingsPath -Destination $backup
    Write-Host "Backed up settings to $backup"
}
[IO.File]::WriteAllText($SettingsPath, (ConvertTo-PrettyJson $settings), (New-Object Text.UTF8Encoding $false))

Write-Host 'Installed. New Claude Code sessions will pick up the hooks (restart running ones).'
Write-Host "State files appear in: $(Join-Path $InstallDir 'state')"
