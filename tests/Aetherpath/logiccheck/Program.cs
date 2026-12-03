// Reproducible checks for Core/SlotLogic.cs (slot overrides, pricing exactness, walk-in ids).
//
//   cd tools/logiccheck && dotnet run -c Release
//
using KosHome.Apps.Aetherpath.Core;

var failures = 0;

void Fail(string message)
{
    Console.WriteLine($"FAIL: {message}");
    failures++;
}

void Ok(string message) => Console.WriteLine($"ok: {message}");

// ---- favored override indices are preserved (not compacted) -----------------
{
    var normalized = SlotLogic.NormalizeFavoredSlots(new uint[] { 0, 123, 0, 0 });
    if (normalized is not [0, 123, 0, 0])
        Fail($"NormalizeFavoredSlots compacted zeros: [{string.Join(',', normalized)}]");
    else
        Ok("NormalizeFavoredSlots keeps slot-2 override in index 1");
}

// ---- merge fills gaps by index ---------------------------------------------
{
    var manual = SlotLogic.NormalizeFavoredSlots(new uint[] { 0, 123, 0, 0 });
    var live = SlotLogic.NormalizeFavoredSlots(new uint[] { 10, 20, 30, 40 });
    SlotLogic.MergeFavoredGaps(manual, live);
    if (manual is not [10, 123, 30, 40])
        Fail($"MergeFavoredGaps wrong: [{string.Join(',', manual)}]");
    else
        Ok("MergeFavoredGaps fills empty slots from live by index");
}

// ---- ResolveOverrides: auto-read, no override -> live ----------------------
{
    var (free, home, favored, isLive) = SlotLogic.ResolveOverrides(
        autoRead: true,
        overrideFree: 0,
        overrideHome: 0,
        overrideFavored: new uint[] { 0, 0, 0, 0 },
        liveFree: 55,
        liveHome: 77,
        liveFavored: new uint[] { 1, 2, 3, 0 });

    if (!isLive || free != 55 || home != 77 || favored is not [1, 2, 3, 0])
        Fail($"auto-read passthrough: free={free} home={home} live={isLive} fav=[{string.Join(',', favored)}]");
    else
        Ok("ResolveOverrides returns live when overrides empty");
}

// ---- ResolveOverrides: home-only override keeps free/favored from live -----
{
    var (free, home, favored, isLive) = SlotLogic.ResolveOverrides(
        autoRead: true,
        overrideFree: 0,
        overrideHome: 99,
        overrideFavored: new uint[] { 0, 0, 0, 0 },
        liveFree: 55,
        liveHome: 77,
        liveFavored: new uint[] { 1, 2, 0, 0 });

    if (isLive || free != 55 || home != 99 || favored is not [1, 2, 0, 0])
        Fail($"home override merge: free={free} home={home} live={isLive} fav=[{string.Join(',', favored)}]");
    else
        Ok("ResolveOverrides merges home override without wiping live free/favored");
}

// ---- ResolveOverrides: identical override stays live -----------------------
{
    var (free, home, favored, isLive) = SlotLogic.ResolveOverrides(
        autoRead: true,
        overrideFree: 55,
        overrideHome: 77,
        overrideFavored: new uint[] { 1, 2, 3, 0 },
        liveFree: 55,
        liveHome: 77,
        liveFavored: new uint[] { 1, 2, 3, 0 });

    if (!isLive || free != 55 || home != 77)
        Fail($"matching override should stay live: live={isLive} free={free} home={home}");
    else
        Ok("ResolveOverrides treats matching override as live");
}

// ---- PriceFor: projected favored is never exact ----------------------------
{
    var (cost, exact, baseline) = SlotLogic.PriceFor(
        liveCost: 500,
        baseCost: 1000,
        isLive: false,
        isFree: false,
        isFavored: true,
        baseIsExact: true,
        unknownEstimate: 1442);

    if (cost != 500 || exact || baseline != 1000)
        Fail($"projected favored: cost={cost} exact={exact} baseline={baseline}");
    else
        Ok("PriceFor marks projected favored prices as inexact");
}

{
    var (cost, exact, _) = SlotLogic.PriceFor(
        liveCost: 250,
        baseCost: 500,
        isLive: true,
        isFree: false,
        isFavored: true,
        baseIsExact: false,
        unknownEstimate: 1442);

    if (cost != 250 || !exact)
        Fail($"live favored should keep exact live cost: cost={cost} exact={exact}");
    else
        Ok("PriceFor keeps live costs exact");
}

// ---- PriceFor: live-free entry (no base) moved off the free slot is not 0 ---
{
    var (cost, exact, baseline) = SlotLogic.PriceFor(
        liveCost: 0,
        baseCost: null,
        isLive: false,
        isFree: false,
        isFavored: false,
        baseIsExact: false,
        unknownEstimate: 1442);

    if (cost == 0 || exact || baseline != null)
        Fail($"unpriced override entry ranked as free: cost={cost} exact={exact} baseline={baseline}");
    else
        Ok("PriceFor estimates (not 0) an old free destination in override mode");
}

// ---- PriceFor: estimated base (favored-derived) is not exact in override ----
{
    var (cost, exact, _) = SlotLogic.PriceFor(
        liveCost: 400,
        baseCost: 800,
        isLive: false,
        isFree: false,
        isFavored: false,
        baseIsExact: false,
        unknownEstimate: 1442);

    if (cost != 800 || exact)
        Fail($"estimated base reported exact: cost={cost} exact={exact}");
    else
        Ok("PriceFor keeps an estimated base inexact");
}

// ---- Walk-in candidates: same zone, a zone exit, or a shared aethernet - never region names --
{
    // 137 Eastern La Noscea, 135 Lower La Noscea (exit 135->137 only, one direction recorded),
    // 138 Western La Noscea (same "La Noscea" region, no exit to 137), 128/129 Limsa districts.
    var exits = new HashSet<(uint, uint)> { (135, 137) };
    var groups = new Dictionary<uint, IReadOnlyCollection<byte>>
    {
        [128] = new byte[] { 1 },
        [129] = new byte[] { 1 },
    };
    bool Exit(uint a, uint b) => exits.Contains((a, b));
    IReadOnlyCollection<byte> Groups(uint t) => groups.TryGetValue(t, out var g) ? g : Array.Empty<byte>();

    var aetherytes = new (uint Id, uint TerritoryId, bool IsAetheryte, bool Invisible)[]
    {
        (11, 137, true, false),  // Costa del Sol
        (12, 137, true, false),  // Wineport
        (52, 135, true, false),  // Moraby Drydocks
        (14, 138, true, false),  // Aleport - same region, not adjacent
        (8, 129, true, false),   // Limsa Lower Decks
        (90, 137, false, false), // a shard, not a main aetheryte
        (91, 135, true, true),   // invisible
    };

    var into137 = SlotLogic.WalkInCandidateIds(137, aetherytes, Exit, Groups);
    if (!into137.SetEquals(new HashSet<uint> { 11, 12, 52 }))
        Fail($"WalkInCandidateIds(137) expected {{11,12,52}}, got {{{string.Join(',', into137.OrderBy(x => x))}}}");
    else
        Ok("WalkInCandidateIds: same zone + exit (either direction), not a same-region zone with no exit");

    var into128 = SlotLogic.WalkInCandidateIds(128, aetherytes, Exit, Groups);
    if (!into128.SetEquals(new HashSet<uint> { 8 }))
        Fail($"WalkInCandidateIds(128) expected {{8}} via the aethernet, got {{{string.Join(',', into128.OrderBy(x => x))}}}");
    else
        Ok("WalkInCandidateIds reaches a shard-only city district through its aethernet network");

    if (SlotLogic.WalkLinked(138, 137, Exit, Groups) || !SlotLogic.WalkLinked(137, 135, Exit, Groups) || SlotLogic.WalkLinked(0, 0, Exit, Groups))
        Fail("WalkLinked: 138-137 must be false, 137-135 true (reverse of a recorded exit), territory 0 false");
    else
        Ok("WalkLinked uses exits in both directions and rejects unknown territory 0");
}

// ---- Unknown full price: no 999 cap, never 0 ---------------------------------
{
    var est = SlotLogic.UnknownCostEstimate(new long?[] { 120, null, 1442, 0, 870 });
    var empty = SlotLogic.UnknownCostEstimate(Array.Empty<long?>());
    if (est != 1442 || empty == 0)
        Fail($"UnknownCostEstimate: got {est} (want 1442, above the old 999 cap) and empty={empty} (want > 0)");
    else
        Ok("UnknownCostEstimate takes the dearest known full price (1442 > old 999 cap) and is never 0");

    var (cost, exact, _) = SlotLogic.PriceFor(liveCost: 0, baseCost: null, isLive: false, isFree: false, isFavored: false, baseIsExact: false, unknownEstimate: est);
    if (cost != 1442 || exact)
        Fail($"PriceFor unknown base should use the passed estimate inexactly: cost={cost} exact={exact}");
    else
        Ok("PriceFor prices an unknown full price at the passed estimate, marked inexact");
}

// ---- Ranking: 'make it free/favored' advice never wins this trip ---------------
{
    var direct = new TravelOption { Mode = TravelMode.Direct, GilCost = 640, CostIsExact = true, SelectionAetheryteId = 11 };
    var freeAdvice = new TravelOption { Mode = TravelMode.FreeSlot, GilCost = 0, CostIsExact = true, SelectionAetheryteId = 11, IsAdvice = true };
    var favAdvice = new TravelOption { Mode = TravelMode.FavoredSlot, GilCost = 320, SelectionAetheryteId = 11, IsAdvice = true };
    var walk = new TravelOption { Mode = TravelMode.WalkIn, GilCost = 410, CostIsExact = true, SelectionAetheryteId = 52 };
    var noTicket = new TravelOption { Mode = TravelMode.Ticket, GilCost = 0, CostIsExact = true, SelectionAetheryteId = 11, Feasible = false };
    var partial = new TravelOption { Mode = TravelMode.Return, GilCost = 0, CostIsExact = true, SelectionAetheryteId = 11, IsPartialLeg = true };
    var dup = new TravelOption { Mode = TravelMode.Direct, GilCost = 640, CostIsExact = true, SelectionAetheryteId = 11 };

    var ranked = SlotLogic.Rank(new[] { freeAdvice, noTicket, direct, favAdvice, partial, walk, dup }, hideAbove999: false, maxShown: 20);
    var order = string.Join(",", ranked.Select(o => o.Mode));
    var want = "WalkIn,Direct,Return,FreeSlot,FavoredSlot,Ticket";
    if (order != want)
        Fail($"Rank order: got {order}, want {want}");
    else
        Ok("Rank: routes now (cheapest first), partial leg, advice, then unusable; duplicate collapsed");

    if (SlotLogic.CheapestNow(ranked) != 410)
        Fail($"CheapestNow should ignore 0-gil advice / partial / unusable rows: got {SlotLogic.CheapestNow(ranked)}");
    else
        Ok("CheapestNow stars the 410 gil walk-in, not the 0 gil 'make it free' advice");

    var here = new TravelOption { Mode = TravelMode.AlreadyHere, GilCost = 0, CostIsExact = true };
    if (SlotLogic.Rank(new[] { direct, here }, false, 20)[0] != here || SlotLogic.CheapestNow(new[] { direct, here }) != 0)
        Fail("AlreadyHere should rank first and be the cheapest route");
    else
        Ok("AlreadyHere (0 gil, no teleport) ranks first and counts as cheapest");
}

// ---- NormalizeFavoredSlots pads null and truncates past the slot count -------
{
    var padded = SlotLogic.NormalizeFavoredSlots(null);
    var cut = SlotLogic.NormalizeFavoredSlots(new uint[] { 1, 2, 3, 4, 5 });
    if (padded is not [0, 0, 0, 0] || cut is not [1, 2, 3, 4])
        Fail($"NormalizeFavoredSlots: null=[{string.Join(',', padded)}] five=[{string.Join(',', cut)}]");
    else
        Ok("NormalizeFavoredSlots pads null to 4 zeros and drops a 5th slot");
}

// ---- ResolveOverrides: auto-read off ignores the live slots ----------------
{
    var (free, home, favored, isLive) = SlotLogic.ResolveOverrides(
        autoRead: false,
        overrideFree: 0,
        overrideHome: 0,
        overrideFavored: new uint[] { 0, 9, 0, 0 },
        liveFree: 55,
        liveHome: 77,
        liveFavored: new uint[] { 1, 2, 3, 0 });

    if (isLive || free != null || home != null || favored is not [0, 9, 0, 0])
        Fail($"auto-read off leaked live: free={free} home={home} live={isLive} fav=[{string.Join(',', favored)}]");
    else
        Ok("ResolveOverrides with auto-read off uses only the override fields");
}

// ---- ResolveOverrides: same favored set in another order is still live ------
{
    var (_, _, favored, isLive) = SlotLogic.ResolveOverrides(
        autoRead: true,
        overrideFree: 0,
        overrideHome: 0,
        overrideFavored: new uint[] { 3, 2, 1, 0 },
        liveFree: 55,
        liveHome: 77,
        liveFavored: new uint[] { 1, 2, 3, 0 });

    if (!isLive || favored is not [1, 2, 3, 0])
        Fail($"reordered favored override should match live: live={isLive} fav=[{string.Join(',', favored)}]");
    else
        Ok("ResolveOverrides matches a reordered favored override to live");
}

// ---- PriceFor: override free destination is 0 and exact, base kept ---------
{
    var (cost, exact, baseline) = SlotLogic.PriceFor(
        liveCost: 600,
        baseCost: 600,
        isLive: false,
        isFree: true,
        isFavored: true,
        baseIsExact: true,
        unknownEstimate: 1442);

    if (cost != 0 || !exact || baseline != 600)
        Fail($"override free: cost={cost} exact={exact} baseline={baseline}");
    else
        Ok("PriceFor prices an override free destination at exactly 0, free beating favored");
}

// ---- Configuration list defaults are replaced, not appended, on load --------
// Source check because Configuration.cs needs Dalamud (and Newtonsoft), which this harness avoids.
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Configuration.cs")))
        dir = dir.Parent;

    if (dir == null)
    {
        Fail("Configuration.cs not found above the harness output");
    }
    else
    {
        var lines = File.ReadAllLines(Path.Combine(dir.FullName, "Configuration.cs"));
        var unguarded = lines
            .Select((line, i) => (line, i))
            .Where(x => x.line.Contains("public List<") && x.line.Contains("= new")
                        && (x.i == 0 || !lines[x.i - 1].Contains("ObjectCreationHandling.Replace")))
            .Select(x => x.line.Trim())
            .ToList();

        if (unguarded.Count > 0)
            Fail($"list with defaults lacks ObjectCreationHandling.Replace (grows on every load): {string.Join(" | ", unguarded)}");
        else
            Ok("Configuration list defaults use ObjectCreationHandling.Replace");
    }
}

Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures == 0 ? 0 : 1;
