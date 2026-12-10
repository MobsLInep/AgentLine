; Inno Setup script for AgentLine's installer (https://jrsoftware.org/isinfo.php).
; Build it with installer\build.ps1, which publishes the app and the hook first and passes
; their folders and the version in. It installs for the current user only (no admin prompt):
;
;   the app (self-contained, so no .NET install needed) -> %LOCALAPPDATA%\Programs\AgentLine
;   the hook program -> %LOCALAPPDATA%\AgentLine\agentline-hook.exe (where the hooks point)
;   the Claude Code hooks -> ~/.claude/settings.json, via AgentLine.exe --install-hooks
;   a login entry (HKCU Run, "--startup"; an option turns it on or off) and a Start menu shortcut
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
; A welcome page first, so a new user learns what AgentLine is before any choice.
DisableWelcomePage=no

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
; The Welcome and Finished pages' side panel: the logo on the box's background colour
; (build.ps1 draws it).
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

; Inno remembers ticked options per install; AgentLine reads the current start-at-login state
; instead ([Code]), since it can also be changed in the app or Task Manager.
UsePreviousTasks=no

[Messages]
WelcomeLabel2=This will install [name/ver] for your Windows account.%n%nAgentLine shows what Claude Code is doing (working, waiting for you, or done) in a small box on the taskbar, so you can keep an eye on your sessions from any app.%n%nNo admin rights are needed.
; There is one option, so the page asks about it directly. What happens without it is
; explained under the box ([Code], InitializeWizard).
WizardSelectTasks=Start at sign-in
SelectTasksDesc=When should AgentLine start?
SelectTasksLabel2=AgentLine can only show your Claude Code sessions while it is running. Starting it when you sign in means it's always ready: it waits in the tray, and its box appears on the taskbar only while a session is open.

[Tasks]
Name: "startatlogin"; Description: "Start AgentLine when I sign in to Windows (recommended)"

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; The hooks in settings.json point here, outside the app folder, as install.ps1 has always put it.
Source: "{#HookExe}"; DestDir: "{localappdata}\AgentLine"; Flags: ignoreversion

[InstallDelete]
; A copy installed from source with install.ps1 lived here; the installer's copy replaces it.
Type: filesandordirs; Name: "{localappdata}\AgentLine\app"

[Registry]
; The login entry is always written, so it points at this copy; whether it runs is Task
; Manager's on/off flag (StartupApproved), which the "startatlogin" option sets via the app
; ([Code]), as the app's own menu does. --startup makes the app wait a little at login.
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
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';

var
  LoginNote: TNewStaticText;   // under the option, on the Start at sign-in page
  // Set when AgentLine was installed before (it has a login entry): whether it starts at
  // login now. The option starts from that rather than ticked, so an update keeps the choice.
  HadLoginEntry, WasStartingAtLogin: Boolean;
  TasksPageSeen: Boolean;

function InitializeSetup: Boolean;
var
  Flags: AnsiString;
begin
  HadLoginEntry := RegValueExists(HKCU, RunKey, 'AgentLine');
  // Same rule as StartAtLogin.IsOn: a missing flag or an even first byte means enabled.
  WasStartingAtLogin := HadLoginEntry and
    not (RegQueryBinaryValue(HKCU, ApprovedKey, 'AgentLine', Flags) and (Length(Flags) > 0)
         and (Ord(Flags[1]) mod 2 = 1));
  Result := True;
end;

procedure InitializeWizard;
begin
  // The option list is made tall enough for many options; with one, make it fit that and
  // put a note under it on what turning it off means.
  WizardForm.TasksList.Height := ScaleY(28);
  LoginNote := TNewStaticText.Create(WizardForm);
  LoginNote.Parent := WizardForm.SelectTasksPage;
  LoginNote.Left := WizardForm.TasksList.Left;
  LoginNote.Top := WizardForm.TasksList.Top + WizardForm.TasksList.Height + ScaleY(12);
  LoginNote.Width := WizardForm.SelectTasksLabel.Width;
  LoginNote.AutoSize := False;
  LoginNote.WordWrap := True;
  LoginNote.Caption := 'If you turn this off, start AgentLine from the Start menu whenever you ' +
    'want it, before or after opening Claude Code. You can change this later in AgentLine''s ' +
    'settings (Start at login) or in Task Manager > Startup apps.';
  WizardForm.AdjustLabelHeight(LoginNote);
end;

function StartsAtLogin: Boolean;
begin
  // A silent update keeps the current state; otherwise the option decides.
  if WizardSilent and HadLoginEntry then
    Result := WasStartingAtLogin
  else
    Result := WizardIsTaskSelected('startatlogin');
end;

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

// Runs AgentLine.exe with the given arguments, hidden; true if it exits with 0.
function RunApp(Args: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(ExpandConstant('{app}\AgentLine.exe'), Args, '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

// --install-hooks / --remove-hooks (src\AgentLine\HookSetup.cs).
function RunHookSetup(Mode: String): Boolean;
begin
  Result := RunApp('--' + Mode + '-hooks');
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Text: String;
begin
  // Updating: start the option from the current state (once, so Back doesn't reset it).
  if (CurPageID = wpSelectTasks) and not TasksPageSeen then
  begin
    TasksPageSeen := True;
    if HadLoginEntry and not WasStartingAtLogin then
      WizardSelectTasks('!startatlogin');
  end;

  if CurPageID = wpFinished then
  begin
    if StartsAtLogin then
      Text := 'AgentLine is installed and will start when you sign in to Windows.'
    else
      Text := 'AgentLine is installed. It won''t start when you sign in; turn on ' +
        '"Start at login" in its settings to change that.';
    WizardForm.FinishedLabel.Caption := Text + #13#10#13#10 +
      'Restart any open Claude Code sessions so they pick up AgentLine''s hooks.' + #13#10#13#10 +
      'Its icon is in the tray''s ^ overflow; drag it onto the taskbar to keep it in view.';
    // The label has a fixed height made for Inno's own shorter text: fit it to this one
    // and put the "Start AgentLine now" box below it.
    WizardForm.AdjustLabelHeight(WizardForm.FinishedLabel);
    WizardForm.RunList.Top := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(16);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseAgentLine;
  Result := '';
end;

// Says on the "Ready to install" page what will be changed outside the app folder.
function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var
  Login: String;
begin
  if WizardIsTaskSelected('startatlogin') then
    Login := 'Starts when you sign in to Windows (can be turned off in its settings)'
  else
    Login := 'Doesn''t start when you sign in (can be turned on in its settings)';
  Result :=
    'Install to:' + NewLine +
    Space + '%LOCALAPPDATA%\Programs\AgentLine' + NewLine + NewLine +
    'Connect to Claude Code, so AgentLine can see what Claude is doing:' + NewLine +
    Space + 'Adds AgentLine''s hooks to ' + ClaudeSettings + NewLine +
    Space + '(backed up first; your other settings and hooks are kept)' + NewLine +
    Space + 'Hook program: %LOCALAPPDATA%\AgentLine\agentline-hook.exe' + NewLine + NewLine +
    'Also:' + NewLine +
    Space + Login + NewLine +
    Space + 'Adds AgentLine to the Start menu' + NewLine + NewLine +
    'AgentLine makes no network connections and never reads Claude''s login or chats.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then
    Exit;
  // Sets Task Manager's flag for the login entry, the same switch the app's menu uses.
  if StartsAtLogin then
    RunApp('--start-at-login on')
  else
    RunApp('--start-at-login off');
  if not RunHookSetup('install') then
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
