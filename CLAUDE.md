# CLAUDE.md

Context for Claude Code sessions working on AgentLine. Read README.md for the full plan and design.

## What this is

A Windows 11 taskbar widget (FluentFlyout-style rounded box) that shows the live state of
Claude Code sessions: working / needs you / idle, the current action, project and elapsed time.

## About the owner

- Not experienced in C#. Explain C#/WPF/Win32 choices briefly when they're not obvious, and
  prefer simple, readable code over clever patterns.
- Calls the taskbar box "the widget": use "widget" in anything users read (UI text, installer,
  READMEs, log messages). "box" stays only as an internal name in code and in this file.
- Wants a minimal UI with Claude-inspired greys and one orange accent. Nothing flashy or
  "AI-generated looking": no gradients, glow, emoji or icon packs. The one agreed exception
  is the single-colour Claude logo in the box (trademark note at the end of README.md).

## Architecture (agreed)

- **Data:** Claude Code hooks → a small script writes `%LOCALAPPDATA%\AgentLine\state\<session_id>.json`
  → the app watches that folder.
- **Hooks used:** SessionStart, UserPromptSubmit, PreToolUse, PermissionRequest, Notification, Stop,
  StopFailure, PostModelSwitch, SessionEnd.
  PermissionRequest was added after a live test: the permission Notification only fires
  ~6 s after the prompt. No hook fires on a denied prompt or Esc (see hooks/README.md).
- **App:** C# / WPF. A borderless, topmost, non-activating window placed over the taskbar, just left
  of the tray overflow (^) button. Windows 11 has no deskband API, so this is the only option.
- **Display:** the latest/current session in the box, other sessions in a hover flyout.
  Clicking focuses that session's terminal.

## Hard rules

- **Safe by design:** never read Claude credentials/OAuth tokens, cookies or transcripts, and make
  no network calls. Only the local state folder is shared between the hook script and the app.
- Don't edit the user's real `~/.claude/settings.json` without asking. Provide the hook config
  as a file in the repo plus install instructions or an install script the user runs.
- The repo is private for now and may be open-sourced later, so commit nothing personal: no
  usernames, absolute home paths, emails, device names or tokens. Use `%LOCALAPPDATA%` / `~`.

## Palette

Dark is the default; light is used while the taskbar is light (`src/AgentLine/Themes/*.xaml`).

| Role | Dark | Light |
|---|---|---|
| Box background | `#262624` | `#faf9f5` |
| Divider | `#3a3a37` | `#e0ded6` |
| Flyout row hover | `#30302e` | `#efede6` |
| Primary text | `#e8e6e1` | `#1f1e1d` |
| Secondary text | `#8f8d87` | `#6b6963` |
| Accent / working | `#d97757` | `#c15f3c` |
| Needs you | `#e5a54b` | `#9a6212` |
| Idle | `#6b6a66` | `#9b9992` |

## Layout

```
AgentLine/
  README.md       plan, design, milestones
  CLAUDE.md       this file
  src/AgentLine/  C# / WPF app (dotnet build src/AgentLine -c Release)
  install.ps1     installs/uninstalls from source (publish, hooks, login entry, shortcut)
  installer/      Inno Setup installer: AgentLine.iss, build.ps1 (-> installer/out/), tests
  hooks/          hook program (C#), build/test scripts, state format docs
  src/AgentLine/Assets/Icons/  app, tray and setup .ico files, drawn by make-icons.ps1 there;
                  README.md there has the logo's rules, geometry and every variant tried
```

## Environment notes

- The .NET 9 SDK is installed; the app targets `net9.0-windows`.
- The hook (`hooks/AgentLineHook.cs`) is deliberately built with the C# compiler that
  ships in Windows (`csc.exe`, .NET Framework 4.x), so it needs no SDK. That compiler only
  supports C# 5: no `$"..."`, `?.`, `nameof`, etc. Keep that file plain ASCII.
- The hook runs before every tool call, so speed matters: ~100 ms as an exe vs ~450 ms
  as a Windows PowerShell script (measured). Don't move it back to PowerShell.
- Shell is PowerShell or Git Bash on Windows 11.
- Inno Setup 6.7 is installed per user (`%LOCALAPPDATA%\Programs\Inno Setup 6`), for
  `installer\build.ps1`. The owner runs the installer's copy of AgentLine (not install.ps1's).

## Current status

Milestone 1 is done: `hooks/` has the hook exe source, build script, tests
(`hooks/test-hook.ps1`, all passing) and the state file format in `hooks/README.md`.
The owner has everything installed via the root `install.ps1` (re-run it after changes).

Milestone 2 is done: `src/AgentLine/` draws the box left of the tray's ^ button
(`TrayNotifyWnd`'s left edge is exactly that button on Windows 11). Right-click to exit;
a named mutex keeps it single-instance.

Milestone 3 is done: `SessionStore.cs` watches the state folder (FileSystemWatcher, 100 ms
debounce, keeps the last good copy of a file caught mid-swap, full re-scan every 5 s as a
backup and to pick up a folder created later). `SessionState.PickCurrent` chooses the session:
needs-you > working > rest. Working/needs-you unchanged for 10 min shows as grey "quiet";
files untouched for 24 h are ignored. The needs-you state icon pulses (opacity fade). Elapsed time
ticks on the 1 s timer. `AGENTLINE_STATE_DIR` overrides the folder for testing.
(Superseded: the box was a topmost window kept above the taskbar by re-asserting HWND_TOPMOST
on every foreground change, with a slight blink; it is now a taskbar child window, see below.)
Right-click menu: in ContextMenuOpening a window of ours is brought to the front so clicks
elsewhere/Esc close it (since the test pass that's the hidden `_menuOwner`, not the box, see
"Full test pass"). Focusing the menu itself after it opens makes WPF close it at once; don't do that.

UI revamp (before milestone 4, owner approved): corner radius 4 (matches the taskbar's own
buttons). The dot is now `StateIcon`, the Claude logo (`Assets/ClaudeLogo.xaml`, path data
from Simple Icons, merged in `App.xaml`) tinted with the state colour. Semi-bold action line,
amber when needs-you; project left and time right-aligned on line 2; a divider and `+N` count
of other non-stale sessions (not counting "Ready" ones, see below) on the right, hidden when zero (the flyout's entry point).
Only Claude Code is supported, so the logo is always Claude's; other agent CLIs could be
added later via their own hooks, and the icon would then show which tool a session uses.

UI tweaks (owner approved): no border on the box (`#3a3a37` is now only the `+N` divider).
The time on line 2 is JetBrains Mono, embedded as a WPF `Resource` (`Assets/Fonts/`, OFL
licence copied next to the exe), falling back to Cascadia Mono / Consolas. Its second unit is
zero-padded (`2m 04s`) so the width only changes when the unit does. The fonts put their
baseline at different heights, so `AlignBaseline` shifts the top-aligned time at startup to
match the project text's baseline (checked to the pixel). Idle shows `Just now` (capital J).

Model on line 2 (`AgentLine | Opus 5.5`): the hook stores `model` from SessionStart (`model`,
may be omitted, then the last value is kept) and PostModelSwitch (`to_model`, Claude Code
2.1.251+), carried on every other event. SessionStart creates the file as idle "Ready" and
otherwise changes only the model (compaction can fire it mid-turn). `ModelName.Shorten` turns
the id into `Opus 5.5`. When line 2 is too long only the project name is cut short. The box
width follows line 2 and the `+N` (not the action), 220-270 px in 10 px steps; it grows at
once but only shrinks when a different session or state is shown (owner's choice). Sessions
already running at install have no model until restarted or /model. Never read transcripts
for it (hard rule).

App install (since milestone 9 the installer is the main route and install.ps1 is for source
builds; its settings.json edit moved into the app, HookSetup.cs) (done, owner-tested; start at login seen working after a reboot, but see "Blank box" below): `install.ps1` is in the repo root and installs
everything. It `dotnet publish`es (framework-dependent) into a temp folder, with
`BaseOutputPath` there too so a running dev copy's locked `bin\Release` doesn't break it,
then closes any running AgentLine, swaps in `%LOCALAPPDATA%\AgentLine\app\`, adds the
`HKCU\...\Run` value "AgentLine" and the Start menu shortcut, and starts the app.
`-Uninstall` also removes those (plus Task Manager's StartupApproved value). It backs up and rewrites
`settings.json` only when the AgentLine hooks would change (compared after parsing). Reinstalling
keeps a "Disabled" choice from Task Manager. No menu toggle or real installer for now.

Show the box only while a session is open (done, owner-tested): the hook walks up from itself (Toolhelp snapshot) to the first `claude.exe` or
`node.exe` and stores `claude_pid` + `claude_started_at` (exact, 7-digit UTC) on every
event, keeping the old values if not found. Claude Code here is the native
`~/.local/bin/claude.exe`, running hooks via a shell. `ProcessCheck.IsRunning` (OpenProcess,
exit code, start time; unsure = alive) lets `SessionStore` delete dead sessions' files on
each reload (5 s re-scan catches a process exit). The window is Hidden while
`PickCurrent` finds nothing; "No sessions" text is gone. Files without `claude_pid`
(older hook) only fall to the 24 h HideAfter. Tested: hook tests (`AGENTLINE_PROCESS_NAMES`
lets the test pose as Claude Code) and a fake-state-folder run with a sleeping process as
"Claude" (shown, hidden after kill, reused id and missing id deleted, shown again).
Owner tested live: a second terminal session showed +1, and closing it with X removed it
within seconds. VS Code extension (checked): it runs its own bundled `claude.exe`, so the
process check works and all hooks fire, but in its SDK mode SessionStart has no `model`, so
line 2 has no model until one is picked in the extension (that fires PostModelSwitch).
Details in hooks/README.md. Install retries deleting the old app folder: right after the kill its DLL
was briefly still locked (seen once).

Milestone 4 (done, owner-tested): `SessionRow.xaml`
is the logo + two lines, shared by the box and the flyout rows (formatting, pulse and
baseline alignment moved there from MainWindow). `SessionState.Ordered` sorts sessions
(PickCurrent = first). Click on the box -> `TerminalWindow.Focus`: AttachConsole(claude_pid)
+ GetConsoleWindow; a classic console is used as is, Windows Terminal's `PseudoConsoleWindow`
is owned by the right WT window (GA_ROOTOWNER). Otherwise (VS Code) it walks up the parent
processes (start times checked, stops at explorer.exe) to the first with Alt+Tab-style windows,
preferring a title containing the project name. Lookup checked live for a WT session (both
routes found the right window); owner then reported click, flyout and VS Code checks all working.
It selects the window, not the WT tab. `FlyoutWindow`: hovering the box 300 ms with 2+ sessions
opens it above the box (right edges aligned, 300 DIP wide, radius 8, 1 px `#3a3a37` border, row
hover `#30302e`); a 100 ms cursor-position check closes it 300 ms after the mouse leaves box,
flyout and the gap between them. Screenshot-checked with fake sessions.

Taskbar child window (replaces the topmost approach): the owner found the box vanished while
the Start menu was open (Start raises the taskbar into a layer above normal topmost windows),
while FluentFlyout stayed. A foreground logger showed the earlier fullscreen check was not the
cause. Like FluentFlyout (`TaskbarWindow.xaml.cs`), the box is now WS_CHILD of `Shell_TrayWnd`
(`AttachTo`), placed in taskbar client coordinates with HWND_TOP among the taskbar's children
and SWP_ASYNCWINDOWPOS, re-checked every second. So it layers with the taskbar: visible over
Start, covered by fullscreen apps. Removed: the HWND_TOPMOST re-asserts (and so the click
blink), the fullscreen check and the location hook; the foreground hook only closes the
right-click menu now. A child dies with Explorer's taskbar: App uses OnExplicitShutdown and
makes a new box 2 s after one closes without Exit (`ExitRequested`); simulated by re-parenting
the box into a dummy window and destroying it (new box attached to the taskbar, same process).
Side effect: a cross-process child shares the taskbar thread's input queue, so a hung UI thread
here would freeze the taskbar; keep the UI thread light. Owner-tested: Start (key and button),
fullscreen YouTube and VS Code F11, right-click menu, click-to-focus, hover flyout. A real
Explorer restart was tested live later (see "Explorer restart").

Elapsed-time fix (owner saw Claude at 2m, box at 1m): a message sent mid-turn, and a background
agent's report, fire UserPromptSubmit, which restarted `turn_started_at`. They carry the running
turn's `prompt_id` (checked live), so the hook now stores `prompt_id` and ignores a
UserPromptSubmit with the same id while working/needs-you. Tests added; verified live.

Milestone 5 (done, owner-tested; Explorer restart too, see below): `Taskbar.Info` now has the
taskbar's monitor rect, `IsShown` (false while auto-hide has it tucked away; the box, a child,
slides with it, and the flyout is closed/not opened then) and `IsVertical`. DPI: checked that
WPF takes on the taskbar's DPI by itself when the box is re-parented (made on the 125% second
screen, 96 right after SetParent), so no DPI code is needed for the box; owner checked 125/150%.
The flyout is placed with two SetWindowPos calls: moving a WPF window to a screen with another
DPI makes it rescale itself mid-call (measured 240x80 instead of 300x100); the second call
fixes the size. It opens above/below the taskbar within its monitor, or beside a side taskbar.
The box only uses the primary taskbar (the only one with the tray).
Layouts (`RowLayout` in SessionRow): TwoLines; OneLine (action + time, when the taskbar is under
44 DIP, i.e. Taskbar size Small, box = taskbar height - 4); LogoOnly (a square). `TaskbarRoom`
reads, every 2 s on a thread-pool timer (never the UI thread: the box shares the taskbar's
input queue), where the taskbar's buttons end: UI Automation children of the "TaskbarFrame"
element, skipping `SystemTray.*`, max right (or bottom) edge of those before the tray (~20 ms;
the Widgets button is a special case, see "Full test pass").
`MainWindow.ChoosePlace` keeps 8 DIP clear of them: full width, else narrowed in 10-DIP steps
down to 150 with the model hidden first (`HideModel`; the wanted width still counts the model,
so it comes back when there's room), else LogoOnly, else hidden. Whenever the box leaves
something out (`_showsAll` false) hovering opens the flyout even for one session. Side
taskbars: a logo square above the tray (owner chose this). With centred icons it hides once
the icons reach it (often, on a side taskbar); putting it at the top end was dropped because
FluentFlyout's media widget sits there and its window covers the whole taskbar, so its extent
can't be known. Apps can't make the taskbar reserve space (no deskbands in Win11); suggested
left-aligned icons instead (with Widgets on, that hid the box until the test-pass fix). Owner tested: auto-hide, small, top and left taskbars, 125/150%.
Self-tested with a scratch copy that fakes the buttons' end (not in the repo).
Needs-you time (owner's request): the hook writes `needs_you_since` while state is needs_you,
kept while it stays needs_you (the permission Notification ~6 s later must not reset it); the
box shows the wait instead of the turn time, then the turn time again. Hook tests added.

Explorer restart (owner, live; now passes, 5 scripted + 4 by hand): it first crashed. Event log:
InvalidOperationException "Cannot set Visibility ... after a Window has closed" in
PlaceOnTaskbar: SetParent/SetWindowPos let Windows deliver WM_DESTROY from the dying taskbar
mid-call. In that case WPF marks the window closed but never raises Closed (seen: no box, old
flyout window still there, app idle). So `IsGone` = `_closed` or `!IsWindow(_hwnd)` guards
PlaceOnTaskbar, HideBox and the tick; the tick calls `Finish()` (cleanup, once) when the
window has vanished, and OnClosed calls it too. Finish raises `Gone`, which App listens to
(not Closed) to make a new box 2 s later. When the destroy lands while idle, WPF does raise
Closed (the earlier simulation and a scripted 5x restart hit only that path).
Crash details for .NET apps: Application event log (source ".NET Runtime"). A scripted
graceful Explorer exit: PostMessage(Shell_TrayWnd, 0x5B4) then start explorer.exe (ask first).
Careful: once (milestone 7) the old explorer.exe didn't exit within 10 s, starting another left
an empty, undrawn taskbar (TrayNotifyWnd 0x0); `Stop-Process explorer -Force` + start fixed it.
Wait for the process owning Shell_TrayWnd to exit before starting a new one. Box and tray icon
both came back on their own (tray checked with Shell_NotifyIconGetRect, no mouse needed);
Taskbar.Find now treats a zero-size tray area as no taskbar (the box had gone off-screen).
FluentFlyout lost its widget after one restart (its own issue).

Blank box after a reboot (owner, 2026-12-05): started at login ~20 s after Explorer, the box was
attached, placed and "visible", the app responsive and ticking, but the layered window drew
nothing (PrintWindow: all transparent). A restart of the process fixed it; starting from the Start
menu didn't, as the single-instance mutex made the new copy quit. Cause not proven (likely WPF
rendering set up before the desktop/GPU was ready). Fix: the Run entry passes `--startup`, which
waits 15 s before making the box; and a second launch now replaces the running copy (sets the
`Local\AgentLine.Replace` event, the old copy exits via `MainWindow.Exit`, the new one waits up
to 10 s for the mutex). Handover and delay tested.
Real cause found later (milestone 7, reproduced): starting with no session open (normal at
login) made PlaceOnTaskbar hide the box before attaching it, so it was first shown as a
normal window and re-parented into the taskbar later; such a box never draws. Hiding and
re-showing an attached box is fine, and drawing one see-through frame first didn't help. Fix:
attach whenever a taskbar exists, then hide if there's no session; App only makes a box once
a taskbar exists (else retries in 2 s). Reproduced and fixed with a fake state folder filled
after start. The 15 s `--startup` delay is likely unneeded now but kept. Owner confirmed (2026-12-09)
it has worked after reboots over the past days.

Ready sessions (done, self-tested with fake sessions; owner confirmed it works with VS Code's
restored tabs, 2026-12-09):
owner saw `+3` from VS Code extension tabs restored at VS Code start (each runs its own
claude.exe, some `--resume`, all "Ready" with no model). `SessionState.IsReady` = state idle
+ action "Ready": the hook writes "Ready" only for a new file, and every event that does
something replaces it (the planned "event SessionStart" test was dropped: `event` is the latest
event, so a manual /compact on an idle session would have matched). Ready sessions rank last,
don't count toward `+N`, the box still shows one if nothing else is open, and hovering opens the
flyout with 2+ sessions as before. hooks/README.md notes the app relies on this.

Safety net (milestone 6, done, self-tested; owner chose all the recommended options):
`ErrorLog.cs` appends to `%LOCALAPPDATA%\AgentLine\error.log` (time, where, version, `ex.ToString()`,
user folder replaced by `~`; past 100 KB renamed to `error.old.log`; never throws). `<PathMap>` in
the csproj makes stack traces say `/_/AgentLine/...`. App: `DispatcherUnhandledException` marks
it handled, forgets `_box` (Gone from a box that is no longer `_box` is ignored), calls
`MainWindow.Abandon` and `ShowBoxLater` (one pending new box at most); a 4th error within a
minute logs and exits. `AppDomain.UnhandledException` logs, then kills its own process: left
alone, WER held the process ~11 s (measured) while the box shares the taskbar's input queue.
`OnForegroundChanged` (a raw Win32 callback, outside WPF's error routing) runs as before but
catches errors and re-raises them on the dispatcher (ExceptionDispatchInfo) for the safety net.
Right-click menu: "Open error log" when the log isn't empty (shell open). Tested with a scratch
copy (own mutex names and log folder, files triggering one error, an error every tick, a
background-thread error): rebuilt 3x then closed on the 4th; every-tick closed after 4;
background exits in <1 s and logs; relaunch fine. Scripted clicks: the item shows with a log,
opens it in Notepad, is hidden with an empty log; Exit works.
Testing quirk (also before milestone 6): a scripted right-click (mouse_event) showed no menu
while another app (Windows Terminal) was in front, only when the taskbar already was. With a
real mouse it works every time (owner checked), so for scripted menu tests make the taskbar
the foreground first (e.g. one right-click before the real one).

Milestone 7, light theme (done, self-tested; owner OK'd the test): colours live in
`Themes/Dark.xaml` / `Themes/Light.xaml` (same keys) and are used only by key, via
`{DynamicResource}` in XAML and `SetResourceReference` in code, never as hex. `Theme.cs`
merges the palette matching `SystemUsesLightTheme` (the taskbar's mode, not the apps' one) and
swaps it on `SystemEvents.UserPreferenceChanged` (its own hidden window; the box, a taskbar
child, gets no broadcasts). Light orange/amber are a shade darker for contrast. Tested by
switching the registry value + broadcasting WM_SETTINGCHANGE "ImmersiveColorSet": box and
flyout switch live both ways (screenshots).

Milestone 7, tray icon and menu (done, self-tested with scripted clicks): `TrayIcon.cs` calls
Shell_NotifyIcon (version 4) from a hidden top-level HwndSource (not message-only: it must get
the TaskbarCreated broadcast to re-add the icon after an Explorer restart; NIM_ADD also retries
every 2 s, e.g. at login). Right-click opens the menu 150 ms later: opened at once, Windows'
^ overflow panel closed and took focus back, closing the menu (seen in a scripted test; a
posted callback message opened it fine). Left-click (NIN_SELECT) shows/hides the box (owner's
choice for now; it should open the settings window once there is one, see README milestone 8). `AppMenu.cs` is the one menu, a copy each for the
tray and the box (a WPF menu has one owner): version (0.7.0, `<Version>` in the csproj), Show
the box, Start at login, Open error log (only with entries), Exit (since reworked, see "Menu icons"); actions live in App.
Hiding the box sets `MainWindow.SetPaused`, kept in App for boxes made later, not remembered
after exit. `StartAtLogin.cs` flips Task Manager's StartupApproved flag (02 on / 03 + FILETIME
off), adding the Run value only if missing, so Task Manager and reinstalls agree. The tray icon
is Windows' generic one until the logo exists. Owner wants a theme choice (follow Windows /
dark / light) later, in the settings milestone (README).

Milestone 7, own logo (done; full record in `src/AgentLine/Assets/Icons/README.md`, the canvas
is deleted; owner chose it on a design canvas, from 4 directions, then 5
prompt variants, then 4 callout variants: "04 as picked"): a callout with its tail on the
left holding `>` and an orange cursor. Path data lives only in `Assets/Icons/make-icons.ps1`,
which draws it with WPF into PNG-in-ICO files: `AgentLine.ico` (mark on a `#3a3a37` tile, 16-256
px; `<ApplicationIcon>`, so exe, Start menu shortcut, Task Manager) and `TrayDark.ico` /
`TrayLight.ico` (bare mark, 16-64 px, Resources). TrayIcon picks by `Theme.IsLight`, swaps on
`Theme.Changed` (NIM_MODIFY), and sizes it with GetSystemMetricsForDpi(SM_CXSMICON) at the
taskbar's DPI, picking the closest .ico image from above (CreateIconFromResourceEx takes PNG).
Checked: exe icon (extracted), preview sheet of every size on dark/light, and live (scripted
clicks, owner's OK): the tray icon in the ^ overflow is dark on a light taskbar, light on a
dark one, and swaps while running; light-mode flyout row hover seen too. Owner checked: tray
left-click toggle, Start menu relaunch, icons in Task Manager and Start, keyboard (Enter on
the tray icon toggles the box, Shift+F10 opens the menu; Win+B lands on Start on this build,
so scripted keyboard tests can't reach the tray that way). A DPI change while running
doesn't remake the tray icon (only theme changes and TaskbarCreated do).

Start menu relaunch (owner, after milestone 7): started from Start's search, the box once
showed at the top of the screen (child coordinates on a still top-level window, so the
attach had failed), then went blank once attached a second later. `AttachTo` now checks
GetParent after SetParent; if refused, `StartOver` hides (Opacity 0) and closes that box and App
makes a new one in 2 s, and the refusal is written to error.log with the Win32 error. Not
reproduced: the owner's retry from Start attached first time (trace), so the cause is a
likely explanation, not proven. Watch error.log for "Attaching the widget to the taskbar".

Themed menu (owner's request, after a few days' use): the right-click menu was WPF's
default white one. `Themes/Menu.xaml` (merged in App.xaml) restyles every ContextMenu,
MenuItem and menu Separator (the latter by `MenuItem.SeparatorStyleKey`, not by type) with the
palette keys: box fill, 1 px divider border, radius 8, padding 4, rows radius 4 with
HoverBrush, a drawn tick, disabled text in SecondaryTextBrush, no drop shadow. No submenu
template. Screenshot-checked in both palettes (corners transparent) via a scratch script
that opens the menu at a fixed point, no mouse.
Menu icons (owner asked for FluentFlyout-like ones): each row has a Segoe Fluent Icons glyph
(Windows 11's own icon font, fallback Segoe MDL2 Assets; the owner asked for these, so they're
not the banned "icon packs") as `MenuItem.Icon`, the tick moved to the right. Items: version,
Show the widget (renamed from "Show the box"), Start at login | Repository, Report a bug
(both hidden while `AppMenu.RepositoryUrl` is empty, i.e. until open-sourcing), View logs
(always shown: error.log if it has entries, else the AgentLine folder) | Exit AgentLine.
Installed; screenshot-checked both palettes; owner approved the look (2026-12-09).
After 2-3 days of use the owner found nothing else to polish; the menu was the only item.

Milestone 8, settings window (part 1 done, self-tested; owner chose the list and look,
2026-12-09; plan in README milestone 8): `SettingsWindow.xaml(.cs)` is a WPF-UI `FluentWindow`
(Mica, NuGet `WPF-UI` 4.3.0, MIT). WPF-UI's `ThemesDictionary`/`ControlsDictionary` are merged
in the window's own resources, never App.xaml, so its implicit styles can't reach the box,
flyout or menu. Its light/dark follows `Theme.IsLight`; the accent is set by hand in the
window's resources from `WorkingBrush` (WPF-UI's `ApplicationAccentColorManager` writes to the
app's resources, which the window-level theme dictionary overrides, so it showed Windows blue);
`WindowBackgroundManager.UpdateBackground` must run after SourceInitialized (before it, the
dark window got a light Mica background). One page, cards built in code (`AddToggle`/`AddChoice`,
one line per setting), search hides non-matching cards and empty sections. Toggles save on
Checked/Unchecked guarded by `_filling` (Click misses UI Automation toggles). `Settings.cs`:
`Settings.Current`, `Save()` (temp file + move) raises `Settings.Changed`, which MainWindow,
App (show/hide) and Theme follow; snake_case JSON in `%LOCALAPPDATA%\AgentLine\settings.json`,
a broken file gives defaults and an error.log entry. Settings: show the widget (now remembered),
start at login (registry, as before), theme (follow Windows/dark/light), tray left-click
(settings, the default / show-hide), project/model/time/`+N` on the box (`SessionRow.SetParts`;
the flyout shows all; with neither project nor model the action sits alone), quiet after
5/10/15/30/never, show unused ("Ready") sessions. Menu has "Settings" (gear). `--settings`
opens the window at start (used for scripted tests). Version 0.8.0.
Owner feedback fixed: toggles went near-invisible on hover (WPF-UI's own `ToggleSwitchFillOn*` /
`ToggleSwitchKnobFillOn*` keys, now set from the palette); the wheel scroll glides (since
replaced by the Windows-Settings-like glide, see "Smooth scrolling" below). Owner tested (2026-12-09): tray left-click,
settings live on the box, toggle hover in both themes, scrolling "smooth now".
Tested: fake state folder + settings.json variants (screenshots of every part combination,
quiet, Ready hidden); the window via UI Automation (search, no matches, toggles and theme
change the box live, saved file, closing keeps the app running), dark and light screenshots.
Notifications (milestone 8, part 2, done; tested on the owner's screen with a stand-in session): `Notifier.cs`,
made by App, has its own `SessionStore` (5 s poll), so it works while the widget is hidden or
rebuilt. It compares each session with the last reload (nothing for states found at start, or
when `updated_at` is unchanged, or quiet): needs_you begins (or `needs_you_since` changes) ->
"<project> needs you" / action; working|needs_you -> idle "Done" -> "<project> is done" /
"Finished in 2m 04s". Skipped when `TerminalWindow.IsInFront` (root owner of the foreground
window = the session's window; in WT any tab counts). Sent by `TrayIcon.ShowNotification`
(NIF_INFO balloon, NIIF_NOSOUND unless `notify_sound`), chosen over the Windows toast APIs to
avoid the WinRT TFM (~25 MB of projection DLLs) and an AUMID/COM registration. Clicking it
(NIN_BALLOONUSERCLICK) focuses the session's window. Settings: needs you (on), finishes (off by default, owner's choice),
sound (off). Tested (2026-12-09, Do not disturb off, owner's go-ahead for clicks): dev build on a
fake state folder whose claude_pid was a real cmd window (opened in WT): no popup while it was in
front; minimised, "demo-project needs you / Needs permission" popped up as "AgentLine" with the
app icon; clicking it brought the console back to the front; "demo-project is done / Finished
in 2m 04s" popped up. Under Do not disturb nothing pops up (they go to the centre). Scripted
clicks on a notification must come within ~5 s of it showing. Not yet seen with real sessions.
About (milestone 8, done, self-tested and owner-tested 2026-12-10): last section of
the settings window. Hook check card: newest `updated_at` among the state files, refreshed by a
5 s DispatcherTimer while the window is open (state folder and the hook exe's presence only).
Settings file card: Export/Import (Win32 file dialogs; `Settings.Import` rejects files with
none of the known snake_case names, bad values fall back to defaults) and Reset (first click
relabels it "Confirm reset" for 5 s; WPF-UI's Caution/Primary looks were off-palette or drew as
disabled). Logs card: View logs (`AppMenu.ViewLogs`) and open folder. Licences in a
`CardExpander`; texts in `Assets/Licenses/` (font OFL moved there, `WPF-UI-LICENSE.txt` = its
LICENSE + ThirdPartyNotices), copied to the output. Tested via UI Automation Invoke + window
messages to the file dialogs (WM_SETTEXT, WM_COMMAND IDOK), no mouse; the real settings.json
backed up and restored around it.
View logs with nothing logged (owner's idea): the menu shows a "No errors logged" notification
(click opens the folder; folder at once if the tray icon is missing), the settings card shows
"Nothing logged" instead (a pop-up would be a detour, and DND swallows it). Button results on
About cards go in a `Note` line under the description (owner: plain text merged with it):
orange (i) `WorkingBrush` for info, amber warning `NeedsYouBrush` for problems; a DockPanel so it
wraps. Screenshot-checked dark and light.
Export dialog starts on the Desktop, Import in Downloads (owner's choice; `SHGetKnownFolderPath`,
since the user can move Downloads); `InitialDirectory`, so it's the same every time. The
suggested export name has the date (`AgentLine settings 2026-12-10.json`; no time, as
a same-day export gets Windows' replace prompt).
Menu-side "View logs" notification: owner confirmed it pops up and opens the folder.
App icon (2026-12-10, owner): looked smaller than its taskbar neighbours; the mark now fills 90%
of the tile with heavier strokes (option B, record in Assets/Icons/README.md). Tray icons unchanged.
The pinned taskbar icon kept the old image until an Explorer restart (icon cache; see README
milestone 9); owner confirmed it looks right after that.
API errors (2026-12-10, owner saw "API Error: Connection lost mid-response" leave the box on
working): Claude Code fires `StopFailure` instead of `Stop` then. The hook now writes needs_you
"API error: <Claude Code's error text>" (owner chose needs-you over grey idle), so the box goes
amber and the needs-you notification fires; no app change. A resend always starts a new turn
(guard on `event == StopFailure`). Hook tests added; box screenshot-checked with a fake file.
Live (Claude Code 2.1.340): `claude -p --model <bogus> hi` in a scratch folder with
`AGENTLINE_STATE_DIR` set (state copied every 50 ms, SessionEnd deletes it) fired StopFailure;
the file read needs_you "API error: Failed to authenticate: ..." (a child `claude` couldn't
refresh OAuth; still an API error). A real network error mid-session isn't reproducible.
Esc and a denied permission prompt still fire no hook (docs), so those still rely on quiet.
`TrayIcon.ShowNotification` now takes the click action per notification (replaced the
NotificationClicked event, so clicking this one can't focus the last notified session).
Settings card self-tested; the menu path needs a real right-click (owner).
Full test pass (milestone 8, done 2026-12-10, 11 blocks with the owner's go-ahead each): install,
states, box/flyout/menu, every setting, About, themes, notifications, tray, taskbar variants,
Explorer restarts, bad state files, a real session, uninstall/reinstall all passed. Taskbar
size, position (top/left/right) and alignment apply live via the Advanced registry values
`TaskbarSize`/`TaskbarLocation`/`TaskbarAl` + WM_SETTINGCHANGE "TraySettings" (no Explorer
restart). Fixed from it:
- Left-aligned icons with Widgets on (the Windows default) hid the box: Windows puts the Widgets
  button (`WidgetsButton`) next to the tray. `TaskbarRoom.FreeSpace` now reports its start
  (`Space.Before`) when it sits after all the app buttons, and the box goes just left of it.
- Esc didn't close the box's menu: SetForegroundWindow on the box (a taskbar child) made the
  taskbar the foreground, so keys went to Explorer. A hidden top-level `_menuOwner` HwndSource
  takes the foreground instead (as the tray menu does): Esc, arrows + Enter, outside clicks
  (taskbar included) all checked.
- Settings toggles/choices had no UI Automation names: `AddCard` sets Name/HelpText.
Not verified: the notification sound (Windows filed the sound-on balloons in the notification
centre without a pop-up; it did so for a third-party balloon too), a live permission prompt and
/model (the test window's `claude` wasn't logged in; it gave a real StopFailure instead).
Left as is: a script-minimised window still counts as in front (real minimises move focus);
no size cap/version check on state files; WPF-UI's title-bar buttons are unnamed.
Milestone 9, installer (done 2026-12-10, self-tested; owner's choices: Inno Setup,
self-contained, per-user, uninstall removes everything): `installer/build.ps1` publishes
win-x64 self-contained (`SatelliteResourceLanguages=en`) into `installer/out/app`, adds
`Assets/Licenses/DotNet-LICENSE.txt` (LICENSE + ThirdPartyNotices from the dotnet root; the
About credit shows its button only when the file exists), extracts the .ico's 64/96/128 PNGs
for the wizard corner, builds the hook, runs ISCC (Inno 6.7, installed per-user by winget at
`%LOCALAPPDATA%\Programs\Inno Setup 6`). 43 MB installer, ~140 MB installed.
`AgentLine.iss`: AppId {76E77382-...} (never change; install.ps1 refuses to run, install or
uninstall, when its uninstall key exists), `PrivilegesRequired=lowest`, app in
`{localappdata}\Programs\AgentLine`, hook exe still in `%LOCALAPPDATA%\AgentLine` (the hooks
and the About check point there), deletes install.ps1's `AgentLine\app`, HKCU Run value with
`--startup` (StartupApproved left alone, removed on uninstall), `WizardStyle=modern dynamic
windows11` (dark needs the `...DynamicDark` image directive too), Ready page memo lists every
change. [Code]: taskkill AgentLine before install/uninstall; `AgentLine.exe --install-hooks` after
install, `--remove-hooks` before uninstall deletes files (message box on failure).
`HookSetup.cs` replaced install.ps1's PowerShell JSON merge (install.ps1 now calls the staged/
installed exe for it): System.Text.Json nodes, ours = command containing "agentline-hook",
rewrites only when `JsonNode.DeepEquals` says it changed, backup first, temp file + move,
invalid JSON or odd shapes -> exit 1 + error.log, untouched. Handled in App.OnStartup before
the mutex. `installer/test-hook-setup.ps1`: 31 checks (incl. a copy of the real settings.json
staying byte-identical); restores the real error.log afterwards.
Live test (owner OK'd): silent install over the install.ps1 copy, update over itself,
uninstall, reinstall; all checks passed, the owner now runs the installer's copy. Gotchas:
PowerShell 7's `Start-Process -Wait` also waits for child processes, so it hangs on setup
(which starts AgentLine): use `-PassThru` + `WaitForExit()`. File.Copy keeps the source's
modified time, so find fresh backups by CreationTime. The wizard window's title is
"Setup - AgentLine 0.8.0" (process `AgentLine-Setup-0.8.0.tmp`). UI walked without the mouse:
BM_CLICK posted to the TNewButton children (Install, Finish; the uninstaller's Yes/OK are
TNewButtons too, in Inno's own dark dialogs). Seen in dark mode: Ready page, Finished page,
uninstall confirm and "successfully removed". The Finished page's stock box-and-CD picture was
replaced by a panel build.ps1 draws (256 px icon, 88 DIP, on `#262624` / `#faf9f5`, at 100/150/200%).
Pages: Welcome (owner: options shouldn't come first for new users; says what AgentLine is;
Inno appends its own "Click Next to continue" line), "Start at sign-in", Ready, Finished.
The sign-in page (owner's wording asks: singular, a reason to keep it on, what to do if off):
the reason is SelectTasksLabel2, the box says "(recommended)", and InitializeWizard shrinks
TasksList to one row and adds a TNewStaticText under it (start from the Start menu; change
later in settings or Task Manager). Later owner polish: the side panel has "Version x.y.z" under
the logo (drawn by build.ps1 in the secondary text colour). Wizard pictures are drawn at Inno
6.6+'s exact area sizes for 100-250% (side panel 202x386 ... 534x1022, corner 58 ... 159; table in
Inno's help, topic WizardImageFile): the old 164x314/150%/200% set was stretched ~1.23x at 100%
and the owner saw the version text blurry. Logo 108 px and text 12 px (ClearType) at 100%.
Inno's help can be read by unpacking it: `hh.exe -decompile <dir> ISetup.chm`.
Asked and settled: the blue tick box and button borders come from Inno's built-in windows11
style (a fixed Windows blue; script colours are ignored while a style is active). Orange would
need a custom `.vsf` (WizardStyleFile), made with Embarcadero's Bitmap Style Designer (comes with RAD Studio);
owner kept the blue. Next keeps its accent border while Back is hovered because it's the default
button (Enter); normal Windows behaviour, not a bug; welcome text calls it a taskbar widget,
"on this computer (for your Windows account only, ...)"; the note has a Segoe Fluent Icons Info
glyph (E946) in the accent colour (`StyleElements := []`, or the dark style repaints it; BGR
`$5777D9` / `$3C5FC1` by `AppsUseLightTheme`); the corner logo moved to the bottom-right corner of the
Start at sign-in, Preparing and Installing pages, right edge in line with Cancel's and the same
gap below (a TBitmapImage is a graphic control and can't be drawn above the InnerNotebook, which
stops ~30 px short of that corner, so it sits on a borderless TPanel `LogoHolder` on InnerPage;
`PlaceLogo` shows it per page; hidden on the Ready page, whose memo would otherwise have to
scroll); Finished text: status line and "Restart any open Claude Code sessions so AgentLine can see
them." on consecutive lines, a blank line, "Happy coding!" (owner dropped the drag-the-tray-icon tip); Cancel before Install closes without "Exit Setup?"
(CancelButtonClick, `CurPageID <= wpReady`; during install Inno's confirm stays). Owner asked if
the "Exit Setup?" No default is a dark pattern: no, it's the safe default (Enter doesn't throw
away progress); the dark pattern is making leaving hard. All checked dark and light.
The option: a "Start AgentLine when I sign in to Windows" task
(`UsePreviousTasks=no`; on an update it starts from the current state, read in InitializeSetup
with StartAtLogin.IsOn's rule; a silent update keeps it). The Run value is always written; the
choice is applied by `AgentLine.exe --start-at-login on|off` (StartAtLogin.RunFromCommandLine,
Task Manager's flag, like the menu). Pin to Start/taskbar was asked for and declined: Windows
blocks programmatic pinning for unpackaged apps (only undocumented Explorer hacks). Ready memo
shows `%LOCALAPPDATA%` paths and explains the hooks; the Finished text depends on the option and
`AdjustLabelHeight` + moving `RunList` keep the checkbox below it. In Inno .iss [Code], a line
starting with `#` (e.g. `#13#10`) is read as a preprocessor directive. When testing new app
command-line options through the installed copy, install the new build first: an old exe
ignores them and takes over as the running app. Tested (dark): off -> page unticked, memo and
Finished say so, stays 03; silent update keeps 03; on -> ticked, stays 02.
Light mode checked the same way (Inno's dynamic mode follows `AppsUseLightTheme`; set to 1 +
WM_SETTINGCHANGE "ImmersiveColorSet" for the run, then back): all four screens fine.
Uninstall card (done 2026-12-10, owner-tested; owner chose both recommended options): the last
card in the settings window, after Licences and credits. "Uninstall" starts `unins000.exe` from
`AppContext.BaseDirectory` (not silent), so Inno's own "Are you sure...?" is the only
confirmation; the card isn't added when that file is missing (dev build, install.ps1 copy), so
the .iss must keep the uninstaller in {app} under that name.
- Started with CreateProcess (no shell; working folder = temp, not the app folder it deletes)
  under `SetThreadErrorMode(SEM_FAILCRITICALERRORS)`: a broken file otherwise made Windows show
  its own "Unsupported 16-Bit Application" dialog first, with shell execute or without. A failed
  start logs to error.log and shows a short amber Note pointing to Settings > Apps.
- Pressing twice started two uninstallers: the second said "unins000.dat could not be opened ...
  Error 32" and, left open, kept unins000.exe in use, so after Yes on the first the app folder
  stayed behind with that file. Now a static `_uninstaller` Process is kept, and while it hasn't
  exited (unins000.exe waits for its temp copy `_unins.tmp` until done or No) a press only shows
  the Note "The uninstaller is already open."
- Tested with a scratch build (own mutex/data folder names, empty state folder): no card without
  the file; card in dark and light; search "uninstall"/"remove" finds it; a text file as
  unins000.exe gives only the Note; a copy of the real unins000.exe/.dat shows Inno's dialog.
  Live on the installed copy (silent install, `--settings`, the button invoked by UI Automation,
  Inno's TTaskDialogForm answered by BM_CLICK on its TNewButtons): No changes nothing; Yes closes
  AgentLine and removes app and data folders, hooks, Run value, uninstall key and shortcut
  ("successfully removed" ~4 s after Yes); double press gives one dialog + the note; after No a
  press opens it again; reinstall gave a byte-identical ~/.claude/settings.json and start at
  login on. Owner clicked it with the mouse: dialog shown, No kept AgentLine running.
Setup icon (2026-12-10, owner picked from three rounds of previews): `Assets/Icons/Setup.ico`,
made by make-icons.ps1 (`-badge`), is the app icon with an orange outlined cube (a package) in
the bottom-right corner, in a see-through gap (from 24 px up). It's the .iss `SetupIconFile`,
so the setup file and its taskbar button don't look like the app (the uninstaller gets it
too). Geometry and options in Assets/Icons/README.md. The other icon files came out
byte-identical. Checked: every image in the .ico and the built setup exe's icon
(PrivateExtractIcons 16-256) on dark and light; owner saw it on the taskbar ("looks good").
Explorer kept showing the first build's icon for `installer\out\AgentLine-Setup-0.8.0.exe`
(its icon cache, per path); SHChangeNotify UPDATEITEM/UPDATEDIR + F5 didn't refresh it, a copy
at a new path showed the right one. Clears on an Explorer restart; new downloads aren't affected.
Smooth scrolling (2026-12-10, owner: "pretty smooth now"): the FluentFlyout-style glide (120 DIP
a notch, 250 ms DoubleAnimation, ExponentialEase out 2.5) still wasn't as smooth as Windows
Settings. Measured, not guessed: a scratch Desktop Duplication recorder (every frame Windows
shows, its QPC time, and how far a pixel strip moved; not in the repo) on a stand-in window
that scrolls itself, and on Windows Settings while the owner scrolled it. Findings:
- Settings: ~280 px a notch (maximised, 100%), ~235 ms, constant deceleration (the step per
  frame shrinks evenly); extra notches mid-glide extend it at about the same speed. It also
  misses ~1 refresh in 4-5, but every frame shows the position for when it's displayed.
- WPF: an animation's value is worked out when the UI thread ticks, but shows at the next
  refresh a variable time later, so even a constant-speed block moved 1-4-1-3 px a frame.
  About a third of frames miss a 165 Hz refresh, even in an empty WPF window (Mica, software
  rendering and BitmapCache made no difference): WPF redraws per frame, Settings scrolls in
  the compositor, so that gap can't be closed fully.
- Red herring: animations that redraw nothing tick at only ~32 fps (WPF assumes 60 Hz,
  dotnet/wpf#2294), but anything that redraws already runs at the full rate. A "boost"
  (empty CompositionTarget.Rendering handler) was built on that and removed: it changed nothing.
`SmoothScroll.cs` (attached to the settings ScrollViewer): moved per frame on
CompositionTarget.Rendering, position from a constant-deceleration curve evaluated at the next
display refresh (`FrameClock`: DwmGetCompositionTimingInfo's qpcVBlank + qpcRefreshPeriod, same
clock as Stopwatch; only on the main screen, as that timing is the main screen's, else "now").
The clock starts at the first frame, showing one refresh of movement. A notch is 180 DIP
(owner tried 280, 200, 180), 235 ms from rest; a new notch restarts from the current position
with speed sqrt(2 x deceleration x distance), so it carries on rather than kicking. A press on
the scroll bar stops the glide. Measured on the stand-in: positions are time-correct; WPF
still drops more frames than Settings early in a notch.
Expanding cards (2026-12-10, owner-tested): WPF-UI's CardExpander template already uses WinUI's
exact motion (checked in microsoft-ui-xaml's Expander.xaml: open 333 ms KeySpline 0,0,0,1;
close 167 ms 1,1,0,1, which jumps from 50% to 99% around the middle by design; content slides
in a clip, the height jumps at once; chevron 167 ms linear), but on WPF's animation clock:
recorded, opening's first frame was already 127-161 px (~40%), closing went 42/51/18/41/22 px.
`SmoothExpander.Attach` (used for "Licences and credits") replaces the template's content
`RenderTransform` and the chevron's (`ContentPresenterBorder` / `ChevronGrid`; a local value
beats the template's) and drives both per frame with the same curves at the next refresh
(`FrameClock.cs`, shared with SmoothScroll). The template's storyboards still do Visibility
and corners; its chevron storyboard targets our RotateTransform too, so it's cleared each frame.
Closing takes its first step at once (else WPF's idle ~32 fps pace started it ~60 ms late);
opening waits one layout for the content's height. Recorded after: opening's first frame 70 px
(one refresh), closing 15/20/21/23/26/30/39 px. If a WPF-UI update renames those parts, the
card falls back to WPF-UI's own animation.
Scroll on open (owner's choice of three): the page sometimes jumped when a card opened. Cause:
WPF scrolls a newly focused control into view; a click focuses the card's header button
(`ExpanderToggleButton`), which in WPF-UI's template spans the content too, and the scroll ran
after the card had grown, so the whole card jumped into view, only when focus moved and only
near the bottom. Now that request is ignored when the last input was the mouse (Tab still
gets it), and an opening card that doesn't fit glides into view (`SmoothScroll.Reveal`: 8 DIP
gap, never past its header) with the slide. Checked in a stand-in; the click part by the owner.
Making way (owner's request, 2026-12-10, owner-tested "works well"): the cards below now move
with the sliding content both ways (WinUI/Settings jump them: content shows at full height at
once, hides 200 ms into closing). `SmoothExpander.SetSlide` sets the template's clipping Grid's
bottom Margin to the slide offset, so it asks for only the shown part. That margin stretches
the content's laid-out box, so the height comes from `DesiredSize`, not ActualHeight (using
ActualHeight read ~100000 px: the slide crawled and Reveal over-scrolled). `Reveal` takes
`growBy` (the card grows after the call) and may glide past today's end by that much.
Testing note: `ScrollViewer.ScrollToEnd()` stores "the end", so a page left there sticks to the
end as it grows; reach the bottom with a number when testing.
Next: open-source prep (milestone 10).
Future ideas in README: custom fonts/colours, other languages.
The 10-minute "quiet" grey also applies to a long needs-you wait (owner says fine for now).
Update this section at the end of each working session.
