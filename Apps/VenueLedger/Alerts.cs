using System;
using System.Collections.Generic;
using System.Globalization;

namespace KosHome.Apps.VenueLedger;

/// <summary>Where an "opens soon" alert goes. Saved as a number: values are pinned, append only.</summary>
public enum AlertChannel
{
    Toast = 0,
    Chat = 1,
    Both = 2,
}

/// <summary>One alert to show: everything already worked out, so the caller only prints it.</summary>
public sealed record VenueAlert(string VenueId, string Name, DateTimeOffset Opens, string Text);

/// <summary>
/// Decides which favourites are about to open. Dalamud-free; the plugin calls <see cref="ShouldCheck"/> every frame
/// (a comparison, nothing else) and <see cref="Check"/> at most once a second. Each session alerts once: the key is the
/// venue id plus the session's opening instant, so tomorrow's session alerts again and a reload of the same window does
/// not repeat within this plugin session. Nothing is sent anywhere - the caller shows a toast or a local echo.
/// </summary>
public sealed class AlertPlanner
{
    public const int MaxLeadMinutes = 180;

    private readonly Dictionary<string, DateTimeOffset> fired = new(StringComparer.Ordinal);
    private long lastSecond = long.MinValue;

    public static int ClampLead(int minutes) => Math.Clamp(minutes, 1, MaxLeadMinutes);

    /// <summary>True once per wall-clock second.</summary>
    public bool ShouldCheck(DateTimeOffset now)
    {
        var second = now.ToUnixTimeSeconds();
        if (second == lastSecond) return false;
        lastSecond = second;
        return true;
    }

    public List<VenueAlert> Check(IReadOnlyList<Venue> venues, DateTimeOffset now, int leadMinutes, string? boardZoneId, bool use24Hour)
    {
        var alerts = new List<VenueAlert>();
        var lead = TimeSpan.FromMinutes(ClampLead(leadMinutes));

        foreach (var venue in venues)
        {
            if (venue is null || !venue.Favourite) continue;

            foreach (var session in Scheduler.Sessions(venue, now, daysBack: 0, daysForward: 1))
            {
                if (session.Opens <= now || session.Opens - lead > now) continue;

                var key = venue.Id + "|" + session.Opens.UtcTicks.ToString(CultureInfo.InvariantCulture);
                if (fired.ContainsKey(key)) continue;

                fired[key] = session.Opens;
                alerts.Add(new VenueAlert(venue.Id, venue.DisplayName, session.Opens, Text(venue, session.Opens, now, boardZoneId, use24Hour)));
            }
        }

        Prune(now);
        return alerts;
    }

    /// <summary>"Jade Parlour opens in 15 min (17:00 your time)." Minutes are rounded up, so 14m30s reads 15.</summary>
    private static string Text(Venue venue, DateTimeOffset opens, DateTimeOffset now, string? boardZoneId, bool use24Hour)
    {
        var minutes = (int)Math.Ceiling((opens - now).TotalMinutes);
        var local = TimeZoneInfo.ConvertTime(opens, ZoneBook.Resolve(boardZoneId));
        return venue.DisplayName + " opens in " + minutes.ToString(CultureInfo.InvariantCulture) + " min (" +
               ClockText.Format((int)local.TimeOfDay.TotalMinutes, use24Hour) + " your time).";
    }

    /// <summary>Keys for sessions that opened more than a day ago can never match again.</summary>
    private void Prune(DateTimeOffset now)
    {
        if (fired.Count < 64) return;

        var stale = new List<string>();
        foreach (var (key, opens) in fired)
        {
            if (opens < now.AddDays(-1)) stale.Add(key);
        }

        foreach (var key in stale) fired.Remove(key);
    }
}
