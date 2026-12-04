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
/// venue id plus the session's opening instant, so tomorrow's session alerts again and an edited opening time is a new
/// session. The keys live in the saved configuration (<see cref="Configuration.AlertedSessions"/>), so switching the app
/// off and on, or restarting the game, inside the warning window does not repeat an alert. A key is dropped once its
/// session has opened, because it can never match again. Nothing is sent anywhere - the caller shows a toast or a
/// local echo.
/// </summary>
public sealed class AlertPlanner
{
    public const int MaxLeadMinutes = 180;

    /// <summary>Key "venueId|opening UtcTicks" → opening UtcTicks. Shared with the saved configuration.</summary>
    private readonly IDictionary<string, long> fired;
    private long lastSecond = long.MinValue;

    /// <summary>A planner that remembers only for its own lifetime (tests, previews).</summary>
    public AlertPlanner() : this(new Dictionary<string, long>(StringComparer.Ordinal)) { }

    /// <summary>A planner over the saved alerted-sessions list; the caller saves the config when <see cref="Changed"/>.</summary>
    public AlertPlanner(IDictionary<string, long> alerted) => fired = alerted ?? new Dictionary<string, long>(StringComparer.Ordinal);

    /// <summary>True when the last <see cref="Check"/> added or dropped a key, so the saved list needs writing.</summary>
    public bool Changed { get; private set; }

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
        Changed = Prune(now);

        foreach (var venue in venues)
        {
            if (venue is null || !venue.Favourite) continue;

            foreach (var session in Scheduler.Sessions(venue, now, daysBack: 0, daysForward: 1))
            {
                if (session.Opens <= now || session.Opens - lead > now) continue;

                var key = venue.Id + "|" + session.Opens.UtcTicks.ToString(CultureInfo.InvariantCulture);
                if (fired.ContainsKey(key)) continue;

                fired[key] = session.Opens.UtcTicks;
                Changed = true;
                alerts.Add(new VenueAlert(venue.Id, venue.DisplayName, session.Opens, Text(venue, session.Opens, now, boardZoneId, use24Hour)));
            }
        }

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

    /// <summary>
    /// Drops keys whose session has already opened: <see cref="Check"/> skips opened sessions, so they can never match
    /// again. This also keeps the saved list to a handful of entries. Returns true when anything was dropped.
    /// </summary>
    private bool Prune(DateTimeOffset now)
    {
        if (fired.Count == 0) return false;

        var nowTicks = now.UtcTicks;
        var stale = new List<string>();
        foreach (var (key, opens) in fired)
        {
            if (opens <= nowTicks) stale.Add(key);
        }

        foreach (var key in stale) fired.Remove(key);
        return stale.Count > 0;
    }
}
