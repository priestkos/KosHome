<img src="images/icon.png" width="96">

# KosHome

One home for the PriestKos plugin tools. Ten former standalone Dalamud plugins and three apps written for it live here
as **apps** you switch on and off from one window, laid out like a tablet: a home screen of app icons on frosted glass.

`/koshome` · Dalamud API 15 · .NET 10

> **No support will be provided. This software is to be used as is, without warranty of any kind.**

## Screenshots

These images are **mock-ups** (HTML rendered to PNG). They are not real in-game captures and do not show the actual FFXIV client UI.

| | |
| --- | --- |
| ![Home mock-up](docs/screenshots/01-home.png) | **Home** — clock card, WorldClock14 widget, an icon per app that is on. Three apps are off and not shown; Gate Alert is dimmed (its old plugin is still loaded) (tablet resized wider). |
| ![Apps page mock-up](docs/screenshots/02-apps-page.png) | **Apps page** — a switch per app, Open/Close, Settings, and why an app is not running. |
| ![Home with every app off mock-up](docs/screenshots/03-home-all-off.png) | **Every app switched off** — Home shows only the hint. |
| ![KosHome Settings mock-up](docs/screenshots/04-settings.png) | **KosHome Settings** — look, motion and the quick launcher's shortcuts. |
| ![Calc14 inside the tablet mock-up](docs/screenshots/05-app-calc14.png) | **An app inside the tablet** — Calc14 under the app header: the result with ± and Copy, the keys, and the saved history. |
| ![Aetherpath settings tab mock-up](docs/screenshots/06-app-aetherpath-settings.png) | **Window tabs** — Aetherpath's main and settings windows as tabs; the settings page (free and favored destinations, travel options to price) scrolls (tablet resized wider). |
| ![Quill14 inside the tablet mock-up](docs/screenshots/07-app-quill14.png) | **Quill14** — Scene chat (Say, /em and Party lines together) above a Tell draft with the Say / Emote / Party / Tell / Reply channels, Recent tells, marker buttons, Plain quotes and Undo; the split preview and Send are further down the page. |
| ![KeyLock inside the tablet mock-up](docs/screenshots/08-app-keylock.png) | **KeyLock** — Swap, Restore and Status in chat, and whether this character is swapped (tablet resized shorter). |
| ![Character Sync inside the tablet mock-up](docs/screenshots/09-app-charactersync.png) | **Character Sync** — the main character, whether syncing is active this session, backups and a switch per save file. |
| ![DataCompressor inside the tablet mock-up](docs/screenshots/10-app-datacompressor.png) | **DataCompressor** — a scan, one mod's textures with their size now and after (the mask stays uncompressed), and a Compress... button per mod (tablet resized wider). |
| ![Ocean Fishing inside the tablet mock-up](docs/screenshots/11-app-oceanfishing.png) | **Ocean Fishing** — both ships' next voyages with their stops and what each is worth. |
| ![Inventory Search Bar inside the tablet mock-up](docs/screenshots/12-app-inventorysearchbar.png) | **Inventory Search Bar** — the open inventory windows and how many items match in each, the search syntax and Settings (tablet resized shorter); beside it, a plain stand-in inventory with the search box on top and the slots that don't match dimmed. |
| ![VenueLedger inside the tablet mock-up](docs/screenshots/13-app-venueledger.png) | **VenueLedger** — the ledger list with each venue's status in your time, and a venue's page: address and `/li` travel command, hours, days, schedule, and the **Doorbell14** row (its opens at this address, here a running one), drawn only while Doorbell14 is loaded (tablet resized wider). |

### Mock-up video

A short **mock-up** walkthrough (not real gameplay) cross-fades through Home, the Apps page (VenueLedger switched on), VenueLedger inside the tablet with its Doorbell14 row, KosHome Settings, the quick launcher and Home with every app off, with captions. The gold **Mock-up** label stays visible for the whole clip.

- [mockup-walkthrough.mp4](docs/videos/mockup-walkthrough.mp4) (H.264, 1280×720, ~15 s)
- [mockup-walkthrough.gif](docs/videos/mockup-walkthrough.gif) (preview)

## What it does

| App | What it does |
|---|---|
| Aetherpath | Prices and times every way to get where you're going (an aetheryte, a zone or your map flag), and where your free and favored destinations save the most gil. |
| Calc14 | A fast, pretty calculator. Results show thousands separators; ± and Copy sit by the number; pressing `=` again repeats the last step (`5 + = =` gives 15); the history (last 100) and its panel switch are kept between sessions. |
| Character Sync | Every character uses your main character's hotbars, macros, keybinds and settings. |
| DataCompressor | Shrinks your Penumbra mods' textures after a preview, and backs up every file it replaces. |
| FrontlineAdvisor | Who to hit, on an overlay docked to the right during Frontline; who is winning and who is about to matter. Reads your own Grand Company from the game each match, so your company is never the focus or the threat. On Danshig Naadam it adds a CAPTURE / FIGHT / DENY / REGROUP call from the score flow. Its chat lines print to your own chat log only, in Echo (default, so Discord Bridge can forward them) or Debug — never Say, Party or any channel other players see. |
| Gate Alert | Yells at you the moment your GATE opens in the Gold Saucer. When the attendant's start line names no GATE, the alert lists the three the 20-minute schedule can run then. Reminders stop when entries close or the GATE ends. English client wording checked against game data; other client languages are read from the game's own text but unverified in a live client. Optional, off by default: also alert from the game's own GATE state (any client language), and a map link in the alert that flags the GATE — from the game's own marker when it is read, otherwise from a fixed position for that GATE (every GATE except Cliffhanger in Round Square; for Cliffhanger, English client only); both untested in a live client. |
| Inventory Search Bar | A search box on top of your inventory, saddlebag, retainer and armoury windows; slots that don't match go dark, and tabs holding a match light up. Every open window is searched at once. Filters by name, type, job, equip level and tradable (`t:ingredient`, `j:blm`, `l:>=70`, `trade:yes`). See below. |
| KeyLock | Moves movement off WASD and jump off Space on demand, and puts them back. |
| Nameplate Offset | Raise or lower the nameplate above a character's head: separate heights for you (and you mounted), other players and NPCs; pick who it applies to (you, party, alliance, friends, other players, NPCs, optionally not your minion); settings per character if you want them. |
| Ocean Fishing | Both ships' next voyage with all three stops and what it is worth; on the boat, what bites, on what, right now. |
| Quill14 | Roleplay posts to Say, Emote (`/em`), Party, Tell or Reply: smart splitting, markup, templates and paced sending; a Scene chat list at the top of Write shows Say, `/em` and Party lines together (session only, cleared on logout; `/wave`-style emotes optional); a recent-tells picker, undo, plain quotes and a per-chunk timeline with resend. A yellow line above Send warns when a template put your last tell partner's name into a draft that will now go to someone else (a newer tell moved Reply, or the Tell is to another person); it only warns. |
| VenueLedger | Every venue you know, on one clock. Favourites can alert you a set number of minutes before they open (off until you turn it on; a toast and/or a line in your own chat, nothing is sent). Each opening alerts once, even if you switch the app off and on or restart the game inside the warning time. Pick a venue's world from the game's public worlds, with a warning when it is on another data centre than yours. Import this app's own Export text, or listing lines like `Fri 9pm-1am EST`, through a preview that adds nothing and overwrites nothing until you tick it; zones that read more than one way (CST, MST, IST, BST, GMT, AEST) are refused, not guessed. Filter by open now, next 12 hours, favourites or tag; undo the last delete. Apartments and FC rooms are kept in the address and the export. Apartments copy a Lifestream command too (`/li [world] <district> w<ward> [subdivision ]apartment <n>`, apartment 1-99), in the form Lifestream's own `/li` address parser reads; an FC room's command goes to its house. With [Doorbell14](https://github.com/priestkos/Doorbell14) loaded, the two link up over IPC: Doorbell14 names each venue open after the ledger venue at that address and can add a house to the ledger, and the venue page shows that address's Doorbell14 opens (how many, the last one's date, length, guests and peak, or the running one's guests inside). |
| WorldClock14 | A home-screen widget: your timezones live, one click to copy for chat (or as a Discord timestamp); an optional Eorzea time row; zones reorder by drag. |

- **All apps start switched on.** Switching one off removes its commands and windows until it is back on.
- **Home** has a clock card (local time, Eorzea time, "N of 13 running"), the WorldClock14 widget (click a zone to copy
  it for chat; buttons copy all, open the `/tz` converter and its settings) and an icon per app that is switched on. **Apps that are switched off are not
  shown on Home**; when every app is off, Home says "Every app is switched off. Switch them on in Apps (the dock)."
- **Icons:** click to open the app, or to show it again when it is already open. A light under the name means its window is open; a dimmed icon with an orange dot
  means it is not running (hover says why). Right-click for Open/Close, Settings and Switch off.
- **Every app opens inside the tablet**, from an icon, a shortcut or its own command: a header with Home (the app stays
  open), its name and close, plus a tab per window when it has more than one (a main and a settings window). A window that throws stops drawing, with a
  Try again button.
- **Three apps draw outside the tablet: FrontlineAdvisor, Ocean Fishing and Inventory Search Bar** (below). During a Frontline match FrontlineAdvisor's overlay names the
  Grand Company to focus, docked to the right edge, whether the tablet is open or shut. Three sizes: Minimal (focus
  and match clock), Compact (plus score bars with points per minute and the reason) and Full (plus the threat, your
  posture and a map tip). On Danshig Naadam, Compact and Full also show the capture/fight call under the focus. Locked, it stays put and clicks pass through; unlocked, you drag it. An overlay that throws
  is logged once and hidden until its app is switched off and on.
- **The island** at the top briefly says "<App> opened", "switched on", "switched off" or "couldn't start".
- **Dock:** Home, Apps (switch, Open/Close and Settings per app) and KosHome Settings.
- **Quick launcher:** the arrows at the top left fold the tablet into a bar of shortcuts. A shortcut opens its app and
  unfolds the tablet; a shortcut to an app that is switched off switches it on first.

### Inventory Search Bar

Replaces the standalone InventorySearchBar plugin, rewritten from scratch after reading how it works
(see *Where four apps came from*). It hooks nothing and sends nothing. The only thing it changes in the game is how
bright inventory slots and tabs are drawn, and it puts them back as soon as the search ends or the app stops.

- **Open an inventory window and press Ctrl+F** (the hotkey is a setting). A search box appears on top of the window.
  Type two letters or more: slots that don't match go dark. With *Show the bar only after the hotkey* off, the box is
  always on the open window.
- **Every open window is searched at once:** inventory (all three sizes), saddlebag, retainer (both sizes) and the
  armoury chest's current tab. The box sits on the window that has focus. Slots follow the game's own sort order.
- **Search syntax:** a bare word searches names. `type:` / `t:` (item category), `job:` / `j:`, `level:` / `l:`
  (`l:90` means up to 90; `l:>=70`, `l:<50`, `l:=100`) and `tradable:` / `trade:` (`yes` / `no`) pick one filter.
  Words separated by a space must all match. Tags, separators and which filters need their tag are settings.
- **The hotkey is kept from the game** unless *Let the hotkey reach the game too* is on, and it does nothing while you
  type in chat or in a Dalamud text box.
- **Settings import:** on first start it reads the old plugin's `pluginConfigs/InventorySearchBar/Settings.json` once
  (never writes it): hotkey, behaviour, colours, width, per-window bar positions and filter tags.

### Ocean Fishing

A new app (not a former plugin), written from scratch. Read-only: it hooks nothing, writes nothing to the game and
never acts for you.

- **When it shows** — one setting: *Off*; *On the boat only* (the default: the fishing overlay on the boat, nothing
  off it); *Always on screen* (the next-voyage card stays up off the boat); *Every N minutes* (the card pops up on the
  local clock, at :00, :10, :20 … for 10, for 20 seconds by default, and stays up through the 15-minute boarding
  window). N is 5, 10, 15, 20, 30 or 60. On the boat every choice but Off shows the overlay. Cutscenes and a hidden game
  UI hide everything; combat and other duties hide the card (a setting, on by default).
- **Next-voyage card** — departure in local time with a countdown and the boarding window, then for **both** ships the
  route name, all three stops with their time of day, and a *worth boarding* line: the fabled (five-star) fish this
  voyage can reach (it bites in a stop's spectral current at that stop's time) and the kind of fish it is best for
  (the content-bonus kind with the most spectral-current fish across the three stops, at least three, ties all shown).
  The tags come from the app's data only. On the nine Ruby routes they match the community spreadsheet's route names
  except one extra (*Squid* next to *Shrimp* on the Shrimp / Hells' Claw route).
- **Boat overlay** — header: stop *n*/3 with its name and time of day, time left at the stop, the spectral current
  (time left on a running current, or the length of the next one: 2:00, 3:00 after a stop with no current, plus any
  time a current lost to the 0:30 cut-off), points, Fisher's Intuition time left while you have it, your current bait
  with its icon, and the three voyage missions with progress. *Full* adds the fish list with tabs *Spectral*,
  *Intuition*, *Voyage missions* and *All*: icon, name, stars, bite (! !! !!!), hookset, the best two baits with bite
  times (or the mooch fish), double/triple-hook yield, times of day when not all, and what Fisher's Intuition needs.
  Fish your fish guide does not have yet are marked **new**. Between stops it shows the next stop's fish.
  *Short* is the header only.
- **Lock** — locked, the overlay is docked to the right edge, clicks pass through and the tab follows the current
  (Spectral during one, else All); unlocked, drag it (the spot is saved relative to the right edge) and pick tabs.
- **Departure alarm** (off by default) — N minutes before boarding opens (default 5), once per departure: a chat line
  ("boarding opens in 5 min (14:00, closes 14:15)"),
  a toast and optionally one of the game's chat sounds. Per ship: never, every departure, only routes worth boarding,
  or only routes you tick.
- **The app window** lists the next twelve departures of both ships (the *Boarding* column is when boarding opens)
  with their paths and tags.
- **Names come from the game** (Item, PlaceName, IKDRoute and mission sheets) in the client's language. The data file
  `Apps/OceanFishing/Data/ocean-fishing.json` holds item ids only. It is generated outside this repo from the
  ocean-fishing project's data (the community Ocean Fishing Spreadsheet, Teamcraft bite times, the legacy tracker) and
  the ids of the game's own sheets, Patch 7.5's Thavnairian coast included.
  Hooksets for 36 Patch 7.5 fish rows and Great Grandmarlin's mooch bite time were added only where the community
  spreadsheet and Teamcraft's catch records agree. Gaps that remain: 4 fish rows have no hookset (Darpana and Pliosaurus,
  where the two sources disagree; Frolicsome Fish and Manasvin, with too few Teamcraft samples), and 6 Indigo mooch fish
  have no bite time (Gladius, Aetheric Seadragon, Roguesaurus, Elder Dinichthys, Trollfish, Placodus: the sources differ).
- **Settings** also hold the overlay's opacity, *Dock to the right edge*, a preview of the card or a sample boat overlay
  for placing it (not saved), the *new* marking, the next-stop preview, and an experimental *intuition chain progress*
  ("2/3" next to each need, from the voyage's catch table; off by default, unverified).
- If DistantSeas is loaded too, settings says so: you get two overlays; they do not conflict.

### DataCompressor

Shrinks the textures of installed Penumbra mods, after a preview, with a backup of every file it replaces. Based on
[AetherPress](https://github.com/ShaalaXIV/AetherPress) by ShaalaXIV (MIT; notice in
`Apps/DataCompressor/AETHERPRESS-LICENSE.txt`). The logic is rewritten; no AetherPress code is used.

- **Backup folder first.** Settings > *Backup folder* opens a folder picker; the path is shown read-only. Until you
  choose one, nothing can be compressed (scanning and previews still work). The folder must be a full path, creatable
  and writable (a probe file is written and deleted), and outside the Penumbra mod folder (from Penumbra's
  `GetModDirectory`), the game install and `pluginConfigs/KosHome/DataCompressor`; links, drive roots and `\\?\`, UNC or
  short-name spellings of those folders are resolved before the check. Backups go into a `DataCompressor backups`
  sub-folder of it, and nothing else in your folder is read or touched. It cannot be changed or cleared while it holds
  backups ("Restore or forget the N backups first"); files are never moved. If the folder cannot be found or read (an
  unplugged drive), the change is refused too, because its backups cannot be counted; Ctrl+click overrides that.
- **Scan first, write later.** *Scan what I'm wearing* (the mods supplying your character's loaded textures, from
  Penumbra's resource paths), *Scan all mods*, or one mod from a list. Scanning only reads. The preview lists every
  texture with its role, current format, size and file size, what it would become, the saving, and why a texture is
  left alone. Mods are sorted by saving. Totals show disk saving and an estimate of video memory.
- **Mod by mod.** Each mod in the preview has its own *Compress...* button; a run covers exactly one mod. It asks
  first, with the mod's totals and the backup space it needs. For each file: check it has not
  changed since the scan, build the new texture outside the mod, check it, copy the original to the backup store and
  check the copy's hash, then replace the mod file in one step (write to `<file>.dcomp-new`, flush, rename over the
  file). A file that fails at any step keeps its original; if the written file does not read back as built, the
  original is put back, and the result says which files need a restore. Penumbra then reloads the mod, and you are
  redrawn.
- **What changes.** Plain BGRA diffuse and normal textures become BC7 (a quarter of the size) when the role's rule says so; Penumbra does
  the conversion through its own `ConvertTextureFile` IPC, so nothing is bundled. Textures already block-compressed
  (BC1-BC7) are never re-encoded. A size limit drops the largest stored mip levels, so the smaller copies the author
  shipped are kept byte for byte; a texture without stored smaller levels keeps its size, unless it is converted
  anyway (Penumbra then builds the levels). BC results need both sides a multiple of 4.
- **What is never touched:** masks (`_m`, `_mask`, legacy `_s`) are always kept uncompressed, at any size, with no
  setting to change it; ID maps (`_id`), anything outside `chara/` (UI, VFX, world), files no option redirects
  to, textures with an irregular mip table, any file reached through a junction or symbolic link inside the mod (it
  could be outside the mod folder), and, while *Protect body* is on (default), `chara/human/...` and custom body
  paths (skin, face, hair, tails). Role comes from the game path the mod redirects to the file: `_d`/`_base` diffuse,
  `_n`/`_norm` normal, `_m`/`_mask`/`_s` mask.
- **Backups:** `<your backup folder>/DataCompressor backups/<mod folder>/`, one per mod with its own `manifest.json`
  index (marked as DataCompressor's; a folder without that mark is never listed, restored, cleaned or deleted) and `files/`,
  holding the true originals (a later run never overwrites them), so one mod's backup can be restored or deleted on
  its own. *Restore* per mod or *Restore all*; a file changed since DataCompressor wrote it (a mod update) is skipped
  unless you press *Restore anyway*. A restore cut off by a crash picks up where it stopped. *Forget...* deletes only that mod's index and files (anything else you keep in
  its folder stays). The cap (default 25 GB, for the whole folder) refuses a run that would pass it, and free space is
  checked on the backup folder's drive; *Forget oldest to fit the cap...* lists what it would delete first. Backups
  found in the old location (`pluginConfigs/KosHome/DataCompressor/backups`) are listed read-only with *Restore*.
- **Exclusions:** a *Skip* tick per texture and *Never compress this mod*, both saved.
- **New installs:** *Do nothing* (default), *Ask* (a notification and a *New installs* tab with Preview), or
  *Automatic* (opt-in, with its own confirmation; backs up, then compresses that one mod once its files have stopped
  changing, at the earliest about 25 s after the install; if they are still changing after about a minute, it asks).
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
on-screen overlay (FrontlineAdvisor's, Ocean Fishing's and Inventory Search Bar's) outside it, every frame.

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
| `/dcomp` | DataCompressor; `settings`, `probe` (read-only report: Penumbra, mod folder, backup folder, backups, AetherPress) |
| `/calc [expression]` | Calc14; with an expression (`+ - * /`, `x` also multiplies, brackets, gil suffixes `k`/`m`/`b` as in `1.5m`, thousands commas as in `1,000,000`, full-width IME input and `× ÷ −`) prints `expression = result` (or why it could not be evaluated) in your own chat log, never to a channel, and adds it to its history. `%` is a percentage: `500k*5%` is 25,000, and `200+10%` adds 10% of 200 (220). A comma is never a decimal point: `1,5` is refused |
| `/fla` | FrontlineAdvisor details window; `on`, `off`, `overlay [on\|off\|lock\|unlock\|minimal\|compact\|full]`, `team <mael\|adder\|flame\|auto>`, `map <name\|auto>`, `probe`, `dump`, `test`, `config` |
| `/gatealert` | Gate Alert; `on`, `off`, `test [GATE name]`, `probe` (print the game's GATE state, local only) |
| `/gatetest [GATE name]` | Fire a test GATE alert |
| `/isb` | Inventory Search Bar settings |
| `/keylock` | KeyLock: swap movement to the arrow keys and clear Space from Jump, or restore when swapped; `on`, `off`/`restore`, `status` |
| `/npoffset [yalms \| toggle]` | Nameplate Offset; a number sets your height (−1.5 to 3; `0` resets; `0,35` works too) and confirms it in chat; `toggle` switches it off and on, keeping your heights |
| `/ofish` | Ocean Fishing voyage list; `mode boat\|always\|every [minutes]\|off`, `lock`, `unlock`, `short`, `full`, `alarm [on\|off\|test]`, `probe`, `config` |
| `/quill` | Quill14; `<template>` inserts it, `send <template>`, `ooc <text>`, `next`, `stop`, `probe` |
| `/venue` | VenueLedger; `copy`, `export`, `list`, `help` |
| `/tz [time]` | WorldClock14; a time is converted and copied, and the full date read plus the copied line are echoed in your own chat log (never sent); `07/10` is read day/month or month/day as set in `/tzconfig` (Auto follows your system date format); `8pm JST` / `20:00 ET` reads the time in that zone (a label from your list, or a common name; one that could mean several zones, like `CST`, is refused); `8pm JST tomorrow` / `20:00 ET wed` (date words after the zone); `noon`, `midnight`, `midnight tonight` (the end of today; `tonight 1am` is tomorrow's small hours), `in 2h`, `in 1h30m`, `830pm`, `8.30pm`, `20.30`; `ET 20:00` is Eorzea time (the next time it comes round); a setting rolls a time already past today to tomorrow (off by default); `now`, `config`, `help` |
| `/tzconfig` | WorldClock14 settings |

The cog in `/xlplugins` opens KosHome Settings.

## Settings

KosHome Settings is a page of the tablet (the dock's cog, or the cog in `/xlplugins`):

- **Window** — opacity, 20–100% (default 85%); frosted glass (on); glow wallpaper (on).
- **Motion** — animations (on); off anyway while Dalamud's Reduce motion is on.
- **Quick launcher** — a tick per app picks the folded bar's shortcuts (default Calc14, Quill14, Aetherpath,
  WorldClock14).
- **Reset look** restores those four; shortcuts and switches stay.
- **About** — the running version, e.g. `KosHome 1.0.0.x`, the same number `/xlplugins` shows. A dev build adds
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

A host xUnit suite (81 tests: settings migration, type allowlist, animation maths, window tracking, quick launcher
defaults, version label, no-network scan, old Quill14 settings) and fourteen app suites: xUnit for Calc14 (194) and Quill14 (190);
console checks for Character Sync (117), DataCompressor (246: tex header, roles, planner, mask rule, backup folder
checks, per-mod backups and restore, foreign folders left alone, links refused, resumable restore, atomic writes, apply with a stand-in converter, new-install mode, settings import),
FrontlineAdvisor (261), GateAlert (224), Inventory Search Bar (93: search syntax, tags, level and tradable filters,
display-order hit maps, old settings import incl. this machine's file read in place), KeyLock (65),
Nameplate Offset (113), Ocean Fishing (173: the schedule against route.py for 301 departures per ship, card timing,
alarm, worth-boarding tags, fish tabs, spectral clock, layout, the added hooksets), VenueLedger (614: incl. the Doorbell14 link, pinned to Doorbell14's own JSON), WorldClock14 (759,440) and
Aetherpath (logic and maths). All fifteen run in CI before the build.

```
powershell -File tests/run-all.ps1    # 15 test projects
```

## Limits

- Not verified in game for this README; the media are mock-ups drawn from the code.
- App windows show only inside the tablet: closing or folding the tablet closes them. FrontlineAdvisor's overlay is the
  exception.
- FrontlineAdvisor's match clock (`ContentTimeLeft`, read as seconds) and its team reading are not checked in a match
  yet. Your company is read from `Character.Battalion` (0 Maelstrom, 1 Twin Adder, 2 Immortal Flames, the numbering
  PvpStats' results packet uses; that Battalion follows it is inferred, not verified) and is trusted only after three
  readings in a row with at least 3 in 4 visible allies agreeing. It says once per match which company it read, logs
  `/fla probe` 30 s in, and `/fla team` still overrides it.
- The Danshig Naadam call is read from the scores, your rank, the clock and your Battle High: the game does not tell the
  plugin which ovoos are active or where. Deaths are inferred from score drops (-8 each), which a gain in the same
  second can hide. The Battle High III cut-off and the 24/16-point fight readings are this plugin's defaults.
- Ocean Fishing is not verified in game. Its boat reads (route, stop, phase, time left, spectral flag, missions,
  points, bait, the Fisher's Intuition status, the fish-guide bits) come from FFXIVClientStructs and match what
  DistantSeas and AutoHook read, but whether the next-stop preview's zone index has already moved while sailing, whether
  the fish guide's caught bits cover ocean fish, and whose catches the experimental intuition-chain count holds are
  unchecked: `/ofish probe` prints each raw value to compare with the game. The data lacks a hookset for the 40 fish
  of the four Patch 7.5 spots (shown as "-") and a bite time for 7 Indigo mooch fish.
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
- Inventory Search Bar is not verified in game yet. Which grid addon each window size draws a page in, the tab node
  positions (kept from the original plugin) and the armoury tab reading are the parts a patch can break; the app
  window lists each open window with its match count to compare against what you see.
- The no-network test scans KosHome.dll only, not the bundled Penumbra API library.

## Where four apps came from

Kept so the originals can be checked for new features, or for fixes after a game update.

| App | Original | Licence | Taken from | Look there when |
|---|---|---|---|---|
| Character Sync | [Dalamud.CharacterSync](https://github.com/goaaats/Dalamud.CharacterSync) by goaaats, continued in the forks [reiichi001](https://github.com/reiichi001/Dalamud.CharacterSync) and [Xpahtalo](https://github.com/Xpahtalo/Dalamud.CharacterSync) (the active one) | none stated | started as a port of priestkos's fixed fork of Xpahtalo's `2a9f15e` (2.1.1.2), then partly rewritten clean-room from a behaviour spec without reading the original; 24 of 232 code lines still match it (settings names and defaults kept so saved settings load, plus a few button labels) | a patch moves `FileInterface.OpenFile` or changes which `.DAT` files hold what; Xpahtalo's Dec 2026 hotfix commits (`e756d24`..`9c284d5`) are already covered here |
| DataCompressor | [AetherPress](https://github.com/ShaalaXIV/AetherPress) by ShaalaXIV | MIT | rewritten from AetherPress 1.3.8 (`9bb22cf`); no code used | Penumbra's API or texture formats change, or AetherPress adds a feature |
| Inventory Search Bar | [InventorySearchBar](https://github.com/Tischel/InventorySearchBar) by Tischel, continued in the fork [caitlyn-gg](https://github.com/caitlyn-gg/InventorySearchBar) | AGPL-3.0 | written from scratch from its behaviour; no code or icon used, and no CriticalCommonLib (the sort order is read from the game's `ItemOrderModule`). Kept from it as plain numbers: the tab node positions, the bar's default offsets and height on each window, the slot and tab brightness values, and its settings file's key names (to import them) | a patch changes an inventory window's layout (tab nodes, grid addons) |
| Ocean Fishing | [DistantSeas](https://github.com/NotNite/DistantSeas) by NotNite | AGPL-3.0 | written from scratch on the user's own route data; no code used | a patch adds routes, fish or spots, or changes the boat's game state |

## Not planned for now

Considered on 2026-12-03 and left out on purpose; each would widen what KosHome does in the game:

- **Quill14: more channels.** Sending to `/fc`, linkshells or cross-world linkshells. Quill14 sends to Say, Emote
  (`/em`), Party, Tell and Reply.
- **GateAlert: a sound.** Playing a game sound effect means calling a game function; the alert stays text and toast.
- **Calc14: a market-tax helper.** The tax rates could not be confirmed from a reliable source.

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
