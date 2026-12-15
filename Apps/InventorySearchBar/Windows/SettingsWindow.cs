using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using KosHome.Apps.InventorySearchBar.Core;

namespace KosHome.Apps.InventorySearchBar.Windows;

internal sealed class SettingsWindow : Window
{
    private static readonly VirtualKey[] Modifiers =
        [VirtualKey.CONTROL, VirtualKey.LCONTROL, VirtualKey.RCONTROL, VirtualKey.MENU, VirtualKey.LMENU, VirtualKey.RMENU,
         VirtualKey.SHIFT, VirtualKey.LSHIFT, VirtualKey.RSHIFT, VirtualKey.LBUTTON, VirtualKey.RBUTTON];

    private readonly Plugin app;
    private readonly IKeyState keyState;
    private bool capturing;

    public SettingsWindow(Plugin app, IKeyState keyState) : base("Inventory Search Bar settings###KosHome.InventorySearchBar.Settings")
    {
        this.app = app;
        this.keyState = keyState;
        Size = new Vector2(420, 380);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Configuration Config => app.Config;

    public override void OnClose()
    {
        StopCapture();
        app.Save();
    }

    public override void Draw()
    {
        var changed = false;
        if (!ImGui.BeginTabBar("##isb-settings"))
            return;
        try
        {
            if (ImGui.BeginTabItem("General"))
            {
                changed |= DrawGeneral();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Look"))
            {
                changed |= DrawLook();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Filters"))
            {
                changed |= DrawFilters();
                ImGui.EndTabItem();
            }
        }
        finally
        {
            ImGui.EndTabBar();
        }

        if (changed)
        {
            Config.Normalize();
            app.Save();
        }
    }

    private bool DrawGeneral()
    {
        var changed = false;
        ImGui.TextUnformatted("Hotkey");
        ImGui.SameLine();
        if (capturing)
        {
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "press a key (Esc cancels, Backspace clears)");
            changed |= PollCapture();
        }
        else
        {
            ImGui.TextUnformatted(Config.Hotkey.ToString());
            ImGui.SameLine();
            if (ImGui.SmallButton("Change"))
            {
                capturing = true;
                app.CapturingHotkey = true;
            }
        }

        changed |= Check("Show the bar only after the hotkey", () => Config.HideUntilHotkey, v => Config.HideUntilHotkey = v,
            "Off: the bar is always on the open inventory window.");
        changed |= Check("Let the hotkey reach the game too", () => Config.HotkeyReachesGame, v => Config.HotkeyReachesGame = v,
            "Off: the game never sees the hotkey, so it cannot also trigger a game keybind.");
        changed |= Check("Focus the bar when an inventory opens", () => Config.FocusOnOpen, v => Config.FocusOnOpen = v,
            "Only matters while the bar is always shown.");
        changed |= Check("Clear the search when the inventory closes", () => Config.ClearOnClose, v => Config.ClearOnClose = v);
        changed |= Check("Light up tabs that hold matches", () => Config.LightTabs, v => Config.LightTabs = v);
        return changed;
    }

    private bool PollCapture()
    {
        if (keyState[VirtualKey.ESCAPE])
        {
            keyState[VirtualKey.ESCAPE] = false;
            StopCapture();
            return false;
        }
        if (keyState[VirtualKey.BACK])
        {
            Config.Hotkey = new KeyCombo { Key = 0, Ctrl = false };
            StopCapture();
            return true;
        }

        foreach (var key in keyState.GetValidVirtualKeys())
        {
            if (Modifiers.Contains(key) || !keyState[key])
                continue;
            Config.Hotkey = new KeyCombo
            {
                Key = (int)key,
                Ctrl = keyState[VirtualKey.CONTROL],
                Alt = keyState[VirtualKey.MENU],
                Shift = keyState[VirtualKey.SHIFT],
            };
            keyState[key] = false;
            StopCapture();
            return true;
        }
        return false;
    }

    private void StopCapture()
    {
        capturing = false;
        app.CapturingHotkey = false;
    }

    private bool DrawLook()
    {
        var changed = false;
        var width = Config.BarWidth;
        ImGui.SetNextItemWidth(160);
        if (ImGui.SliderInt("Bar width", ref width, 50, 500))
        {
            Config.BarWidth = width;
            changed = true;
        }
        changed |= Colour("Background", Config.BarBackground);
        changed |= Colour("Text", Config.BarText);

        ImGui.Spacing();
        ImGui.TextUnformatted("Bar position, pixels right of each window's centre");
        changed |= Offset("Inventory", () => Config.OffsetInventory, v => Config.OffsetInventory = v);
        changed |= Offset("Inventory (open all)", () => Config.OffsetInventoryLarge, v => Config.OffsetInventoryLarge = v);
        changed |= Offset("Inventory (all four)", () => Config.OffsetInventoryExpansion, v => Config.OffsetInventoryExpansion = v);
        changed |= Offset("Saddlebag", () => Config.OffsetSaddlebag, v => Config.OffsetSaddlebag = v);
        changed |= Offset("Retainer", () => Config.OffsetRetainer, v => Config.OffsetRetainer = v);
        changed |= Offset("Retainer (open all)", () => Config.OffsetRetainerLarge, v => Config.OffsetRetainerLarge = v);
        changed |= Offset("Armoury chest", () => Config.OffsetArmoury, v => Config.OffsetArmoury = v);
        return changed;
    }

    private bool DrawFilters()
    {
        var changed = false;
        changed |= Text("Term separator", () => Config.TermSeparator, v => Config.TermSeparator = v, 3,
            "Splits the box into several searches that must all match. Empty: the whole box is one search.");
        changed |= Text("Tag separator", () => Config.TagSeparator, v => Config.TagSeparator = v, 3,
            "Ends a filter tag, as in type:ingredient.");
        ImGui.Spacing();

        var rules = Config.Rules();
        if (!ImGui.BeginTable("##isb-filters", 5, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg))
            return changed;
        try
        {
            ImGui.TableSetupColumn("Filter");
            ImGui.TableSetupColumn("On");
            ImGui.TableSetupColumn("Tag only");
            ImGui.TableSetupColumn("Tag");
            ImGui.TableSetupColumn("Short");
            ImGui.TableHeadersRow();
            foreach (var (kind, rule) in rules)
            {
                ImGui.PushID(kind.ToString());
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Describe(kind));
                ImGui.TableNextColumn();
                var on = rule.Enabled;
                if (ImGui.Checkbox("##on", ref on)) { rule.Enabled = on; changed = true; }
                ImGui.TableNextColumn();
                var tagOnly = rule.RequireTag;
                if (ImGui.Checkbox("##tagonly", ref tagOnly)) { rule.RequireTag = tagOnly; changed = true; }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("On: this filter only runs for terms that start with its tag.");
                ImGui.TableNextColumn();
                var tag = rule.Tag;
                ImGui.SetNextItemWidth(80);
                if (ImGui.InputText("##tag", ref tag, 12)) { rule.Tag = tag.Trim(); changed = true; }
                ImGui.TableNextColumn();
                var shortTag = rule.ShortTag;
                ImGui.SetNextItemWidth(50);
                if (ImGui.InputText("##short", ref shortTag, 6)) { rule.ShortTag = shortTag.Trim(); changed = true; }
                ImGui.PopID();
            }
        }
        finally
        {
            ImGui.EndTable();
        }
        return changed;
    }

    private static string Describe(FilterKind kind) => kind switch
    {
        FilterKind.Name => "Name",
        FilterKind.Type => "Type (item category)",
        FilterKind.Job => "Job",
        FilterKind.Level => "Equip level",
        FilterKind.Tradable => "Tradable",
        _ => kind.ToString(),
    };

    private static bool Check(string label, Func<bool> get, Action<bool> set, string? tip = null)
    {
        var v = get();
        var changed = ImGui.Checkbox(label, ref v);
        if (tip is not null && ImGui.IsItemHovered())
            ImGui.SetTooltip(tip);
        if (changed)
            set(v);
        return changed;
    }

    private static bool Offset(string label, Func<int> get, Action<int> set)
    {
        var v = get();
        ImGui.SetNextItemWidth(160);
        if (!ImGui.DragInt(label, ref v, 0.5f, -500, 500))
            return false;
        set(v);
        return true;
    }

    private static bool Text(string label, Func<string> get, Action<string> set, int max, string tip)
    {
        var v = get();
        ImGui.SetNextItemWidth(40);
        var changed = ImGui.InputText(label, ref v, max);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tip);
        if (changed)
            set(v);
        return changed;
    }

    private static bool Colour(string label, Rgba c)
    {
        var v = Plugin.Vec(c);
        if (!ImGui.ColorEdit4(label, ref v, ImGuiColorEditFlags.NoInputs))
            return false;
        (c.R, c.G, c.B, c.A) = (v.X, v.Y, v.Z, v.W);
        return true;
    }
}
