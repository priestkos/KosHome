using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Configuration;

namespace KosHome.Apps.VenueLedger;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public List<Venue> Venues { get; set; } = new();

    /// <summary>Empty means: project every venue onto the system timezone - the same clock as the header.</summary>
    public string BoardZone { get; set; } = string.Empty;

    public bool Use24Hour { get; set; } = true;

    public bool IncludeTravelInExport { get; set; } = true;

    public bool IncludeNotesInExport { get; set; } = true;

    /// <summary>Remembered selection so reopening the window lands where the user left off.</summary>
    public string SelectedId { get; set; } = string.Empty;

    /// <summary>Default timezone for a brand-new venue: the system's own, read live.</summary>
    public string NewVenueZone { get; set; } = string.Empty;

    /// <summary>"Opens soon" alerts for favourites. Off until the user turns them on; older configs load as off.</summary>
    public bool AlertsEnabled { get; set; }

    /// <summary>How many minutes before a favourite opens the alert fires.</summary>
    public int AlertMinutes { get; set; } = 15;

    public AlertChannel AlertChannel { get; set; } = AlertChannel.Toast;

    /// <summary>
    /// Sessions already alerted ("venueId|opening UtcTicks" → opening UtcTicks), so a restart inside the warning window
    /// does not alert again. Entries are dropped once their session opens; older configs load with an empty list.
    /// </summary>
    public Dictionary<string, long> AlertedSessions { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Repairs anything a hand-edited config file could break. Runs once at load.</summary>
    public void Normalize()
    {
        Venues ??= new List<Venue>();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var venue in Venues)
        {
            if (venue is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(venue.Id) || !seen.Add(venue.Id))
            {
                venue.Id = Venue.NewId();
                seen.Add(venue.Id);
            }

            venue.Name ??= string.Empty;
            venue.Location ??= string.Empty;
            venue.World ??= string.Empty;
            venue.Website ??= string.Empty;
            venue.Discord ??= string.Empty;
            venue.Notes ??= string.Empty;
            venue.OpenTime ??= string.Empty;
            venue.CloseTime ??= string.Empty;
            venue.OpenZone ??= string.Empty;
            venue.CloseZone ??= string.Empty;

            // A district typed by hand ("lavender") is folded onto the canonical name so /li can build;
            // anything that is not exactly a district or a known alias is cleared rather than guessed.
            var district = Districts.Match(venue.District);
            venue.District = district ?? string.Empty;

            // An out-of-range ward or plot is unknown, not the nearest valid one: clamping 99 to 30 built a
            // travel command for a plot nobody named.
            if (venue.Ward is < 0 or > Districts.MaxWard) venue.Ward = 0;
            if (venue.Plot is < 0 or > Districts.MaxPlot) venue.Plot = 0;

            // Only the seven day bits mean anything.
            venue.Days &= Weekdays.All;

            venue.Tags ??= string.Empty;
            if (!Enum.IsDefined(venue.Kind)) venue.Kind = PropertyKind.House;
            if (venue.Unit is < 0 or > Address.MaxUnit) venue.Unit = 0;
        }

        Venues = Venues.Where(v => v is not null).ToList();

        if (SelectedId is null || Venues.All(v => v.Id != SelectedId))
        {
            SelectedId = Venues.FirstOrDefault()?.Id ?? string.Empty;
        }

        BoardZone ??= string.Empty;
        NewVenueZone ??= string.Empty;

        AlertMinutes = AlertPlanner.ClampLead(AlertMinutes);
        AlertedSessions ??= new Dictionary<string, long>(StringComparer.Ordinal); // the alert planner holds this instance
        if (!Enum.IsDefined(AlertChannel)) AlertChannel = AlertChannel.Toast;
    }

    public Venue? Selected => Venues.FirstOrDefault(v => v.Id == SelectedId);

    public Venue AddVenue()
    {
        var venue = new Venue
        {
            OpenZone = NewVenueZone,
            CloseZone = NewVenueZone,
        };

        Venues.Add(venue);
        SelectedId = venue.Id;
        return venue;
    }

    public void Remove(Venue venue)
    {
        var index = Venues.IndexOf(venue);
        if (index < 0) return;

        Venues.RemoveAt(index);

        var next = Venues.Count == 0 ? null : Venues[Math.Min(index, Venues.Count - 1)];
        SelectedId = next?.Id ?? string.Empty;
    }
}
