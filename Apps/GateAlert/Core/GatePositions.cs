using System;
using System.Collections.Generic;

namespace KosHome.Apps.GateAlert.Core;

/// <summary>
/// One GATE's fixed map marker in The Gold Saucer: the Level row the game marks it with and that row's world X/Z.
/// <see cref="Location"/> is set only for a GATE that runs in more than one place; it is compared with the place the
/// attendant's start line names (English text, see <see cref="GateLexicon.English"/>).
/// </summary>
public readonly record struct GateFixedPosition(string GateName, string? Location, uint LevelId, float WorldX, float WorldZ);

/// <summary>
/// Map flags for alerts that come from the attendant's chat line alone (no game-state read), so the existing
/// <see cref="GateMapLink"/> path can still build a link. Each row is sourced twice:
///   - Game data (installed client, Lumina): GFATE sheet, GFATEParams[] entry with Icon 71311, LGBPopRange = a Level row
///     in territory 144, map 196; X/Z below are that Level row's values. Map 196: SizeFactor 400, OffsetX/Y 0.
///   - Guide coordinates for the GATE's entry NPC (Console Games Wiki NPC/GATE pages; The Slice Is Right also the
///     Lodestone Patch 5.1 notes), each within 0.5 map units of the Level row converted the way MapLinkPayload does.
/// Left out: Cliffhanger in Round Square (Level 4982056 at map 5.8, 4.5): only a whole-number guide coordinate
/// ("5-4", Gamer Escape) was found. Leap of Faith and Air Force One are instanced; their row is the entry NPC.
/// </summary>
public static class GatePositions
{
    /// <summary>Map row of The Gold Saucer (TerritoryType 144's Map, verified with Lumina).</summary>
    public const uint GoldSaucerMapId = 196;

    public static readonly IReadOnlyList<GateFixedPosition> Table =
    [
        // Stricken Schoolgirl (7.1, 7.0); Level -> (7.12, 7.03).
        new("Cliffhanger", "Wonder Square East", 4982059, 49.6006f, 45.0887f),

        // Supercilious Spellweaver (7.6, 4.7); Level -> (7.68, 4.73).
        new("Any Way the Wind Blows", null, 5126495, 77.5934f, -69.821f),

        // Strangely Garbed Gentleman (7.6, 4.7); Level -> (7.68, 4.73).
        new("The Slice Is Right", null, 8138065, 77.8934f, -69.821f),

        // Sabotender Guia (4.9, 4.8), the registration NPC for both; Level -> (4.97, 4.82).
        new("Leap of Faith", null, 7621822, -57.8622f, -65.3993f),
        new("Air Force One", null, 7773571, -57.8622f, -65.3993f),
    ];

    /// <summary>The fixed flag for a named GATE announcement; false for the generic line, unknown names or places.</summary>
    public static bool TryFind(GateAnnouncement? announcement, out GateMapPoint point)
    {
        point = default;
        if (announcement is null || announcement.IsGeneric)
            return false;

        foreach (var row in Table)
        {
            if (!string.Equals(row.GateName, announcement.GateName?.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            if (row.Location is not null
                && !string.Equals(row.Location, announcement.Location?.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            return GateMapLink.TryBuild(GateCatalog.GoldSaucerTerritoryId, GoldSaucerMapId, row.WorldX, row.WorldZ, out point);
        }

        return false;
    }

    /// <summary>
    /// The point the alert links to: nothing unless the map link option is on; the game's own marker when it was read;
    /// otherwise the fixed flag for the announced GATE.
    /// </summary>
    public static GateMapPoint? ForAlert(bool showMapLink, GateMapPoint? directorPoint, GateAnnouncement? announcement)
    {
        if (!showMapLink)
            return null;

        if (directorPoint is { } live)
            return live;

        return TryFind(announcement, out var point) ? point : null;
    }
}
