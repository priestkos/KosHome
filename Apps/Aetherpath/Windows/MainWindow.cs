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
        var request = this.BuildRequest();

        var key = string.Create(
            CultureInfo.InvariantCulture,
            $"{model.RefreshCount}|{Plugin.GameData.ExitsReady}|{request.CurrentTerritoryId}|{this.selectedAetheryteId}|{this.selectedTerritoryId}|{config.AetheryteTickets}|{config.AutoReadSlots}|{slots.IsLive}|{slots.FreeDestinationId}|{slots.HomePointId}|{string.Join(',', slots.Favored)}|{config.MaxRoutesShown}|{config.HideTravelAbove999}|{config.IncludeWalkInDestinations}|{config.CompactNumbers}|{config.ConsiderMultiLeg}{config.ConsiderReturn}{config.ConsiderTickets}{config.ConsiderEstates}{config.ConsiderFreeSlot}{config.ConsiderFavoredSlots}{config.ConsiderDirect}");

        if (key != this.cacheKey)
        {
            this.cacheKey = key;
            this.cachedSlots = slots;
            this.cachedPlan = this.plugin.Planner.Plan(config, model, slots, request);
            this.cachedAdvice = SlotOptimizer.Analyse(model, slots, config, request);
        }

        this.DrawHeader(model, slots, config);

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
        }
    }

    private PlanRequest BuildRequest() => new()
    {
        AetheryteId = this.selectedAetheryteId,
        TerritoryId = this.selectedTerritoryId,
        Label = this.selectedLabel,
        CurrentTerritoryId = Plugin.ClientState.TerritoryType,
    };

    private void DrawHeader(CostModel model, SlotState slots, Configuration config)
    {
        var where = Plugin.ClientState.TerritoryType != 0
            ? Plugin.GameData.TerritoryName(Plugin.ClientState.TerritoryType)
            : "unknown";

        ImGui.TextColored(Accent, "AETHER");
        ImGui.SameLine(0, 0);
        ImGui.TextColored(Gold, "PATH");

        ImGui.SameLine();
        ImGui.TextColored(Muted, $"| you are in {where}");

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
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ap_search", "Search aetheryte or zone...", ref this.search, 128);

        ImGui.Checkbox("Zones##ap_zones", ref this.showZones);
        ImGui.SameLine();
        if (ImGui.SmallButton("Clear##ap_clear"))
        {
            this.selectedAetheryteId = null;
            this.selectedTerritoryId = null;
            this.selectedLabel = string.Empty;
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
                    var selected = this.selectedTerritoryId == zone.TerritoryId;

                    ImGui.PushStyleColor(ImGuiCol.Text, selected ? Gold : Muted);
                    if (ImGui.Selectable(label, selected))
                    {
                        this.selectedTerritoryId = zone.TerritoryId;
                        this.selectedAetheryteId = null;
                        this.selectedLabel = zone.Label;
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
            var selected = this.selectedAetheryteId == entry.AetheryteId;
            var tag = entry.KindTag.Length > 0 ? $"  [{entry.KindTag}]" : string.Empty;

            var color = selected ? Gold : entry.KindTag.Length > 0 ? Good : (Vector4?)null;
            PushText(color);
            if (ImGui.Selectable($"{entry.Label}{tag}##ae{entry.AetheryteId}_{entry.SubIndex}", selected))
            {
                this.selectedAetheryteId = entry.AetheryteId;
                this.selectedTerritoryId = null;
                this.selectedLabel = entry.Label;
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
            ImGui.TextWrapped("Aetherpath prices every way to get there: the plain teleport, your free and favored destinations, aetheryte tickets, Return, estate teleports, and teleporting to a cheaper aetheryte next door and walking in.");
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

        if (plan.Count == 0)
        {
            ImGui.TextColored(Bad, "Nothing to price: you have no attuned aetheryte in that zone or next to it.");
        }
        else if (ImGui.BeginTable("ap_routes", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Route", ImGuiTableColumnFlags.WidthStretch, 0.42f);
            ImGui.TableSetupColumn("Gil", ImGuiTableColumnFlags.WidthFixed, 70f * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Saves", ImGuiTableColumnFlags.WidthFixed, 80f * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("What it needs", ImGuiTableColumnFlags.WidthStretch, 0.40f);

            ImGui.TableHeadersRow();

            var best = SlotLogic.CheapestNow(plan);

            foreach (var option in plan)
            {
                ImGui.TableNextRow();

                ImGui.TableSetColumnIndex(0);
                var isBest = option.IsRouteNow && option.GilCost == best;
                var routeColor = !option.Feasible || option.IsAdvice ? Muted : isBest ? Good : (Vector4?)null;
                PushText(routeColor);
                ImGui.TextUnformatted(option.ModeLabel + (isBest ? "  ★ cheapest" : string.Empty));
                PopText(routeColor);
                var showTooltip = ImGui.IsItemHovered();

                if (option.SelectionLabel.Length > 0 && option.Mode is not (TravelMode.Direct or TravelMode.AlreadyHere))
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

                ImGui.TableSetColumnIndex(1);
                ImGui.PushStyleColor(ImGuiCol.Text, option.IsAdvice || !option.Feasible ? Muted : option.GilCost == 0 ? Good : Gold);
                ImGui.TextUnformatted(option.GilCost == 0 ? "0 (free)" : FormatGil(config, option.GilCost));
                ImGui.PopStyleColor();
                if (!option.CostIsExact)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Muted, "~");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Estimate, not read from the game: favored prices can be 1 gil off, and an unknown full price uses your dearest destination as a stand-in.");
                }

                if (option.IsAdvice)
                    ImGui.TextColored(Muted, "later trips");

                if (option.ConsumesTicket)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Muted, "+1 ticket");
                }

                ImGui.TableSetColumnIndex(2);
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

                ImGui.TableSetColumnIndex(3);
                ImGui.TextWrapped(option.Requirement.Length > 0 ? option.Requirement : "-");
                if (option.IsPartialLeg)
                {
                    ImGui.TextColored(Muted, "first leg only");
                }
            }

            ImGui.EndTable();
        }

        ImGuiHelpers.ScaledDummy(8f);
        this.DrawSlotAdvice(advice, model, slots, config);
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