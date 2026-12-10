<#
.SYNOPSIS
    Installs (or removes) AgentLine from source: the taskbar app and its Claude Code hooks.

.DESCRIPTION
    For building from the repo; most people should use the installer instead
    (installer\build.ps1 makes it). Use one or the other, not both.

    1. Builds agentline-hook.exe from hooks\AgentLineHook.cs (see hooks\build.ps1; no SDK
       needed) and copies it to %LOCALAPPDATA%\AgentLine\, so the hooks keep working even
       if this repo is moved or deleted.
    2. Publishes the app (needs the .NET 9 SDK) to %LOCALAPPDATA%\AgentLine\app\, so the
       running copy never locks the repo's build output. A running AgentLine is closed
       first and the new one started afterwards.
    3. Adds AgentLine's hook entries to ~/.claude/settings.json, leaving every other setting
       and every other hook as it is. The app does this (AgentLine.exe --install-hooks, see
       src\AgentLine\HookSetup.cs), the same code the installer uses. When the file changes,
       the original is backed up next to it first (settings.json.agentline-backup-<time>);
       when AgentLine's hooks are already in place it is left alone.
    4. Starts the app at login (HKCU Run key; switch it off in Task Manager > Startup
       apps) and adds an "AgentLine" Start menu shortcut. Starting AgentLine while it
       runs (e.g. from that shortcut) restarts it, which brings back a box that went blank.

    It shows what it will change and asks before writing.
    Running it again is safe: old AgentLine entries are replaced, never duplicated.

.PARAMETER Uninstall
    Close the app and remove it, its login entry and shortcut, AgentLine's hook
    entries and the whole %LOCALAPPDATA%\AgentLine folder (hook exe, settings and session state).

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
# Present when the installer (installer\AgentLine.iss, same AppId) has installed AgentLine.
$InstallerKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{76E77382-D094-4AF7-81BB-D016A6E2C392}_is1'

# ---------------------------------------------------------------- helpers

# Runs the app to add or remove the hooks (HookSetup.cs). It's a GUI exe, so wait for it
# explicitly. Returns true on success; on failure the reason is in error.log.
function Invoke-HookSetup([string]$exe, [string]$mode) {
    $p = Start-Process -FilePath $exe -ArgumentList "--$mode-hooks", '--settings-path', "`"$SettingsPath`"" -Wait -PassThru
    return $p.ExitCode -eq 0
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

# The installer's copy is managed by the installer (Settings > Apps); don't half-manage it here.
if (Test-Path -LiteralPath $InstallerKey) {
    throw 'AgentLine is installed with its installer. Update it with a newer installer, or uninstall it in Settings > Apps, instead of using install.ps1.'
}

# ---------------------------------------------------------------- uninstall

if ($Uninstall) {
    Write-Host "AgentLine uninstall"
    Write-Host "  Close AgentLine if it is running"
    Write-Host "  Remove AgentLine's hooks from: $SettingsPath (backed up first)"
    Write-Host "  Remove the login entry and Start menu shortcut"
    Write-Host "  Folder to delete: $InstallDir (app, hook exe, settings and session state)"
    if (-not (Confirm-Step 'Go ahead?')) { Write-Host 'Nothing changed.'; exit 1 }

    Stop-AgentLine
    if (-not (Test-Path -LiteralPath $AppExe)) {
        Write-Warning "The app isn't at $AppExe, so its hooks were not removed: delete the entries naming agentline-hook from $SettingsPath by hand."
    } elseif (Invoke-HookSetup $AppExe 'remove') {
        Write-Host 'Removed the hooks from settings.json (if any were there).'
    } else {
        throw "Could not remove the hooks from $SettingsPath (reason in $InstallDir\error.log). Nothing else was removed."
    }
    Remove-RegValue $RunKey 'AgentLine'
    Remove-RegValue $ApprovedKey 'AgentLine'
    if (Test-Path -LiteralPath $Shortcut) { Remove-Item -LiteralPath $Shortcut }

    if (Test-Path -LiteralPath $InstallDir) { Remove-Item -LiteralPath $InstallDir -Recurse -Force }
    Write-Host 'Done. Restart any running Claude Code sessions.'
    exit 0
}

# ---------------------------------------------------------------- install

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet was not found. Install the .NET 9 SDK to build the app, then run this again.'
}

Write-Host 'AgentLine install'
Write-Host "  Build and copy hook to: $InstalledHook"
Write-Host "  Add hooks to:           $SettingsPath (backed up first; left as is if already there)"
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

if (-not (Invoke-HookSetup (Join-Path $stagedApp 'AgentLine.exe') 'install')) {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    throw "Could not add the hooks to $SettingsPath (reason in $InstallDir\error.log). The app was not replaced."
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
