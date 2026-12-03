using System;
using System.Collections.Generic;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>Which routes of a ship the alarm rings for.</summary>
public enum AlarmFilter
{
    /// <summary>Never for this ship.</summary>
    None = 0,

    /// <summary>Every departure.</summary>
    All = 1,

    /// <summary>Only routes tagged "worth boarding" (a fabled fish or a best-for kind).</summary>
    WorthOnly = 2,

    /// <summary>Only the routes ticked in settings.</summary>
    Picked = 3,
}

/// <summary>The alarm settings the planner needs, copied out of the app's configuration.</summary>
public sealed record AlarmSettings(bool Enabled, int LeadMinutes, AlarmFilter Indigo, AlarmFilter Ruby, IReadOnlySet<uint> PickedRoutes);

/// <summary>One alarm to ring: this ship's route on this departure.</summary>
public sealed record AlarmCall(RouteFamily Family, Voyage Voyage, RouteDef Route, RouteTags Tags);

/// <summary>The alarm's chat/toast text. Pure, so the harness checks the wording against the schedule.</summary>
public static class AlarmText
{
    public static string Line(string ship, string routeName, long nowMs, Voyage voyage, TimeZoneInfo zone)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling((voyage.DepartureMs - nowMs) / 60_000.0));
        // DepartureMs is the even hour boarding opens; the ship sails when boarding closes 15 minutes later.
        return $"{ship} route: {routeName}, boarding opens in {minutes} min ({Text.LocalClock(voyage.DepartureMs, zone)}, closes {Text.LocalClock(voyage.BoardingClosesMs, zone)}).";
    }
}

/// <summary>
/// Decides when the departure alarm rings: once per departure and ship, from <c>LeadMinutes</c> before the departure up
/// to the departure itself. Polling again in the window does not ring twice for the same departure; a window that passed while
/// the game was closed is not rung late. The memory is per instance, so switching the app off and on inside a window
/// rings that departure once more.
/// </summary>
public sealed class AlarmPlanner(Schedule schedule, OceanData data)
{
    private readonly long[] lastRung = [long.MinValue, long.MinValue];
    private readonly Dictionary<uint, RouteTags> tagCache = [];

    public IReadOnlyList<AlarmCall> Poll(long utcMs, AlarmSettings settings)
    {
        var calls = new List<AlarmCall>();
        if (!settings.Enabled || settings.LeadMinutes <= 0)
            return calls;

        var next = schedule.Next(utcMs);
        var lead = settings.LeadMinutes * 60_000L;
        if (utcMs < next.DepartureMs - lead || utcMs >= next.DepartureMs)
            return calls;

        foreach (var family in new[] { RouteFamily.Indigo, RouteFamily.Ruby })
        {
            if (lastRung[(int)family] == next.DepartureMs)
                continue;
            var route = next.Route(family);
            var tags = TagsOf(route);
            var filter = family == RouteFamily.Indigo ? settings.Indigo : settings.Ruby;
            var wanted = filter switch
            {
                AlarmFilter.All => true,
                AlarmFilter.WorthOnly => tags.Worth,
                AlarmFilter.Picked => settings.PickedRoutes.Contains(route.Id),
                _ => false,
            };
            if (!wanted)
                continue;
            lastRung[(int)family] = next.DepartureMs;
            calls.Add(new AlarmCall(family, next, route, tags));
        }

        return calls;
    }

    public RouteTags TagsOf(RouteDef route)
    {
        if (!tagCache.TryGetValue(route.Id, out var tags))
            tagCache[route.Id] = tags = Worth.Tag(data, route);
        return tags;
    }
}
