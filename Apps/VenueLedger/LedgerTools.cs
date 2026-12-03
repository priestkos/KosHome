using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.VenueLedger;

public enum ShowFilter
{
    All = 0,
    OpenNow = 1,
    Tonight = 2,
    Favourites = 3,
}

public enum ListSort
{
    Ledger = 0,
    Name = 1,
    OpensNext = 2,
}

/// <summary>Filtering and sorting for the ledger list and the board. Dalamud-free.</summary>
public static class ListView
{
    /// <summary>"Tonight" runs to 06:00 on the board clock: tomorrow's 06:00, or today's when it is still before it.</summary>
    public const int TonightEndsHour = 6;

    public static DateTimeOffset TonightEnd(DateTimeOffset now, TimeZoneInfo boardZone)
    {
        var local = TimeZoneInfo.ConvertTime(now, boardZone);
        var end = ZoneBook.AtLocal(local.Date.AddHours(TonightEndsHour), boardZone);
        return end > now ? end : ZoneBook.AtLocal(local.Date.AddDays(1).AddHours(TonightEndsHour), boardZone);
    }

    public static List<VenueRow> Apply(IReadOnlyList<VenueRow> rows, ShowFilter show, string? tag, string? text,
        ListSort sort, DateTimeOffset now, TimeZoneInfo boardZone)
    {
        var tonightEnd = TonightEnd(now, boardZone);
        var needle = text?.Trim() ?? string.Empty;

        var kept = new List<VenueRow>();
        foreach (var row in rows)
        {
            var venue = row.Venue;
            var keep = show switch
            {
                ShowFilter.OpenNow => row.IsOpen,
                ShowFilter.Tonight => row.IsOpen || row.Status is { State: VenueState.Closed, Session: { } next } && next.Opens < tonightEnd,
                ShowFilter.Favourites => venue.Favourite,
                _ => true,
            };

            if (keep && !string.IsNullOrWhiteSpace(tag)) keep = TagList.Has(venue.Tags, tag);

            if (keep && needle.Length > 0)
            {
                keep = venue.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                       venue.Location.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                       venue.Tags.Contains(needle, StringComparison.OrdinalIgnoreCase);
            }

            if (keep) kept.Add(row);
        }

        return sort switch
        {
            ListSort.Name => kept.OrderBy(r => r.Venue.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
            ListSort.OpensNext => kept.OrderByDescending(r => r.IsOpen)
                .ThenBy(r => r.Status.Session?.Opens ?? DateTimeOffset.MaxValue).ToList(),
            _ => kept,
        };
    }

    /// <summary>Every tag in the ledger, once, sorted - for the tag picker.</summary>
    public static IReadOnlyList<string> AllTags(IEnumerable<Venue> venues)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tags = new List<string>();
        foreach (var venue in venues)
        {
            foreach (var tag in TagList.Parse(venue.Tags))
            {
                if (seen.Add(tag)) tags.Add(tag);
            }
        }

        tags.Sort(StringComparer.OrdinalIgnoreCase);
        return tags;
    }
}

/// <summary>
/// One-step undo for Delete, held in memory only: it is gone when the plugin unloads, and a second delete replaces it.
/// </summary>
public sealed class DeleteUndo
{
    private Venue? venue;
    private int index;

    public bool CanUndo => venue is not null;

    public string Name => venue?.DisplayName ?? string.Empty;

    public void Delete(Configuration config, Venue target)
    {
        var at = config.Venues.IndexOf(target);
        if (at < 0) return;

        config.Remove(target);
        venue = target;
        index = at;
    }

    /// <summary>Puts the venue back where it was (or at the end if the ledger has shrunk) and selects it.</summary>
    public Venue? Restore(Configuration config)
    {
        var restored = venue;
        if (restored is null) return null;

        venue = null;
        if (config.Venues.Any(v => v.Id == restored.Id)) restored.Id = Venue.NewId();

        config.Venues.Insert(Math.Clamp(index, 0, config.Venues.Count), restored);
        config.SelectedId = restored.Id;
        return restored;
    }
}
