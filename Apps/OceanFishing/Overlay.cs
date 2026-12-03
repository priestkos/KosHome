using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using KosHome.Apps.OceanFishing.Core;

namespace KosHome.Apps.OceanFishing;

/// <summary>
/// The on-screen part: the next-voyage card off the boat and the fishing overlay on it, docked to the right edge.
/// KosHome calls <see cref="Draw"/> every frame from outside the tablet. Draws state the update loop already read; the
/// only game access here is name and icon lookups from the sheets.
/// </summary>
internal sealed class Overlay : IDisposable
{
    private static readonly Vector4 TextMain = new(0.95f, 0.96f, 1f, 1f);
    private static readonly Vector4 TextDim = new(0.68f, 0.73f, 0.84f, 1f);
    private static readonly Vector4 Accent = new(0.36f, 0.78f, 0.95f, 1f);
    private static readonly Vector4 Gold = new(0.98f, 0.80f, 0.28f, 1f);
    private static readonly Vector4 Spectral = new(0.78f, 0.55f, 1f, 1f);
    private static readonly Vector4 Need = new(0.55f, 0.95f, 0.55f, 1f);

    private readonly Plugin plugin;
    private Vector2 lastSize = new(300, 160);

    public Overlay(Plugin plugin) => this.plugin = plugin;

    /// <summary>Settings toggle: draw outside the boat so it can be placed. Not saved.</summary>
    public PreviewKind Preview { get; set; }

    public enum PreviewKind
    {
        None,
        Card,
        Boat,
    }

    public void Draw()
    {
        var config = plugin.Config;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var (showBoat, showCard) = DisplayRules.Decide(config.Mode, plugin.Screen, now,
            TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.UtcNow), config.IntervalMinutes, config.ShowSeconds, config.HideInCombatAndDuties);

        BoatSnapshot? boat = null;
        if (showBoat && plugin.Boat is { } live)
            boat = live;
        else if (Preview == PreviewKind.Boat)
            boat = SampleBoat();
        var card = boat is null && (showCard || Preview == PreviewKind.Card);
        if (boat is null && !card)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var width = OverlayLayout.Width(boat is not null, config.Detail, scale);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
                    | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;
        if (config.Locked)
            flags |= ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoMove;

        var viewport = ImGui.GetMainViewport();
        var (x, y) = OverlayLayout.TopLeft(viewport.Pos.X, viewport.Pos.Y, viewport.Size.X, viewport.Size.Y,
            width, lastSize.Y, config.RightGap, config.TopFraction);
        ImGui.SetNextWindowPos(new Vector2(x, y), config.Locked ? ImGuiCond.Always : ImGuiCond.Appearing);
        ImGui.SetNextWindowSize(new Vector2(width, 0), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(config.Opacity);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, config.Locked ? 0f : 1.5f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 6f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8) * scale);
        ImGui.PushStyleColor(ImGuiCol.Border, Accent);
        try
        {
            ImGui.Begin("Ocean Fishing overlay###KosOceanFishingOverlay", flags);
            try
            {
                if (boat is not null)
                    DrawBoat(boat, config, Preview == PreviewKind.Boat && plugin.Boat is null);
                else
                    DrawCard(now, Preview == PreviewKind.Card && !showCard);
                if (!config.Locked)
                    Wrapped("Unlocked: drag to move, click the tabs. /ofish lock docks it again.", Gold);
                lastSize = ImGui.GetWindowSize();
                if (!config.Locked)
                    RememberDraggedPosition(viewport, config);
            }
            finally
            {
                ImGui.End();
            }
        }
        finally
        {
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }
    }

    private void RememberDraggedPosition(ImGuiViewportPtr viewport, Configuration config)
    {
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            return; // save once, when the drag ends
        var pos = ImGui.GetWindowPos();
        var (gap, frac) = OverlayLayout.FromTopLeft(viewport.Pos.X, viewport.Pos.Y, viewport.Size.X, viewport.Size.Y, lastSize.X, pos.X, pos.Y);
        if (Math.Abs(gap - config.RightGap) < 0.5f && Math.Abs(frac - config.TopFraction) < 0.0005f)
            return;
        config.RightGap = gap;
        config.TopFraction = frac;
        plugin.SaveConfiguration();
    }

    // ---------------- off the boat: the next-voyage card ----------------

    private void DrawCard(long now, bool isPreview)
    {
        var v = plugin.Schedule.Boardable(now);
        var local = Text.LocalClock(v.DepartureMs, TimeZoneInfo.Local);
        if (Schedule.BoardingOpen(now))
        {
            ImGui.TextColored(Gold, $"Boarding now  \u00b7  closes in {Text.Countdown((v.BoardingClosesMs - now) / 1000.0)}");
        }
        else
        {
            ImGui.TextColored(TextDim, isPreview ? "NEXT VOYAGE  \u00b7  preview" : "NEXT VOYAGE");
            ImGui.TextColored(TextMain, $"{local}  \u00b7  in {Text.Countdown((v.DepartureMs - now) / 1000.0)}");
            ImGui.TextColored(TextDim, $"Boarding {local}-{Text.LocalClock(v.BoardingClosesMs, TimeZoneInfo.Local)}");
        }

        ImGui.Spacing();
        DrawShip("Indigo", v.Indigo);
        ImGui.Spacing();
        DrawShip("Ruby", v.Ruby);
    }

    private void DrawShip(string ship, RouteDef route)
    {
        ImGui.TextColored(Accent, $"{ship}  \u00b7  {plugin.Names.Route(route.Id, route.NameEn)}");
        var path = string.Join("  \u2192  ", route.Stops.Select(s => $"{StopName(s)} ({Text.Time(s.Time)})"));
        Wrapped(path, TextMain);
        var worth = plugin.WorthLine(plugin.TagsOf(route));
        Wrapped(worth.Length > 0 ? worth : "Nothing special on this route.", worth.Length > 0 ? Gold : TextDim);
    }

    private string StopName(StopDef s) =>
        plugin.Data.IkdSpots.TryGetValue(s.IkdSpot, out var spot) ? plugin.Names.Place(spot.PlaceName) : $"#{s.IkdSpot}";

    // ---------------- on the boat ----------------

    private void DrawBoat(BoatSnapshot s, Configuration config, bool isPreview)
    {
        if (!plugin.Data.Routes.TryGetValue(s.RouteId, out var route))
        {
            Wrapped($"Unknown route {s.RouteId}: this app's data predates it.", Gold);
            return;
        }

        var (index, preview) = StopChoice.Shown(s, config.PreviewNextStop);
        var stop = route.Stops[index];

        // Line 1: stop and time left there.
        var title = preview ? "Next stop" : $"Stop {index + 1}/3";
        ImGui.TextColored(TextDim, isPreview ? $"{title}  \u00b7  preview" : title);
        ImGui.SameLine();
        var left = Text.Countdown(s.TimeLeftInZone);
        ImGui.SetCursorPosX(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(left).X);
        ImGui.TextColored(TextMain, preview ? "" : left);
        ImGui.TextColored(Accent, $"{StopName(stop)}  \u00b7  {Text.Time(stop.Time)}");

        // Line 2: spectral current, points, intuition.
        // A current already running when the clock started watching has an unknown start: no made-up countdown.
        var spectral = !s.SpectralActive
            ? $"Next current {Text.Countdown(plugin.Spectral.NextLength)}"
            : plugin.Spectral.Remaining is { } rem ? $"Spectral {Text.Countdown(rem)}" : "Spectral (time unknown)";
        ImGui.TextColored(s.SpectralActive ? Spectral : TextDim, spectral);
        if (s.Points is { } pts)
        {
            ImGui.SameLine();
            ImGui.TextColored(TextMain, $"  \u00b7  {pts:N0} pts");
        }

        if (s.IntuitionSecondsLeft is { } intu)
        {
            ImGui.SameLine();
            ImGui.TextColored(Need, $"  \u00b7  Intuition {Text.Countdown(intu)}");
        }

        // Line 3: current bait.
        if (s.BaitItem is { } bait)
        {
            Icon(bait, ImGui.GetTextLineHeight());
            ImGui.SameLine();
            ImGui.TextColored(TextDim, plugin.Names.Item(bait));
        }

        // Missions.
        var missions = new List<(MissionRule Rule, int Progress)>();
        foreach (var m in s.Missions)
        {
            var done = plugin.Data.Missions.TryGetValue(m.Row, out var rule) && m.Progress >= rule.Total;
            var total = rule?.Total.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?";
            ImGui.TextColored(done ? Need : TextDim, $"{plugin.Names.Mission(m.Row)}  {m.Progress}/{total}");
            if (rule is not null)
                missions.Add((rule, m.Progress));
        }

        if (config.Detail == OverlayDetail.Short)
            return;

        ImGui.Separator();
        DrawFish(stop, s, missions, config, index);
    }

    private void DrawFish(StopDef stop, BoatSnapshot s, List<(MissionRule Rule, int Progress)> missions, Configuration config, int zone)
    {
        // Locked, the overlay is click-through, so it picks the tab itself: Spectral during a current, otherwise All.
        var tab = FishLists.DefaultTab(s.SpectralActive);
        if (!config.Locked)
        {
            if (ImGui.BeginTabBar("##of_tabs"))
            {
                foreach (var t in new[] { FishTab.Spectral, FishTab.Intuition, FishTab.Missions, FishTab.All })
                {
                    if (ImGui.BeginTabItem(TabName(t)))
                    {
                        tab = t;
                        ImGui.EndTabItem();
                    }
                }

                ImGui.EndTabBar();
            }
        }
        else
        {
            ImGui.TextColored(TextDim, TabName(tab));
        }

        var fish = FishLists.For(plugin.Data, stop, tab, s.SpectralActive, missions);
        if (fish.Count == 0)
        {
            ImGui.TextColored(TextDim, "Nothing here for this tab.");
            return;
        }

        var size = ImGui.GetTextLineHeight() * 1.6f;
        foreach (var f in fish)
            DrawFishRow(f, size, config, zone);
    }

    private static string TabName(FishTab t) => t switch
    {
        FishTab.Spectral => "Spectral",
        FishTab.Intuition => "Intuition",
        FishTab.Missions => "Voyage missions",
        _ => "All",
    };

    private void DrawFishRow(FishInfo f, float size, Configuration config, int zone)
    {
        Icon(f.Item, size);
        ImGui.SameLine();
        ImGui.BeginGroup();
        var needed = config.MarkNeededFish && plugin.Data.FishParameter.TryGetValue(f.Item, out var fp) && GameReader.InFishGuide(fp) == false;
        ImGui.TextColored(f.Stars >= 5 ? Gold : f.Spectral ? Spectral : TextMain, plugin.Names.Item(f.Item));
        ImGui.SameLine();
        ImGui.TextColored(TextDim, $"{Text.Stars(f.Stars)} {Text.Tug(f.Tug)} {Text.Hook(f.Hook)}");
        if (needed)
        {
            ImGui.SameLine();
            ImGui.TextColored(Need, "new");
        }

        var bait = f.Bites.OrderByDescending(b => b.Best).Take(2)
            .Select(b => $"{(b.Bait == 0 ? "mooch" : plugin.Names.Item(b.Bait))} {Text.Bite(b)}");
        var line = string.Join("  \u00b7  ", bait);
        if (f.MoochFrom.Count > 0)
            line = (line.Length > 0 ? line + "  \u00b7  " : "") + "mooch " + string.Join("/", f.MoochFrom.Select(plugin.Names.Item));
        line += $"  \u00b7  DH {Text.Yield(f.DoubleHookMin, f.DoubleHookMax)} TH {Text.Yield(f.TripleHookMin, f.TripleHookMax)}";
        if (f.Times != "DSN")
            line += $"  \u00b7  {Text.Times(f.Times)}";
        Wrapped(line, TextDim);

        if (f.Intuition is { } intu)
        {
            var needs = string.Join(", ", intu.Needs.Select(n =>
            {
                var got = config.ShowChainProgress ? plugin.Reader.Caught(zone, n.Item) : null;
                return got is { } c ? $"{Math.Min(c, n.Count)}/{n.Count} {plugin.Names.Item(n.Item)}" : $"{n.Count}\u00d7 {plugin.Names.Item(n.Item)}";
            }));
            Wrapped($"Intuition ({intu.Seconds}s): {needs}{(config.ShowChainProgress ? " (unverified)" : "")}", Need);
        }

        ImGui.EndGroup();
    }

    private void Icon(uint item, float size)
    {
        var icon = plugin.Names.ItemIcon(item);
        if (icon == 0)
        {
            ImGui.Dummy(new Vector2(size, size));
            return;
        }

        var wrap = plugin.Textures.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, new Vector2(size, size));
    }

    private static void Wrapped(string text, Vector4 colour)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, colour);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>Made-up boat state for placing the overlay: route 2 (Northern Strait of Merlthor), Galadion at Night,
    /// a spectral current running, one mission under way.</summary>
    private static BoatSnapshot SampleBoat() =>
        new(2, 1, VoyagePhase.Fishing, 312f, true, 2140, [new MissionProgress(7, 2)], 29714, 41f);

    public void Dispose()
    {
    }
}
