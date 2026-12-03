<img src="images/icon.png" width="96">

# KosHome

One home for the PriestKos plugin tools. Ten former standalone Dalamud plugins live here as **apps** you switch on
and off from one window, laid out like a tablet: a home screen of app icons on frosted glass.

`/koshome` · Dalamud API 15 · .NET 10

> **No support will be provided. This software is to be used as is, without warranty of any kind.**

## Screenshots

These images are **mock-ups** (HTML rendered to PNG). They are not real in-game captures and do not show the actual FFXIV client UI.

| | |
| --- | --- |
| ![Home mock-up](docs/screenshots/01-home.png) | **Home** — clock card, WorldClock14 widget, an icon per app that is on. Two apps are off and not shown; Gate Alert is dimmed (its old plugin is still loaded). |
| ![Apps page mock-up](docs/screenshots/02-apps-page.png) | **Apps page** — a switch per app, Open/Close, Settings, and why an app is not running. |
| ![Home with every app off mock-up](docs/screenshots/03-home-all-off.png) | **Every app switched off** — Home shows only the hint. |
| ![KosHome Settings mock-up](docs/screenshots/04-settings.png) | **KosHome Settings** — look, motion and the quick launcher's shortcuts. |
| ![Calc14 inside the tablet mock-up](docs/screenshots/05-app-calc14.png) | **An app inside the tablet** — Calc14 under the app header. |
| ![Aetherpath settings tab mock-up](docs/screenshots/06-app-aetherpath-settings.png) | **Window tabs** — Aetherpath's main and settings windows as tabs; the settings page scrolls (tablet resized wider). |
| ![Quill14 inside the tablet mock-up](docs/screenshots/07-app-quill14.png) | **Quill14** — a Say draft with marker buttons, the split preview with its byte count, and Send. |
| ![KeyLock inside the tablet mock-up](docs/screenshots/08-app-keylock.png) | **KeyLock** — Swap, Restore and Status in chat, and whether this character is swapped (tablet resized shorter). |
| ![Character Sync inside the tablet mock-up](docs/screenshots/09-app-charactersync.png) | **Character Sync** — the main character, whether syncing is active this session, backups and a switch per save file. |

### Mock-up video

A short **mock-up** walkthrough (not real gameplay) cross-fades through Home, the Apps page, Calc14 inside the tablet, KosHome Settings, the quick launcher and Home with every app off, with captions. The gold **Mock-up** label stays visible for the whole clip.

- [mockup-walkthrough.mp4](docs/videos/mockup-walkthrough.mp4) (H.264, 1280×720, ~15 s)
- [mockup-walkthrough.gif](docs/videos/mockup-walkthrough.gif) (preview)

## What it does

| App | What it does |
|---|---|
| Aetherpath | Prices and times every way to get where you're going (an aetheryte, a zone or your map flag), and where your free and favored destinations save the most gil. |
| Calc14 | A fast, pretty calculator. |
| Character Sync | Every character uses your main character's hotbars, macros, keybinds and settings. |
| FrontlineAdvisor | Who to hit, on an overlay docked to the right during Frontline; who is winning and who is about to matter. |
| Gate Alert | Yells at you the moment your GATE opens in the Gold Saucer. When the attendant's start line names no GATE, the alert lists the three the 20-minute schedule can run then. Reminders stop when entries close or the GATE ends. English client wording checked against game data; other client languages are read from the game's own text but unverified in a live client. |
| KeyLock | Moves movement off WASD and jump off Space on demand, and puts them back. |
| Nameplate Offset | Raise or lower the nameplate above a character's head. |
| Quill14 | Roleplay posts: smart splitting, markup, templates and paced sending. |
| VenueLedger | Every venue you know, on one clock. Favourites can alert you a set number of minutes before they open (off until you turn it on; a toast and/or a line in your own chat, nothing is sent). Pick a venue's world from the game's public worlds, with a warning when it is on another data centre than yours. Import this app's own Export text, or listing lines like `Fri 9pm-1am EST`, through a preview that adds nothing and overwrites nothing until you tick it; zones that read more than one way (CST, MST, IST, BST, GMT, AEST) are refused, not guessed. Filter by open now, tonight, favourites or tag; undo the last delete. Apartments and FC rooms are kept in the address and the export, but apartments get no Lifestream command, because Lifestream's help documents only district, ward and plot. |
| WorldClock14 | A home-screen widget: your timezones live, one click to copy for chat. |

- **All apps start switched on.** Switching one off removes its commands and windows until it is back on.
- **Home** has a clock card (local time, Eorzea time, "N of 10 running"), the WorldClock14 widget (click a zone to copy
  it for chat; buttons copy all, open the `/tz` converter and its settings) and an icon per app that is switched on. **Apps that are switched off are not
  shown on Home**; when every app is off, Home says "Every app is switched off. Switch them on in Apps (the dock)."
- **Icons:** click to open the app, or to show it again when it is already open. A light under the name means its window is open; a dimmed icon with an orange dot
  means it is not running (hover says why). Right-click for Open/Close, Settings and Switch off.
- **Every app opens inside the tablet**, from an icon, a shortcut or its own command: a header with Home (the app stays
  open), its name and close, plus a tab per window when it has more than one (a main and a settings window). A window that throws stops drawing, with a
  Try again button.
- **The one thing drawn outside the tablet is FrontlineAdvisor's overlay.** During a Frontline match it names the
  Grand Company to focus, docked to the right edge, whether the tablet is open or shut. Three sizes: Minimal (focus
  and match clock), Compact (plus score bars with points per minute and the reason) and Full (plus the threat, your
  posture and a map tip). Locked, it stays put and clicks pass through; unlocked, you drag it. An overlay that throws
  is logged once and hidden until its app is switched off and on.
- **The island** at the top briefly says "<App> opened", "switched on", "switched off" or "couldn't start".
- **Dock:** Home, Apps (switch, Open/Close and Settings per app) and KosHome Settings.
- **Quick launcher:** the arrows at the top left fold the tablet into a bar of shortcuts. A shortcut opens its app and
  unfolds the tablet; a shortcut to an app that is switched off switches it on first.

### What it is not meant to do

- **It does not run an app beside its old plugin.** While the old plugin is loaded the app stays off, and an app that
  is running stops if the old plugin loads later.
- **It does not change or delete the old plugins' settings files.** They are read once, on first start.
- **It does not talk to the network itself.** A test checks KosHome.dll for networking APIs and Square Enix hosts.
- **It does not merge the apps' settings.** Each app keeps its own; KosHome Settings covers only the tablet.

## How it works

KosHome is one Dalamud plugin. Each app is the old plugin's code under `Apps/<Name>`, built through Dalamud's
`Create<T>()` so its services are injected as before. KosHome draws the apps' windows inside the tablet, and an app's
on-screen overlay (only FrontlineAdvisor has one) outside it, every frame.

### Moving from the standalone plugins

- **Uninstall the old plugin** in `/xlplugins`. KosHome checks the installed plugins by internal name: a loaded old
  plugin keeps the app off ("The old <App> plugin is still loaded. Disable it in /xlplugins, then press Retry."), and
  one that loads later stops the app. Two copies would double every command.
- **Settings carry over.** Each app saves its own file under `pluginConfigs/KosHome/<App>.json`. Until that exists, it
  reads the old plugin's `pluginConfigs/<App>.json`, never changing it. Only the apps' own types and simple .NET
  types and collections are accepted from a settings file. An unreadable copy is kept as `<App>.json.bad-<time>` and the app
  starts from defaults.

The look is KosLib's Material style; frosted glass uses Dalamud's blur. [KosLib](https://github.com/priestkos/KosLib) is source-included as a git submodule:
`git clone --recurse-submodules`, or `git submodule update --init` in an existing clone. Each hour the Library pins
workflow moves the pin to KosLib's latest `main` once the build and tests pass, or opens an issue if they don't.

## Commands

| Command | Effect |
| --- | --- |
| `/koshome` | Open or close the tablet |
| `/aetherpath`, `/ap` | Aetherpath; `cfg`, `config` or `settings` opens its settings |
| `/csync` | Character Sync settings |
| `/calc [expression]` | Calc14; with an expression (`+ - * /`, `x` also multiplies) prints `expression = result` (or why it could not be evaluated) in your own chat log, never to a channel, and adds it to its history |
| `/fla` | FrontlineAdvisor details window; `on`, `off`, `overlay [on\|off\|lock\|unlock\|minimal\|compact\|full]`, `team <mael\|adder\|flame\|auto>`, `map <name\|auto>`, `probe`, `dump`, `test`, `config` |
| `/gatealert` | Gate Alert; `on`, `off`, `test [GATE name]` |
| `/gatetest [GATE name]` | Fire a test GATE alert |
| `/keylock` | KeyLock: swap movement to the arrow keys and clear Space from Jump, or restore when swapped; `on`, `off`/`restore`, `status` |
| `/npoffset [yalms]` | Nameplate Offset; a number sets the height (−1.5 to 3; `0` resets; `0,35` works too) and confirms it in chat |
| `/quill` | Quill14; `<template>` inserts it, `send <template>`, `ooc <text>`, `next`, `stop`, `probe` |
| `/venue` | VenueLedger; `copy`, `export`, `list`, `help` |
| `/tz [time]` | WorldClock14; a time is converted and copied, and the full date read plus the copied line are echoed in your own chat log (never sent); `07/10` is read day/month or month/day as set in `/tzconfig` (Auto follows your system date format); `now`, `config`, `help` |
| `/tzconfig` | WorldClock14 settings |

The cog in `/xlplugins` opens KosHome Settings.

## Settings

KosHome Settings is a page of the tablet (the dock's cog, or the cog in `/xlplugins`):

- **Window** — opacity, 20–100% (default 85%); frosted glass (on); glow wallpaper (on).
- **Motion** — animations (on); off anyway while Dalamud's Reduce motion is on.
- **Quick launcher** — a tick per app picks the folded bar's shortcuts (default Calc14, Quill14, Aetherpath,
  WorldClock14).
- **Reset look** restores those four; shortcuts and switches stay.
- **About** — the running version, e.g. `KosHome 1.0.0.4`, the same number `/xlplugins` shows. A dev build adds
  "(dev build)", because its number comes from the csproj rather than a release.

Switched-off apps and the folded state are saved too. An app's own settings open from its Settings button, its
right-click menu or its command.

## Build

Requires the .NET 10 SDK, the KosLib submodule and the Dalamud dev distribution
(`%APPDATA%\XIVLauncher\addon\Hooks\dev`, or `DALAMUD_HOME`).

```
dotnet build -c Debug      # load bin/Debug/KosHome.dll as a dev plugin
dotnet build -c Release    # zip in bin/Release/KosHome/latest.zip
```

## Install (dev plugin)

1. Uninstall the standalone plugins KosHome replaces.
2. `/xlsettings` → Experimental → Dev Plugin Locations → add `bin\Debug\KosHome.dll`.
3. `/xlplugins` → Dev Tools → enable **KosHome**.
4. `/koshome` opens the tablet.

## Tests

A host xUnit suite (71 tests: settings migration, type allowlist, animation maths, window tracking, quick launcher
defaults, version label, no-network scan) and eleven app suites from the standalone plugins: xUnit for Calc14 (80) and Quill14 (96);
console checks for Character Sync (72), FrontlineAdvisor (185), GateAlert (130), KeyLock (65), Nameplate Offset (43),
VenueLedger (344), WorldClock14 (550,927) and Aetherpath (logic and maths). All twelve run in CI before the build.

```
powershell -File tests/run-all.ps1    # 12 test projects
```

## Limits

- Not verified in game for this README; the media are mock-ups drawn from the code.
- App windows show only inside the tablet: closing or folding the tablet closes them. FrontlineAdvisor's overlay is the
  exception.
- FrontlineAdvisor's match clock (`ContentTimeLeft`, read as seconds) and the `/fla probe` team reading
  (`Character.Battalion`) are not checked in a match yet. Your team is still set by hand with `/fla team`.
- Home has no scrollbar: in a short tablet, scroll the mouse wheel to reach icons below the edge.
- Frosted glass is skipped for a window popped out of the game window.
- Character Sync redirects save files only when it started while no character was logged in (normally with the game).
  Switched on mid-game, it waits for the next game start, because the logged-in character's files are already loaded.
  Its backups (one per game start) go to `pluginConfigs/KosHome/Dalamud.CharacterSync/backups`; the standalone
  plugin's backups stay where they were. Its file hook is not tested in game yet.
- The no-network test scans KosHome.dll only, not the bundled Penumbra API library.

## Not planned for now

Considered on 2026-12-03 and left out on purpose; each would widen what KosHome does in the game:

- **Quill14: more channels.** Sending to `/em`, `/fc`, linkshells or cross-world linkshells. Quill14 sends to Say,
  Party, Tell and Reply only.
- **GateAlert: a sound.** Playing a game sound effect means calling a game function; the alert stays text and toast.
- **Calc14: a market-tax helper.** The tax rates could not be confirmed from a reliable source.

## Layout

```
KosHomePlugin.cs     entry: /koshome, app start/stop, old-plugin check
MainWindow.cs        the tablet: pages, dock, quick launcher
SettingsPage.cs      KosHome Settings
Configuration.cs     tablet settings, switched-off apps, shortcuts
Host/                app contract, catalog, per-app settings, motion
Apps/<Name>/         the ten apps
Assets/Apps/         app icons
KosLib/              UI library (git submodule)
tests/               test suites, run-all.ps1
docs/                mock-up screenshots and video
```
