# AgentLine

A small widget on the Windows taskbar that shows what Claude Code is doing,
so you can tell its state while you're working in another app.

Status: **milestone 9 done**: a live widget on the taskbar, click to bring the session's
terminal to the front, and a hover flyout listing every session. An installer starts it at
login, and the widget shows only while a Claude Code session is open. It follows display
scaling, auto-hide, small and side taskbars, and steers clear of the app icons. Unexpected
errors are logged and the widget rebuilds itself instead of the app closing. It has a tray
icon and menu, its own logo, and light and dark colours that follow Windows, a settings
window (with an About section) and Windows notifications when a session needs you. A full
test pass is done, and it has an installer that needs no .NET install. Next: open-source prep.

## Install

Run `AgentLine-Setup-<version>.exe`. It needs no admin rights and no .NET install (the app
carries its own), and needs 64-bit Windows 11. Windows SmartScreen may warn about an
unrecognised app, as the installer isn't code-signed: choose "More info", then "Run anyway".
Before installing, it lists what it will change:

- the app, in `%LOCALAPPDATA%\Programs\AgentLine\`
- the Claude Code hooks, added to `~/.claude/settings.json` (backed up first if it changes;
  other settings and hooks kept), and the hook program they run, in `%LOCALAPPDATA%\AgentLine\`
- start at login, an option on its "Start at sign-in" page (recommended and on by default;
  an update keeps the current choice; it can also be changed later in AgentLine's settings
  or Task Manager > Startup apps)
- an "AgentLine" Start menu shortcut

It can't pin AgentLine to Start or the taskbar: Windows doesn't let programs pin themselves.
AgentLine runs from the tray, so there's little reason to pin it anyway.

Restart open Claude Code sessions so they pick up the hooks. To update, run a newer
installer. To remove everything (app, hooks, login entry, shortcut, settings and logs),
uninstall AgentLine in Settings > Apps > Installed apps, or with the Uninstall button at the
bottom of AgentLine's settings window (it starts the same uninstaller).

If you update and the pinned taskbar icon keeps an old picture, that's Windows' icon cache:
it refreshes when Explorer restarts (or after signing out and in).

### From source

Needs the .NET 9 SDK. `install.ps1` builds and installs the app from the repo (into
`%LOCALAPPDATA%\AgentLine\app\`), with the same hooks, login entry and shortcut; it shows what
it will change and asks first. Use it or the installer, not both: it stops if the installer's
copy is there, and the installer replaces its copy.

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1             # install or update
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall  # remove everything
```

To build the installer: install Inno Setup 6.7 or later (`winget install JRSoftware.InnoSetup`),
then run `powershell -ExecutionPolicy Bypass -File installer\build.ps1`. It writes
`installer\out\AgentLine-Setup-<version>.exe` (the version comes from `AgentLine.csproj`).
`installer\test-hook-setup.ps1` tests the part that edits `settings.json`.

AgentLine also has a tray icon (Windows puts new ones in the ^ overflow; drag it onto the
taskbar to keep it in view). Left-click it for the settings window. Right-click it, or the
widget, for the menu: show the widget, start at login, settings, view logs and exit. The Start
menu shortcut starts AgentLine again after an exit. "View logs" opens
`%LOCALAPPDATA%\AgentLine\error.log` if something went wrong; with nothing logged, a
notification says so (click it to open the AgentLine folder).

## Build and run from source

```powershell
dotnet build src/AgentLine -c Release
src/AgentLine/bin/Release/net9.0-windows/AgentLine.exe
```

Only one copy runs at a time: starting another one closes the running copy and takes its place.

To try it with made-up state files instead of your real sessions, point it at another
folder first: `$env:AGENTLINE_STATE_DIR = "C:\temp\agentline-test"`.

## Goals

- Sits on the taskbar like FluentFlyout: a small rounded widget, not a floating window. A tray
  icon holds its menu.
- Shows at a glance whether Claude is **working**, **waiting for you** or **idle**, and what it's doing right now.
- Minimal look in Claude-inspired greys with one orange accent, light or dark to match the
  taskbar. No icon packs, gradients or animation clutter. The one image in the widget is the
  Claude logo, in a single colour (see Trademarks); the app's own icon is its own logo.
- Safe by design: no login token, no cookies, no network access. It only reads a local state file.

## UI

A rounded widget with no border, placed on the empty part of the taskbar. Dark grey on a dark
taskbar, warm off-white on a light one:

```
╭──────────────────────────────────╮
│ ✱ Editing auth.ts           │    │   ✱ orange = working
│   my-project        2m 14s  │ +2 │   ✱ amber/pulsing = needs you
╰──────────────────────────────────╯   ✱ grey = idle / done
```

- **Logo:** the Claude logo, tinted with the state colour. It pulses while a session needs you.
- **Line 1:** what Claude is doing (`Editing auth.ts`, `Running npm test`, `Needs permission`),
  in semi-bold. It turns amber too when the session needs you.
- **Line 2:** project folder name and model on the left, elapsed time on the right, in dim
  grey. The time is in JetBrains Mono (`45s`, `2m 04s`, `1h 05m`), so it keeps its width as
  it ticks. While working it counts from the prompt, like Claude Code's own timer; while
  the session needs you, how long it has been waiting.
  When idle, how long ago it finished (`Just now`, `5m ago`). If a working/needs-you session hasn't changed for
  10 minutes (adjustable in Settings, or never), the logo goes grey and the time says `no update for 12m`.
- **+N:** how many other sessions there are, shown only when there are any. Sessions not
  prompted yet ("Ready") don't count; they are still listed in the flyout.
- **Click:** brings the window running that session to the front (Windows Terminal, the
  classic console, or VS Code), restoring it if minimized. It picks the right window when
  there are several, but not the tab inside it.
- **Hover:** with more than one session, a flyout above the widget lists them all, in the
  same order the widget picks from, in the same two-line style. Clicking a row brings that
  session's window to the front. It also opens for a single session when the widget is
  leaving something out for lack of room (see below).
- **Fullscreen and Start:** the widget is part of the taskbar, so it's hidden when a fullscreen
  app (a video, a game, F11) covers the taskbar, and stays visible with the Start menu open.
- **No sessions:** the widget is hidden while no Claude Code session is open.
- **Right-click:** the app menu, the same as the tray icon's (see Install).
- **Light and dark:** the widget, the flyout and the tray icon follow the taskbar's mode
  (Settings > Personalization > Colors > Choose your mode), switching live when it changes.

Palette (`src/AgentLine/Themes/`). The light orange and amber are a shade darker, so they
read about as well on a light background:

| Role             | Dark      | Light     |
|------------------|-----------|-----------|
| Widget background   | `#262624` | `#faf9f5` |
| Divider          | `#3a3a37` | `#e0ded6` |
| Flyout row hover | `#30302e` | `#efede6` |
| Primary text     | `#e8e6e1` | `#1f1e1d` |
| Secondary text   | `#8f8d87` | `#6b6963` |
| Accent (working) | `#d97757` | `#c15f3c` |
| Needs you        | `#e5a54b` | `#9a6212` |
| Idle             | `#6b6a66` | `#9b9992` |

## How it works

```
Claude Code ──hooks──▶ %LOCALAPPDATA%\AgentLine\state\<session>.json ──watch──▶ taskbar widget
```

1. **Hooks** in `~/.claude/settings.json` run a tiny program (`hooks/`) on these events:
   - `SessionStart` → a new session, shown as "Ready" until the first prompt (also records the model)
   - `UserPromptSubmit` → working (a message sent while Claude is still working doesn't
     restart the clock, matching Claude Code's own timer)
   - `PreToolUse` → working + current tool and target (file or command)
   - `PermissionRequest` → needs you (as a permission prompt appears)
   - `Notification` → needs you, for input requests only
   - `Stop` → done
   - `StopFailure` → needs you, with the error (the turn ended on an API error, such as a
     lost connection or a rate limit, and needs resending)
   - `PostModelSwitch` → the model shown on line 2 changed (`/model`)
   - `SessionEnd` → remove the session

   It also records which Claude Code process the session runs in.
2. It writes one small JSON file per session. That's the only shared data.
   Format: [hooks/README.md](hooks/README.md).
3. The app watches that folder and redraws the widget. With several sessions it shows one
   that needs you first, then one that's working (the most recently prompted), then the
   most recently finished. A working/needs-you file with no update for 10 minutes (adjustable) is shown
   grey as "no update for 12m", since no hook fires on a denied prompt, Esc or a crash;
   files with no update for 24 hours are ignored.
4. The widget is shown only while a Claude Code session is open. If a session's Claude Code
   process has gone without `SessionEnd` (terminal closed with X, a crash), the app deletes
   its file. It has no network access, and it never reads credentials or transcripts.

## Taskbar placement

Windows 11 has no official way to embed things inside the taskbar (deskbands were removed).
So, like FluentFlyout, the app makes its borderless, non-activating window a child window
of the taskbar, placed over its empty area. Windows then treats it as part of the taskbar:
it stays visible while the Start menu is open, and a fullscreen app covers it along with
the taskbar. If Explorer restarts, the widget goes down with the old taskbar and the app
makes a new one.

- **Scaling:** sizes follow the taskbar's DPI, so the widget grows at 125% or 150%.
- **Multiple monitors:** the widget sits on the main screen's taskbar, the one with the tray.
- **Auto-hide:** the widget slides away and back with the taskbar.
- **Small taskbar** (Taskbar size: Small): one line, the action and the time.
- **Top taskbar:** as at the bottom, with the flyout opening downward.
- **Left or right taskbar:** too narrow for text, so the logo alone, just above the tray,
  with the flyout opening beside the taskbar.
- **App icons:** the taskbar doesn't know the widget is there and won't make room for it,
  and Windows 11 gives other apps no way to reserve space. So every 2 seconds the app reads
  where the taskbar's buttons end (UI Automation, on a background thread) and keeps clear
  of them: the widget narrows, leaving out the model and then cutting the project name short,
  then shows the logo alone, and hides if even that doesn't fit. Centred icons spread
  toward the widget as apps open and at larger scales; with left-aligned icons (Taskbar
  behaviors > Taskbar alignment: Left) they grow away from it. Windows then moves the
  Widgets button (the weather) next to the tray, and the widget sits just left of it.

## Decisions

- **Language:** C# / WPF on .NET, built as one small exe.
- **Sessions:** the widget shows the latest/current session, and a hover flyout lists the others.
- **Position:** right side of the taskbar, just left of the tray overflow (^) button.

## Milestones

1. ~~Hook script and state file format, tested by hand.~~ Done: `hooks/`.
2. ~~A static widget drawn on the taskbar that reads one state file.~~ Done: `src/AgentLine/`.
3. ~~Live updates, the three states and elapsed time.~~ Done.
4. ~~Click to focus the terminal, hover flyout for multiple sessions.~~ Done.
5. ~~Edge cases (DPI, multiple monitors, auto-hide taskbar).~~ Done, plus small, top and
   side taskbars and keeping clear of the app icons. Also: hiding under fullscreen apps,
   starting with Windows (the installer adds a login entry) and clearing away files left by
   sessions whose Claude Code process has gone, and surviving an Explorer restart (tested
   live, several times in a row).
   Sessions still at "Ready" (no prompt yet, e.g. tabs VS Code's Claude Code extension
   restores at startup) don't count toward `+N`; they stay in the flyout, listed last.
6. ~~Safety net for unexpected errors.~~ Done. An error on the UI thread no longer ends the
   app: it is written to `%LOCALAPPDATA%\AgentLine\error.log` and the widget is rebuilt 2 s
   later (the same path as after an Explorer restart). A fourth error within a minute closes
   the app instead, so a bug that keeps happening can't loop. An error on another thread
   can't be stopped from ending the app; it is logged, then the process ends at once (rather
   than ~10 s of crash-dump collection while the widget, part of the taskbar, could hold it up).
   The log has the time, the error and its stack trace only, with the user folder written
   as `~` and build paths as `/_/AgentLine/...`; past 100 KB it moves to `error.old.log`.
   The menu's "View logs" opens it (or the AgentLine folder while nothing is logged).
7. Make it feel like an app (done). It was a widget with a right-click "Exit", and the only
   way back was the Start menu shortcut.
   - **Tray icon** (done), like FluentFlyout, alongside the widget (not instead of it). Menu:
     version, show the widget on/off (pause without exiting), start at login on/off, view
     logs (ties in with milestone 6), exit. Right-clicking the widget opens the same menu. It is
     drawn in the widget's colours with rounded corners and Windows 11's own icon font (Segoe
     Fluent Icons), like FluentFlyout's. "Repository" and "Report a bug" are in the code but
     hidden until the repo is public and its address is filled in (milestone 10).
     Left-clicking the tray icon opened or hid the widget until milestone 8; it now opens the
     settings window (a setting can switch it back). Windows 11 puts new tray icons in the ^
     overflow by default; the user can pin it. WPF has no tray icon of its own, so it calls
     Windows' `Shell_NotifyIcon` directly.
   - **Own logo** (done): a callout (a speech bubble whose tail points down at the taskbar)
     holding a terminal prompt, `>` and an orange cursor: the agent's info popping up from
     the taskbar. Not the Claude logo (that's Anthropic's trademark, and an app icon using
     it would look official). The app icon (exe, Start menu, Task Manager) has the mark on a
     dark rounded tile; the tray icon is the bare mark, light or dark to match the taskbar.
     `src/AgentLine/Assets/Icons/make-icons.ps1` draws all three `.ico` files.
   - **Light taskbar** (done): the widget was always dark grey, so it stood out when Windows is
     in light mode. There is now a light palette (same roles, one orange accent) that follows
     the taskbar's light/dark mode, switching live when it changes. Widget, flyout and logo tint
     all follow it.

Later, once the core features are polished:

8. Settings window (done). Opened by a left-click on the tray icon (as FluentFlyout,
   Lively Wallpaper and Rainmeter do) or the menu's "Settings". Windows 11 style (Mica,
   Fluent toggles and dropdowns, setting cards) using [WPF-UI](https://github.com/lepoco/wpfui)
   (MIT), in the window only, so the widget and menu keep their own look. One page: name,
   version, a search box, then the settings in sections. Choices are saved at once to
   `%LOCALAPPDATA%\AgentLine\settings.json`. Chosen after looking at FluentFlyout,
   TrafficMonitor and Claude Code menu bar apps for macOS.
   - **General** (done): show the widget (now remembered after exit), start at login, theme
     (follow Windows / dark / light, for the widget, flyout, menu, tray icon and the window),
     what a left-click on the tray icon does (open settings / show or hide the widget).
   - **Widget** (done): project name, model, elapsed time and the `+N` count, each on/off.
     They apply to the widget; hovering it still lists every session in full.
   - **Sessions** (done): "quiet" after 5 / 10 / 15 / 30 min or never, show unused
     ("Ready") sessions on/off.
   - **Notifications** (done, tested with a stand-in session): a Windows notification when a
     session needs you, and (off by default) when one finishes, sent only while that session's
     window isn't in front; Windows' notification sound is off unless chosen. Clicking one
     brings the session's window to the front. Sent as a tray icon "balloon", which Windows 11
     shows as a normal notification (and holds back under Do not disturb), so no extra
     library or app registration is needed.
     Claude Code itself has no Windows notifications (only the terminal bell, if set).
   - **About** (done, owner-tested): a hook check ("Last event from Claude Code: 2 min ago
     (1 session open)", read from the state folder only, every 5 s while the window is open;
     it also says when the hook program is missing or no session is open), export, import
     and reset of the settings file (Reset asks for a second click; Start at login is not
     part of it), view logs and open the AgentLine folder, and licences and credits
     (WPF-UI, JetBrains Mono, .NET, Segoe Fluent Icons, the Claude logo's trademark note) in a
     fold-out card. The licence texts are installed in `Assets\Licenses` next to the app.
     Export starts on the Desktop with a dated name (`AgentLine settings 2026-12-10.json`),
     Import in Downloads. What a button did (exported, nothing logged, couldn't import)
     shows on a line of its own under the card's text: an orange (i) for news, an amber
     warning sign for a problem. Last, an Uninstall button (done, owner-tested), shown only
     for an installer's copy: it starts the same uninstaller as Settings > Apps, whose own
     "Are you sure?" is the confirmation; a second press while it's open only says so.
   - **Motion** (done, owner-tested): the mouse wheel glides like Windows' own Settings app
     (measured from it frame by frame: a steady slow-down, and extra notches carry the glide
     on rather than kicking it), with each frame placed for the moment it reaches the screen.
     Fold-out cards open and close along Windows' own curves, the cards below move with
     them, and a card that opens near the bottom glides into view.
   - Left out: update checks and usage data (no network calls), monitor and position (the
     widget belongs by the tray, on the main taskbar), a pulse and fixed-width toggle.
   - **Full test pass** (after About, before packaging; owner agreed): one end-to-end check of
     everything on the finished milestone 8 build, done by Claude with scripted mouse and
     keyboard input in short blocks the owner OKs one at a time. Covers session states
     (fake files plus a real Claude Code session or two), click-to-focus, flyout, menu, narrow
     layouts, taskbar size/auto-hide/position/alignment, Explorer restart and the safety net,
     themes, every setting, notifications (each toggle, sound, Do not disturb), the tray, and
     install/reinstall/uninstall (settings.json backed up first). Not covered: reboot/login
     start (owner) and a DPI change while running. Ends with a short report of what passed,
     failed and was fixed.
     Done 2026-12-10: everything passed except three things, now fixed: the widget hid with
     left-aligned icons when Widgets is on, Esc didn't close the widget's menu, and the settings
     toggles had no names for screen readers. The notification sound couldn't be checked
     (Windows held the pop-ups back during those runs).
9. Packaging (done): an [Inno Setup](https://jrsoftware.org/isinfo.php) installer
   (`installer/`), chosen over a zip (no uninstall entry) and MSIX (needs signing, and its
   container would get in the way of the hooks and the state folder). Per-user, so no admin
   prompt; the app is published self-contained for win-x64 (43 MB installer, 140 MB
   installed), so it needs no .NET; listed in Settings > Apps. The wizard follows Windows'
   light/dark mode, uses AgentLine's logo and colours (drawn at each display scale's exact
   size), and has four pages: Welcome, Start at sign-in (an option, explained), Ready (lists
   everything it changes outside the app folder) and Finished. Cancel before Install closes
   it without asking, as nothing has changed yet. The setup file has the app's icon with an
   orange cube (a package) in the corner, so it doesn't look like the app itself.
   The `settings.json` edit moved from `install.ps1` into the app (`--install-hooks` /
   `--remove-hooks`), so the installer, its uninstaller and `install.ps1` share it. .NET's
   licence ships with it (About section). Unsigned, so SmartScreen warns on first run.
   When the app icon changes, Windows keeps showing the old one on a pinned taskbar icon:
   its icon cache (`iconcache_*.db`) is keyed by the exe's path, and neither re-pinning,
   `ie4uinit -show` nor `SHChangeNotify(SHCNE_ASSOCCHANGED)` refreshed it (2026-12-10); an
   Explorer restart did. The README mentions it rather than the installer restarting Explorer.
   - The settings window's About section can start the uninstaller too (see milestone 8).
10. Open-source prep, last (the repo stays private until then): LICENSE, screenshots in the
    README, a version number, and the repo's address in `RepositoryUrl` (`AppMenu.cs`), which
    turns on the menu's "Repository" and "Report a bug".

Ideas for later, depending on interest once it's public:

- Custom fonts and colours for the widget (it keeps one minimal palette for now).
- Languages other than English.

## Trademarks

The Claude logo shown in the widget (`src/AgentLine/Assets/ClaudeLogo.xaml`) is a trademark of
Anthropic and is not covered by this project's license. AgentLine is an independent project,
not made or endorsed by Anthropic. The shape data comes from [Simple Icons](https://simpleicons.org) (CC0).
AgentLine's own logo (the app and tray icons, `src/AgentLine/Assets/Icons/`) is the project's
own design and is not the Claude logo.

## Fonts

The elapsed time uses [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono), built
into the app (`src/AgentLine/Assets/Fonts/`). It is licensed under the SIL Open Font License
1.1, included as `src/AgentLine/Assets/Licenses/JetBrainsMono-OFL.txt` and installed next to
the app. WPF-UI's MIT licence (and its own third-party notices) is in the same folder.

## Libraries

The settings window uses [WPF-UI](https://github.com/lepoco/wpfui) (MIT licence) for its
Windows 11 controls. Its licence (with its third-party notices) ships with the app in
`Assets\Licenses` and is shown in the settings window's About section.

The installer's build carries the [.NET](https://dotnet.microsoft.com) runtime (MIT licence),
so its licence and third-party notices ship too (`Assets\Licenses\DotNet-LICENSE.txt`, added
by `installer\build.ps1`). The installer is made with [Inno Setup](https://jrsoftware.org/isinfo.php).
