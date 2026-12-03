<img src="images/icon.png" width="96">

# KosHome

One home for the PriestKos plugin tools. Eleven former standalone Dalamud plugins and DataCompressor live here as **apps** you switch on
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
| DataCompressor | Shrinks your Penumbra mods' textures after a preview, and backs up every file it replaces. |
| FrontlineAdvisor | Who to hit, on an overlay docked to the right during Frontline; who is winning and who is about to matter. |
| Gate Alert | Yells at you the moment your GATE opens in the Gold Saucer. |
| KeyLock | Moves movement off WASD and jump off Space on demand, and puts them back. |
| Nameplate Offset | Raise or lower the nameplate above a character's head. |
| Quill14 | Roleplay posts: smart splitting, markup, templates and paced sending. |
| VenueLedger | Every venue you know, on one clock. |
| Wardrobe14 | A cross-collection view of your Penumbra mods. |
| WorldClock14 | A home-screen widget: your timezones live, one click to copy for chat. |

- **All apps start switched on.** Switching one off removes its commands and windows until it is back on.
- **Home** has a clock card (local time, Eorzea time, "N of 12 running"), the WorldClock14 widget (click a zone to copy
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

### DataCompressor

Shrinks the textures of installed Penumbra mods, after a preview, with a backup of every file it replaces. Based on
[AetherPress](https://github.com/ShaalaXIV/AetherPress) by ShaalaXIV (MIT; notice in
`Apps/DataCompressor/AETHERPRESS-LICENSE.txt`). The logic is rewritten; no AetherPress code is used.

- **Backup folder first.** Settings > *Backup folder* opens a folder picker; the path is shown read-only. Until you
  choose one, nothing can be compressed (scanning and previews still work). The folder must be a full path, creatable
  and writable (a probe file is written and deleted), and outside the Penumbra mod folder (from Penumbra's
  `GetModDirectory`), the game install and `pluginConfigs/KosHome/DataCompressor`. It cannot be changed or cleared while
  it holds backups ("Restore or forget the N backups first"); files are never moved.
- **Scan first, write later.** *Scan what I'm wearing* (the mods supplying your character's loaded textures, from
  Penumbra's resource paths), *Scan all mods*, or one mod from a list. Scanning only reads. The preview lists every
  texture with its role, current format, size and file size, what it would become, the saving, and why a texture is
  left alone. Mods are sorted by saving. Totals show disk saving and an estimate of video memory.
- **Mod by mod.** Each mod in the preview has its own *Compress...* button; a run covers exactly one mod. It asks
  first, with the mod's totals and the backup space it needs. For each file: check it has not
  changed since the scan, build the new texture outside the mod, check it, copy the original to the backup store and
  check the copy's hash, then replace the mod file in one step (write to `<file>.dcomp-new`, flush, rename over the
  file). A file that fails at any step keeps its original. Penumbra then reloads the mod, and you are redrawn.
- **What changes.** Plain BGRA diffuse and normal textures become BC7 (a quarter of the size) when the role's rule says so; Penumbra does
  the conversion through its own `ConvertTextureFile` IPC, so nothing is bundled. Textures already block-compressed
  (BC1-BC7) are never re-encoded. A size limit drops the largest stored mip levels, so the smaller copies the author
  shipped are kept byte for byte; a texture without stored smaller levels keeps its size, unless it is converted
  anyway (Penumbra then builds the levels). BC results need both sides a multiple of 4.
- **What is never touched:** masks (`_m`, `_mask`, legacy `_s`) are always kept uncompressed, at any size, with no
  setting to change it; ID maps (`_id`), anything outside `chara/` (UI, VFX, world), files no option redirects
  to, textures with an irregular mip table, and, while *Protect body* is on (default), `chara/human/...` and custom body
  paths (skin, face, hair, tails). Role comes from the game path the mod redirects to the file: `_d`/`_base` diffuse,
  `_n`/`_norm` normal, `_m`/`_mask`/`_s` mask.
- **Backups:** `<your backup folder>/<mod folder>/`, one per mod with its own `manifest.json` index and `files/`,
  holding the true originals (a later run never overwrites them), so one mod's backup can be restored or deleted on
  its own. *Restore* per mod or *Restore all*; a file changed since DataCompressor wrote it (a mod update) is skipped
  unless you press *Restore anyway*. *Forget...* deletes only that mod's index and files (anything else you keep in
  its folder stays). The cap (default 25 GB, for the whole folder) refuses a run that would pass it, and free space is
  checked on the backup folder's drive; *Forget oldest to fit the cap...* lists what it would delete first. Backups
  found in the old location (`pluginConfigs/KosHome/DataCompressor/backups`) are listed read-only with *Restore*.
- **Exclusions:** a *Skip* tick per texture and *Never compress this mod*, both saved.
- **New installs:** *Do nothing* (default), *Ask* (a notification and a *New installs* tab with Preview), or
  *Automatic* (opt-in, with its own confirmation; backs up, then compresses that one mod ~15 s after the install).
  Automatic needs a backup folder: without one it behaves as *Ask* and the notification says why.
- **One job at a time**, off the game's main thread, with a progress bar and *Cancel* (takes effect between files).
- **AetherPress still loaded:** previews work, but nothing is written, and a running job stops if AetherPress loads.
- **Settings import:** on first start it reads `pluginConfigs/AetherPress.json` once (never writes it): Base/Normal
  scale and format, skin protection. Its mask rule is ignored (masks stay uncompressed) and the note says so.
  AetherPress's automatic compression of new mods becomes *Ask*; BC5 becomes BC7; automatic compression of worn items
  is not carried over. Settings shows what was mapped.

What it fixes compared with AetherPress 1.3.8: no backup and in-place, non-atomic overwrites; already-compressed
normal maps converted to 4x larger BGRA by the default rule; textures whose mip byte has its flag bit set (or whose
array-size byte is 1) refused as unreadable; `_s` maps treated as diffuse; custom body paths missed by skin protection;
block-compressed textures decoded and re-encoded to downscale; no Penumbra reload or redraw after a change; work
started on the game's thread; a texconv process left running on cancel or unload; and `meta.json` rewritten in place.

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
| `/pcharsync` | Character Sync settings |
| `/dcomp` | DataCompressor; `settings`, `probe` (read-only report: Penumbra, mod folder, backup folder, backups, AetherPress) |
| `/calc [expression]` | Calc14; with an expression (`+ - * /`, `x` also multiplies) adds `expression = result` to its history |
| `/fla` | FrontlineAdvisor details window; `on`, `off`, `overlay [on\|off\|lock\|unlock\|minimal\|compact\|full]`, `team <mael\|adder\|flame\|auto>`, `map <name\|auto>`, `probe`, `dump`, `test`, `config` |
| `/gatealert` | Gate Alert; `on`, `off`, `test [GATE name]` |
| `/gatetest [GATE name]` | Fire a test GATE alert |
| `/keylock` | KeyLock: swap movement to the arrow keys and clear Space from Jump, or restore when swapped; `on`, `off`/`restore`, `status` |
| `/npoffset [yalms]` | Nameplate Offset; a number sets the height (−1.5 to 3; `0` resets) |
| `/quill` | Quill14; `<template>` inserts it, `send <template>`, `ooc <text>`, `next`, `stop`, `probe` |
| `/venue` | VenueLedger; `copy`, `export`, `list`, `help` |
| `/pmm` | Wardrobe14; `probe`, `redraw` |
| `/tz [time]` | WorldClock14; a time is converted and copied; `now`, `config`, `help` |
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

A host xUnit suite (75 tests: settings migration, type allowlist, animation maths, window tracking, quick launcher
defaults, version label, no-network scan) and thirteen app suites: xUnit for Calc14 (53), Quill14 (70) and
Wardrobe14 (10); console checks for Character Sync (72), FrontlineAdvisor (185), GateAlert (52), KeyLock (65), Nameplate Offset (25),
VenueLedger (228), WorldClock14 (550,827), DataCompressor (199: tex header, roles, planner, mask rule, backup folder
checks, per-mod backups and restore, atomic writes, apply with a stand-in converter, new-install mode, settings import) and Aetherpath (logic and maths). All fourteen run in CI before the build.

```
powershell -File tests/run-all.ps1    # 14 test projects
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
- DataCompressor is not verified in game: the conversion through Penumbra's `ConvertTextureFile`, the mod reload and
  the redraw are taken from Penumbra 1.7.2.1's decompiled code, not a live run. The offline tests use a stand-in
  converter. Whether the game accepts a BC texture whose size is not a multiple of 4 is not tested; DataCompressor
  never makes one. Normal maps are kept as they are by default; BC7 for them is your call. Masks are never compressed.
  The backup-folder picker (Dalamud's file dialog) is not tried in game.
- The no-network test scans KosHome.dll only, not the bundled Penumbra and Glamourer API libraries.

## Layout

```
KosHomePlugin.cs     entry: /koshome, app start/stop, old-plugin check
MainWindow.cs        the tablet: pages, dock, quick launcher
SettingsPage.cs      KosHome Settings
Configuration.cs     tablet settings, switched-off apps, shortcuts
Host/                app contract, catalog, per-app settings, motion
Apps/<Name>/         the apps
Assets/Apps/         app icons
KosLib/              UI library (git submodule)
tests/               test suites, run-all.ps1
docs/                mock-up screenshots and video
```
