using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.VenueLedger;

public enum ShowFilter
{
    All = 0,
    OpenNow = 1,
    Next12Hours = 2,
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
    /// <summary>"Next 12 hours": open now, or opening within this many hours of now. A rolling window rather than a
    /// cut-off on the board clock, so venues in another region's evening are not hidden (the user's choice).</summary>
    public const int WindowHours = 12;

    public static DateTimeOffset WindowEnd(DateTimeOffset now) => now.AddHours(WindowHours);

    public static List<VenueRow> Apply(IReadOnlyList<VenueRow> rows, ShowFilter show, string? tag, string? text,
        ListSort sort, DateTimeOffset now)
    {
        var windowEnd = WindowEnd(now);
        var needle = text?.Trim() ?? string.Empty;

        var kept = new List<VenueRow>();
        foreach (var row in rows)
        {
            var venue = row.Venue;
            var keep = show switch
            {
                ShowFilter.OpenNow => row.IsOpen,
                ShowFilter.Next12Hours => row.IsOpen || row.Status is { State: VenueState.Closed, Session: { } next } && next.Opens <= windowEnd,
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
/// The Delete button's "Confirm delete" step. It remembers which venue Delete was pressed on and deletes only that
/// one, and only while it is still the selected venue: New venue, Duplicate, Undo delete or a click in the list all
/// change the selection, and any change disarms it for good (selecting the venue again does not re-arm).
/// </summary>
public sealed class DeleteConfirm
{
    private string? armedId;

    /// <summary>True while armed for <paramref name="selectedId"/>; a different selection disarms.</summary>
    public bool IsArmed(string? selectedId)
    {
        if (armedId is not null && armedId != selectedId) armedId = null;
        return armedId is not null;
    }

    public void Arm(Venue venue) => armedId = venue.Id;

    public void Disarm() => armedId = null;

    /// <summary>The venue to delete now, or null. Used once: the confirmation disarms either way.</summary>
    public Venue? Take(Configuration config)
    {
        var id = armedId;
        armedId = null;
        if (id is null || id != config.SelectedId) return null;
        return config.Venues.FirstOrDefault(v => v.Id == id);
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
