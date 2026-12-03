using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using KosHome.Apps.OceanFishing.Core;

namespace KosHome.Apps.OceanFishing.Windows;

/// <summary>The app window: the next twelve departures of both ships with their full paths and tags. No game reads.</summary>
public sealed class MainWindow : Window
{
    private static readonly Vector4 Accent = new(0.36f, 0.78f, 0.95f, 1f);
    private static readonly Vector4 Gold = new(0.98f, 0.80f, 0.28f, 1f);
    private static readonly Vector4 TextDim = new(0.62f, 0.66f, 0.78f, 1f);

    private readonly Plugin plugin;

    public MainWindow(Plugin plugin)
        : base("Ocean Fishing###OceanFishingMain")
    {
        this.plugin = plugin;
        Flags = ImGuiWindowFlags.None;
        Size = new Vector2(560, 520); // WindowHost applies GlobalScale
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12, 12) * ImGuiHelpers.GlobalScale);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var next = plugin.Schedule.Boardable(now);

        using (ImRaii.PushColor(ImGuiCol.Text, Accent))
            ImGui.TextUnformatted("Ocean Fishing");
        using (ImRaii.PushColor(ImGuiCol.Text, TextDim))
        {
            ImGui.TextWrapped(Schedule.BoardingOpen(now)
                ? $"Boarding now, closes in {Text.Countdown((next.BoardingClosesMs - now) / 1000.0)}."
                : $"Next departure {Text.LocalClock(next.DepartureMs, TimeZoneInfo.Local)} (in {Text.Countdown((next.DepartureMs - now) / 1000.0)}), boarding for 15 minutes.");
            ImGui.TextWrapped(plugin.StatusLine());
        }

        if (plugin.ScheduleCheck is { } warn)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Gold))
                ImGui.TextWrapped("Schedule check: " + warn + ". The times below may be wrong until this app's data is regenerated.");
        }

        ImGui.Spacing();
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH;
        var height = ImGui.GetContentRegionAvail().Y - ImGui.GetFrameHeightWithSpacing() * 1.5f;
        if (ImGui.BeginTable("##of_voyages", 3, flags, new Vector2(0, Math.Max(100f, height))))
        {
            ImGui.TableSetupColumn("Boarding", ImGuiTableColumnFlags.WidthFixed, 72 * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Indigo", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Ruby", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();
            foreach (var v in plugin.Schedule.Upcoming(now, 12))
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.TextUnformatted(Text.LocalClock(v.DepartureMs, TimeZoneInfo.Local));
                ImGui.TableSetColumnIndex(1);
                Route(v.Indigo);
                ImGui.TableSetColumnIndex(2);
                Route(v.Ruby);
            }

            ImGui.EndTable();
        }

        if (ImGui.Button("Settings"))
            plugin.OpenConfig();
        ImGui.SameLine();
        if (ImGui.Button("Test alarm"))
            plugin.Notify("Test: this is how the departure alarm looks.");
    }

    private void Route(RouteDef route)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Accent))
            ImGui.TextWrapped(plugin.Names.Route(route.Id, route.NameEn));
        var path = string.Join(" \u2192 ", route.Stops.Select(s =>
            $"{(plugin.Data.IkdSpots.TryGetValue(s.IkdSpot, out var spot) ? plugin.Names.Place(spot.PlaceName) : "?")} {Text.Time(s.Time)[0]}"));
        ImGui.TextWrapped(path);
        var worth = plugin.WorthLine(plugin.TagsOf(route));
        if (worth.Length > 0)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Gold))
                ImGui.TextWrapped(worth);
        }
    }
}
