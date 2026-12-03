using System;
using System.Collections.Generic;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>One departure: both ships leave at the same moment, each on its own route.</summary>
public sealed record Voyage(long DepartureMs, RouteDef Indigo, RouteDef Ruby)
{
    public RouteDef Route(RouteFamily family) => family == RouteFamily.Indigo ? Indigo : Ruby;

    public long BoardingClosesMs => DepartureMs + Schedule.BoardingMs;
}

/// <summary>
/// Voyage times, from UTC milliseconds only (no local clock, no time zones, so no DST). Voyages leave every two hours on
/// even UTC hours; boarding is open for the first 15 minutes. The route of voyage number <c>vn = ms / 7,200,000</c> is
/// row <c>(vn + offset) % 144</c> of the game's IKDRouteTable, which the generator copied into the data file. That
/// table matched the ocean-fishing project's route.py (Indigo <c>PATTERN[(88 + vn) % 144]</c>, Ruby
/// <c>RUBY[vn % 144]</c>) on all 144 rows with offset 136; the harness re-checks 300 departures per ship against it.
/// </summary>
public sealed class Schedule(OceanData data)
{
    public const long VoyageMs = 2 * 60 * 60 * 1000;
    public const long BoardingMs = 15 * 60 * 1000;

    /// <summary>Floor division: correct for instants before 1970 too.</summary>
    public static long VoyageNumber(long utcMs) => Math.DivRem(utcMs, VoyageMs, out var rem) - (rem < 0 ? 1 : 0);

    public static long DepartureOf(long voyageNumber) => voyageNumber * VoyageMs;

    /// <summary>True from the departure time up to, not including, departure + 15:00.</summary>
    public static bool BoardingOpen(long utcMs) => utcMs - DepartureOf(VoyageNumber(utcMs)) < BoardingMs;

    public Voyage At(long voyageNumber)
    {
        var row = (int)(((voyageNumber + data.RouteTableOffset) % OceanData.CycleLength + OceanData.CycleLength) % OceanData.CycleLength);
        var (indigo, ruby) = data.RouteTable[row];
        return new Voyage(DepartureOf(voyageNumber), data.Routes[indigo], data.Routes[ruby]);
    }

    /// <summary>The voyage you can still board: the current one while its boarding window is open, else the next.</summary>
    public Voyage Boardable(long utcMs)
    {
        var vn = VoyageNumber(utcMs);
        return BoardingOpen(utcMs) ? At(vn) : At(vn + 1);
    }

    /// <summary>The next departure strictly after <paramref name="utcMs"/> (route.py's next_voyage).</summary>
    public Voyage Next(long utcMs) => At(VoyageNumber(utcMs) + 1);

    public IEnumerable<Voyage> Upcoming(long utcMs, int count)
    {
        var first = Boardable(utcMs);
        var vn = VoyageNumber(first.DepartureMs);
        for (var i = 0; i < count; i++)
            yield return At(vn + i);
    }
}
