using System;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using KosHome.Apps.FrontlineAdvisor.Core;
using KosHome.Apps.FrontlineAdvisor.Windows;

namespace KosHome.Apps.FrontlineAdvisor;

// Namespace-scoped so it wins over KosHome.MainWindow (outer namespaces bind before file-level usings).
using MainWindow = KosHome.Apps.FrontlineAdvisor.Windows.MainWindow;

public sealed class Plugin : IKosApp, IKosOverlay
{
    public string Name => "Frontline Advisor";

    internal const string CommandName = "/fla";
    private const string DtrTitle = "Frontline Advisor";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IClientState clientState;
    private readonly IFramework framework;
    private readonly IChatGui chatGui;
    private readonly IPluginLog log;
    private readonly IDtrBar dtrBar;
    private readonly IObjectTable objectTable;
    private readonly Notifier notifier;
    private readonly Overlay overlay;

    private readonly Configuration configuration;
    private readonly MatchTracker tracker = new();
    private readonly WindowSystem windowSystem = new("FrontlineAdvisor");
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;

    private IDtrBarEntry? dtrEntry;
    private DateTime lastPollUtc = DateTime.MinValue;
    private DateTime? lastWarnUtc;
    private DirectorSnapshot snapshot;
    private FrontlineMap? activeMap;
    private DateTime lastReadUtc;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IClientState clientState,
        IFramework framework,
        IChatGui chatGui,
        IToastGui toastGui,
        IDtrBar dtrBar,
        IObjectTable objectTable,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.clientState = clientState;
        this.framework = framework;
        this.chatGui = chatGui;
        this.dtrBar = dtrBar;
        this.objectTable = objectTable;
        this.log = log;

        configuration = AppConfig.Load<Configuration>(pluginInterface, "FrontlineAdvisor");
        configuration.Normalize();

        notifier = new Notifier(chatGui, toastGui, log);
        overlay = new Overlay(this, pluginInterface);
        mainWindow = new MainWindow(this);
        configWindow = new ConfigWindow(this);

        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(configWindow);

        commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Frontline Advisor. /fla opens the details window; on|off, overlay [on|off|lock|unlock|minimal|compact|full], team <mael|adder|flame|auto>, map <name|auto>, probe, dump, test, config.",
        });

        framework.Update += OnFrameworkUpdate;

        UpdateDtrVisibility();

        log.Information("[FrontlineAdvisor] loaded.");
    }

    // ---- state the windows read ----

    internal Configuration Config => configuration;

    internal MatchTracker Tracker => tracker;

    internal DirectorSnapshot Snapshot => snapshot;

    internal FrontlineMap? ActiveMap => activeMap;

    internal bool InFrontline => activeMap is not null && snapshot.Ok;

    internal DateTime LastReadUtc => lastReadUtc;

    internal GrandCompanyTeam? LocalTeam => configuration.ResolveLocalTeam();

    internal void SaveConfiguration()
    {
        AppConfig.Save(pluginInterface, "FrontlineAdvisor", configuration);
        // ConfigWindow can flip ShowDtrBar; keep the server info bar entry in sync immediately.
        UpdateDtrVisibility();
        if (configuration.ShowDtrBar && InFrontline)
            UpdateDtr();
    }

    internal void OpenConfig() => configWindow.IsOpen = true;

    internal Overlay Overlay => overlay;

    /// <summary>Called by KosHome every frame, tablet open or shut.</summary>
    public void DrawOverlay() => overlay.Draw();

    internal void FireTestNotice() => FireTest();

    // ---- update loop ----

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            var now = DateTime.UtcNow;
            if ((now - lastPollUtc).TotalMilliseconds < 950) return;
            lastPollUtc = now;

            if (!clientState.IsPvP)
            {
                EndMatch();
                return;
            }

            // Resolve the map from the safe content-id read first: never touch the raw score offsets outside
            // a recognised Frontline map (Crystalline Conflict and Rival Wings use a different director layout).
            var map = MapCatalog.Resolve(FrontlineReader.CurrentDutyId(), configuration.MapOverride);
            if (map is null)
            {
                EndMatch();
                WarnThrottled("In PvP but not on a recognised Frontline map. Run /fla dump to see the live duty id.");
                return;
            }

            snapshot = FrontlineReader.Read();

            if (!snapshot.Ok)
            {
                // Keep activeMap so we can resume when the director becomes readable again, but never
                // present stale standings or a stale server-info-bar line as if they were live.
                ClearStalePresentation();
                WarnThrottled(snapshot.Note ?? "could not read the Frontline scores.");
                return;
            }

            if (activeMap is null || activeMap.DutyId != map.DutyId)
                StartMatch(now, map);

            lastReadUtc = now;

            var sample = ScoreSample.Of(now, snapshot.Maelstrom, snapshot.TwinAdder, snapshot.ImmortalFlames);
            var notices = tracker.Observe(sample, map, configuration.ToNotificationSettings(), snapshot.TimeLeftMinutes);

            if (configuration.Enabled)
            {
                foreach (var notice in notices)
                    notifier.Emit(notice, configuration);
            }

            UpdateDtr();
        }
        catch (Exception ex)
        {
            log.Error(ex, "[FrontlineAdvisor] error in the update loop");
        }
    }

    /// <summary>
    /// Drops the last good analysis and hides the DTR line so a failed read cannot look like a live board.
    /// Does not call <see cref="EndMatch"/> — the map stays so a later good read resumes the same match.
    /// </summary>
    private void ClearStalePresentation()
    {
        tracker.ClearLatest();
        if (dtrEntry is not null) dtrEntry.Shown = false;
    }

    private void StartMatch(DateTime now, FrontlineMap map)
    {
        activeMap = map;
        tracker.Reset(now);
        log.Information($"[FrontlineAdvisor] entering {map.Display}.");
    }

    private void EndMatch()
    {
        if (activeMap is null) return;
        log.Information("[FrontlineAdvisor] leaving the Frontline match.");
        activeMap = null;
        tracker.Reset(DateTime.UtcNow);
        if (dtrEntry is not null) dtrEntry.Shown = false;
    }

    private void WarnThrottled(string message)
    {
        var now = DateTime.UtcNow;
        if (lastWarnUtc is not null && (now - lastWarnUtc.Value).TotalSeconds < 60) return;
        lastWarnUtc = now;
        log.Warning("[FrontlineAdvisor] " + message);
    }

    // ---- server info bar ----

    private void UpdateDtrVisibility()
    {
        if (configuration.ShowDtrBar)
        {
            dtrEntry ??= dtrBar.Get(DtrTitle);
            dtrEntry.OnClick = _ => ToggleMain();
            dtrEntry.Shown = InFrontline;
        }
        else if (dtrEntry is not null)
        {
            dtrEntry.Shown = false;
        }
    }

    private void UpdateDtr()
    {
        if (!configuration.ShowDtrBar || dtrEntry is null) return;
        if (!InFrontline || tracker.Latest is null)
        {
            dtrEntry.Shown = false;
            return;
        }

        var a = tracker.Latest;
        var label = a.TiedLead ? "FR: tie" : $"FR: {a.Standings[0].Team.Short()} {a.Standings[0].Score:N0}";
        dtrEntry.Text = new SeStringBuilder().AddText(label).Build();
        dtrEntry.Tooltip = new SeStringBuilder().AddText(Advisor.Headline(a)).Build();
        dtrEntry.Shown = true;
    }

    // ---- commands ----

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();
        var parts = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            ToggleMain();
            return;
        }

        var verb = parts[0].ToLowerInvariant();
        var rest = parts.Length > 1 ? parts[1].Trim() : string.Empty;

        switch (verb)
        {
            case "on":
                configuration.Enabled = true;
                SaveConfiguration();
                MainInfo("Advisor notices ON.");
                return;

            case "off":
                configuration.Enabled = false;
                SaveConfiguration();
                MainInfo("Advisor notices OFF.");
                return;

            case "team":
            case "me":
                SetTeam(rest);
                return;

            case "map":
                SetMap(rest);
                return;

            case "dump":
                Dump();
                return;

            case "probe":
                Probe();
                return;

            case "overlay":
                SetOverlay(rest);
                return;

            case "test":
                FireTest();
                return;

            case "config":
            case "cfg":
            case "settings":
                ToggleConfig();
                return;

            default:
                MainInfo("Frontline Advisor: /fla (details) | on | off | overlay [on|off|lock|unlock|minimal|compact|full] | team <mael|adder|flame|auto> | map <name|auto> | probe | dump | test | config");
                return;
        }
    }

    private void SetTeam(string value)
    {
        if (value.Length == 0)
        {
            MainInfo($"Your team is '{configuration.LocalTeam}'. Use: /fla team mael | adder | flame | auto");
            return;
        }

        if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
        {
            configuration.LocalTeam = "auto";
            SaveConfiguration();
            MainInfo("Your team set to auto (advice is phrased in absolute terms).");
            return;
        }

        if (!Teams.TryParse(value, out var team))
        {
            MainInfo($"Could not read '{value}'. Use: /fla team mael | adder | flame | auto");
            return;
        }

        configuration.LocalTeam = team.Name();
        SaveConfiguration();
        MainInfo($"Your team set to {team.Name()}.");
    }

    private void SetMap(string value)
    {
        if (value.Length == 0 || string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
        {
            configuration.MapOverride = "auto";
            SaveConfiguration();
            MainInfo("Map detection set to auto.");
            return;
        }

        var map = MapCatalog.ByName(value);
        if (map is null)
        {
            MainInfo($"No Frontline map named '{value}'. Options: Secure, Seize, Shatter, Danshig Naadam, Triumph.");
            return;
        }

        configuration.MapOverride = map.Campaign;
        SaveConfiguration();
        MainInfo($"Map forced to {map.Display} (win at {map.Target:N0}).");
    }

    private void Dump()
    {
        var ptr = FrontlineReader.DirectorAddress();
        var dutyId = FrontlineReader.CurrentDutyId();

        // The raw score offsets only mean something in a Frontline director; never read them elsewhere.
        if (MapCatalog.ByDutyId(dutyId) is null)
        {
            MainInfo(
                $"dump: IsPvP={clientState.IsPvP} territory={clientState.TerritoryType} dutyId={dutyId} " +
                $"director=0x{ptr:X} - not a Frontline duty, scores not read.");
            return;
        }

        var live = FrontlineReader.Read();

        log.Information(
            $"[FrontlineAdvisor] dump territory={clientState.TerritoryType} dutyId={live.DutyId} " +
            $"contentTimeMax={live.ContentTimeMax} clockRaw={live.TimeLeftRaw:0.0} director=0x{ptr:X} rawOk={live.Ok} " +
            $"raw=[{live.Maelstrom},{live.TwinAdder},{live.ImmortalFlames}] bh={live.BattleHigh} " +
            $"map={(activeMap?.Display ?? "none")} note={live.Note ?? "-"}");

        MainInfo(
            $"dump: IsPvP={clientState.IsPvP} territory={clientState.TerritoryType} dutyId={live.DutyId} " +
            $"timeMax={live.ContentTimeMax} clock={Advisor.FormatClock(live.TimeLeftMinutes)} ok={live.Ok} scores=[{live.Maelstrom}/{live.TwinAdder}/{live.ImmortalFlames}] " +
            $"map={(activeMap?.Display ?? "none")}");
    }

    private void SetOverlay(string value)
    {
        switch (value.ToLowerInvariant())
        {
            case "":
                MainInfo($"Overlay {(configuration.OverlayEnabled ? "on" : "off")}, {(configuration.OverlayLocked ? "locked" : "unlocked")}, {configuration.OverlayDetail}. It shows only during a Frontline match.");
                return;
            case "on": configuration.OverlayEnabled = true; break;
            case "off": configuration.OverlayEnabled = false; break;
            case "lock": configuration.OverlayLocked = true; break;
            case "unlock": configuration.OverlayLocked = false; break;
            case "minimal": configuration.OverlayDetail = OverlayDetail.Minimal; break;
            case "compact": configuration.OverlayDetail = OverlayDetail.Compact; break;
            case "full": configuration.OverlayDetail = OverlayDetail.Full; break;
            default:
                MainInfo("Use: /fla overlay on | off | lock | unlock | minimal | compact | full");
                return;
        }

        SaveConfiguration();
        MainInfo($"Overlay {(configuration.OverlayEnabled ? "on" : "off")}, {(configuration.OverlayLocked ? "locked" : "unlocked")}, {configuration.OverlayDetail}.");
    }

    /// <summary>Read-only lines for the two unverified reads: the match clock and the Battalion team candidate.</summary>
    private void Probe()
    {
        try
        {
            var line = FrontlineReader.Probe(objectTable);
            log.Information("[FrontlineAdvisor] probe " + line);
            MainInfo("probe: " + line + ". Compare clockRaw with the game's match timer.");
        }
        catch (Exception ex)
        {
            log.Error(ex, "[FrontlineAdvisor] probe failed");
            MainInfo("probe failed; the reason is in /xllog.");
        }
    }

    private void FireTest()
    {
        var sample = new Notice(
            NoticeKind.LeadChange,
            GrandCompanyTeam.Maelstrom,
            "Maelstrom takes the lead on 1,240, 60 clear of Adders. Focus Maelstrom.",
            Urgent: true);

        notifier.Emit(sample, configuration);
        MainInfo("Test notice fired (a sample lead change).");
    }

    private void MainInfo(string message)
    {
        log.Information("[FrontlineAdvisor] " + message);
        try
        {
            chatGui.Print("[Frontline Advisor] " + message);
        }
        catch (Exception ex)
        {
            log.Error(ex, "[FrontlineAdvisor] could not print to chat");
        }
    }

    private void ToggleMain() => mainWindow.Toggle();

    private void ToggleConfig() => configWindow.Toggle();

    void IKosApp.ToggleMain() => ToggleMain();

    public bool MainOpen => mainWindow.IsOpen;

    /// <summary>Drawn inside KosHome's window, not by this app's WindowSystem.</summary>
    public IReadOnlyList<IWindow> Windows => windowSystem.Windows;

    public void OpenSettings() => ToggleConfig();

    public void Dispose()
    {
        framework.Update -= OnFrameworkUpdate;

        commandManager.RemoveHandler(CommandName);

        if (dtrEntry is not null)
        {
            dtrEntry.Remove();
            dtrEntry = null;
        }

        windowSystem.RemoveAllWindows();
        mainWindow.Dispose();
        configWindow.Dispose();
        overlay.Dispose();
    }
}
