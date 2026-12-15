using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KosHome.Apps.InventorySearchBar.Core;
using KosHome.Apps.InventorySearchBar.Windows;
using Lumina.Excel.Sheets;

namespace KosHome.Apps.InventorySearchBar;

/// <summary>
/// Inventory Search Bar: a search box on top of the open inventory window; slots that do not match go dark. Rewritten from
/// scratch after reading the plugin by Tischel (AGPL-3.0, forked by caitlyn-gg); no CriticalCommonLib. Its tab node
/// positions, offsets and brightness values are kept as plain numbers.
/// Reads the game's own sort order (ItemOrderModule); the only thing it writes is the brightness of inventory slots
/// and tabs, which it puts back as soon as the search ends or the app stops.
/// </summary>
public sealed unsafe class Plugin : IKosApp, IKosOverlay
{
    internal const string AppId = "InventorySearchBar";
    internal const string CommandName = "/isb";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IFramework framework;
    private readonly IKeyState keyState;
    private readonly IClientState clientState;
    private readonly IPluginLog log;
    private readonly Bags bags;
    private readonly Dictionary<uint, ItemFacts?> itemFacts = [];
    private readonly Lumina.Excel.ExcelSheet<Item> items;
    private readonly ActionWindow mainWindow;
    private readonly SettingsWindow settingsWindow;

    private string term = "";
    private bool barShown;
    private bool wantFocus;
    private int focusGrace; // frames left before an empty, unfocused bar may hide (focus lands a frame late)
    private bool anyOpen;
    private bool hotkeyHeld;
    private volatile bool hotkeyFired;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IGameGui gameGui,
        IKeyState keyState,
        IClientState clientState,
        IDataManager dataManager,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.framework = framework;
        this.keyState = keyState;
        this.clientState = clientState;
        this.log = log;
        items = dataManager.GetExcelSheet<Item>();

        Config = AppConfig.Load<Configuration>(pluginInterface, AppId);
        var repaired = Config.Normalize();
        if (!Config.ImportedOldSettings)
        {
            ImportOldSettings();
            repaired = true;
        }
        if (repaired)
            Save();

        bags = new Bags(gameGui, Facts);
        mainWindow = new ActionWindow("Inventory Search Bar###KosHome.InventorySearchBar", DrawMain)
        {
            Size = new Vector2(380, 300),
            SizeCondition = ImGuiCond.FirstUseEver,
        };
        settingsWindow = new SettingsWindow(this, keyState);

        framework.Update += OnFrameworkUpdate;
        commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Inventory Search Bar settings. Open an inventory and press the hotkey (Ctrl+F by default) to search it.",
        });
    }

    internal Configuration Config { get; }

    /// <summary>The windows open last frame, for the status line.</summary>
    internal List<Bags.Open> LastOpen { get; private set; } = [];

    /// <summary>True while the settings window waits for a key: the hotkey must not fire then.</summary>
    internal bool CapturingHotkey { get; set; }

    public void ToggleMain() => mainWindow.Toggle();

    public bool MainOpen => mainWindow.IsOpen;

    public void OpenSettings() => settingsWindow.IsOpen = true;

    public IReadOnlyList<IWindow> Windows => [mainWindow, settingsWindow];

    public void Dispose()
    {
        framework.Update -= OnFrameworkUpdate;
        commandManager.RemoveHandler(CommandName);
        // The game's UI is already being torn down while the framework unloads; touching it then is what crashed the old plugin.
        if (!framework.IsFrameworkUnloading)
            bags.ResetAll();
        Save();
    }

    internal void Save() => AppConfig.Save(pluginInterface, AppId, Config);

    private void OnCommand(string command, string args) => settingsWindow.Toggle();

    private void ImportOldSettings()
    {
        var path = OldSettings.PathUnder(pluginInterface.ConfigFile.DirectoryName!);
        Config.ImportedOldSettings = true;
        if (!File.Exists(path))
            return;
        try
        {
            var taken = OldSettings.Apply(File.ReadAllText(path), Config);
            log.Information("[InventorySearchBar] took {Count} settings from the old plugin's {Path} (left unchanged)", taken, path);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[InventorySearchBar] could not read the old plugin's settings at {Path}; using defaults", path);
        }
    }

    private ItemFacts? Facts(uint id)
    {
        if (itemFacts.TryGetValue(id, out var known))
            return known;
        ItemFacts? f = null;
        if (items.GetRowOrDefault(id) is { } row)
            f = new ItemFacts(
                row.Name.ExtractText(),
                row.ItemUICategory.ValueNullable?.Name.ExtractText() ?? "",
                row.ClassJobCategory.ValueNullable?.Name.ExtractText() ?? "",
                row.LevelEquip,
                !row.IsUntradable);
        itemFacts[id] = f;
        return f;
    }

    // ---- hotkey: read in Framework.Update, before the game acts on the key, so it can be kept from the game ----

    private void OnFrameworkUpdate(IFramework _)
    {
        var combo = Config.Hotkey;
        if (combo.Key == 0 || CapturingHotkey || !anyOpen || !keyState.IsVirtualKeyValid(combo.Key))
        {
            hotkeyHeld = false;
            return;
        }

        var down = keyState[combo.Key]
                   && keyState[VirtualKey.CONTROL] == combo.Ctrl
                   && keyState[VirtualKey.MENU] == combo.Alt
                   && keyState[VirtualKey.SHIFT] == combo.Shift;
        if (!down)
        {
            hotkeyHeld = false;
            return;
        }

        if (GameTextInputActive() || ImGui.GetIO().WantTextInput)
            return;

        if (!Config.HotkeyReachesGame)
            keyState[combo.Key] = false;
        if (!hotkeyHeld)
            hotkeyFired = true;
        hotkeyHeld = true;
    }

    private static bool GameTextInputActive()
    {
        var ui = UIModule.Instance();
        var atk = ui == null ? null : ui->GetRaptureAtkModule();
        return atk != null && atk->AtkModule.IsTextInputActive();
    }

    // ---- the bar ----

    public void DrawOverlay()
    {
        if (!clientState.IsLoggedIn)
        {
            bags.ResetAll();
            LastOpen = [];
            anyOpen = false;
            return;
        }

        var active = barShown || term.Length > 0;
        var query = active ? SearchQuery.Parse(term, Config.TermSeparator, Config.TagSeparator, Config.Rules()) : null;
        var open = bags.Update(query, Config.LightTabs);
        LastOpen = open;

        if (open.Count == 0)
        {
            if (anyOpen && Config.ClearOnClose)
                term = "";
            anyOpen = false;
            barShown = false;
            hotkeyFired = false;
            return;
        }

        if (!anyOpen)
        {
            anyOpen = true;
            barShown = !Config.HideUntilHotkey;
            wantFocus = barShown && Config.FocusOnOpen;
        }

        if (hotkeyFired)
        {
            hotkeyFired = false;
            barShown = true;
            wantFocus = true;
        }

        if (!barShown && term.Length == 0)
            return;

        var host = open.FirstOrDefault(o => o.Focused);
        DrawBar(host.Address != 0 ? host : open[0]);
    }

    private void DrawBar(Bags.Open host)
    {
        var unit = (AtkUnitBase*)host.Address;
        var width = Config.BarWidth;
        var x = unit->X + unit->GetScaledWidth(true) / 2f - width / 2f + Offset(host.Kind);
        var y = unit->Y + 13 * unit->Scale;
        ImGui.SetNextWindowPos(ImGuiHelpers.MainViewport.Pos + new Vector2(x, y), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, 0), ImGuiCond.Always);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vec(Config.BarBackground));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Vec(Config.BarBackground));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Vec(Config.BarBackground));
        ImGui.PushStyleColor(ImGuiCol.Text, Vec(Config.BarText));
        try
        {
            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
                                           ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove |
                                           ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing |
                                           ImGuiWindowFlags.NoDocking;
            if (ImGui.Begin("##KosHome.InventorySearchBar.Bar", flags))
            {
                if (wantFocus)
                {
                    ImGui.SetKeyboardFocusHere();
                    wantFocus = false;
                    focusGrace = 3;
                }
                else if (focusGrace > 0)
                {
                    focusGrace--;
                }
                ImGui.SetNextItemWidth(width);
                ImGui.InputTextWithHint("##isb", "Search", ref term, 100);
                var typing = ImGui.IsItemActive();
                if (Config.HideUntilHotkey && !typing && term.Length == 0 && focusGrace == 0)
                    barShown = false;
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleColor(4);
            ImGui.PopStyleVar(4);
        }
    }

    private int Offset(Bags.Kind kind) => kind switch
    {
        Bags.Kind.Inventory => Config.OffsetInventory,
        Bags.Kind.InventoryLarge => Config.OffsetInventoryLarge,
        Bags.Kind.InventoryExpansion => Config.OffsetInventoryExpansion,
        Bags.Kind.Saddlebag or Bags.Kind.Saddlebag2 => Config.OffsetSaddlebag,
        Bags.Kind.Retainer => Config.OffsetRetainer,
        Bags.Kind.RetainerLarge => Config.OffsetRetainerLarge,
        Bags.Kind.Armoury => Config.OffsetArmoury,
        _ => 0,
    };

    internal static Vector4 Vec(Rgba c) => new(c.R, c.G, c.B, c.A);

    // ---- the app's own window ----

    private void DrawMain()
    {
        ImGui.TextWrapped($"Open an inventory window and press {Config.Hotkey} to search it. Slots that don't match go dark; " +
                          "every open inventory, saddlebag, retainer and armoury window is searched at once.");
        ImGui.Spacing();

        if (!clientState.IsLoggedIn)
            ImGui.TextDisabled("Not logged in.");
        else if (LastOpen.Count == 0)
            ImGui.TextDisabled("No inventory window open.");
        else
            foreach (var o in LastOpen)
                ImGui.TextUnformatted(o.Matches < 0 ? $"{o.Label}: sorting..." :
                    term.Trim().Length < SearchQuery.MinimumLength ? $"{o.Label}{(o.Focused ? " (focused)" : "")}" :
                    $"{o.Label}{(o.Focused ? " (focused)" : "")}: {o.Matches} match{(o.Matches == 1 ? "" : "es")}");

        ImGui.Separator();
        ImGui.TextUnformatted("Search syntax");
        ImGui.BulletText("potion - names containing \"potion\" (at least 2 letters)");
        var t = Config.TagSeparator;
        ImGui.BulletText($"{Config.TypeFilter.ShortTag}{t}ingredient   {Config.JobFilter.ShortTag}{t}blm   {Config.TradableFilter.ShortTag}{t}yes");
        ImGui.BulletText($"{Config.LevelFilter.ShortTag}{t}90 (up to 90)   {Config.LevelFilter.ShortTag}{t}>=70   {Config.LevelFilter.ShortTag}{t}=100");
        ImGui.BulletText(Config.TermSeparator.Length == 0
            ? "The whole box is one search (no term separator set)."
            : $"Several terms separated by \"{Config.TermSeparator}\" must all match.");
        ImGui.Spacing();
        if (ImGui.Button("Settings"))
            OpenSettings();
    }
}
