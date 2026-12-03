using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.VenueLedger;

/// <summary>
/// One World sheet row as the plugin reads it: <c>IsPublic</c>, and the data centre from the sheet's unnamed
/// <c>Unknown0</c> column (→ WorldDCGroupType). The named <c>DataCenter</c> column is not used: in the installed client
/// and on xivapi v2 it still files Lich under Chaos and Halicarnassus under Aether, while <c>Unknown0</c> gives Light
/// and Dynamis - the column Lifestream and ECommons' "visual" data-centre helpers compare.
/// </summary>
public readonly record struct WorldRow(uint Id, string Name, bool IsPublic, uint DataCentreId, string DataCentre);

public sealed record WorldEntry(uint Id, string Name, uint DataCentreId, string DataCentre)
{
    /// <summary>"Mateus (Crystal)".</summary>
    public string Label => Name + " (" + DataCentre + ")";
}

/// <summary>The public worlds, grouped by data centre. Dalamud-free so the harness can build one from plain rows.</summary>
public sealed class WorldBook
{
    private readonly Dictionary<string, WorldEntry> byName = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<WorldEntry> Worlds { get; private init; } = Array.Empty<WorldEntry>();

    public static WorldBook From(IEnumerable<WorldRow> rows)
    {
        var worlds = rows
            .Where(r => r.IsPublic && !string.IsNullOrWhiteSpace(r.Name) && !string.IsNullOrWhiteSpace(r.DataCentre))
            .Select(r => new WorldEntry(r.Id, r.Name.Trim(), r.DataCentreId, r.DataCentre.Trim()))
            .OrderBy(w => w.DataCentre, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var book = new WorldBook { Worlds = worlds };
        foreach (var world in worlds) book.byName.TryAdd(world.Name, world);
        return book;
    }

    public WorldEntry? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : byName.GetValueOrDefault(name.Trim());

    /// <summary>
    /// A warning when the venue's world is on another data centre than the one the player stands on; null when they
    /// match or either world is unknown (free text that is not a world, or not logged in).
    /// </summary>
    public string? DataCentreWarning(string? venueWorld, string? currentWorld)
    {
        var venue = Find(venueWorld);
        var here = Find(currentWorld);
        if (venue is null || here is null || venue.DataCentreId == here.DataCentreId) return null;

        return venue.Name + " is on " + venue.DataCentre + "; you are on " + here.Name + " (" + here.DataCentre +
               "). Getting there needs data-centre travel.";
    }
}
