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

// ---- TeleportFee: reproduces the 34 fees the official forum listed from Costa del Sol -------
// Sheet rows below were read from the installed client (game 2026.11.25) with Lumina: TerritoryTypeTelepo
// (X, Y, Expansion, Relay) and TelepoRelay rows 0-1. Fees: forum.square-enix.com/ffxiv/threads/443522 (Endwalker).
{
    var points = new Dictionary<uint, TelepoPoint>
    {
        [137] = new(10392, 8516, 200, 0), [129] = new(9924, 8856, 200, 0), [134] = new(9974, 8632, 200, 0),
        [135] = new(10214, 8914, 200, 0), [138] = new(9824, 8384, 200, 0), [139] = new(10160, 8278, 200, 0),
        [180] = new(10294, 8126, 200, 0), [250] = new(9476, 8798, 200, 0), [132] = new(12212, 7646, 200, 0),
        [148] = new(12252, 7936, 200, 0), [152] = new(12628, 7794, 200, 0), [153] = new(12056, 8234, 200, 0),
        [154] = new(11814, 7702, 200, 0), [130] = new(11540, 9608, 200, 0), [628] = new(17734, 7326, 400, 0),
        [613] = new(17234, 6878, 400, 0), [614] = new(16430, 6918, 400, 0), [622] = new(16108, 6172, 400, 0),
        [759] = new(16316, 7248, 400, 0), [819] = new(1411, 783, 500, 1), [820] = new(670, 999, 500, 1),
        [813] = new(1248, 879, 500, 1), [814] = new(806, 896, 500, 1), [815] = new(1341, 1211, 500, 1),
        [156] = new(11376, 8388, 200, 0),
    };
    var relays = new Dictionary<byte, TelepoRelayRow>
    {
        [0] = new() { Wrap = 9250, Hops = new TelepoHop[] { new(0, 0, 0), new(156, 819, 100), new(958, 959, 300), new(156, 961, 200), new(956, 960, 300), new(957, 1077, 100), new(958, 1162, 400), new(1189, 1192, 100), new(1189, 1265, 100) } },
        [1] = new() { Wrap = 100000, Hops = new TelepoHop[] { new(819, 156, 100), new(0, 0, 0), new(819, 959, 1740), new(819, 961, 100), new(819, 960, 1622), new(819, 1077, 1029), new(819, 1162, 1840), new(819, 1192, 1310), new(819, 1265, 1310) } },
    };
    TelepoPoint? Pt(uint t) => points.TryGetValue(t, out var p) ? p : null;
    TelepoRelayRow? Rl(byte r) => relays.GetValueOrDefault(r);

    // (territory, forum fee): Limsa, Summerford, Moraby, Costa/Wineport, Swiftperch/Aleport, Bronze Lake, Overlook,
    // Wolves' Den, Gridania, Bentbranch, Hawthorne, Quarrymill/Tranquil, Fallgourd, Ul'dah, Kugane, Ruby Sea,
    // Yanxia, Azim Steppe, Doman Enclave, Crystarium, Eulmore, Lakeland, Kholusia, Amh Araeng.
    var forum = new (uint T, long Fee)[]
    {
        (129, 215), (134, 186), (135, 187), (137, 100), (138, 216), (139, 166), (180, 180), (250, 291), (132, 503),
        (148, 489), (152, 569), (153, 437), (154, 427), (130, 416), (628, 1442), (613, 1394), (614, 1299), (622, 1291),
        (759, 1276), (819, 498), (820, 744), (813, 558), (814, 694), (815, 636),
    };
    var wrong = forum.Where(f => TeleportFee.Base(137, f.T, Pt, Rl) != f.Fee)
        .Select(f => $"T{f.T}: {TeleportFee.Base(137, f.T, Pt, Rl)} vs {f.Fee}").ToList();
    if (wrong.Count > 0)
        Fail($"TeleportFee.Base differs from the forum fees: {string.Join(", ", wrong)}");
    else
        Ok($"TeleportFee.Base matches all {forum.Length} distinct forum destinations (34 aetherytes) from Costa del Sol, relay route to Norvrandt included");

    // Above 1,000 the rest is halved: Limsa -> Kugane leg is 2,009 before, 1,504 after.
    if (TeleportFee.Base(129, 628, Pt, Rl) != 1504)
        Fail($"1,000+ halving: Limsa -> Kugane = {TeleportFee.Base(129, 628, Pt, Rl)}, want 1504");
    else
        Ok("TeleportFee.Base halves everything above 1,000 (Limsa -> Kugane 2,009 -> 1,504)");

    // Missing territory: null base, and the client then charges a flat 999 with no favored discount.
    var missing = TeleportFee.Base(137, 99999, Pt, Rl);
    if (missing != null || TeleportFee.Charge(missing, 2, 100) != 999 || TeleportFee.Charge(missing, 1, 50) != 499)
        Fail($"missing territory: base={missing} favored={TeleportFee.Charge(missing, 2, 100)}");
    else
        Ok("A territory missing from the fee map costs a flat 999, favored or not (x bonus)");

    // Charge floors at each step: favored halves first, then the bonus percentage.
    if (TeleportFee.Charge(1442, 2, 100) != 721 || TeleportFee.Charge(1443, 2, 100) != 721 || TeleportFee.Charge(215, 1, 70) != 150 || TeleportFee.Charge(215, 2, 70) != 74)
        Fail($"Charge rounding: {TeleportFee.Charge(1442, 2, 100)} {TeleportFee.Charge(1443, 2, 100)} {TeleportFee.Charge(215, 1, 70)} {TeleportFee.Charge(215, 2, 70)}");
    else
        Ok("Charge: favored /2 then bonus %, floored at each step (1,443 favored = 721; 215 at 70% = 150, favored 74)");
}

// ---- TeleportFee.Leg: the fee map wraps round past Wrap -------------------------
{
    var a = new TelepoPoint(1000, 5000, 200, 0);
    var b = new TelepoPoint(19000, 5000, 200, 0);
    var wrapped = TeleportFee.Leg(a, b, 9250);     // dx 18,000 -> 18,500 - 18,000 = 500
    var straight = TeleportFee.Leg(a, b, 100000);  // dx 18,000
    if (wrapped != (500 + 500) / 5 || straight != (18000 + 500) / 5)
        Fail($"Leg wrap: wrapped={wrapped} straight={straight}");
    else
        Ok("TeleportFee.Leg wraps X past the relay's Wrap (500 yalm-units the short way round)");
}

// ---- FittingMultipliers: pins the bonus %, and refuses to guess ------------------
{
    var bases = new long?[] { 215, 503, 1442, 186, 100 };
    var plain100 = bases.Select(b => (b, (uint)TeleportFee.Charge(b, 1, 100), 1)).ToList();
    var plain70 = bases.Select(b => (b, (uint)TeleportFee.Charge(b, 1, 70), 1))
        .Append(((long?)1442, (uint)TeleportFee.Charge(1442, 2, 70), 2)).ToList();
    var off = plain100.Select((p, i) => i == 2 ? (p.b, p.Item2 + 1, 1) : p).ToList();

    var f100 = TeleportFee.FittingMultipliers(plain100);
    var f70 = TeleportFee.FittingMultipliers(plain70);
    var fOff = TeleportFee.FittingMultipliers(off);
    var fNone = TeleportFee.FittingMultipliers(new List<(long?, uint, int)>());
    if (f100.FirstOrDefault() != 100 || !f70.Contains(70) || f70.Contains(100) || fOff.Count != 0 || fNone.Count != 0)
        Fail($"FittingMultipliers: 100->[{string.Join(',', f100)}] 70->[{string.Join(',', f70)}] off->[{string.Join(',', fOff)}] none->[{string.Join(',', fNone)}]");
    else
        Ok("FittingMultipliers finds 100 first, finds 70% from live prices, and returns nothing when one price is 1 gil off or there is nothing to check");
}

// ---- PriceFor: exact favored price when the formula checked out ------------------
{
    var (cost, exact, baseline) = SlotLogic.PriceFor(
        liveCost: 1442, baseCost: 1443, isLive: false, isFree: false, isFavored: true,
        baseIsExact: true, unknownEstimate: 2000, exactFavoredCost: 721);
    var (estCost, estExact, _) = SlotLogic.PriceFor(
        liveCost: 1442, baseCost: 1443, isLive: false, isFree: false, isFavored: true,
        baseIsExact: false, unknownEstimate: 2000);
    if (cost != 721 || !exact || baseline != 1443 || estExact || estCost != 721)
        Fail($"PriceFor exact favored: {cost}/{exact}/{baseline}, estimate {estCost}/{estExact}");
    else
        Ok("PriceFor uses the formula's favored price as exact, and keeps the halved estimate inexact without it");
}

// ---- TravelTime.Walk: same zone, exits, reverse-only exits, aethernet, unknown ----------
{
    var none = Array.Empty<ExitLink>();
    var noShards = Array.Empty<Pos>();
    var start = new Pos(0, 0);

    var sameZone = TravelTime.Walk(1, start, 1, new Pos(30, 40), none, none, noShards, false);
    var sameZoneNoGoal = TravelTime.Walk(1, start, 1, null, none, none, noShards, false);

    // Two exits from 1 to 2: the nearer one (100) lands far from the goal; the farther (150) lands next to it.
    var forward = new[]
    {
        new ExitLink(1, 2, new Pos(100, 0), new Pos(0, 500)),
        new ExitLink(1, 2, new Pos(150, 0), new Pos(0, 10)),
    };
    var viaExit = TravelTime.Walk(1, start, 2, new Pos(0, 0), forward, none, noShards, false);
    var intoZone = TravelTime.Walk(1, start, 2, null, forward, none, noShards, false);

    // Only a 2 -> 1 exit listed: stand where it drops you in 1, arrive where it stands in 2.
    var back = new[] { new ExitLink(2, 1, new Pos(0, 20), new Pos(60, 80)) };
    var reverse = TravelTime.Walk(1, start, 2, new Pos(0, 0), none, back, noShards, false);

    var aethernet = TravelTime.Walk(1, start, 2, new Pos(0, 0), none, none, new[] { new Pos(3, 4), new Pos(30, 40) }, true);
    var unknown = TravelTime.Walk(1, start, 2, new Pos(0, 0), none, none, noShards, false);
    var noStart = TravelTime.Walk(1, null, 2, null, forward, none, noShards, false);

    var problems = new List<string>();
    if (sameZone != (50, 0)) problems.Add($"same zone {sameZone}");
    if (sameZoneNoGoal != (0, 0)) problems.Add($"same zone no goal {sameZoneNoGoal}");
    if (viaExit.Yalms is not { } v || Math.Abs(v - 160) > 0.01 || viaExit.ExtraLoads != 1) problems.Add($"via exit {viaExit}");
    if (intoZone.Yalms is not { } z || Math.Abs(z - 100) > 0.01) problems.Add($"into zone {intoZone}");
    if (reverse.Yalms is not { } r || Math.Abs(r - 120) > 0.01) problems.Add($"reverse {reverse}");
    if (aethernet.Yalms is not { } ae || Math.Abs(ae - 5) > 0.01 || aethernet.ExtraLoads != 1) problems.Add($"aethernet {aethernet}");
    if (unknown.Yalms != null || noStart.Yalms != null) problems.Add($"unknown {unknown} / {noStart}");
    if (problems.Count > 0)
        Fail($"TravelTime.Walk: {string.Join("; ", problems)}");
    else
        Ok("TravelTime.Walk: straight line in a zone, best exit by total walk (not nearest exit), reverse-only exits, aethernet shard, unknown stays null");

    if (TravelTime.WalkSeconds(600) != 100 || TravelTime.Format(45) != "45 s" || TravelTime.Format(100) != "2 min" || TravelTime.Format(3900) != "1 h 05 min")
        Fail($"TravelTime: {TravelTime.WalkSeconds(600)} {TravelTime.Format(45)} {TravelTime.Format(100)} {TravelTime.Format(3900)}");
    else
        Ok("TravelTime: 600 yalms = 100 s at 6 yalms/s; 45 s, 2 min, 1 h 05 min");
}

// ---- Affordability and the quickest mark -----------------------------------------
{
    TravelOption Row(TravelMode mode, uint gil, double? yalms = 0, bool advice = false, bool ticket = false)
        => new() { Mode = mode, GilCost = gil, CastSeconds = 5, WalkYalms = yalms, IsAdvice = advice, HasTime = !advice, ConsumesTicket = ticket, SelectionAetheryteId = gil };

    var dear = Row(TravelMode.Direct, 900, 0);
    var cheap = Row(TravelMode.WalkIn, 300, 1200);
    var ticket = Row(TravelMode.Ticket, 0, 0, ticket: true);
    var advice = Row(TravelMode.FavoredSlot, 450, advice: true);
    var unknownWalk = Row(TravelMode.EstateTeleport, 200, null);
    var rows = new List<TravelOption> { dear, cheap, ticket, advice, unknownWalk };

    SlotLogic.MarkUnaffordable(rows, 500);
    var ranked = SlotLogic.Rank(rows, hideAbove999: false, maxShown: 10);
    var quickest = SlotLogic.QuickestNow(ranked);

    var problems = new List<string>();
    if (!dear.Unaffordable || dear.Feasible || !dear.Requirement.Contains("500")) problems.Add("900 gil row not marked with 500 gil");
    if (cheap.Unaffordable || ticket.Unaffordable || advice.Unaffordable) problems.Add("affordable / ticket / advice row marked");
    if (ranked.Last() != dear) problems.Add("unaffordable row not ranked last");
    if (quickest != 5) problems.Add($"quickest {quickest} (want the 5 s ticket, not the unaffordable 5 s direct)");

    var untouched = Row(TravelMode.Direct, 900);
    SlotLogic.MarkUnaffordable(new[] { untouched }, null);
    if (untouched.Unaffordable || !untouched.Feasible) problems.Add("unknown gil marked a row");

    if (problems.Count > 0)
        Fail($"affordability: {string.Join("; ", problems)}");
    else
        Ok("MarkUnaffordable: rows above your gil drop to the bottom; tickets, advice and unknown gil untouched; quickest skips them");
}

// ---- Teleport discounts: Reduced Rates and Priority Aetheryte Pass ----------------------
// Client 2026.11.25 (read-only disassembly): Param of every Status with ParamEffect 15 is summed in two pots split by
// Status.IsFcBuff; a non-FC pot that isn't 0 wins outright, else the FC pot if positive; clamped 0-100.
// Sheets: Status 364 "Reduced Rates" (IsFcBuff), 1061 "Priority Aetheryte Pass" (not); CompanyAction 16/46/76 = 20/30/40%.
{
    FeeDiscount Rr(int pct) => new(364, "Reduced Rates", pct, true, 3600);
    FeeDiscount Pass(int pct) => new(1061, "Priority Aetheryte Pass", pct, false, 600);

    var cases = new (string Name, FeeDiscount[] On, int Want)[]
    {
        ("none", Array.Empty<FeeDiscount>(), 0),
        ("Reduced Rates (20%)", new[] { Rr(20) }, 20),
        ("Reduced Rates III (40%)", new[] { Rr(40) }, 40),
        ("Pass 40% + RR 30% (pass wins, no stacking)", new[] { Rr(30), Pass(40) }, 40),
        ("Pass 0 + RR 30% (empty pass pot falls through)", new[] { Rr(30), Pass(0) }, 30),
        ("negative FC pot", new[] { Rr(-10) }, 0),
        ("over 100", new[] { Pass(70), Pass(60) }, 100),
    };
    var wrong = cases.Where(c => TeleportFee.DiscountPercent(c.On) != c.Want)
        .Select(c => $"{c.Name}: {TeleportFee.DiscountPercent(c.On)} want {c.Want}").ToList();
    if (wrong.Count > 0 || TeleportFee.MultiplierFor(30) != 70 || TeleportFee.MultiplierFor(150) != 0 || TeleportFee.MultiplierFor(-5) != 100)
        Fail($"DiscountPercent: {string.Join("; ", wrong)} / MultiplierFor {TeleportFee.MultiplierFor(30)} {TeleportFee.MultiplierFor(150)} {TeleportFee.MultiplierFor(-5)}");
    else
        Ok($"DiscountPercent: {cases.Length} cases (no buff, RR I/III, Pass overrides RR, empty Pass falls through, clamps); multiplier = 100 - discount");

    // Costa del Sol -> Kugane: 1,442 full. Reduced Rates 20%: 1,153; favored 721 -> 576; free 0; flat-999 territory 799.
    var p80 = (TeleportFee.Price(1442, false, false, 80), TeleportFee.Price(1442, false, true, 80), TeleportFee.Price(1442, true, true, 80), TeleportFee.Price(null, false, true, 80));
    if (p80 != (1153, 576, 0, 799))
        Fail($"Price at 80%: {p80}");
    else
        Ok("Price with Reduced Rates 20%: Kugane 1,442 -> 1,153, favored 576 (halved first, then 80%), free 0, flat 999 -> 799");

    // The live list already has the discount in it: fitting it finds the status percentage, and picking prefers it.
    var bases = new long?[] { 215, 503, 1442, 186, 100, 744 };
    var live70 = bases.Select(b => (b, (uint)TeleportFee.Charge(b, 1, 70), 1)).Append(((long?)558, (uint)TeleportFee.Charge(558, 2, 70), 2)).ToList();
    var fits70 = TeleportFee.FittingMultipliers(live70);
    var picks = (
        Status: TeleportFee.PickMultiplier(fits70, fitsAgree: false, statusMultiplier: 70),
        StatusWrong: TeleportFee.PickMultiplier(new List<int> { 100 }, fitsAgree: true, statusMultiplier: 70),
        NoStatus: TeleportFee.PickMultiplier(new List<int> { 60 }, fitsAgree: true, statusMultiplier: null),
        Ambiguous: TeleportFee.PickMultiplier(new List<int> { 100, 101 }, fitsAgree: false, statusMultiplier: null),
        Nothing: TeleportFee.PickMultiplier(new List<int>(), fitsAgree: false, statusMultiplier: 100));
    if (!fits70.Contains(70) || fits70.Contains(100) || picks != (70, 100, 60, null, null))
        Fail($"PickMultiplier: fits [{string.Join(',', fits70)}] picks {picks}");
    else
        Ok("Live prices at Reduced Rates II fit 70%; the status percentage is used when it fits, the live fit wins when it doesn't, nothing when ambiguous");
}

// ---- Return, then teleport on: the second leg is priced from the home point's zone -----------
// Same sheet rows as the forum check. Standing in Kugane (628) with home in Limsa Lower Decks (129):
// Gridania (132) direct from Kugane vs Return + Limsa -> Gridania.
{
    var pts = new Dictionary<uint, TelepoPoint>
    {
        [129] = new(9924, 8856, 200, 0), [132] = new(12212, 7646, 200, 0), [628] = new(17734, 7326, 400, 0),
        [137] = new(10392, 8516, 200, 0), [819] = new(1411, 783, 500, 1), [156] = new(11376, 8388, 200, 0),
    };
    var rel = new Dictionary<byte, TelepoRelayRow>
    {
        [0] = new() { Wrap = 9250, Hops = new TelepoHop[] { new(0, 0, 0), new(156, 819, 100) } },
        [1] = new() { Wrap = 100000, Hops = new TelepoHop[] { new(819, 156, 100), new(0, 0, 0) } },
    };
    long? B(uint a, uint b) => TeleportFee.Base(a, b, t => pts.TryGetValue(t, out var p) ? p : null, r => rel.GetValueOrDefault(r));

    var direct = B(628, 132);
    var fromHome = B(129, 132);
    var costa = B(137, 628);
    var crystarium = B(129, 819);
    // Limsa -> Crystarium goes through the relay: leg to Limsa's gateway (156), the hop's 100, leg from 819.
    var relayRoute = TeleportFee.Leg(pts[129], pts[156], 9250) + 100 + TeleportFee.Leg(pts[819], pts[819], 100000);
    if (direct is not { } d || fromHome is not { } h || costa != 1442 || h >= d || B(132, 129) != h || crystarium != relayRoute || B(137, 819) != 498)
        Fail($"Return leg: Kugane->Gridania {direct}, Limsa->Gridania {fromHome}, Costa->Kugane {costa}, Limsa->Crystarium {crystarium}");
    else
        Ok($"Return leg priced from home: Kugane->Gridania {d:N0} direct vs Limsa->Gridania {h:N0} after a free Return (symmetric, relay legs too: Limsa->Crystarium {crystarium:N0})");
}

// ---- Route table sort: stable, keyless rows last both ways ------------------------------
{
    TravelOption R(TravelMode m, uint gil, double? yalms) => new() { Mode = m, GilCost = gil, CastSeconds = 5, WalkYalms = yalms };
    var a = R(TravelMode.Direct, 500, 0);
    var b = R(TravelMode.WalkIn, 300, 600);
    var c = R(TravelMode.EstateTeleport, 300, null);
    var d = R(TravelMode.Ticket, 0, 0);
    var plan = new List<TravelOption> { a, b, c, d };

    var gilUp = SlotLogic.SortBy(plan, o => o.GilCost, true);
    var gilDown = SlotLogic.SortBy(plan, o => o.GilCost, false);
    var timeUp = SlotLogic.SortBy(plan, o => o.Seconds, true);
    var timeDown = SlotLogic.SortBy(plan, o => o.Seconds, false);
    bool Is(List<TravelOption> got, params TravelOption[] want) => got.SequenceEqual(want);
    if (!Is(gilUp, d, b, c, a) || !Is(gilDown, a, b, c, d) || !Is(timeUp, a, d, b, c) || !Is(timeDown, b, a, d, c) || plan[0] != a)
        Fail("SortBy order wrong");
    else
        Ok("SortBy: gil up/down keeps ties in planner order; an untimed route sorts last both ways; the plan itself is untouched");
}

Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures == 0 ? 0 : 1;
