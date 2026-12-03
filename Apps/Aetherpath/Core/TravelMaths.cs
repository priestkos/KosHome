using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.Aetherpath.Core;

/// <summary>A point on a zone's ground plane (world X and Z, in yalms).</summary>
public readonly record struct Pos(float X, float Z)
{
    public double DistanceTo(Pos other)
    {
        var dx = (double)this.X - other.X;
        var dz = (double)this.Z - other.Z;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}

/// <summary>One territory's row of the TerritoryTypeTelepo sheet: where it sits on the teleport fee map.</summary>
public readonly record struct TelepoPoint(ushort X, ushort Y, ushort Expansion, byte Relay);

/// <summary>One cross-region hop in the TelepoRelay sheet: leave through Enter, arrive at Exit, plus a flat Cost.</summary>
public readonly record struct TelepoHop(uint Enter, uint Exit, ushort Cost);

/// <summary>One TelepoRelay row: the hop to each other region, and the X distance at which its map wraps round.</summary>
public sealed class TelepoRelayRow
{
    public uint Wrap { get; init; }

    public IReadOnlyList<TelepoHop> Hops { get; init; } = Array.Empty<TelepoHop>();
}

/// <summary>A zone exit: where it is in the zone you leave, and where it puts you in the next one (null if unknown).</summary>
public readonly record struct ExitLink(uint From, uint To, Pos At, Pos? Arrival);

/// <summary>
/// The game's teleport fee, reproduced from the installed client (Telepo.GetTeleportCost, client 2026.11.25,
/// disassembled read-only) and its two sheets. Checked against the 34 fees the official forum listed for
/// Endwalker; Aetherpath also checks it against the live teleport list every refresh and only trusts it when
/// every undiscounted live price matches.
/// <list type="bullet">
/// <item>Same fee region: one leg. Different regions: leg to the region's gateway + the hop's flat cost + leg from
/// the other side's gateway.</item>
/// <item>A leg: straight-line distance on the fee map (X wraps round past <c>Wrap</c>), scaled by 1.0 or by
/// (600 + both expansions) / 1000 once those sum to 400 or more, then /5 + 100.</item>
/// <item>Above 1,000 the rest is halved. Then favored /2 (housing /4), then the bonus multiplier %, all floored.</item>
/// <item>A territory missing from the sheet costs a flat 999 (times the bonus, no favored discount), as in the client.</item>
/// </list>
/// </summary>
public static class TeleportFee
{
    public const long MissingTerritoryFee = 999;

    public static long Leg(TelepoPoint a, TelepoPoint b, uint wrap)
    {
        long dx = Math.Abs((long)a.X - b.X);
        if (dx > wrap && dx < 2L * wrap)
            dx = 2L * wrap - dx;
        long dy = (long)a.Y - b.Y;
        var dist = (long)Math.Sqrt((double)(dx * dx + dy * dy));
        long scale = a.Expansion + b.Expansion >= 400 ? a.Expansion + b.Expansion + 600 : 1000;
        return ((dist * scale / 1000) + 500) / 5;
    }

    /// <summary>
    /// The fee before any discount or bonus (the 1,000+ halving already applied). Null when a territory is missing
    /// from the fee map: the client then charges a flat 999 (times the bonus), with no favored discount.
    /// </summary>
    public static long? Base(
        uint fromTerritory,
        uint toTerritory,
        Func<uint, TelepoPoint?> point,
        Func<byte, TelepoRelayRow?> relay)
    {
        if (point(fromTerritory) is not { } from || point(toTerritory) is not { } to)
            return null;
        if (relay(from.Relay) is not { } fromRelay)
            return null;

        long fee;
        if (from.Relay == to.Relay)
        {
            fee = Leg(from, to, fromRelay.Wrap);
        }
        else
        {
            if (to.Relay >= fromRelay.Hops.Count)
                return null;
            var hop = fromRelay.Hops[to.Relay];
            if (point(hop.Enter) is not { } enter || point(hop.Exit) is not { } exit || relay(exit.Relay) is not { } exitRelay)
                return null;
            fee = hop.Cost + Leg(from, enter, fromRelay.Wrap) + Leg(exit, to, exitRelay.Wrap);
        }

        if (fee > 1000)
            fee = ((fee - 1000) / 2) + 1000;
        return fee;
    }

    /// <summary>What the game charges for a base fee: /divisor (2 favored, 4 housing), then the bonus percentage.</summary>
    public static long Charge(long? baseFee, int divisor, int multiplierPercent)
        => baseFee is { } fee
            ? fee / Math.Max(1, divisor) * multiplierPercent / 100
            : MissingTerritoryFee * multiplierPercent / 100;

    /// <summary>
    /// Every bonus percentage (1-200) that turns each base fee into the live price it was paired with. 100 is
    /// tried first. Empty when nothing fits or there are no pairs to check against.
    /// </summary>
    public static List<int> FittingMultipliers(IReadOnlyCollection<(long? Base, uint Live, int Divisor)> pairs)
    {
        var result = new List<int>();
        if (pairs.Count == 0)
            return result;

        foreach (var m in Enumerable.Range(100, 101).Concat(Enumerable.Range(1, 99)))
        {
            if (pairs.All(p => Charge(p.Base, p.Divisor, m) == p.Live))
                result.Add(m);
        }

        return result;
    }

    /// <summary>Status sheet ParamEffect of every status that discounts teleport fees (Reduced Rates, Priority Aetheryte Pass).</summary>
    public const byte DiscountParamEffect = 15;

    /// <summary>
    /// The teleport discount the client works out from your status effects (read-only disassembly, client 2026.11.25):
    /// it adds up the live Param of every ParamEffect-15 status in two pots split by Status.IsFcBuff. A non-FC discount
    /// (Priority Aetheryte Pass) wins outright when its pot is not zero; otherwise the FC pot (Reduced Rates I-III:
    /// 20/30/40%) counts if positive. They don't stack. Clamped to 0-100.
    /// </summary>
    public static int DiscountPercent(IEnumerable<FeeDiscount> discounts)
    {
        int other = 0, fc = 0;
        foreach (var d in discounts)
        {
            if (d.IsFcBuff)
                fc += d.Percent;
            else
                other += d.Percent;
        }

        return Math.Clamp(other != 0 ? other : Math.Max(0, fc), 0, 100);
    }

    /// <summary>The bonus percentage a discount turns into: 100 - discount.</summary>
    public static int MultiplierFor(int discountPercent) => 100 - Math.Clamp(discountPercent, 0, 100);

    /// <summary>
    /// Which bonus percentage to price with. The one read from your status effects, when the live prices fit it;
    /// else the live prices' own fit when every fitting percentage prices everything the same; else none (estimates).
    /// </summary>
    public static int? PickMultiplier(IReadOnlyList<int> fits, bool fitsAgree, int? statusMultiplier)
    {
        if (statusMultiplier is { } sm && fits.Contains(sm))
            return sm;
        return fitsAgree && fits.Count > 0 ? fits[0] : null;
    }

    /// <summary>A teleport priced with the formula: 0 for the free destination, half (floored) when favored, then the bonus.</summary>
    public static long Price(long? baseFee, bool free, bool favored, int multiplierPercent)
        => free ? 0 : Charge(baseFee, favored ? 2 : 1, multiplierPercent);
}

/// <summary>An active status that discounts teleport fees; Percent is its live Param.</summary>
public readonly record struct FeeDiscount(uint StatusId, string Name, int Percent, bool IsFcBuff, float SecondsLeft);

/// <summary>Travel time: casts, loading screens and the walk, from sourced numbers only.</summary>
public static class TravelTime
{
    /// <summary>Teleport and Return both cast in 5 s (Action sheet rows 5 and 6).</summary>
    public const int CastSeconds = 5;

    /// <summary>Return's recast, 900 s (Action sheet row 6).</summary>
    public const int ReturnRecastSeconds = 900;

    /// <summary>
    /// Running speed in yalms a second. 6 is MappingTheRealm's on-foot figure, and a player timing a 50-yalm map
    /// square at ~8.5 s agrees (~5.9). Mounts and flying are faster; walls and hills make real paths longer.
    /// </summary>
    public const double RunYalmsPerSecond = 6.0;

    public static int WalkSeconds(double yalms) => (int)Math.Round(yalms / RunYalmsPerSecond);

    /// <summary>
    /// Straight-line yalms from a start point to a goal (null goal = just reach the zone), and the extra loading
    /// screens on the way. Null distance means the walk length can't be worked out from game data.
    /// </summary>
    public static (double? Yalms, int ExtraLoads) Walk(
        uint fromTerritory,
        Pos? start,
        uint toTerritory,
        Pos? goal,
        IReadOnlyList<ExitLink> exitsForward,
        IReadOnlyList<ExitLink> exitsBack,
        IReadOnlyList<Pos> shardsInGoalZone,
        bool sharedAethernet)
    {
        if (fromTerritory == toTerritory)
        {
            if (goal is not { } g)
                return (0, 0);
            return start is { } s ? (s.DistanceTo(g), 0) : (null, 0);
        }

        if (start is not { } from)
            return (null, 1);

        double? best = null;
        foreach (var exit in exitsForward)
        {
            double? leg = goal is not { } g
                ? from.DistanceTo(exit.At)
                : exit.Arrival is { } arrival ? from.DistanceTo(exit.At) + arrival.DistanceTo(g) : null;
            if (leg is { } d && (best == null || d < best))
                best = d;
        }

        // Exits listed only the other way: that exit stands where you arrive, and drops its user where you leave.
        if (best == null)
        {
            foreach (var exit in exitsBack)
            {
                if (exit.Arrival is not { } leave)
                    continue;
                var d = from.DistanceTo(leave) + (goal is { } g ? exit.At.DistanceTo(g) : 0);
                if (best == null || d < best)
                    best = d;
            }
        }

        if (best != null)
            return (best, 1);

        if (sharedAethernet)
        {
            if (goal is not { } g)
                return (0, 1);
            if (shardsInGoalZone.Count == 0)
                return (null, 1);
            return (shardsInGoalZone.Min(shard => shard.DistanceTo(g)), 1);
        }

        return (null, 1);
    }

    /// <summary>"45 s", "3 min", "1 h 05 min".</summary>
    public static string Format(int seconds)
    {
        if (seconds < 60)
            return $"{seconds} s";
        var minutes = (int)Math.Round(seconds / 60.0);
        return minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60:00} min";
    }
}
