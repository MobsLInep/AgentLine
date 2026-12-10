; Inno Setup script for AgentLine's installer (https://jrsoftware.org/isinfo.php).
; Build it with installer\build.ps1, which publishes the app and the hook first and passes
; their folders and the version in. It installs for the current user only (no admin prompt):
;
;   the app (self-contained, so no .NET install needed) -> %LOCALAPPDATA%\Programs\AgentLine
;   the hook program -> %LOCALAPPDATA%\AgentLine\agentline-hook.exe (where the hooks point)
;   the Claude Code hooks -> ~/.claude/settings.json, via AgentLine.exe --install-hooks
;   a login entry (HKCU Run, "--startup") and a Start menu shortcut
;
; Uninstalling (Settings > Apps) removes all of that, the hooks included, plus the whole
; %LOCALAPPDATA%\AgentLine folder (settings, logs and session state), as install.ps1 -Uninstall does.

#ifndef AppVersion
  #error Build with installer\build.ps1 (it defines AppVersion, AppDir, HookExe, OutDir and the wizard images).
#endif

[Setup]
; Identifies AgentLine to Windows across versions, so a newer installer updates it in place.
; Never change it. (install.ps1 checks for it too.)
AppId={{76E77382-D094-4AF7-81BB-D016A6E2C392}
AppName=AgentLine
AppVersion={#AppVersion}
AppVerName=AgentLine {#AppVersion}
AppPublisher=AgentLine
AppComments=Shows what Claude Code is doing on the Windows taskbar
VersionInfoVersion={#AppVersion}
VersionInfoDescription=AgentLine installer

; Per-user install: no admin rights, and the app goes where per-user apps live.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\AgentLine
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes

; 64-bit Windows 11 only (the taskbar code relies on it; Windows 11 is 22000 and up).
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000

; Windows 11 look, light or dark following Windows.
WizardStyle=modern dynamic windows11
SetupIconFile=..\src\AgentLine\Assets\Icons\AgentLine.ico
; AgentLine's icon in the top corner instead of Inno's stock picture (build.ps1 extracts it).
WizardSmallImageFile={#WizardImages}
WizardSmallImageFileDynamicDark={#WizardImages}
; The Finished page's side panel: the logo on the box's background colour (build.ps1 draws it).
WizardImageFile={#PanelLight}
WizardImageFileDynamicDark={#PanelDark}
UninstallDisplayIcon={app}\AgentLine.exe
UninstallDisplayName=AgentLine

; AgentLine is closed by the [Code] below (it keeps no unsaved data), so Setup doesn't need
; the Restart Manager's "close these apps" page.
CloseApplications=no

Compression=lzma2/ultra64
SolidCompression=yes
OutputDir={#OutDir}
OutputBaseFilename=AgentLine-Setup-{#AppVersion}

[Messages]
; The Ready page is the first page, so there is no Back to click.
ReadyLabel2a=Click Install to continue.
FinishedLabel=AgentLine is installed and will start at login. Its icon is in the tray's ^ overflow; drag it onto the taskbar to keep it in view.%n%nRestart any open Claude Code sessions so they pick up AgentLine's hooks.
FinishedLabelNoIcons=AgentLine is installed and will start at login.%n%nRestart any open Claude Code sessions so they pick up AgentLine's hooks.

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; The hooks in settings.json point here, outside the app folder, as install.ps1 has always put it.
Source: "{#HookExe}"; DestDir: "{localappdata}\AgentLine"; Flags: ignoreversion

[InstallDelete]
; A copy installed from source with install.ps1 lived here; the installer's copy replaces it.
Type: filesandordirs; Name: "{localappdata}\AgentLine\app"

[Registry]
; Start at login. --startup makes the app wait a little before showing the box (App.xaml.cs).
; Task Manager's on/off choice (StartupApproved) is kept on update, removed on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AgentLine"; ValueData: """{app}\AgentLine.exe"" --startup"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "AgentLine"; Flags: uninsdeletevalue dontcreatekey

[Icons]
Name: "{autoprograms}\AgentLine"; Filename: "{app}\AgentLine.exe"; Comment: "Shows what Claude Code is doing on the taskbar"

[Run]
Filename: "{app}\AgentLine.exe"; Description: "Start AgentLine now"; Flags: postinstall nowait

[UninstallDelete]
; Settings, error logs, session state and the hook program.
Type: filesandordirs; Name: "{localappdata}\AgentLine"

[Code]
const
  ClaudeSettings = '~\.claude\settings.json';

// Closes every running AgentLine: it holds its files open, and only one copy may run.
procedure CloseAgentLine;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AgentLine.exe', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode);
  // Windows can keep a killed app's files locked for a moment (seen with install.ps1).
  Sleep(500);
end;

// Runs AgentLine.exe --install-hooks / --remove-hooks (src\AgentLine\HookSetup.cs).
function RunHookSetup(Mode: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(ExpandConstant('{app}\AgentLine.exe'), '--' + Mode + '-hooks', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseAgentLine;
  Result := '';
end;

// Says on the "Ready to install" page what will be changed outside the app folder.
function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result :=
    'App folder:' + NewLine + Space + ExpandConstant('{app}') + NewLine + NewLine +
    'Claude Code hooks:' + NewLine +
    Space + 'Added to ' + ClaudeSettings + ' (backed up first; other settings kept)' + NewLine +
    Space + 'Hook program: ' + ExpandConstant('{localappdata}\AgentLine\agentline-hook.exe') + NewLine + NewLine +
    'Also:' + NewLine +
    Space + 'Starts at login (turn off in AgentLine''s settings or Task Manager)' + NewLine +
    Space + 'Start menu shortcut' + NewLine + NewLine +
    'AgentLine makes no network connections and never reads Claude''s login or chats.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not RunHookSetup('install') then
    SuppressibleMsgBox('AgentLine is installed, but the Claude Code hooks could not be added to ' +
      ClaudeSettings + ', so the widget will not show your sessions. The reason is in ' +
      ExpandConstant('{localappdata}\AgentLine\error.log') +
      '. Fix the file (it may not be valid JSON) and run this installer again.',
      mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    CloseAgentLine;
    // Before the files go: the app removes its own hooks, leaving the user's.
    if not RunHookSetup('remove') then
      SuppressibleMsgBox('AgentLine''s hooks could not be removed from ' + ClaudeSettings +
        '. Delete the hook entries that name agentline-hook there, or Claude Code will report ' +
        'a missing hook program.', mbError, MB_OK, IDOK);
  end;
end;
