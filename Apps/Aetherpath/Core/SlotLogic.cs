using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.Aetherpath.Core;

/// <summary>
/// Pure slot-merge, pricing, walk-link and ranking helpers with no Dalamud / Lumina dependency
/// (only Models.cs), so <c>tests/Aetherpath/logiccheck</c> can exercise them without the game SDK.
/// </summary>
public static class SlotLogic
{
    public const int FavoredSlotCount = 4;

    /// <summary>Pad/truncate a favored id list without dropping zeros (index-preserving).</summary>
    public static List<uint> NormalizeFavoredSlots(IEnumerable<uint>? favoredIds, int slotCount = FavoredSlotCount)
    {
        var result = new List<uint>(slotCount);
        if (favoredIds != null)
        {
            foreach (var id in favoredIds)
            {
                if (result.Count >= slotCount)
                    break;
                result.Add(id);
            }
        }

        while (result.Count < slotCount)
            result.Add(0);

        return result;
    }

    /// <summary>Fill empty manual favored slots from the live list by index.</summary>
    public static void MergeFavoredGaps(IList<uint> manual, IReadOnlyList<uint> live, int slotCount = FavoredSlotCount)
    {
        for (var i = 0; i < slotCount; i++)
        {
            if (manual[i] == 0 && i < live.Count && live[i] != 0)
                manual[i] = live[i];
        }
    }

    public static bool SlotSetsMatch(
        uint? freeA,
        uint? homeA,
        IReadOnlyList<uint> favoredA,
        uint? freeB,
        uint? homeB,
        IReadOnlyList<uint> favoredB)
    {
        if (freeA != freeB || homeA != homeB)
            return false;

        return favoredA.OrderBy(id => id).SequenceEqual(favoredB.OrderBy(id => id));
    }

    /// <summary>
    /// Merge manual overrides onto a live slot snapshot. Returns free, home, favored, and whether
    /// the result still matches live prices (IsLive).
    /// </summary>
    public static (uint? Free, uint? Home, List<uint> Favored, bool IsLive) ResolveOverrides(
        bool autoRead,
        uint overrideFree,
        uint overrideHome,
        IReadOnlyList<uint> overrideFavored,
        uint? liveFree,
        uint? liveHome,
        IReadOnlyList<uint> liveFavored)
    {
        var hasOverride = overrideFree != 0
                          || overrideHome != 0
                          || overrideFavored.Any(id => id != 0);

        var liveFav = NormalizeFavoredSlots(liveFavored);
        var liveFreeId = NullIfZero(liveFree);
        var liveHomeId = NullIfZero(liveHome);

        if (autoRead && !hasOverride)
            return (liveFreeId, liveHomeId, liveFav, true);

        var free = overrideFree == 0 ? null : (uint?)overrideFree;
        var home = overrideHome == 0 ? null : (uint?)overrideHome;
        var favored = NormalizeFavoredSlots(overrideFavored);

        if (autoRead)
        {
            free ??= liveFreeId;
            home ??= liveHomeId;
            MergeFavoredGaps(favored, liveFav);

            if (SlotSetsMatch(free, home, favored, liveFreeId, liveHomeId, liveFav))
                return (liveFreeId, liveHomeId, liveFav, true);
        }

        return (free, home, favored, false);
    }

    /// <summary>
    /// Price a destination under a given slot configuration. Projected favored prices are never
    /// flagged exact (game rounding on the 50% discount is undocumented).
    /// </summary>
    public static (uint Cost, bool Exact, long? Baseline) PriceFor(
        uint liveCost,
        long? baseCost,
        bool isLive,
        bool isFree,
        bool isFavored,
        bool baseIsExact,
        uint unknownEstimate,
        long? exactFavoredCost = null)
    {
        if (isLive)
            return (liveCost, baseCost != null || liveCost == 0, baseCost);

        var baseline = baseCost;
        if (isFree)
            return (0, true, baseline);

        // No base means the game reports this as its free destination (live 0); off that slot the
        // fee is unknown. There is no fee cap to fall back on (Endwalker removed the 999 gil cap),
        // so the caller passes an estimate - the dearest full price it can see - and it stays inexact.
        if (baseline == null)
            return (unknownEstimate, false, null);

        // With the fee formula verified against the live list, the favored price is the game's own sum.
        if (isFavored && exactFavoredCost is { } favored)
            return ((uint)favored, true, baseline);

        if (isFavored)
            return (ApplyFavoured(baseline.Value), false, baseline);

        return ((uint)baseline.Value, baseIsExact, baseline);
    }

    /// <summary>
    /// Estimate for a destination whose full price is unknown (the live free destination, moved off
    /// in a what-if): the highest full price among the destinations we could price. Never 0, so an
    /// unknown price is never ranked as free.
    /// </summary>
    public static uint UnknownCostEstimate(IEnumerable<long?> knownBaseCosts)
    {
        var max = knownBaseCosts.Where(c => c is > 0).Select(c => c!.Value).DefaultIfEmpty(1).Max();
        return (uint)System.Math.Min(max, uint.MaxValue);
    }

    /// <summary>
    /// True when you can get from one territory to the other without another teleport: the same
    /// territory, a zone exit between them (either direction), or a shared aethernet network
    /// (city districts such as Limsa's Upper and Lower Decks).
    /// </summary>
    public static bool WalkLinked(
        uint fromTerritory,
        uint toTerritory,
        System.Func<uint, uint, bool> exitBetween,
        System.Func<uint, IReadOnlyCollection<byte>> aethernetGroups)
    {
        if (fromTerritory == 0 || toTerritory == 0)
            return false;
        if (fromTerritory == toTerritory)
            return true;
        if (exitBetween(fromTerritory, toTerritory) || exitBetween(toTerritory, fromTerritory))
            return true;

        var to = aethernetGroups(toTerritory);
        return to.Count > 0 && aethernetGroups(fromTerritory).Any(g => g != 0 && to.Contains(g));
    }

    /// <summary>
    /// Main aetherytes you could teleport to and then walk (or take the aethernet) into a
    /// territory from: those in it, one zone exit away, or on the same aethernet network.
    /// Region names (PlaceNameZone: "La Noscea", "Norvrandt") are deliberately not used - they
    /// span many zones that do not touch.
    /// </summary>
    public static HashSet<uint> WalkInCandidateIds(
        uint territoryId,
        IEnumerable<(uint Id, uint TerritoryId, bool IsAetheryte, bool Invisible)> aetherytes,
        System.Func<uint, uint, bool> exitBetween,
        System.Func<uint, IReadOnlyCollection<byte>> aethernetGroups)
    {
        return aetherytes
            .Where(a => a.IsAetheryte
                        && !a.Invisible
                        && WalkLinked(a.TerritoryId, territoryId, exitBetween, aethernetGroups))
            .Select(a => a.Id)
            .ToHashSet();
    }

    /// <summary>Undo whatever discount the game already applied, to recover the full price.</summary>
    public static long? InvertBase(uint liveCost, bool favoured, bool isFree, out bool exact)
    {
        exact = true;

        if (isFree)
        {
            // The game reports 0 for the free destination; the undiscounted price is not recoverable.
            if (liveCost == 0)
            {
                exact = false;
                return null;
            }

            return liveCost;
        }

        if (!favoured)
            return liveCost;

        // Favored destinations are billed at 50% of the fee. The game's rounding is undocumented,
        // so this is an estimate: +-1 gil.
        exact = false;
        return (long)liveCost * 2;
    }

    /// <summary>
    /// Order the priced options: routes you can take now (cheapest first), then partial legs, then
    /// "make it your free / favored destination" advice, then options you cannot use (no tickets).
    /// Duplicate rows (same mode, aetheryte and price) collapse to one.
    /// </summary>
    public static List<TravelOption> Rank(IEnumerable<TravelOption> options, bool hideAbove999, int maxShown)
    {
        var ranked = options
            .GroupBy(o => (o.Mode, o.SelectionAetheryteId, o.GilCost))
            .Select(g => g.First())
            .OrderBy(o => !o.Feasible ? 3 : o.IsAdvice ? 2 : o.IsPartialLeg ? 1 : 0)
            .ThenBy(o => o.GilCost)
            .ThenBy(o => o.CostIsExact ? 0 : 1)
            .ToList();

        if (hideAbove999)
            ranked = ranked.Where(o => o.GilCost < 1000 || o.IsPartialLeg).ToList();

        return ranked.Take(System.Math.Max(1, maxShown)).ToList();
    }

    /// <summary>The price the "cheapest" star goes to: the lowest route you can take right now (advice rows never count).</summary>
    /// <summary>
    /// A stable sort for the route table: by <paramref name="key"/> up or down, rows without a key (no time,
    /// advice rows for gil) last either way, ties in the planner's own order.
    /// </summary>
    public static List<TravelOption> SortBy(IReadOnlyList<TravelOption> plan, Func<TravelOption, long?> key, bool ascending)
    {
        var keyed = plan.Select((o, i) => (Option: o, Index: i, Key: key(o))).ToList();
        var known = keyed.Where(x => x.Key != null);
        var ordered = ascending
            ? known.OrderBy(x => x.Key).ThenBy(x => x.Index)
            : known.OrderByDescending(x => x.Key).ThenBy(x => x.Index);
        return ordered.Concat(keyed.Where(x => x.Key == null)).Select(x => x.Option).ToList();
    }

    public static long? CheapestNow(IEnumerable<TravelOption> plan)
        => plan.Where(o => o.IsRouteNow).Select(o => (long?)o.GilCost).Min();

    /// <summary>The time the "quickest" mark goes to: the shortest known time among routes you can take now.</summary>
    public static int? QuickestNow(IEnumerable<TravelOption> plan)
        => plan.Where(o => o.IsRouteNow).Select(o => o.Seconds).Where(s => s != null).Min();

    /// <summary>
    /// Mark rows that cost more gil than you carry as unusable. Advice rows (later trips) are left alone; ticket
    /// rows cost 0 gil, so they never trip it. Null gil = unknown, nothing marked.
    /// </summary>
    public static void MarkUnaffordable(IEnumerable<TravelOption> options, uint? gil)
    {
        if (gil is not { } have)
            return;

        foreach (var option in options)
        {
            if (option.IsAdvice || option.GilCost <= have)
                continue;

            option.Unaffordable = true;
            option.Feasible = false;
            option.Requirement = $"costs more than your {have:N0} gil";
        }
    }

    /// <summary>Apply the game's favored-destination discount to an undiscounted price.</summary>
    public static uint ApplyFavoured(long baseCost) => (uint)(baseCost / 2);

    private static uint? NullIfZero(uint? id) => id is null or 0 ? null : id;
}
