using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using KosHome.Apps.Aetherpath.Core;

namespace KosHome.Apps.Aetherpath.Windows;

public sealed class ConfigWindow : Window, IDisposable
{
    private static readonly Vector4 Muted = new(0.65f, 0.65f, 0.70f, 1f);

    private readonly Plugin plugin;

    private string pickerFilter = string.Empty;

    public ConfigWindow(Plugin plugin)
        : base("Aetherpath settings###AetherpathConfigWindow")
    {
        this.plugin = plugin;
        this.Size = new Vector2(520, 560);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose()
    {
    }

    public override void Draw()
    {
        var config = this.plugin.Configuration;

        if (ImGui.CollapsingHeader("My free and favored destinations", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.TextWrapped("Aetherpath reads your free destination, favored destinations and home point from the game. Pick others here to price a what-if setup - nothing here is written back to the game.");
            ImGuiHelpers.ScaledDummy(4f);

            var auto = config.AutoReadSlots;
            if (ImGui.Checkbox("Read them from the game##ap_auto", ref auto))
            {
                config.AutoReadSlots = auto;
                config.Save();
            }

            ImGui.TextColored(Muted, auto
                ? "A pick below replaces what the game reports; (game) keeps the game's value."
                : "Reading from the game is off: only your picks below count.");
            ImGuiHelpers.ScaledDummy(4f);

            var free = config.OverrideFreeDestination;
            if (this.AetherytePicker("Free destination", "ap_free_override", ref free))
            {
                config.OverrideFreeDestination = free;
                config.Save();
            }

            var home = config.OverrideHomePoint;
            if (this.AetherytePicker("Home point (Return)", "ap_home_override", ref home))
            {
                config.OverrideHomePoint = home;
                config.Save();
            }

            ImGui.TextUnformatted("Favored destinations");
            ImGui.SameLine();
            ImGui.TextColored(Muted, "(the 4th needs the Companion app unlock)");
            for (var i = 0; i < SlotState.FavoredSlotCount; i++)
            {
                while (config.OverrideFavored.Count <= i)
                    config.OverrideFavored.Add(0);

                var value = config.OverrideFavored[i];
                if (this.AetherytePicker($"Favored {i + 1}", $"ap_fav_override{i}", ref value))
                {
                    config.OverrideFavored[i] = value;
                    config.Save();
                }
            }
        }

        if (ImGui.CollapsingHeader("Travel options to price", ImGuiTreeNodeFlags.DefaultOpen))
        {
            Check("Plain teleport", config.ConsiderDirect, v => config.ConsiderDirect = v);
            Check("Making it your free destination", config.ConsiderFreeSlot, v => config.ConsiderFreeSlot = v);
            Check("Making it a favored destination", config.ConsiderFavoredSlots, v => config.ConsiderFavoredSlots = v);
            Check("Return to home point", config.ConsiderReturn, v => config.ConsiderReturn = v);
            Check("Aetheryte tickets", config.ConsiderTickets, v => config.ConsiderTickets = v);
            Check("Estate / apartment teleports", config.ConsiderEstates, v => config.ConsiderEstates = v);
            Check("Teleport to the zone next door, then walk in", config.ConsiderMultiLeg, v => config.ConsiderMultiLeg = v);

            ImGuiHelpers.ScaledDummy(4f);
            Check("Count aetheryte tickets in my bags", config.ReadTicketsFromBags, v => config.ReadTicketsFromBags = v);
            if (config.ReadTicketsFromBags)
            {
                ImGui.TextColored(Muted, "Read-only: Aetherpath counts them, it never uses one.");
            }
            else
            {
                ImGui.TextUnformatted("Aetheryte tickets you carry");
                var tickets = config.AetheryteTickets;
                ImGui.SetNextItemWidth(140 * ImGuiHelpers.GlobalScale);
                if (ImGui.InputInt("##ap_tickets", ref tickets))
                {
                    config.AetheryteTickets = Math.Max(0, tickets);
                    config.Save();
                }
            }

            Check("Mark routes that cost more gil than I carry", config.CheckGil, v => config.CheckGil = v);
        }

        if (ImGui.CollapsingHeader("Display"))
        {
            Check("Show diagnostics counters", config.ShowDiagnostics, v => config.ShowDiagnostics = v);
            Check("Hide routes costing 1000 gil or more", config.HideTravelAbove999, v => config.HideTravelAbove999 = v);
            Check("Also list zones you reach on foot (not attuned there, or city districts)", config.IncludeWalkInDestinations, v => config.IncludeWalkInDestinations = v);
            Check("Thousands separators (1,234)", config.CompactNumbers, v => config.CompactNumbers = v);

            ImGui.TextUnformatted("Routes shown");
            var max = config.MaxRoutesShown;
            ImGui.SetNextItemWidth(140 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderInt("##ap_max", ref max, 3, 20))
            {
                config.MaxRoutesShown = max;
                config.Save();
            }

            ImGuiHelpers.ScaledDummy(4f);
            ImGui.TextColored(Muted, "Route table: drag a column edge to resize it, drag a header to move it, click Gil, Time or Saves to sort (a third click goes back to Aetherpath's order), right-click a header to hide or show columns.");
            if (ImGui.Button("Reset route table columns##ap_cols"))
            {
                config.RouteTableLayout++;
                config.Save();
            }
        }

        ImGuiHelpers.ScaledDummy(6f);
        ImGui.Separator();
        ImGui.TextWrapped("Read-only by design: Aetherpath never teleports, never spends a ticket and never writes to game memory. It reads the teleport window the game already built for you, your gil and tickets, your map flag and the teleport discounts on your status effects (Reduced Rates).");
        ImGui.TextWrapped($"Config v{config.Version} · live teleport entries: {this.plugin.CostModel.Entries.Count}");
    }

    /// <summary>
    /// A searchable aetheryte list instead of a raw id box. 0 means "no pick": the game's own
    /// value is used (or none, with auto-read off).
    /// </summary>
    private bool AetherytePicker(string label, string id, ref uint value)
    {
        var current = value;
        var none = this.plugin.Configuration.AutoReadSlots ? "(game)" : "(none)";
        var preview = current == 0
            ? none
            : Plugin.GameData.Get(current)?.Label ?? $"aetheryte {current}";

        ImGui.TextUnformatted(label);
        ImGui.SameLine(150 * ImGuiHelpers.GlobalScale);
        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);

        var changed = false;
        using var combo = ImRaii.Combo($"##{id}", preview, ImGuiComboFlags.HeightLarge);
        if (!combo.Success)
            return false;

        if (ImGui.IsWindowAppearing())
        {
            this.pickerFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint($"##{id}_filter", "Search...", ref this.pickerFilter, 64);

        if (ImGui.Selectable(none, current == 0))
        {
            value = 0;
            changed = true;
        }

        var filter = this.pickerFilter.Trim();
        foreach (var a in Plugin.GameData.AllAetherytes
                     .Where(a => a.IsAetheryte && !a.Invisible && a.TerritoryId != 0)
                     .Where(a => filter.Length == 0 || a.Label.Contains(filter, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(a => a.Label, StringComparer.OrdinalIgnoreCase))
        {
            if (ImGui.Selectable($"{a.Label}##{id}_{a.Id}", a.Id == current))
            {
                value = a.Id;
                changed = true;
            }
        }

        return changed;
    }

    private void Check(string label, bool current, Action<bool> apply)
    {
        var value = current;
        if (ImGui.Checkbox($"{label}##ap_opt_{label}", ref value))
        {
            apply(value);
            this.plugin.Configuration.Save();
        }
    }
}