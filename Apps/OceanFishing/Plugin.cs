using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Toast;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using KosHome.Apps.OceanFishing.Core;
using KosHome.Apps.OceanFishing.Windows;

namespace KosHome.Apps.OceanFishing;

// Namespace-scoped so it wins over KosHome.MainWindow (outer namespaces bind before file-level usings).
using MainWindow = KosHome.Apps.OceanFishing.Windows.MainWindow;

/// <summary>
/// Ocean Fishing: the next voyage of both ships off the boat, a fishing overlay on it, and an optional departure alarm.
/// Read-only: no hooks, no game actions (bait is never switched for you), nothing written to game memory.
/// </summary>
public sealed class Plugin : IKosApp, IKosOverlay
{
    internal const string AppId = "OceanFishing";
    internal const string CommandName = "/ofish";
    private const string DataResource = "oceanfishing.data.json";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IFramework framework;
    private readonly IChatGui chatGui;
    private readonly IToastGui toastGui;
    private readonly ICondition condition;
    private readonly IGameGui gameGui;
    private readonly IPluginLog log;
    private readonly WindowSystem windowSystem = new("OceanFishing");
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;
    private readonly Overlay overlay;
    private readonly AlarmPlanner alarm;

    private DateTime nextPollUtc = DateTime.MinValue;
    private uint lastRoute;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IClientState clientState,
        IFramework framework,
        IChatGui chatGui,
        IToastGui toastGui,
        IObjectTable objectTable,
        IDataManager dataManager,
        ICondition condition,
        IGameGui gameGui,
        ITextureProvider textureProvider,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.framework = framework;
        this.chatGui = chatGui;
        this.toastGui = toastGui;
        this.condition = condition;
        this.gameGui = gameGui;
        this.log = log;

        Config = AppConfig.Load<Configuration>(pluginInterface, AppId);
        Config.Normalize();

        Data = LoadData();
        Schedule = new Schedule(Data);
        alarm = new AlarmPlanner(Schedule, Data);
        Reader = new GameReader(clientState, objectTable, dataManager);
        Names = new GameNames(dataManager);
        Textures = textureProvider;
        ScheduleCheck = CheckRouteTable(dataManager);

        overlay = new Overlay(this);
        mainWindow = new MainWindow(this);
        configWindow = new ConfigWindow(this);
        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(configWindow);

        commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Ocean Fishing. /ofish opens the voyage list; mode boat|always|every [minutes]|off, lock, unlock, short, full, alarm [on|off|test], probe, config.",
        });

        framework.Update += OnFrameworkUpdate;
    }

    // ---- state the windows read ----

    internal Configuration Config { get; }

    internal OceanData Data { get; }

    internal Schedule Schedule { get; }

    internal GameReader Reader { get; }

    internal GameNames Names { get; }

    internal ITextureProvider Textures { get; }

    internal SpectralClock Spectral { get; } = new();

    /// <summary>The last boat read (null off the boat), refreshed four times a second.</summary>
    internal BoatSnapshot? Boat { get; private set; }

    internal ScreenContext Screen { get; private set; }

    /// <summary>Null when the embedded route table matches the game's IKDRouteTable; otherwise what differs.</summary>
    internal string? ScheduleCheck { get; }

    internal Overlay Overlay => overlay;

    internal bool DistantSeasLoaded =>
        pluginInterface.InstalledPlugins.Any(p => p.InternalName == "DistantSeas" && p.IsLoaded);

    internal void SaveConfiguration() => AppConfig.Save(pluginInterface, AppId, Config);

    internal void OpenConfig() => configWindow.IsOpen = true;

    internal RouteTags TagsOf(RouteDef route) => alarm.TagsOf(route);

    /// <summary>Called by KosHome every frame, tablet open or shut.</summary>
    public void DrawOverlay() => overlay.Draw();

    // ---- data ----

    private OceanData LoadData()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream(DataResource)
                           ?? throw new InvalidOperationException($"embedded resource {DataResource} is missing");
        using var reader = new StreamReader(stream);
        return OceanData.Parse(reader.ReadToEnd());
    }

    /// <summary>
    /// Compares the embedded route table with the game's own IKDRouteTable sheet, so a patch that changes the rotation shows
    /// up as a warning in settings instead of a silently wrong card. Columns: Route (Indigo) and Unknown0 (Ruby), the same
    /// ones the generator read.
    /// </summary>
    private string? CheckRouteTable(IDataManager dataManager)
    {
        try
        {
            var sheet = dataManager.GetExcelSheet<Lumina.Excel.Sheets.IKDRouteTable>();
            var rows = sheet.ToList();
            if (rows.Count != OceanData.CycleLength)
                return $"the game's route table has {rows.Count} rows, this app expects {OceanData.CycleLength}";
            var differ = rows.Where((r, i) => r.Route.RowId != Data.RouteTable[i].Indigo || r.Unknown0 != Data.RouteTable[i].Ruby).Count();
            return differ == 0 ? null : $"{differ} of 144 rows of the game's route table differ from this app's copy";
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[OceanFishing] could not compare the route table with the game's");
            return "could not read the game's route table";
        }
    }

    // ---- update loop ----

    private void OnFrameworkUpdate(IFramework fw)
    {
        try
        {
            var now = DateTime.UtcNow;
            if (now < nextPollUtc)
                return;
            nextPollUtc = now.AddMilliseconds(250);

            var boat = Reader.Read();
            if (boat is null || boat.RouteId != lastRoute)
                Spectral.Reset();
            lastRoute = boat?.RouteId ?? 0;
            if (boat is not null)
                Spectral.Observe(boat.ZoneIndex, boat.SpectralActive, boat.TimeLeftInZone);
            Boat = boat;

            Screen = new ScreenContext(
                OnBoat: Reader.OnBoat,
                InCutscene: condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78],
                InCombat: condition[ConditionFlag.InCombat],
                InOtherDuty: !Reader.OnBoat && (condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95]),
                UiHidden: gameGui.GameUiHidden);

            foreach (var call in alarm.Poll(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Config.ToAlarmSettings()))
                Ring(call);
        }
        catch (Exception ex)
        {
            log.Error(ex, "[OceanFishing] error in the update loop");
        }
    }

    // ---- alarm ----

    private void Ring(AlarmCall call)
    {
        var ship = call.Family == RouteFamily.Indigo ? "Indigo" : "Ruby";
        var minutes = Math.Max(1, (int)Math.Ceiling((call.Voyage.DepartureMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 60_000.0));
        var line = $"{ship} route: {Names.Route(call.Route.Id, call.Route.NameEn)} leaves in {minutes} min ({Text.LocalClock(call.Voyage.DepartureMs, TimeZoneInfo.Local)}).";
        var worth = WorthLine(call.Tags);
        if (worth.Length > 0)
            line += " " + worth;
        Notify(line);
    }

    internal void Notify(string line)
    {
        try
        {
            if (Config.AlarmChat)
            {
                var b = new SeStringBuilder().AddUiForeground(37).AddText("[Ocean Fishing] ").AddUiForegroundOff().AddText(line);
                chatGui.Print(b.Build());
            }

            if (Config.AlarmToast)
                toastGui.ShowNormal("[Ocean Fishing] " + line, new ToastOptions { Position = ToastPosition.Bottom, Speed = ToastSpeed.Slow });

            // A local UI sound (the <se.N> chat sounds); ClientStructs UIGlobals, the same call DistantSeas' alarm makes.
            if (Config.AlarmSound)
                UIGlobals.PlayChatSoundEffect((uint)Config.AlarmSoundEffect);
        }
        catch (Exception ex)
        {
            log.Error(ex, "[OceanFishing] could not ring the alarm");
        }
    }

    /// <summary>"Fabled: Sothis, Elasmosaurus. Best for: Shark." or empty.</summary>
    internal string WorthLine(RouteTags tags)
    {
        var parts = new List<string>();
        if (tags.Fabled.Count > 0)
            parts.Add("Fabled: " + string.Join(", ", tags.Fabled.Select(f => Names.Item(f.Item))) + ".");
        if (tags.Categories.Count > 0)
            parts.Add("Best for: " + string.Join(", ", tags.Categories.Select(c => c.Category)) + ".");
        return string.Join(" ", parts);
    }

    // ---- commands ----

    private void OnCommand(string command, string args)
    {
        var parts = args.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            mainWindow.Toggle();
            return;
        }

        var rest = parts.Length > 1 ? parts[1].Trim().ToLowerInvariant() : "";
        switch (parts[0].ToLowerInvariant())
        {
            case "mode":
                SetMode(rest);
                return;
            case "lock":
                Config.Locked = true;
                break;
            case "unlock":
                Config.Locked = false;
                break;
            case "short":
                Config.Detail = OverlayDetail.Short;
                break;
            case "full":
                Config.Detail = OverlayDetail.Full;
                break;
            case "alarm":
                if (rest == "test")
                {
                    var next = Schedule.Next(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    Ring(new AlarmCall(RouteFamily.Ruby, next, next.Ruby, TagsOf(next.Ruby)));
                    return;
                }

                if (rest is "on" or "off")
                    Config.AlarmEnabled = rest == "on";
                else
                {
                    Say($"Alarm {(Config.AlarmEnabled ? "on" : "off")}, {Config.AlarmLeadMinutes} min before. Use: /ofish alarm on | off | test");
                    return;
                }

                break;
            case "probe":
                Probe();
                return;
            case "config":
            case "settings":
                configWindow.Toggle();
                return;
            default:
                Say("/ofish (voyage list) | mode boat|always|every [minutes]|off | lock | unlock | short | full | alarm [on|off|test] | probe | config");
                return;
        }

        Config.Normalize();
        SaveConfiguration();
        Say(StatusLine());
    }

    private void SetMode(string value)
    {
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (words.FirstOrDefault())
        {
            case "boat":
                Config.Mode = DisplayMode.BoatOnly;
                break;
            case "always":
                Config.Mode = DisplayMode.Always;
                break;
            case "every":
                Config.Mode = DisplayMode.EveryNMinutes;
                if (words.Length > 1 && int.TryParse(words[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 60)
                    Config.IntervalMinutes = n;
                break;
            case "off":
                Config.Mode = DisplayMode.Off;
                break;
            default:
                Say("Use: /ofish mode boat | always | every [5|10|15|20|30|60] | off");
                return;
        }

        Config.Normalize();
        SaveConfiguration();
        Say(StatusLine());
    }

    internal string StatusLine()
    {
        var mode = Config.Mode switch
        {
            DisplayMode.Off => "off",
            DisplayMode.Always => "always on screen",
            DisplayMode.EveryNMinutes => $"every {Config.IntervalMinutes} min for {Config.ShowSeconds} s",
            _ => "on the boat only",
        };
        return $"Display {mode}; overlay {(Config.Locked ? "locked" : "unlocked")}, {Config.Detail.ToString().ToLowerInvariant()}; alarm {(Config.AlarmEnabled ? "on" : "off")}.";
    }

    private void Probe()
    {
        try
        {
            var line = Reader.Probe(Data);
            log.Information("[OceanFishing] probe " + line);
            Say("probe: " + line);
        }
        catch (Exception ex)
        {
            log.Error(ex, "[OceanFishing] probe failed");
            Say("probe failed; the reason is in /xllog.");
        }
    }

    private void Say(string message)
    {
        log.Information("[OceanFishing] " + message);
        try
        {
            chatGui.Print("[Ocean Fishing] " + message);
        }
        catch (Exception ex)
        {
            log.Error(ex, "[OceanFishing] could not print to chat");
        }
    }

    // ---- IKosApp ----

    void IKosApp.ToggleMain() => mainWindow.Toggle();

    public bool MainOpen => mainWindow.IsOpen;

    /// <summary>Drawn inside KosHome's window, not by this app's WindowSystem.</summary>
    public IReadOnlyList<IWindow> Windows => windowSystem.Windows;

    public void OpenSettings() => configWindow.Toggle();

    public void Dispose()
    {
        framework.Update -= OnFrameworkUpdate;
        commandManager.RemoveHandler(CommandName);
        windowSystem.RemoveAllWindows();
        overlay.Dispose();
    }
}
