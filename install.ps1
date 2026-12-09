<#
.SYNOPSIS
    Installs (or removes) AgentLine: the taskbar app and its Claude Code hooks.

.DESCRIPTION
    1. Builds agentline-hook.exe from hooks\AgentLineHook.cs (see hooks\build.ps1; no SDK
       needed) and copies it to %LOCALAPPDATA%\AgentLine\, so the hooks keep working even
       if this repo is moved or deleted.
    2. Adds AgentLine's hook entries to ~/.claude/settings.json, leaving every
       other setting and every other hook as it is.
    3. Publishes the app (needs the .NET 9 SDK) to %LOCALAPPDATA%\AgentLine\app\, so the
       running copy never locks the repo's build output. A running AgentLine is closed
       first and the new one started afterwards.
    4. Starts the app at login (HKCU Run key; switch it off in Task Manager > Startup
       apps) and adds an "AgentLine" Start menu shortcut. Starting AgentLine while it
       runs (e.g. from that shortcut) restarts it, which brings back a box that went blank.

    It shows what it will change and asks before writing. When settings.json needs a
    change, the original is backed up next to it first (settings.json.agentline-backup-<time>);
    when AgentLine's hooks are already in place it is left alone and no backup is made.

    Running it again is safe: old AgentLine entries are replaced, never duplicated.

.PARAMETER Uninstall
    Close the app and remove it, its login entry and shortcut, AgentLine's hook
    entries and the whole %LOCALAPPDATA%\AgentLine folder (hook exe and session state).

.PARAMETER Yes
    Don't ask for confirmation.

.PARAMETER SettingsPath
    Settings file to edit. Defaults to ~/.claude/settings.json; mainly for testing.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File install.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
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
                 'Stop', 'StopFailure', 'PostModelSwitch', 'SessionEnd'
$ToolEvents    = 'PreToolUse', 'PermissionRequest'   # these take a tool-name matcher
$Marker        = 'agentline-hook'   # how we recognise our own entries
$InstallDir    = Join-Path $env:LOCALAPPDATA 'AgentLine'
$InstalledHook = Join-Path $InstallDir 'agentline-hook.exe'
$BuiltHook     = Join-Path $PSScriptRoot 'hooks\bin\agentline-hook.exe'
$AppProject    = Join-Path $PSScriptRoot 'src\AgentLine'
$AppDir        = Join-Path $InstallDir 'app'
$AppExe        = Join-Path $AppDir 'AgentLine.exe'
$RunKey        = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
# Where Task Manager records "Disabled" for a startup app. Cleared only on uninstall,
# so reinstalling keeps the owner's choice.
$ApprovedKey   = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
$Shortcut      = Join-Path ([Environment]::GetFolderPath('Programs')) 'AgentLine.lnk'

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

# Closes every running AgentLine (installed or a dev build): only one copy can run, so a
# leftover one would make the new one quit at once. The app keeps no data, so a kill is safe.
function Stop-AgentLine {
    $running = @(Get-Process -Name AgentLine -ErrorAction SilentlyContinue)
    if ($running.Count -eq 0) { return }
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
    Write-Host 'Closed the running AgentLine.'
}

function Remove-RegValue($key, $name) {
    if (Get-ItemProperty -LiteralPath $key -Name $name -ErrorAction SilentlyContinue) {
        Remove-ItemProperty -LiteralPath $key -Name $name
    }
}

function Confirm-Step([string]$question) {
    if ($Yes) { return $true }
    $answer = Read-Host "$question [y/N]"
    return $answer -match '^(y|yes)$'
}

# ---------------------------------------------------------------- load settings

$text = ''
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
    Write-Host "  Close AgentLine if it is running"
    Write-Host "  Hook entries to remove from settings.json: $removed"
    Write-Host "  Remove the login entry and Start menu shortcut"
    Write-Host "  Folder to delete: $InstallDir (app, hook exe and session state)"
    if (-not (Confirm-Step 'Go ahead?')) { Write-Host 'Nothing changed.'; exit 1 }

    Stop-AgentLine
    Remove-RegValue $RunKey 'AgentLine'
    Remove-RegValue $ApprovedKey 'AgentLine'
    if (Test-Path -LiteralPath $Shortcut) { Remove-Item -LiteralPath $Shortcut }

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

# Compare with the file as it is, both formatted the same way, so a file that only differs in
# spacing still counts as unchanged. If nothing would change, the file is neither rewritten
# nor backed up (otherwise every reinstall leaves another identical backup behind).
$newSettingsJson = ConvertTo-PrettyJson $settings
$settingsChanged = -not $text.Trim() -or ($newSettingsJson -ne (ConvertTo-PrettyJson ($text | ConvertFrom-Json)))

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet was not found. Install the .NET 9 SDK to build the app, then run this again.'
}

Write-Host 'AgentLine install'
Write-Host "  Build and copy hook to: $InstalledHook"
if ($settingsChanged) {
    Write-Host "  Update settings file:   $SettingsPath"
    if ($removed -gt 0) { Write-Host "  Replace $removed existing AgentLine hook entries" }
    Write-Host "  Add a hook on: $($Events -join ', ')"
    Write-Host "  Hook command:  $HookCommand"
} else {
    Write-Host "  Settings file:          $SettingsPath (hooks already in place, left as is)"
}
Write-Host "  Build the app to:       $AppDir (closing and restarting a running AgentLine)"
Write-Host "  Start at login:         $RunKey\AgentLine"
Write-Host "  Start menu shortcut:    $Shortcut"
Write-Host ''
if (-not (Confirm-Step 'Go ahead?')) { Write-Host 'Nothing changed.'; exit 1 }

# Build the app first, into a temporary folder, so a failed build changes nothing and the
# running copy is only closed for the moment it takes to swap the files.
$staging = Join-Path ([IO.Path]::GetTempPath()) ('agentline-publish-' + [Guid]::NewGuid().ToString('N'))
$stagedApp = Join-Path $staging 'app'
Write-Host 'Building the app...'
# BaseOutputPath moves the build's bin folder into the temp folder too: the usual
# src\AgentLine\bin may be locked by a dev copy that is running. (No trailing backslash:
# MSBuild adds one, and one before a closing quote can break argument passing.)
& dotnet publish $AppProject -c Release -o $stagedApp "-p:BaseOutputPath=$(Join-Path $staging 'bin')" --nologo -v quiet
if ($LASTEXITCODE -ne 0) {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    throw "dotnet publish failed (exit code $LASTEXITCODE). Nothing was installed."
}

& (Join-Path $PSScriptRoot 'hooks\build.ps1')
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -LiteralPath $BuiltHook -Destination $InstalledHook -Force

if ($settingsChanged) {
    New-Item -ItemType Directory -Path (Split-Path $SettingsPath) -Force | Out-Null
    if (Test-Path -LiteralPath $SettingsPath) {
        $backup = "$SettingsPath.agentline-backup-$(Get-Date -Format yyyyMMdd-HHmmss)"
        Copy-Item -LiteralPath $SettingsPath -Destination $backup
        Write-Host "Backed up settings to $backup"
    }
    [IO.File]::WriteAllText($SettingsPath, $newSettingsJson, (New-Object Text.UTF8Encoding $false))
}

Stop-AgentLine
# Windows can keep a closed app's files locked for a moment after the process has gone
# (seen in practice), so retry the delete for up to ~5 seconds.
for ($try = 1; Test-Path -LiteralPath $AppDir; $try++) {
    try { Remove-Item -LiteralPath $AppDir -Recurse -Force -ErrorAction Stop }
    catch {
        if ($try -ge 20) {
            Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
            throw "Could not replace $AppDir (files in use). Close AgentLine and run this again. ($_)"
        }
        Start-Sleep -Milliseconds 250
    }
}
# Copy rather than move: the temp folder could be on another drive.
Copy-Item -LiteralPath $stagedApp -Destination $AppDir -Recurse
Remove-Item -LiteralPath $staging -Recurse -Force

# The Run key value is the command Windows runs at login; quoted in case the path has spaces.
# --startup makes the app wait a little before showing the box (see App.xaml.cs).
New-ItemProperty -Path $RunKey -Name 'AgentLine' -Value ('"{0}" --startup' -f $AppExe) -PropertyType String -Force | Out-Null

$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($Shortcut)
$link.TargetPath = $AppExe
$link.WorkingDirectory = $AppDir
$link.Description = 'Shows what Claude Code is doing on the taskbar'
$link.Save()

Start-Process -FilePath $AppExe -WorkingDirectory $AppDir

Write-Host 'Installed and started AgentLine. It starts at login (Task Manager > Startup apps to turn off).'
Write-Host 'New Claude Code sessions will pick up the hooks (restart running ones).'
Write-Host "State files appear in: $(Join-Path $InstallDir 'state')"
