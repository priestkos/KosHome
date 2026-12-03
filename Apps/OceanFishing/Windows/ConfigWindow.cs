using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using KosHome.Apps.OceanFishing.Core;

namespace KosHome.Apps.OceanFishing.Windows;

/// <summary>All settings. Nothing here touches the game; it edits the config and saves.</summary>
public sealed class ConfigWindow : Window
{
    private static readonly Vector4 TextDim = new(0.62f, 0.66f, 0.78f, 1f);
    private static readonly Vector4 Accent = new(0.36f, 0.78f, 0.95f, 1f);
    private static readonly Vector4 Gold = new(0.98f, 0.80f, 0.28f, 1f);

    private static readonly string[] ModeNames =
    [
        "Off",
        "On the boat only",
        "Always on screen (next-voyage card off the boat)",
        "Every N minutes (card pops up on the clock)",
    ];

    private static readonly string[] FilterNames = ["Never", "Every departure", "Only routes worth boarding", "Only the routes ticked below"];

    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin)
        : base("Ocean Fishing \u2014 Settings###OceanFishingConfig")
    {
        this.plugin = plugin;
        Flags = ImGuiWindowFlags.None;
        Size = new Vector2(460, 680); // WindowHost applies GlobalScale
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12, 12) * ImGuiHelpers.GlobalScale);
        var c = plugin.Config;
        var changed = false;

        if (plugin.DistantSeasLoaded)
            Note("DistantSeas is loaded too: on the boat you will see two overlays. They do not conflict.", Gold);

        Section("When it shows");
        var mode = (int)c.Mode;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##of_mode", ref mode, ModeNames))
        {
            c.Mode = (DisplayMode)mode;
            changed = true;
        }

        Note("On the boat every choice except Off shows the fishing overlay.", TextDim);
        if (c.Mode == DisplayMode.EveryNMinutes)
        {
            var idx = Array.IndexOf(DisplayRules.Intervals, c.IntervalMinutes);
            var labels = DisplayRules.Intervals.Select(i => $"every {i} minutes").ToArray();
            ImGui.SetNextItemWidth(-1);
            if (ImGui.Combo("##of_interval", ref idx, labels))
            {
                c.IntervalMinutes = DisplayRules.Intervals[Math.Clamp(idx, 0, labels.Length - 1)];
                changed = true;
            }

            changed |= SliderInt("Seconds on screen", c.ShowSeconds, 5, 120, v => c.ShowSeconds = v);
            Note("It also stays up for the whole 15-minute boarding window.", TextDim);
        }

        changed |= Checkbox("Hide the card in combat and duties", c.HideInCombatAndDuties, v => c.HideInCombatAndDuties = v,
            "Off the boat only. Cutscenes and a hidden game UI always hide everything.");

        ImGui.Spacing();
        Section("Overlay");
        var detail = (int)c.Detail;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##of_detail", ref detail, ["Short: timers, points, stop, bait, missions", "Full: plus the fish list"]))
        {
            c.Detail = (OverlayDetail)detail;
            changed = true;
        }

        changed |= Checkbox("Locked", c.Locked, v => c.Locked = v, "Locked: docked to the right edge, clicks pass through, the tab follows the spectral current. Unlocked: drag it and pick tabs.");
        changed |= SliderFloat("Background opacity", c.Opacity, 0f, 1f, v => c.Opacity = v);
        if (ImGui.Button("Dock to the right edge"))
        {
            c.RightGap = OverlayLayout.DefaultRightGap;
            c.TopFraction = OverlayLayout.DefaultTopFraction;
            changed = true;
        }

        changed |= Checkbox("Show the next stop while sailing", c.PreviewNextStop, v => c.PreviewNextStop = v, "Between stops, list the next stop's fish. Not checked in game yet.");
        changed |= Checkbox("Mark fish missing from your fish guide", c.MarkNeededFish, v => c.MarkNeededFish = v, "Adds \"new\" to fish your fish guide does not have. Read from your caught-fish log; not checked in game yet.");
        changed |= Checkbox("Intuition chain progress (experimental)", c.ShowChainProgress, v => c.ShowChainProgress = v, "Shows 2/3 next to an intuition need, from the voyage's catch table. Whose catches it counts is not verified.");

        var preview = (int)plugin.Overlay.Preview;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##of_preview", ref preview, ["No preview", "Preview the card", "Preview the boat overlay (sample)"]))
            plugin.Overlay.Preview = (Overlay.PreviewKind)preview;
        Note("Preview places it outside the boat. Not saved.", TextDim);

        ImGui.Spacing();
        Section("Departure alarm");
        changed |= Checkbox("Alarm", c.AlarmEnabled, v => c.AlarmEnabled = v, "Rings once per departure, before boarding opens (boarding stays open 15 minutes).");
        changed |= SliderInt("Minutes before", c.AlarmLeadMinutes, 1, 30, v => c.AlarmLeadMinutes = v);
        changed |= FilterCombo("Indigo", c.AlarmIndigo, v => c.AlarmIndigo = v);
        changed |= FilterCombo("Ruby", c.AlarmRuby, v => c.AlarmRuby = v);
        if (c.AlarmIndigo == AlarmFilter.Picked || c.AlarmRuby == AlarmFilter.Picked)
            changed |= RoutePicker(c);
        changed |= Checkbox("Chat line", c.AlarmChat, v => c.AlarmChat = v, null);
        changed |= Checkbox("Screen toast", c.AlarmToast, v => c.AlarmToast = v, null);
        changed |= Checkbox("Sound", c.AlarmSound, v => c.AlarmSound = v, "One of the game's chat sound effects.");
        if (c.AlarmSound)
            changed |= SliderInt("Sound effect", c.AlarmSoundEffect, 1, 16, v => c.AlarmSoundEffect = v);
        if (ImGui.Button("Test alarm"))
            plugin.Notify("Test: this is how the departure alarm looks.");

        if (changed)
        {
            c.Normalize();
            plugin.SaveConfiguration();
        }

        ImGui.Spacing();
        ImGui.Separator();
        if (plugin.ScheduleCheck is { } warn)
            Note("Schedule check: " + warn + ".", Gold);
        Note("/ofish mode | lock | unlock | short | full | alarm | probe.  Ocean Fishing reads the game and hooks nothing; it never switches bait or acts for you.", TextDim);
        var version = typeof(Plugin).Assembly.GetName().Version;
        Note($"KosHome {version}", TextDim);
    }

    private bool RoutePicker(Configuration c)
    {
        var changed = false;
        foreach (var route in plugin.Data.Routes.Values.OrderBy(r => r.Family).ThenBy(r => r.Id))
        {
            var path = string.Join(" \u2192 ", route.Stops.Select(s => $"{(plugin.Data.IkdSpots.TryGetValue(s.IkdSpot, out var spot) ? plugin.Names.Place(spot.PlaceName) : "?")} {Text.Time(s.Time)[0]}"));
            var on = c.AlarmRoutes.Contains(route.Id);
            if (ImGui.Checkbox($"{(route.Family == RouteFamily.Indigo ? "Indigo" : "Ruby")}: {path}##of_r{route.Id}", ref on))
            {
                if (on) c.AlarmRoutes.Add(route.Id);
                else c.AlarmRoutes.Remove(route.Id);
                changed = true;
            }
        }

        return changed;
    }

    private static bool FilterCombo(string ship, AlarmFilter value, Action<AlarmFilter> set)
    {
        var i = (int)value;
        ImGui.SetNextItemWidth(-90 * ImGuiHelpers.GlobalScale);
        if (!ImGui.Combo(ship + "##of_f" + ship, ref i, FilterNames))
            return false;
        set((AlarmFilter)i);
        return true;
    }

    private static bool Checkbox(string label, bool value, Action<bool> set, string? tooltip)
    {
        var local = value;
        if (ImGui.Checkbox(label, ref local))
            set(local);
        if (tooltip is not null && ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
        return value != local;
    }

    private static bool SliderFloat(string label, float value, float min, float max, Action<float> set)
    {
        var local = value;
        ImGui.SetNextItemWidth(-140 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderFloat(label, ref local, min, max, "%.2f"))
            set(local);
        return Math.Abs(value - local) > float.Epsilon;
    }

    private static bool SliderInt(string label, int value, int min, int max, Action<int> set)
    {
        var local = value;
        ImGui.SetNextItemWidth(-140 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt(label, ref local, min, max))
            set(local);
        return value != local;
    }

    private static void Section(string title)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Accent))
            ImGui.TextUnformatted(title);
    }

    private static void Note(string text, Vector4 colour)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, colour))
            ImGui.TextWrapped(text);
    }
}
