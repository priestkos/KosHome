using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using KosHome.Apps.Aetherpath.Core;

namespace KosHome.Apps.Aetherpath.Windows;

public sealed class MainWindow : Window, IDisposable
{
    private static readonly Vector4 Accent = new(0.55f, 0.82f, 1.00f, 1.00f);
    private static readonly Vector4 AccentSoft = new(0.55f, 0.82f, 1.00f, 0.65f);
    private static readonly Vector4 Gold = new(0.98f, 0.85f, 0.45f, 1.00f);
    private static readonly Vector4 Good = new(0.55f, 0.90f, 0.60f, 1.00f);
    private static readonly Vector4 Bad = new(0.95f, 0.55f, 0.55f, 1.00f);
    private static readonly Vector4 Muted = new(0.65f, 0.65f, 0.70f, 1.00f);

    private readonly Plugin plugin;

    private uint? selectedAetheryteId;
    private uint? selectedTerritoryId;
    private string selectedLabel = string.Empty;

    /// <summary>True when the destination is the map flag (it follows the flag if you move it).</summary>
    private bool flagSelected;

    /// <summary>The flag as last read this frame.</summary>
    private (uint TerritoryId, uint MapId, Pos Position)? flag;

    private string search = string.Empty;
    private bool showZones = true;

    private string cacheKey = string.Empty;
    private List<TravelOption> cachedPlan = new();
    private SlotAdvice cachedAdvice = new();
    private SlotState cachedSlots = new();

    private (int RefreshCount, int ZoneCount, bool WalkIn, bool ExitsReady) zoneRowsKey = (-1, -1, false, false);
    private List<(ZoneInfo Zone, List<CostModel.Entry> Priced)> zoneRows = new();

    public MainWindow(Plugin plugin)
        : base("Aetherpath###AetherpathMainWindow", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;

        this.Size = new Vector2(860, 620);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 380),
            MaximumSize = new Vector2(4000, 4000),
        };
    }

    public void Dispose()
    {
    }

    /// <summary>Push a text colour only when we actually want one - a null keeps the theme colour.</summary>
    private static void PushText(Vector4? color)
    {
        if (color is { } c)
            ImGui.PushStyleColor(ImGuiCol.Text, c);
    }

    private static void PopText(Vector4? color)
    {
        if (color != null)
            ImGui.PopStyleColor();
    }

    public override void Draw()
    {
        var config = this.plugin.Configuration;
        Plugin.GameData.EnsureLoaded();
        var model = this.plugin.CostModel;
        model.Refresh();

        var slots = SlotState.Resolve(config, model);
        this.flag = LiveState.Flag();
        var request = this.BuildRequest(config);

        // The player position only matters to the "already here" row; 10-yalm steps keep the plan from
        // being rebuilt on every frame you move.
        var near = request.PlayerPosition is { } at ? $"{(int)(at.X / 10)},{(int)(at.Z / 10)}" : "-";
        var key = string.Create(
            CultureInfo.InvariantCulture,
            $"{model.RefreshCount}|{Plugin.GameData.ExitsReady}|{request.CurrentTerritoryId}|{this.selectedAetheryteId}|{this.selectedTerritoryId}|{this.flagSelected}|{request.FlagPosition}|{request.Gil}|{request.Tickets}|{request.TicketsFromBags}|{near}|{config.AutoReadSlots}|{slots.IsLive}|{slots.FreeDestinationId}|{slots.HomePointId}|{string.Join(',', slots.Favored)}|{config.MaxRoutesShown}|{config.HideTravelAbove999}|{config.IncludeWalkInDestinations}|{config.CompactNumbers}|{config.ConsiderMultiLeg}{config.ConsiderReturn}{config.ConsiderTickets}{config.ConsiderEstates}{config.ConsiderFreeSlot}{config.ConsiderFavoredSlots}{config.ConsiderDirect}");

        if (key != this.cacheKey)
        {
            this.cacheKey = key;
            this.cachedSlots = slots;
            this.cachedPlan = this.plugin.Planner.Plan(config, model, slots, request);
            this.cachedAdvice = SlotOptimizer.Analyse(model, slots, config, request);
        }

        this.DrawHeader(model, slots, config, request);

        if (!model.HasLiveData)
        {
            ImGuiHelpers.ScaledDummy(6f);
            ImGui.TextColored(Gold, "No teleport data yet - log in to a character and attune to an aetheryte.");
            ImGui.TextColored(Muted, "Aetherpath reads the game's own teleport window, so it needs a character in the world.");
            return;
        }

        if (ImGui.BeginTable("aetherpath_layout", 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("##dest", ImGuiTableColumnFlags.WidthStretch, 0.34f);
            ImGui.TableSetupColumn("##routes", ImGuiTableColumnFlags.WidthStretch, 0.66f);

            ImGui.TableNextRow();

            ImGui.TableSetColumnIndex(0);
            this.DrawDestinationPicker(model, config);

            ImGui.TableSetColumnIndex(1);
            this.DrawRoutes(model, config, this.cachedSlots, this.cachedPlan, this.cachedAdvice);

            ImGui.EndTable();
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.Separator();
        ImGui.TextColored(Muted, "Aetherpath never teleports and never changes your settings - it only does the maths.");
        if (config.ShowDiagnostics)
        {
            ImGui.SameLine();
            ImGui.TextColored(AccentSoft, "|");
            ImGui.SameLine();
            ImGui.TextColored(Muted, $"live entries: {model.Entries.Count}, exact: {model.ExactCount}, estimated: {model.EstimatedCount}, unpriced: {model.UnknownCount}, zone links: {(Plugin.GameData.ExitsReady ? Plugin.GameData.ExitLinkCount.ToString(CultureInfo.InvariantCulture) : "loading")}");
            ImGui.TextColored(Muted, model.ExactPrices
                ? $"fee formula: matches all {model.FormulaChecked} live prices{(model.FeeMultiplier != 100 ? $" (bonus {model.FeeMultiplier}%)" : string.Empty)}; status discount: {(model.DiscountsReadable ? $"{model.DiscountPercent}%" : "unreadable")}"
                : $"fee formula: not used ({(model.FormulaChecked == 0 ? "nothing to check it against" : $"{model.FormulaMismatches} of {model.FormulaChecked} live prices differ")})");
        }
    }

    private PlanRequest BuildRequest(Configuration config)
    {
        var bagTickets = config.ReadTicketsFromBags ? LiveState.Tickets() : null;
        var flagTarget = this.flagSelected ? this.flag : null;
        if (this.flagSelected && flagTarget is { } f)
            this.selectedLabel = $"Map flag: {Plugin.GameData.FlagLabel(f.TerritoryId, f.MapId, f.Position)}";

        return new PlanRequest
        {
            AetheryteId = this.flagSelected ? null : this.selectedAetheryteId,
            TerritoryId = flagTarget?.TerritoryId ?? this.selectedTerritoryId,
            FlagPosition = flagTarget?.Position,
            Label = this.selectedLabel,
            CurrentTerritoryId = Plugin.ClientState.TerritoryType,
            PlayerPosition = LiveState.PlayerPosition(),
            Gil = config.CheckGil ? LiveState.Gil() : null,
            Tickets = bagTickets ?? config.AetheryteTickets,
            TicketsFromBags = bagTickets != null,
        };
    }

    private void DrawHeader(CostModel model, SlotState slots, Configuration config, PlanRequest request)
    {
        var where = Plugin.ClientState.TerritoryType != 0
            ? Plugin.GameData.TerritoryName(Plugin.ClientState.TerritoryType)
            : "unknown";

        ImGui.TextColored(Accent, "AETHER");
        ImGui.SameLine(0, 0);
        ImGui.TextColored(Gold, "PATH");

        ImGui.SameLine();
        ImGui.TextColored(Muted, $"| you are in {where}");

        if (request.Gil is { } gil)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, $"| {FormatGil(config, gil)} gil");
        }

        ImGui.SameLine();
        ImGui.TextColored(Muted, $"| {request.Tickets} ticket{(request.Tickets == 1 ? string.Empty : "s")}{(request.TicketsFromBags ? string.Empty : " (typed in)")}");

        this.DrawDiscountBadge(model);

        ImGui.SameLine();
        var freeLabel = slots.FreeDestinationId is { } f && model.Get(f) is { } fe ? fe.Label : "not set";
        ImGui.TextColored(Muted, $"| free destination: ");
        ImGui.SameLine(0, 0);
        ImGui.TextColored(slots.FreeDestinationId != null ? Good : Bad, freeLabel);

        var favoredLabels = slots.Favored
            .Where(id => id != 0)
            .Select(id => model.Get(id)?.Label ?? $"#{id}")
            .ToList();
        ImGui.TextColored(Muted, "favored destinations: ");
        ImGui.SameLine(0, 0);
        ImGui.TextColored(favoredLabels.Count > 0 ? AccentSoft : Bad, favoredLabels.Count > 0 ? string.Join(" · ", favoredLabels) : "none");

        if (!slots.IsLive)
        {
            ImGui.SameLine();
            ImGui.TextColored(Gold, "[what-if: using the destinations you picked in settings; prices are estimates]");
        }

        if (slots.FreeDestinationId == null)
        {
            ImGui.TextColored(Muted, "No free destination detected. If you have one (it needs a one-time password on your account), pick it in ");
            ImGui.SameLine(0, 0);
            ImGui.TextColored(AccentSoft, "/aetherpath cfg");
            ImGui.SameLine(0, 0);
            ImGui.TextColored(Muted, " to price routes around it.");
        }

        ImGui.Separator();
    }

    private void DrawDestinationPicker(CostModel model, Configuration config)
    {
        if (this.flag is { } f)
        {
            var label = $"Map flag: {Plugin.GameData.FlagLabel(f.TerritoryId, f.MapId, f.Position)}";
            PushText(this.flagSelected ? Gold : Accent);
            if (ImGui.Selectable($"{label}##ap_flag", this.flagSelected))
            {
                this.flagSelected = true;
                this.selectedAetheryteId = null;
                this.selectedTerritoryId = null;
                this.selectedLabel = label;
            }

            PopText(this.flagSelected ? Gold : Accent);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Price the trip to the flag on your map. It follows the flag if you move it.");
        }
        else
        {
            ImGui.TextColored(Muted, "No map flag set (place one on the map to price a trip to it).");
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ap_search", "Search aetheryte or zone...", ref this.search, 128);

        ImGui.Checkbox("Zones##ap_zones", ref this.showZones);
        ImGui.SameLine();
        if (ImGui.SmallButton("Clear##ap_clear"))
        {
            this.selectedAetheryteId = null;
            this.selectedTerritoryId = null;
            this.selectedLabel = string.Empty;
            this.flagSelected = false;
        }

        using var child = ImRaii.Child("ap_dest_list", new Vector2(0, 0), true);
        if (!child.Success)
            return;

        var filter = this.search.Trim();

        if (this.showZones)
        {
            if (Plugin.GameData.AllZones.Any(z => filter.Length == 0 || z.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                ImGui.TextColored(AccentSoft, "ZONES");
                foreach (var (zone, priced) in this.ZoneRows(model, config))
                {
                    if (filter.Length > 0 && !zone.Label.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var label = $"{zone.Label}##zone{zone.TerritoryId}";
                    var selected = !this.flagSelected && this.selectedTerritoryId == zone.TerritoryId;

                    ImGui.PushStyleColor(ImGuiCol.Text, selected ? Gold : Muted);
                    if (ImGui.Selectable(label, selected))
                    {
                        this.selectedTerritoryId = zone.TerritoryId;
                        this.selectedAetheryteId = null;
                        this.selectedLabel = zone.Label;
                        this.flagSelected = false;
                    }

                    ImGui.PopStyleColor();

                    ImGui.SameLine();
                    if (priced.Count == 0)
                        ImGui.TextColored(Muted, zone.HasAetheryte ? "not attuned - walk in" : "via aethernet");
                    else
                        this.DrawCostTag(config, priced.Min(e => e.LiveCost), priced.Count > 1 ? $"{priced.Count} aetherytes" : "1 aetheryte");
                }

                ImGuiHelpers.ScaledDummy(6f);
                ImGui.TextColored(AccentSoft, "AETHERYTES");
            }
        }

        foreach (var entry in model.Entries
                     .Where(e => !e.IsEstate)
                     .Where(e => filter.Length == 0 || e.Label.Contains(filter, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(e => e.Label, StringComparer.OrdinalIgnoreCase))
        {
            var selected = !this.flagSelected && this.selectedAetheryteId == entry.AetheryteId;
            var tag = entry.KindTag.Length > 0 ? $"  [{entry.KindTag}]" : string.Empty;

            var color = selected ? Gold : entry.KindTag.Length > 0 ? Good : (Vector4?)null;
            PushText(color);
            if (ImGui.Selectable($"{entry.Label}{tag}##ae{entry.AetheryteId}_{entry.SubIndex}", selected))
            {
                this.selectedAetheryteId = entry.AetheryteId;
                this.selectedTerritoryId = null;
                this.selectedLabel = entry.Label;
                this.flagSelected = false;
            }

            PopText(color);

            ImGui.SameLine();
            this.DrawCostTag(config, entry.LiveCost, entry.BaseIsExact ? string.Empty : "estimate");
        }
    }

    /// <summary>
    /// Listable zones with their priced entries. Entries only change on a model refresh, so this is
    /// rebuilt then instead of walking every zone x aetheryte each frame.
    /// </summary>
    private List<(ZoneInfo Zone, List<CostModel.Entry> Priced)> ZoneRows(CostModel model, Configuration config)
    {
        var key = (model.RefreshCount, Plugin.GameData.AllZones.Count, config.IncludeWalkInDestinations, Plugin.GameData.ExitsReady);
        if (key == this.zoneRowsKey)
            return this.zoneRows;

        this.zoneRowsKey = key;
        this.zoneRows = new List<(ZoneInfo, List<CostModel.Entry>)>();
        var attuned = model.Entries.Where(e => !e.IsEstate).Select(e => e.AetheryteId).ToHashSet();
        foreach (var zone in Plugin.GameData.AllZones.OrderBy(z => z.Label, StringComparer.OrdinalIgnoreCase))
        {
            var priced = model.Entries
                .Where(e => e.TerritoryId == zone.TerritoryId && !e.IsEstate)
                .ToList();

            if (priced.Count == 0)
            {
                if (!config.IncludeWalkInDestinations)
                    continue;

                // Only list it when an attuned aetheryte is a zone exit or an aethernet hop away.
                if (!Plugin.GameData.WalkInCandidates(zone.TerritoryId).Overlaps(attuned))
                    continue;
            }

            this.zoneRows.Add((zone, priced));
        }

        return this.zoneRows;
    }

    private void DrawCostTag(Configuration config, uint cost, string suffix)
    {
        var text = cost == 0 ? "free" : FormatGil(config, cost) + "g";
        ImGui.PushStyleColor(ImGuiCol.Text, cost == 0 ? Good : Gold);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();

        if (suffix.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, suffix);
        }
    }

    private static string FormatGil(Configuration config, long cost)
        => config.CompactNumbers ? cost.ToString("N0") : cost.ToString(CultureInfo.InvariantCulture);

    private void DrawRoutes(CostModel model, Configuration config, SlotState slots, List<TravelOption> plan, SlotAdvice advice)
    {
        if (this.selectedLabel.Length == 0)
        {
            ImGui.TextColored(Accent, "Pick a destination on the left.");
            ImGuiHelpers.ScaledDummy(4f);
            ImGui.TextWrapped("Aetherpath prices every way to get there: the plain teleport, your free and favored destinations, aetheryte tickets, Return, estate teleports, and teleporting to a cheaper aetheryte next door and walking in. Each route also shows roughly how long it takes. Pick the map flag at the top of the list to price a trip to it.");
            ImGuiHelpers.ScaledDummy(8f);
            this.DrawSlotAdvice(advice, model, slots, config);
            return;
        }

        ImGui.TextColored(Accent, this.selectedLabel);
        ImGui.SameLine();
        ImGui.TextColored(Muted, plan.Count > 0 ? $"{plan.Count} priced option(s)" : "no priced option");

        if (!slots.IsLive)
        {
            ImGui.TextColored(Gold, "What-if mode: these prices use the free and favored destinations you picked in settings, from where you stand now.");
        }

        ImGuiHelpers.ScaledDummy(4f);

        if (this.flagSelected && this.flag == null)
        {
            ImGui.TextColored(Bad, "The map flag is gone. Place a new one, or pick another destination.");
        }
        else if (plan.Count == 0)
        {
            ImGui.TextColored(Bad, "Nothing to price: you have no attuned aetheryte in that zone or next to it.");
        }
        else if (ImGui.BeginTable($"ap_routes##{config.RouteTableLayout}", 5, RouteTableFlags))
        {
            // Widths, order, hidden columns and the sort are kept by ImGui in Dalamud's UI settings file.
            ImGui.TableSetupColumn("Route", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoSort, 0.40f);
            ImGui.TableSetupColumn("Gil", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortAscending, 70f * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortAscending, 80f * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Saves", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, 70f * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("What it needs", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoSort, 0.34f);
            ImGui.TableSetupScrollFreeze(0, 1);

            ImGui.TableHeadersRow();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Drag edges to resize, drag headers to move, click Gil, Time or Saves to sort, right-click to hide or show columns.");

            var best = SlotLogic.CheapestNow(plan);
            var quickest = SlotLogic.QuickestNow(plan);

            foreach (var option in SortedRows(plan))
            {
                ImGui.TableNextRow();

                if (ImGui.TableSetColumnIndex(0))
                    this.DrawRouteCell(config, option, best, quickest);

                if (ImGui.TableSetColumnIndex(1))
                    this.DrawGilCell(config, option);

                if (ImGui.TableSetColumnIndex(2))
                    this.DrawTime(option);

                if (ImGui.TableSetColumnIndex(3))
                    DrawSavesCell(config, option);

                if (ImGui.TableSetColumnIndex(4))
                {
                    ImGui.TextWrapped(option.Requirement.Length > 0 ? option.Requirement : "-");
                    if (option.IsPartialLeg)
                        ImGui.TextColored(Muted, "first leg only");
                }
            }

            ImGui.EndTable();
        }

        ImGuiHelpers.ScaledDummy(8f);
        this.DrawSlotAdvice(advice, model, slots, config);
    }

    private const ImGuiTableFlags RouteTableFlags =
        ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp
        | ImGuiTableFlags.Resizable | ImGuiTableFlags.Reorderable | ImGuiTableFlags.Hideable
        | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate;

    /// <summary>
    /// The plan in the order the table's sort asks for (Gil, Time or Saves); unsorted = Aetherpath's own ranking.
    /// Ties keep the ranking; a route with no time sorts last either way.
    /// </summary>
    private static IEnumerable<TravelOption> SortedRows(List<TravelOption> plan)
    {
        var specs = ImGui.TableGetSortSpecs();
        if (specs.IsNull || specs.SpecsCount == 0)
            return plan;

        var spec = specs.Specs;
        var ascending = spec.SortDirection != ImGuiSortDirection.Descending;
        return spec.ColumnIndex switch
        {
            1 => SlotLogic.SortBy(plan, o => o.IsAdvice ? null : o.GilCost, ascending),
            2 => SlotLogic.SortBy(plan, o => o.Seconds, ascending),
            3 => SlotLogic.SortBy(plan, o => o.Savings, ascending),
            _ => plan,
        };
    }

    private void DrawRouteCell(Configuration config, TravelOption option, long? best, int? quickest)
    {
        var isBest = option.IsRouteNow && option.GilCost == best;
        var isQuickest = option.IsRouteNow && quickest != null && option.Seconds == quickest;
        var routeColor = option.Unaffordable ? Bad : !option.Feasible || option.IsAdvice ? Muted : isBest ? Good : (Vector4?)null;
        PushText(routeColor);
        ImGui.TextUnformatted(option.ModeLabel + (isBest ? "  ★ cheapest" : string.Empty) + (isQuickest ? "  » quickest" : string.Empty));
        PopText(routeColor);
        var showTooltip = ImGui.IsItemHovered();

        if (option.SelectionLabel.Length > 0 && option.Legs.Count < 2 && option.Mode is not (TravelMode.Direct or TravelMode.AlreadyHere))
        {
            ImGui.TextColored(Muted, $"  via {option.SelectionLabel}");
            showTooltip = showTooltip || ImGui.IsItemHovered();
        }

        if (showTooltip)
        {
            var lines = new List<string>(option.Steps);
            if (option.Note.Length > 0)
                lines.Add(option.Note);
            if (lines.Count > 0)
                ImGui.SetTooltip(string.Join("\n", lines));
        }

        // Every leg of a multi-leg journey, priced.
        for (var i = 0; i < option.Legs.Count; i++)
        {
            var leg = option.Legs[i];
            ImGui.TextColored(Muted, $"  {i + 1}. {leg.Text}: {(leg.Gil == 0 ? "0 gil" : $"{(leg.Exact ? string.Empty : "~")}{FormatGil(config, leg.Gil)} gil")}");
        }
    }

    private void DrawGilCell(Configuration config, TravelOption option)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, option.IsAdvice || !option.Feasible ? Muted : option.GilCost == 0 ? Good : Gold);
        ImGui.TextUnformatted(option.GilCost == 0 ? "0 (free)" : FormatGil(config, option.GilCost));
        ImGui.PopStyleColor();
        if (!option.CostIsExact)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, "~");
            if (ImGui.IsItemHovered() && option.Legs.Count > 1)
                ImGui.SetTooltip("Estimate: the teleport after the Return is worked out with Aetherpath's copy of the game's fee formula, which couldn't be checked against your Teleport window here (inside a house, for example).");
            else if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Estimate: Aetherpath's copy of the game's fee formula didn't match the live prices here (inside a house, for example), so favored prices can be 1 gil off and an unknown full price uses your dearest destination as a stand-in.");
        }

        if (option.IsAdvice)
            ImGui.TextColored(Muted, "later trips");

        if (option.ConsumesTicket)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, "+1 ticket");
        }

        if (option.WithoutDiscountCost is { } plain && plain > option.GilCost)
        {
            ImGui.TextColored(Muted, $"was {FormatGil(config, plain)}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Without your teleport discount (Reduced Rates) this would cost {FormatGil(config, plain)} gil. It is already taken off the price above.");
        }
    }

    private static void DrawSavesCell(Configuration config, TravelOption option)
    {
        if (option.Savings > 0)
        {
            ImGui.TextColored(option.IsAdvice ? Muted : Good, $"-{FormatGil(config, option.Savings)}");
            if (option.IsAdvice)
                ImGui.TextColored(Muted, "a trip");
        }
        else
        {
            ImGui.TextColored(Muted, option.Mode == TravelMode.AlreadyHere ? "-" : "full price");
        }
    }

    /// <summary>"| Reduced Rates -30% (13 h left)" when a discount is on, or a warning when live prices show one it can't name.</summary>
    private void DrawDiscountBadge(CostModel model)
    {
        if (model.DiscountPercent > 0)
        {
            // The pot the client uses: a non-FC discount wins outright, else the FC buffs.
            var counted = model.Discounts.Any(d => !d.IsFcBuff && d.Percent != 0)
                ? model.Discounts.Where(d => !d.IsFcBuff).ToList()
                : model.Discounts.Where(d => d.IsFcBuff).ToList();
            var names = string.Join(" + ", counted.Select(d => d.Name).Distinct());
            var left = counted.Where(d => d.SecondsLeft > 0).Select(d => d.SecondsLeft).DefaultIfEmpty(0).Min();
            ImGui.SameLine();
            ImGui.TextColored(Good, $"| {names} -{model.DiscountPercent}%{(left > 0 ? $" ({TravelTime.Format((int)left)} left)" : string.Empty)}");
            if (ImGui.IsItemHovered())
            {
                var check = model.ExactPrices
                    ? model.FeeMultiplier == TeleportFee.MultiplierFor(model.DiscountPercent)
                        ? "Your Teleport window's prices match it."
                        : $"But your Teleport window's prices fit {100 - model.FeeMultiplier}% off, and Aetherpath uses that."
                    : "Aetherpath could not check it against your Teleport window here.";
                var ignored = model.Discounts.Except(counted).ToList();
                var note = ignored.Count > 0 ? $"\n{string.Join(", ", ignored.Select(d => d.Name).Distinct())} does not stack with it: the game counts only one." : string.Empty;
                ImGui.SetTooltip($"Teleport fees are {model.DiscountPercent}% lower while this lasts. The game's own prices already include it; Aetherpath uses it too for prices it works out itself (the teleport after a Return). {check}{note}");
            }
        }
        else if (model.ExactPrices && model.FeeMultiplier < 100)
        {
            ImGui.SameLine();
            ImGui.TextColored(Gold, $"| fees -{100 - model.FeeMultiplier}%");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Your Teleport window's prices are discounted, but no discount shows on your status effects (a campaign, perhaps). Aetherpath prices with what the window shows.");
        }
    }

    /// <summary>"5 s", "3 min" plus the loading screens; unknown walks say so instead of guessing.</summary>
    private void DrawTime(TravelOption option)
    {
        if (!option.HasTime)
        {
            ImGui.TextColored(Muted, "-");
            return;
        }

        var loads = option.LoadScreens > 0 ? $"+{option.LoadScreens} load{(option.LoadScreens == 1 ? string.Empty : "s")}" : string.Empty;
        if (option.Seconds is { } seconds)
        {
            ImGui.TextUnformatted(TravelTime.Format(seconds));
        }
        else
        {
            ImGui.TextColored(Muted, option.IsPartialLeg ? $"{TravelTime.Format(option.CastSeconds)} + more" : $"{TravelTime.Format(option.CastSeconds)} + walk");
        }

        var hovered = ImGui.IsItemHovered();
        if (loads.Length > 0)
        {
            ImGui.TextColored(Muted, loads);
            hovered = hovered || ImGui.IsItemHovered();
        }

        if (hovered)
        {
            var walk = option.WalkYalms is { } yalms
                ? yalms >= 1 ? $"Walk: about {yalms:N0} yalms in a straight line, at a running pace of 6 yalms a second. Mounts and flying are quicker; hills and walls make the real path longer." : "No walk after landing."
                : option.IsPartialLeg ? "Only the first leg is timed." : "The walk could not be measured from game data (estate positions are not in it).";
            ImGui.SetTooltip($"Cast: {option.CastSeconds} s (Teleport and Return both cast in 5 s).\n{walk}\nLoading screens are not timed: they depend on your machine.");
        }
    }

    private void DrawSlotAdvice(SlotAdvice advice, CostModel model, SlotState slots, Configuration config)
    {
        if (advice.Headline.Length == 0 && advice.Lines.Count == 0)
            return;

        ImGui.PushStyleColor(ImGuiCol.Text, Accent);
        ImGui.TextUnformatted("WHERE YOUR FREE AND FAVORED DESTINATIONS SAVE THE MOST");
        ImGui.PopStyleColor();

        if (advice.Headline.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Gold);
            ImGui.TextWrapped(advice.Headline);
            ImGui.PopStyleColor();
        }

        foreach (var line in advice.Lines)
            ImGui.BulletText(line);

        if (config.ShowDiagnostics && advice.BestFreeHolders.Count > 0 && ImGui.TreeNode("What each destination saves right now##ap_slotvalue"))
        {
            if (ImGui.BeginTable("ap_slot_table", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Destination");
                ImGui.TableSetupColumn("Full price");
                ImGui.TableSetupColumn("Favored");
                ImGui.TableHeadersRow();

                foreach (var candidate in advice.BestFreeHolders)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    ImGui.TextUnformatted(candidate.Label + (candidate.IsFree ? "  [free]" : candidate.IsFavored ? "  [fav]" : string.Empty));
                    ImGui.TableSetColumnIndex(1);
                    ImGui.TextColored(Gold, FormatGil(config, candidate.BaseCost));
                    ImGui.TableSetColumnIndex(2);
                    ImGui.TextColored(Muted, FormatGil(config, SlotLogic.ApplyFavoured(candidate.BaseCost)));
                }

                ImGui.EndTable();
            }

            ImGui.TreePop();
        }
    }
}