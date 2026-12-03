using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>A stop's time of day. The numbers are the game's IKDTimeDefine row ids (IKDRoute.Time points at them).</summary>
public enum TimeOfDay
{
    Day = 1,
    Sunset = 2,
    Night = 3,
}

/// <summary>Which ship: Indigo sails from Limsa Lominsa, Ruby from Kugane. Both leave at the same times.</summary>
public enum RouteFamily
{
    Indigo = 0,
    Ruby = 1,
}

/// <summary>One stop of a voyage: an IKDSpot row and the time of day the boat arrives at it.</summary>
public sealed record StopDef(uint IkdSpot, TimeOfDay Time);

/// <summary>An IKDRoute row: three stops. <see cref="NameEn"/> is the generator's English copy, for the offline tests
/// and as a fallback; the app shows the game's own name.</summary>
public sealed record RouteDef(uint Id, string NameEn, RouteFamily Family, IReadOnlyList<StopDef> Stops);

/// <summary>An IKDSpot row: the normal fishing spot, its spectral-current spot, and its place name.</summary>
public sealed record IkdSpotDef(uint Id, uint NormalSpot, uint SpectralSpot, uint PlaceName, string NameEn);

/// <summary>A bite time with one bait. <see cref="Bait"/> is a bait item, or the fish being mooched (0 = a mooch whose
/// source fish our data does not name). <see cref="Max"/> 0 means open-ended ("5.5 s and up").</summary>
public sealed record BiteInfo(uint Bait, float Min, float Max, bool Best);

/// <summary>What Fisher's Intuition needs before the fish can bite: catch Count of Item (at this stop), then
/// the buff lasts <see cref="Seconds"/>.</summary>
public sealed record IntuitionInfo(int Seconds, IReadOnlyList<IntuitionNeed> Needs);

public sealed record IntuitionNeed(uint Item, int Count);

/// <summary>One fish at one fishing spot, from the generated data file. All ids are game item ids.</summary>
public sealed class FishInfo
{
    public required uint Item { get; init; }
    public required uint Spot { get; init; }
    public required bool Spectral { get; init; }
    public required int Stars { get; init; }
    public required int Points { get; init; }

    /// <summary>1 = light (!), 2 = medium (!!), 3 = heavy (!!!).</summary>
    public required int Tug { get; init; }

    /// <summary>'P' precision, 'W' powerful, or '\0' when our data has no hookset.</summary>
    public required char Hook { get; init; }

    public required int DoubleHookMin { get; init; }
    public required int DoubleHookMax { get; init; }
    public required int TripleHookMin { get; init; }
    public required int TripleHookMax { get; init; }
    public required IReadOnlyList<BiteInfo> Bites { get; init; }
    public required IReadOnlyList<uint> MoochFrom { get; init; }
    public required bool MoochOnly { get; init; }

    /// <summary>Times of day it bites at ("DSN" = always).</summary>
    public required string Times { get; init; }

    public required IntuitionInfo? Intuition { get; init; }

    /// <summary>Content-bonus kinds it counts for ("Shark", "Squid", ...).</summary>
    public required IReadOnlyList<string> Categories { get; init; }

    public bool BitesAt(TimeOfDay time) => Times.Contains(OceanData.TimeLetter(time));
}

/// <summary>A voyage mission (IKDPlayerMissionCondition row) turned into a rule a fish can match: a kind of fish, a
/// minimum star rating, or a bite strength.</summary>
public sealed record MissionRule(uint Id, int Total, IReadOnlyList<string>? Categories, int? MinStars, int? Tug)
{
    public bool Matches(FishInfo fish) =>
        (Categories is not null && fish.Categories.Any(Categories.Contains))
        || (MinStars is { } s && fish.Stars >= s)
        || (Tug is { } t && fish.Tug == t);
}

/// <summary>
/// The embedded data file (Apps/OceanFishing/Data/ocean-fishing.json), generated outside the repo from the
/// ocean-fishing project's data and the game's own sheet ids. Pure: no Dalamud, so the offline harness loads the same file.
/// </summary>
public sealed class OceanData
{
    public const int CycleLength = 144;

    private OceanData()
    {
    }

    /// <summary>Row <c>(voyage number + offset) % 144</c> of the game's IKDRouteTable gives both ships' routes.</summary>
    public int RouteTableOffset { get; private init; }

    /// <summary>144 rows of (Indigo IKDRoute id, Ruby IKDRoute id).</summary>
    public IReadOnlyList<(uint Indigo, uint Ruby)> RouteTable { get; private init; } = [];

    public IReadOnlyDictionary<uint, RouteDef> Routes { get; private init; } = new Dictionary<uint, RouteDef>();

    public IReadOnlyDictionary<uint, IkdSpotDef> IkdSpots { get; private init; } = new Dictionary<uint, IkdSpotDef>();

    /// <summary>Fish by FishingSpot id (normal and spectral spots alike).</summary>
    public IReadOnlyDictionary<uint, IReadOnlyList<FishInfo>> Spots { get; private init; } = new Dictionary<uint, IReadOnlyList<FishInfo>>();

    public IReadOnlyDictionary<uint, MissionRule> Missions { get; private init; } = new Dictionary<uint, MissionRule>();

    /// <summary>FishParameter row id per fish item (the fish-guide bit the caught-fish log is indexed by).</summary>
    public IReadOnlyDictionary<uint, uint> FishParameter { get; private init; } = new Dictionary<uint, uint>();

    public static char TimeLetter(TimeOfDay time) => time switch
    {
        TimeOfDay.Day => 'D',
        TimeOfDay.Sunset => 'S',
        _ => 'N',
    };

    public IEnumerable<FishInfo> FishAt(uint fishingSpot) =>
        Spots.TryGetValue(fishingSpot, out var list) ? list : [];

    /// <summary>The first fish row for an item (a fish appears at one spot only in this data).</summary>
    public FishInfo? Fish(uint item) =>
        Spots.Values.SelectMany(s => s).FirstOrDefault(f => f.Item == item);

    public static OceanData Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var table = root.GetProperty("routeTable").EnumerateArray()
            .Select(r => (r[0].GetUInt32(), r[1].GetUInt32())).ToList();
        if (table.Count != CycleLength)
            throw new InvalidOperationException($"route table has {table.Count} rows, expected {CycleLength}");

        var indigoIds = table.Select(r => r.Item1).ToHashSet();
        var routes = new Dictionary<uint, RouteDef>();
        foreach (var p in root.GetProperty("routes").EnumerateObject())
        {
            var id = uint.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture);
            var stops = p.Value.GetProperty("stops").EnumerateArray()
                .Select(s => new StopDef(s[0].GetUInt32(), (TimeOfDay)s[1].GetInt32())).ToList();
            if (stops.Count != 3 || stops.Any(s => !Enum.IsDefined(s.Time)))
                throw new InvalidOperationException($"route {id} is malformed");
            routes[id] = new RouteDef(id, p.Value.GetProperty("name").GetString() ?? "",
                indigoIds.Contains(id) ? RouteFamily.Indigo : RouteFamily.Ruby, stops);
        }

        foreach (var (a, b) in table)
        {
            if (!routes.ContainsKey(a) || !routes.ContainsKey(b))
                throw new InvalidOperationException($"route table names a missing route ({a}, {b})");
        }

        var ikd = new Dictionary<uint, IkdSpotDef>();
        foreach (var p in root.GetProperty("ikdSpots").EnumerateObject())
        {
            var id = uint.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture);
            var v = p.Value;
            ikd[id] = new IkdSpotDef(id, v.GetProperty("main").GetUInt32(), v.GetProperty("sub").GetUInt32(),
                v.GetProperty("place").GetUInt32(), v.GetProperty("en").GetString() ?? "");
        }

        var spectralSpots = ikd.Values.Select(s => s.SpectralSpot).ToHashSet();
        var spots = new Dictionary<uint, IReadOnlyList<FishInfo>>();
        foreach (var p in root.GetProperty("spots").EnumerateObject())
        {
            var spot = uint.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture);
            var list = new List<FishInfo>();
            foreach (var f in p.Value.EnumerateArray())
                list.Add(ParseFish(f, spot, spectralSpots.Contains(spot)));
            spots[spot] = list;
        }

        var missions = new Dictionary<uint, MissionRule>();
        foreach (var p in root.GetProperty("missions").EnumerateObject())
        {
            var id = uint.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture);
            var v = p.Value;
            missions[id] = new MissionRule(id, v.GetProperty("total").GetInt32(),
                v.TryGetProperty("cats", out var c) ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : null,
                v.TryGetProperty("minStars", out var s) ? s.GetInt32() : null,
                v.TryGetProperty("tug", out var t) ? t.GetInt32() : null);
        }

        var fp = new Dictionary<uint, uint>();
        foreach (var p in root.GetProperty("fishParam").EnumerateObject())
            fp[uint.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture)] = p.Value.GetUInt32();

        return new OceanData
        {
            RouteTableOffset = root.GetProperty("routeTableOffset").GetInt32(),
            RouteTable = table,
            Routes = routes,
            IkdSpots = ikd,
            Spots = spots,
            Missions = missions,
            FishParameter = fp,
        };
    }

    private static FishInfo ParseFish(JsonElement f, uint spot, bool spectral)
    {
        var dh = f.GetProperty("dh");
        var th = f.GetProperty("th");
        var hook = f.GetProperty("hook").GetString();
        IntuitionInfo? intuition = null;
        if (f.GetProperty("intuition") is { ValueKind: JsonValueKind.Object } i)
        {
            intuition = new IntuitionInfo(i.GetProperty("secs").GetInt32(),
                i.GetProperty("req").EnumerateArray().Select(r => new IntuitionNeed(r[0].GetUInt32(), r[1].GetInt32())).ToList());
        }

        return new FishInfo
        {
            Item = f.GetProperty("item").GetUInt32(),
            Spot = spot,
            Spectral = spectral,
            Stars = f.GetProperty("stars").GetInt32(),
            Points = f.GetProperty("points").GetInt32(),
            Tug = f.GetProperty("tug").GetInt32(),
            Hook = hook is { Length: > 0 } ? hook[0] : '\0',
            DoubleHookMin = dh[0].GetInt32(),
            DoubleHookMax = dh[1].GetInt32(),
            TripleHookMin = th[0].GetInt32(),
            TripleHookMax = th[1].GetInt32(),
            Bites = f.GetProperty("bites").EnumerateArray()
                .Select(b => new BiteInfo(b[0].GetUInt32(), b[1].GetSingle(), b[2].GetSingle(), b[3].GetInt32() != 0)).ToList(),
            MoochFrom = f.GetProperty("mooch").EnumerateArray().Select(m => m.GetUInt32()).ToList(),
            MoochOnly = f.GetProperty("moochOnly").GetBoolean(),
            Times = f.GetProperty("time").GetString() ?? "DSN",
            Intuition = intuition,
            Categories = f.GetProperty("cats").EnumerateArray().Select(c => c.GetString() ?? "").ToList(),
        };
    }
}
