// KosHome mock-up renderer: one copy of the app catalog and the tablet's layout rules, shared by every scene and the
// walkthrough so they cannot drift apart. Mirrors Host/AppCatalog.cs, MainWindow.cs and SettingsPage.cs.
(function () {
  const ICON_DIR = "../../../Assets/Apps/";

  // Host/AppCatalog.cs (Id, Name, Summary, Commands, HasSettings, Widget), in catalog (A-Z) order.
  const APPS = [
    { id: "Aetherpath", name: "Aetherpath", summary: "Prices every way to get where you're going - and tells you where your free and favored slots earn the most gil.", commands: "/aetherpath, /ap", settings: true },
    { id: "Calc14", name: "Calc14", summary: "A fast, pretty calculator.", commands: "/calc", settings: false },
    { id: "FrontlineAdvisor", name: "FrontlineAdvisor", summary: "Who is winning, who to hit, who is about to matter.", commands: "/fla", settings: true },
    { id: "GateAlert", name: "Gate Alert", summary: "Yells at you the moment your GATE opens in the Gold Saucer.", commands: "/gatealert, /gatetest", settings: true },
    { id: "InventorySearchBar", name: "Inventory Search Bar", summary: "A search box on your inventory, saddlebag, retainer and armoury windows; what doesn't match goes dark.", commands: "/isb", settings: true },
    { id: "KeyLock", name: "KeyLock", summary: "Moves movement off WASD and jump off Space on demand, and puts them back.", commands: "/keylock", settings: false },
    { id: "NameplateOffset", name: "Nameplate Offset", summary: "Raise or lower the nameplate above a character's head.", commands: "/npoffset", settings: false },
    { id: "OceanFishing", name: "Ocean Fishing", summary: "Both ships' next voyage and what it's worth; on the boat, what bites, on what, right now.", commands: "/ofish", settings: true },
    { id: "WorldClock14", name: "WorldClock14", summary: "A home-screen widget: your timezones live, click one to copy it for chat. /tz converts any time.", commands: "/tz, /tzconfig", settings: true, widget: true },
  ];
  // Apps that left KosHome (now their own plugins). Not in any list, count or quick launcher; kept only so the old
  // scenes 07, 09, 10 and 13 (no longer rendered) still resolve their header name and icon.
  const MOVED_OUT = [
    { id: "Dalamud.CharacterSync", name: "Character Sync", summary: "Every character uses your main character's hotbars, macros, keybinds and settings.", commands: "/csync", settings: true },
    { id: "DataCompressor", name: "DataCompressor", summary: "Shrinks your Penumbra mods' textures after a preview, and backs up every file it replaces.", commands: "/dcomp", settings: true },
    { id: "Quill14", name: "Quill14", summary: "Roleplay posts: smart splitting, markup, templates and paced sending to Say, Party, Tell or Reply.", commands: "/quill", settings: true },
    { id: "VenueLedger", name: "VenueLedger", summary: "Every venue you know, on one clock.", commands: "/venue", settings: false },
  ];
  const DEFAULT_QUICK = ["Calc14", "Aetherpath", "WorldClock14"]; // Configuration.DefaultQuickApps

  // The sample world every scene shares: 2026-11-17 16:00 UTC, local zone IST.
  // Eorzea time from Motion.EorzeaTime (ms * 144 / 7 / 1000): 13:42, so the sun glyph (6 <= hour < 18).
  const SAMPLE = {
    time: "21:30", date: "Tuesday 17 November", et: "13:42", day: true,
    // WorldClock14 Defaults.CreateZones (IST, JST, UTC, ET) against the Local base; Delta = "+1d" when the day differs.
    zones: [["IST", "", "21:30"], ["JST", "+1d", "01:00"], ["UTC", "", "16:00"], ["ET", "", "11:00"]],
  };

  const BLOCKED = (id) => `The old ${id} plugin is still loaded. Disable it in /xlplugins, then press Retry.`; // KosHomePlugin.Start

  const esc = (s) => String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  const icon = (id) => ICON_DIR + id + ".png";
  const app = (id) => APPS.find((a) => a.id === id) || MOVED_OUT.find((a) => a.id === id);

  // MainWindow.Fit: the label cut with "..." when wider than the tile.
  const ctx = document.createElement("canvas").getContext("2d");
  ctx.font = "13.5px 'Segoe UI'";
  function fit(label, width) {
    if (ctx.measureText(label).width <= width) return label;
    for (let n = label.length - 1; n > 1; n--) if (ctx.measureText(label.slice(0, n) + "...").width <= width) return label.slice(0, n) + "...";
    return label.slice(0, 1);
  }

  function state(s) {
    s = s || {};
    const disabled = new Set(s.disabled || []);
    const status = s.status || {};
    const running = (a) => !disabled.has(a.id) && !status[a.id];
    return { disabled, status, running, open: new Set(s.open || []), toast: s.toast || null, quick: s.quick || DEFAULT_QUICK };
  }

  // ------------------------------------------------------------ chrome
  function wallpaper(w, h) {
    // Three glows: CheckMark, PlotLines (both Primary) and ButtonActive; 16 stacked circles of 0.016 * opacity alpha.
    const r = 0.42 * Math.min(w, h);
    const spots = [[0.5 + 0.12, 0.5 - 0.1, "255,179,173"], [0.5 - 0.15, 0.5 + 0.12, "255,179,173"], [0.5 + 0.05, 0.5 + 0.18, "111,71,68"]];
    return `<div class="wallpaper">${spots.map(([x, y, c]) =>
      `<div class="glow" style="left:${x * w - r}px;top:${y * h - r}px;width:${2 * r}px;height:${2 * r}px;background:radial-gradient(circle, rgba(${c},0.2) 0%, rgba(${c},0.1) 45%, rgba(${c},0) 100%)"></div>`).join("")}</div>`;
  }

  function statusBar(toast) {
    const island = toast
      ? `<div class="island"><img src="${icon(toast.id)}">${esc(app(toast.id).name + " " + toast.text)}</div>`
      : `<div class="island" style="width:66px"><span class="cam"></span></div>`;
    return `<div class="statusbar">
      <div class="round" style="left:4px;top:3px;width:18px;height:18px;font-size:11px" title="Fold into the quick launcher">&#x2921;</div>
      ${island}
      <div class="round" style="right:4px;top:3px;width:18px;height:18px;font-size:11px">&#x2715;</div>
    </div>`;
  }

  function dock(active) {
    const items = [["home", "&#x2302;"], ["apps", "&#x25A6;"], ["settings", "&#x2699;"]];
    return `<div class="dock-wrap"><div class="dock">${items.map(([k, g]) => `<div class="btn${k === active ? " active" : ""}">${g}</div>`).join("")}</div></div>`;
  }

  function tablet(opts, inner, active) {
    const w = opts.width || 460, h = opts.height || 650;
    return `<div class="tablet" id="${opts.id || "tablet"}" style="left:${opts.left}px;top:${opts.top}px;width:${w}px;height:${h}px">
      ${opts.wallpaper === false ? "" : wallpaper(w, h)}
      ${statusBar(opts.toast)}
      <div class="page${opts.scroll ? " scroll" : ""}">${inner}</div>
      ${dock(active)}
    </div>`;
  }

  // ------------------------------------------------------------ home
  function clockCard(st) {
    const running = APPS.filter(st.running).length;
    const pips = APPS.map((_, i) => `<span class="pip${i < running ? " on" : ""}"></span>`).join("");
    return `<div class="glass clock">
      <div class="time">${SAMPLE.time}</div>
      <div class="date">${SAMPLE.date}</div>
      <div class="et"><span class="sun">${SAMPLE.day ? "&#x2600;" : "&#x263E;"}</span>${SAMPLE.et}</div>
      <div class="etl">Eorzea</div>
      <div class="runl">${running} of ${APPS.length} running</div>
      <div class="pips">${pips}</div>
    </div>`;
  }

  function worldClockWidget(st) {
    const a = app("WorldClock14");
    if (st.disabled.has(a.id)) return "";
    if (st.status[a.id]) return `<div class="callout">${esc(a.name + ": " + st.status[a.id])}</div>`;
    return `<div class="glass widget">
      <div class="wc-head"><span class="wc-title">WORLD CLOCK</span>
        <span class="ghost">&#x29C9;</span><span class="ghost">&#x21C4;</span><span class="ghost">&#x2699;</span></div>
      <div class="wc-rows">${SAMPLE.zones.map(([z, d, t]) =>
        `<div class="wc-row"><span class="zl">${z}</span>${d ? `<span class="delta">${d}</span>` : ""}<span class="big">${t}</span></div>`).join("")}</div>
    </div>`;
  }

  function grid(st, width) {
    const cols = Math.min(6, Math.max(2, Math.floor(width / 96)));
    const cellW = width / cols;
    const ic = Math.min(72, Math.max(44, cellW * 0.6));
    const shown = APPS.filter((a) => !a.widget && !st.disabled.has(a.id)); // MainWindow.DrawGrid: off apps only on the Apps page
    if (shown.length === 0) return `<div class="disabled">Every app is switched off. Switch them on in Apps (the dock).</div>`;
    return `<div class="grid" style="grid-template-columns:repeat(${cols}, ${cellW}px)">${shown.map((a) => {
      const blocked = !st.running(a);
      const half = ic / 2;
      return `<div class="tile${blocked ? " dim" : ""}" style="height:${ic + 17 + 26}px">
        <img src="${icon(a.id)}" style="width:${ic}px;height:${ic}px">
        ${st.status[a.id] ? `<span class="warn" style="left:${cellW / 2 + half - 3 - 7}px;top:${8 + 3 - 7}px"></span>` : ""}
        <div class="lbl">${esc(fit(a.name, cellW - 8))}</div>
        ${st.open.has(a.id) ? `<div class="opendot"></div>` : ""}
      </div>`;
    }).join("")}</div>`;
  }

  function home(opts, s) {
    const st = state(s);
    const width = (opts.width || 460) - 16;
    return tablet({ ...opts, toast: st.toast }, clockCard(st) + worldClockWidget(st) + grid(st, width), "home");
  }

  // ------------------------------------------------------------ apps page
  function sw(on, label) {
    return `<span class="switch${on ? " on" : ""}"><span class="track"><span class="thumb"></span></span>${label ? `<span>${esc(label)}</span>` : ""}</span>`;
  }
  function section(title, num) {
    return `<div class="section"><span class="dia"></span>${num ? `<span class="num">${esc(num)}</span><span class="slash">&nbsp;/&nbsp;</span>` : ""}<span class="ttl">${esc(title.toUpperCase())}</span><span class="rule"></span></div>`;
  }
  function button(glyph, label) { return `<span class="button"><span class="g">${glyph}</span>${esc(label)}</span>`; }

  function appsPage(opts, s) {
    const st = state(s);
    const running = APPS.filter(st.running).length;
    const cards = APPS.map((a) => {
      const on = !st.disabled.has(a.id);
      const inst = st.running(a);
      const status = st.status[a.id];
      let below = "";
      if (status) below += `<div class="callout">${esc(status)}</div>` + (on && !inst ? `<div class="btns">${button("&#x21BB;", "Retry")}</div>` : "");
      if (inst) {
        const open = st.open.has(a.id);
        below += `<div class="btns">${button(open ? "&#x22A0;" : "&#x25A2;", open ? "Close" : "Open")}${a.settings ? button("&#x2699;", "Settings") : ""}</div>`;
      }
      return `<div class="card${status ? " warn" : ""}">
        <div class="row1"><img class="ico${inst ? "" : " dim"}" src="${icon(a.id)}">
          <div class="txt"><span>${esc(a.name)}</span> <span class="disabled">${esc(a.commands)}</span><div class="disabled">${esc(a.summary)}</div></div>
          ${sw(on)}</div>
        ${below}
      </div>`;
    }).join("");
    return tablet({ ...opts, scroll: true, toast: st.toast },
      section("Apps", `${running}/${APPS.length}`) + cards + (opts.thumb === 0 ? "" : `<div class="scrollbar" style="height:${opts.thumb || 150}px"></div>`), "apps");
  }

  // ------------------------------------------------------------ settings page
  function settingsPage(opts, s) {
    const st = state(s);
    const pct = opts.opacity ?? 85;
    const grabX = ((pct - 20) / (100 - 20)) * (240 - 12); // SliderFloat(Opacity, MinOpacity*100 .. 100)
    const quick = APPS.map((a) => `<div class="check${st.quick.includes(a.id) ? " on" : ""}"><span class="box"></span><img src="${icon(a.id)}"><span>${esc(a.name)}</span></div>`).join("");
    // The settings page scrolls (##page has default flags) once the shortcut list runs past the tablet; opts.thumb is
    // the measured client^2 / scrollHeight, 0 when it fits (no scrollbar).
    return tablet({ ...opts, scroll: opts.thumb !== 0, toast: st.toast },
      section("Window", "01") +
      `<div class="row"><div class="slider"><span class="grab" style="left:${grabX}px"></span>${pct}%</div><span>Opacity</span><span class="help">(?)</span></div>` +
      `<div class="row">${sw(opts.frosted ?? true, "Frosted glass")}</div>` +
      `<div class="row">${sw(opts.wallpaperOn ?? true, "Glow wallpaper")}</div>` +
      section("Motion", "02") +
      `<div class="row">${sw(opts.animations ?? true, "Animations")}</div>` +
      section("Quick launcher", "03") +
      `<div class="disabled" style="margin-bottom:4px">The collapsed bar (the arrows, top left) shows these apps.</div>` +
      quick +
      `<div style="margin-top:6px">${button("&#x21B6;", "Reset look")}</div>` + (opts.thumb === 0 ? "" : `<div class="scrollbar" style="height:${opts.thumb || 496}px"></div>`), "settings");
  }

  // ------------------------------------------------------------ app page (an app's window inside the tablet)
  function appPage(opts, id, body, tabs, active) {
    const a = app(id);
    const head = `<div class="apphead">
      <div class="round" style="position:relative;width:22px;height:22px;font-size:14px">&#x2039;</div>
      <img src="${icon(id)}"><span>${esc(a.name)}</span>
      <div class="round" style="right:0;top:0;width:22px;height:22px;font-size:12px">&#x2715;</div>
    </div>`;
    const tabRow = tabs ? `<div class="tabs">${tabs.map((t, i) => `<span class="tab${i === active ? " sel" : ""}">${esc(t)}</span>`).join("")}</div><div class="sep"></div>` : "";
    // ##appBody is a child with default flags: content taller than the page gets a scrollbar (opts.bodyThumb = its height).
    const content = opts.bodyThumb
      ? `<div class="appbody" style="height:calc(100% - ${tabs ? 56 : 28}px)">${body}<div class="scrollbar" style="top:0;height:${opts.bodyThumb}px"></div></div>`
      : body;
    return tablet({ ...opts, toast: opts.toast }, head + tabRow + content, null); // Page.App: no dock button is active
  }

  // ------------------------------------------------------------ stock ImGui pieces the apps draw (in the KosMos colours)
  const radio = (on, label) => `<span class="radio${on ? " on" : ""}"><span class="dot"></span>${esc(label)}</span>`;
  const check = (on, label) => `<span class="check inline${on ? " on" : ""}"><span class="box"></span><span>${esc(label)}</span></span>`;
  const btn = (label, cls) => `<span class="ibtn${cls ? " " + cls : ""}">${esc(label)}</span>`;
  const tabbar = (names, sel, trailing) =>
    `<div class="tabbar">${names.map((n, i) => `<span class="itab${i === sel ? " sel" : ""}">${esc(n)}</span>`).join("")}${trailing ? `<span class="itab trail">${esc(trailing)}</span>` : ""}</div>`;
  const utf8 = (s) => new TextEncoder().encode(s).length;
  const combo = (label, width) => `<span class="combo"${width ? ` style="width:${width}px"` : ' style="flex:1"'}><span>${esc(label)}</span><span class="arr">&#x25BE;</span></span>`;

  // Apps/Quill14/MainWindow.cs: the Write tab of a Tell draft (DrawWrite > DrawDraft). Markers are MarkerPair.Defaults();
  // one chunk, so no continuation marker; the byte count is the whole line, prefix + space + chunk (Splitter.Bytes).
  // DrawTarget for Tell: the target box (260), From target, "ok" (Channels.IsValidTarget), and the Recent tells combo
  // (DrawRecentTells, shown once someone has told you this session). Plain quotes is enabled while the draft has curly
  // quotes (SmartQuotes.Has); Undo is greyed until the window itself made an edit (EditUndo.CanUndo).
  // DrawSceneFeed above the drafts: open by default (SceneFeed), Say / Emote / Party ticked, /wave etc. off, a 150 px
  // child (SceneFeedHeight) of SceneLine rows: TextDisabled "HH:mm Tag", then the line (Party TankBlue, Emote
  // DalamudOrange, Say white); a 6 px drag bar under it.
  function sceneFeed(lines) {
    const colour = { P: "#4fa9ff", Em: "var(--orange)", S: "#ffffff" };
    return `<div class="collapsing">&#x25BE; Scene chat \u00b7 Say \u00b7 Emote \u00b7 Party</div>` +
      `<div class="row">${check(true, "Say")}${check(true, "Emote (/em)")}${check(true, "Party")}${check(false, "/wave etc.")}${btn("Clear", "small")}</div>` +
      `<div class="ichild" style="height:150px;overflow:hidden">${lines.map(([time, tag, text]) =>
        `<div class="wrap" style="margin-bottom:2px"><span class="disabled">${esc(time + " " + tag)}</span> <span style="color:${colour[tag]}">${esc(text)}</span></div>`).join("")}</div>` +
      `<div style="height:6px;margin-bottom:4px"></div>`;
  }
  function quillBody(q) {
    const prefix = `/tell ${q.target}`; // Channels.Prefix(Tell, target)
    const chunk = q.lines.join(" "); // single line breaks become spaces (Splitter.Split)
    const line = `${prefix} ${chunk}`;
    const smart = /[\u201c\u201d\u2018\u2019\u2014\u2026]/.test(chunk);
    return tabbar(["Write", "Templates", "History", "Settings", "Help"], 0) +
      (q.scene ? sceneFeed(q.scene) : "") +
      tabbar([q.draft], 0, "+") +
      `<div class="row"><span class="field" style="width:140px">${esc(q.draft)}</span>${["Say", "Emote", "Party", "Tell", "Reply"].map((c) => radio(c === "Tell", c)).join("")}</div>` +
      `<div class="row"><span class="field" style="width:260px">${esc(q.target)}</span>${btn("From target")}<span class="ok">ok</span>${combo("Recent tells", 150)}</div>` +
      `<div class="row">${btn("*Action*")}${btn("\"Dialogue\"")}${btn("(OOC)")}${check(false, "Whole post OOC (\u2026)")}${btn("Plain quotes", "small" + (smart ? "" : " dis"))}${btn("Undo", "small dis")}</div>` +
      `<div class="field multi" style="height:150px">${q.lines.map(esc).join("<br>")}</div>` +
      `<div class="ichild" style="height:150px"><div><span class="disabled">1/1 \u00b7 ${utf8(line)}/470 B</span> ${btn("Copy", "small")}</div><div class="wrap">${esc(chunk)}</div></div>` +
      `<div class="row">${btn("Send 1 \u2192 " + prefix)}${check(false, "Step mode")}${btn("Save as template")}</div>` +
      `<div class="row"><span class="field hint" style="flex:1">Quick OOC line (Enter sends)</span>${btn("Send OOC")}</div>` +
      `<div class="row">${btn("Clear draft", "small")}</div>`;
  }

  // Apps/KeyLock/Plugin.cs DrawWindow: the wrapped line, this character's state, the command's three actions.
  function keylockBody(state) {
    return `<div class="wrap">Moves movement to the arrow keys and takes Space off Jump, so typing can never move you. Restore puts back exactly the binds it replaced.</div>` +
      `<div class="wrap" style="margin-top:8px">${esc(state)}</div>` +
      `<div class="row" style="margin-top:8px">${btn("Swap")}${btn("Restore")}${btn("Status in chat")}</div>`;
  }

  // Apps/CharacterSync/Interface/ConfigWindow.cs Draw, logged in with a main character set; the status line is
  // CharacterSyncPlugin.Status after the hook went in at the title screen.
  function charsyncBody(s) {
    const lines = [
      "Character Sync lets all your characters share one character's save data.",
      "Log in on your main character and press the button below: from then on, every login uses that character's save data.",
      "Your save files themselves are never changed.",
      "A game restart is recommended after you change these settings.",
      "Changes are saved as you make them.",
    ];
    const syncs = ["Sync Hotbars", "Sync Macros", "Sync Keybinds", "Sync Chatlog Settings", "Sync Character Settings", "Sync Keyboard Settings",
      "Sync Gamepad Settings", "Sync Card Sets and Verminion Settings", "Sync HUD Layout (ADDON.DAT)"];
    return lines.map((l) => `<div class="wrap">${esc(l)}</div>`).join("") +
      `<div class="wrap" style="margin-top:6px">${esc(s.status)}</div><div class="sep"></div>` +
      `<div>${check(true, "Enable syncing")}</div>` +
      `<div class="row">${btn("Set save data to current character")}${btn("Clear main character")}</div>` +
      `<div class="wrap">Currently set to ${esc(s.main)} (FFXIV_CHR${s.mainCid})</div>` +
      `<div class="wrap" style="margin-top:6px">The logged in character is ${esc(s.current)} (FFXIV_CHR${s.currentCid})</div>` +
      `<div class="row" style="margin-top:14px">Backups to keep: <span class="field" style="width:150px">${s.keep}</span></div>` +
      `<div class="row">${btn("Open Backups Folder")}${s.oldBackups ? btn("Open old plugin's backups") : ""}</div>` +
      syncs.map((n) => `<div>${check(true, n)}</div>`).join("") +
      `<div class="sep"></div><div class="row">${btn("Close")}</div>`;
  }

  // Apps/Calc14/CalculatorWindow.cs: sub-display line, then ± and Copy (SmallButtons) left of the number, which is
  // grouped in thousands (CalcFormat.GroupThousands) and scaled 1.6 / 1.2 / 0.8 by length; the 4x5 keys; History.
  const group = (n) => n.replace(/^(-?)(\d+)/, (_, s, d) => s + d.replace(/\B(?=(\d{3})+(?!\d))/g, ","));
  function calcBody(c) {
    const keys = ["AC", "CE", "&#x232B;", "&#xF7;", "7", "8", "9", "&#xD7;", "4", "5", "6", "&#x2212;", "1", "2", "3", "+", "%", "0", ".", "="];
    const shown = group(c.display);
    const scale = shown.length > 14 ? 0.8 : shown.length > 9 ? 1.2 : 1.6;
    return `<div class="calc-sub">${esc(c.sub || "")}</div>
      <div class="calc-row">${btn("\u00b1", "small")}${btn("Copy", "small")}<span class="calc-display" style="font-size:${13.5 * scale}px">${esc(shown)}</span></div>
      <div class="keys">${keys.map((k) => `<div class="key">${k}</div>`).join("")}</div>
      <div class="check on" style="margin-top:4px"><span class="box"></span><span>History</span></div>
      <div class="child">${c.history.length ? c.history.map((h) => `<div class="hist">${esc(h)}</div>`).join("") : `<div class="disabled">No calculations yet.</div>`}</div>
      ${button("", "Clear History").replace('<span class="g"></span>', "")}`;
  }

  // Apps/DataCompressor/Windows/MainWindow.cs, Preview tab after a scan (DrawStatus > DrawPreview > DrawModPlan >
  // DrawTextureTable). Sizes are Units.Bytes of the .tex sizes TexFile.ChainBytes gives (80-byte header + full mip
  // chain); reasons are Planner.Plan's strings. The plan list is a child of the remaining height.
  function dcompBody(d) {
    const plans = d.plans;
    const changes = (p) => p.textures.filter((t) => t.after);
    const saving = plans.reduce((n, p) => n + changes(p).reduce((m, t) => m + t.saving, 0), 0);
    const kv = (k, v) => `<div class="kv"><span class="disabled">${esc(k)}</span><span>${esc(v)}</span></div>`;
    const row = (p) => {
      const n = changes(p).length;
      const mb = changes(p).reduce((m, t) => m + t.saving, 0);
      const label = n > 0 ? `${p.name}  -  ${d.bytes(mb)} from ${n} texture(s)` : `${p.name}  -  nothing to do`;
      const head = `<div class="row tight">${btn("Compress...", "small" + (n ? "" : " dis"))}<span class="tree">${p.open ? "&#x25BE;" : "&#x25B8;"}</span><span class="pre">${esc(label)}</span></div>`;
      if (!p.open) return head;
      const tex = [...p.textures].sort((x, y) => (y.saving || 0) - (x.saving || 0) || x.rel.localeCompare(y.rel));
      return head + `<div class="indent"><div>${check(false, "Never compress this mod")}</div>
        <table class="itable"><tr><th>Skip</th><th>Texture</th><th>Role</th><th>Now</th><th>After</th><th>Why</th></tr>${tex.map((t) =>
          `<tr><td><span class="check inline"><span class="box sm"></span></span></td><td>${esc(t.rel)}</td><td>${esc(t.role)}</td><td>${esc(t.now)}</td>` +
          (t.after ? `<td class="green">${esc(t.after)}</td><td>${esc(`-${d.bytes(t.saving)}: ${t.why}`)}</td>` : `<td class="disabled">unchanged</td><td class="disabled">${esc(t.why)}</td>`) +
          `</tr>`).join("")}</table></div>`;
    };
    return `<div class="wrap">${esc(`Scanned ${plans.length} mod(s): ${plans.reduce((n, p) => n + changes(p).length, 0)} texture(s) can shrink, saving ${d.bytes(saving)}.`)}</div>` +
      tabbar(["Preview", "Backups (0)"], 0) +
      section("Scan") +
      `<div class="wrap">Scanning only reads. Each mod is compressed on its own, only after you confirm it, and every file replaced is backed up first.</div>` +
      `<div class="row">${button("&#x1F455;&#xFE0E;", "Scan what I'm wearing")}${button("&#x2315;", "Scan all mods")}${btn("Clear list")}</div>` +
      `<div class="row"><span class="field hint" style="width:200px">Find a mod</span>${combo("Choose one mod", null)}${btn("Scan this mod", "dis")}${btn("Refresh list", "small")}</div>` +
      section("Preview") +
      kv("Can shrink", `${plans.reduce((n, p) => n + changes(p).length, 0)} texture(s) in ${plans.filter((p) => changes(p).length).length} of ${plans.length} mod(s)`) +
      kv("Disk saving", `${d.bytes(saving)} (video memory about ${d.bytes(saving)})`) +
      `<div class="disabled" style="line-height:var(--line);margin-bottom:4px">Mod by mod: use the Compress button on a mod's row.</div>` +
      `<div>${check(false, "Show mods with nothing to do")}</div>` +
      `<div class="row"><span class="field hint" style="flex:1">Filter mods</span></div>` +
      plans.filter((p) => changes(p).length).map(row).join(""); // Show mods with nothing to do is off
  }

  // Apps/OceanFishing/Windows/MainWindow.cs: heading, boarding line, StatusLine, the voyages table (Boarding 72 px,
  // Indigo, Ruby), Settings and Test alarm. Rows come from Schedule.Upcoming / Worth.Tag run on the app's data file.
  function ofishBody(o) {
    const route = (r) => `<div class="of-accent">${esc(r[0])}</div><div class="wrap">${esc(r[1])}</div>${r[2] ? `<div class="of-gold">${esc(r[2])}</div>` : ""}`;
    return `<div class="of-accent" style="line-height:var(--line)">Ocean Fishing</div>` +
      `<div class="of-dim wrap">${esc(o.boarding)}</div><div class="of-dim wrap">${esc(o.status)}</div>` +
      `<div class="of-table" style="height:${o.tableHeight}px"><table class="itable of"><tr><th style="width:72px">Boarding</th><th>Indigo</th><th>Ruby</th></tr>${o.voyages.map((v) =>
        `<tr><td>${esc(v[0])}</td><td>${route(v[1])}</td><td>${route(v[2])}</td></tr>`).join("")}</table><div class="scrollbar" style="top:23px;height:${o.thumb}px"></div></div>` +
      `<div class="row">${btn("Settings")}${btn("Test alarm")}</div>`;
  }

  // Apps/InventorySearchBar/Plugin.cs DrawMain with the default Configuration (Ctrl+F, ":" tags, " " between terms): the
  // wrapped intro, one line per open window (Bags.Windows labels, in that table's order; matches once the term has
  // SearchQuery.MinimumLength = 2 letters), Separator, Search syntax bullets, Settings.
  function isbBody(open) {
    const line = (o) => `${o.label}${o.focused ? " (focused)" : ""}: ${o.matches} match${o.matches === 1 ? "" : "es"}`;
    return `<div class="wrap">Open an inventory window and press Ctrl+F to search it. Slots that don't match go dark; every open inventory, saddlebag, retainer and armoury window is searched at once.</div>` +
      `<div style="height:4px"></div>` +
      open.map((o) => `<div style="line-height:var(--line)">${esc(line(o))}</div>`).join("") +
      `<div class="sep" style="margin-top:4px"></div>` +
      `<div style="line-height:var(--line)">Search syntax</div>` +
      [`potion - names containing "potion" (at least 2 letters)`, `t:ingredient   j:blm   trade:yes`, `l:90 (up to 90)   l:>=70   l:=100`,
        `Several terms separated by " " must all match.`].map((b) => `<div class="bullet">${esc(b)}</div>`).join("") +
      `<div class="row" style="margin-top:8px">${btn("Settings")}</div>`;
  }

  // Apps/VenueLedger/MainWindow.cs, Ledger tab: DrawHeader (clock + TextDisabled summary, Separator), the tab bar,
  // DrawLedger (##venuelist child 264 px | ##venueeditor child, both avail.Y - 44 high, bordered), DrawFooter.
  // Every string in v comes from running the app's own Board / Travel / LedgerLink code (scratch harness).
  function vlBody(v) {
    const sec = (label) => `<div style="height:4px"></div><div style="line-height:var(--line)">${esc(label)}</div><div class="sep" style="margin:4px 0"></div>`;
    const input = (val, w) => `<span class="input" style="width:${w}px"><span class="val">${esc(val)}</span><span class="pm">-</span><span class="pm">+</span></span>`;
    const fld = (val, style, hint) => `<span class="field${hint ? " hint" : ""}" style="${style}">${esc(val)}</span>`;
    const rowF = (label, body) => `<tr><td class="disabled">${esc(label)}</td><td>${body}</td></tr>`;
    const ln = (body, cls) => `<div class="row"${cls ? ` style="${cls}"` : ""}>${body}</div>`;
    const list = v.list.map((r, i) =>
      `<div class="vl-sel${i === v.selected ? " on" : ""}">${esc(r[0])}</div>` +
      `<div class="vl-ind disabled">${esc(r[1])}</div>${r[2] ? `<div class="vl-ind disabled">${esc(r[2])}</div>` : ""}<div style="height:4px"></div>`).join("");
    const e = v.editor;
    const days = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"].map((d) => check(e.days.includes(d), d)).join("");
    const editor = sec("Venue") + `<table class="vl-fields">` +
      rowF("Name", ln(fld(e.name, "flex:1") + check(e.favourite, "Favourite"))) +
      rowF("Tags", ln(fld(e.tags, "flex:1"))) +
      rowF("Location", ln(fld(e.location, "flex:1")) + ln(`<span>${esc(e.travel)}</span>${btn("Copy travel")}`)) +
      rowF("Address", ln(combo(e.world, 150) + combo(e.district, 140) + input(e.ward, 64) + input(e.plot, 64)) +
        ln(combo(e.kind, 110)) + `<div class="disabled wrap">${esc(e.addressHint)}</div>`) +
      rowF("Website", ln(fld(e.website, "flex:1") + btn("Open") + btn("Copy"))) +
      rowF("Discord", ln(fld(e.discord, "flex:1") + btn("Open") + btn("Copy"))) +
      rowF("Opens", ln(fld(e.opens, "width:78px") + combo(e.zone, 272) + `<span class="disabled">${esc(e.length)}</span>`)) +
      rowF("Closes", ln(fld(e.closes, "width:78px") + combo(e.zone, 272))) +
      rowF("Days", ln(days + `<span class="disabled">${esc(e.daysLabel)}</span>`)) +
      rowF("Schedule", `<div class="wrap pre" style="margin-bottom:0">${esc(e.schedule)}</div><div class="wrap">${esc(e.status)}</div>`) +
      (e.doorbell ? rowF("Doorbell14", `<div class="wrap${e.doorbellHover ? " vl-hover" : ""}">${esc(e.doorbell)}</div>`) : "") +
      rowF("Notes", `<div class="field multi" style="height:84px">${esc(e.notes)}</div>`) +
      `</table>`;
    return `<div class="row" style="margin-bottom:2px"><span>${esc(v.clock)}</span><span class="disabled pre">${esc(v.header)}</span></div><div class="sep" style="margin-bottom:4px"></div>` +
      tabbar(["Ledger", "Board", "Export", "Import", "Settings"], 0) +
      `<div class="vl-panes" style="height:${v.paneHeight}px">` +
        `<div class="ichild vl-list" style="width:264px">${sec("Ledger")}` +
          `<div class="row">${fld("filter (name, location, tag)", "flex:1", true)}</div>` +
          `<div class="row">${combo("All venues", null)}${combo("Ledger order", null)}</div>` +
          `<div class="row">${combo("any tag", null)}</div>${list}</div>` +
        `<div class="ichild vl-editor vl-scroll">${editor}</div>` +
      `</div>` +
      `<div style="height:4px"></div><div class="sep"></div>` +
      `<div class="row">${btn("New venue", "w120")}${btn("Duplicate", "w100")}${btn("Delete", "w80")}${v.flash ? `<span>${esc(v.flash)}</span>` : ""}</div>`;
  }

  // An ImGui child with default flags scrolled to scrollTop: its scrollbar thumb is client^2 / scrollHeight, placed by the scroll ratio.
  function scrollChild(el, scrollTop) {
    el.scrollTop = scrollTop;
    const max = el.scrollHeight - el.clientHeight;
    if (max <= 0) return;
    const sb = document.createElement("div");
    sb.className = "scrollbar";
    const h = (el.clientHeight * el.clientHeight) / el.scrollHeight;
    sb.style.height = `${h}px`;
    sb.style.top = `${el.scrollTop + (el.scrollTop / max) * (el.clientHeight - h)}px`;
    el.appendChild(sb);
  }

  window.KH = { APPS, SAMPLE, BLOCKED, home, appsPage, settingsPage, appPage, calcBody, quillBody, keylockBody, charsyncBody, dcompBody, ofishBody, isbBody, vlBody, scrollChild, icon, esc, section, sw, button, btn, check, combo };
})();
