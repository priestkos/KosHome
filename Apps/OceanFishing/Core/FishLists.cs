using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>The overlay's fish tabs.</summary>
public enum FishTab
{
    Spectral = 0,
    Intuition = 1,
    Missions = 2,
    All = 3,
}

/// <summary>Which fish each tab lists for one stop. Pure, so the harness checks the lists against the data.</summary>
public static class FishLists
{
    /// <summary>
    /// Fish for a tab at a stop, best first (stars, then points). Fish that do not bite at the stop's time are left out.
    /// Spectral: the spectral current's fish. Intuition: fish that need Fisher's Intuition, normal and spectral. Missions:
    /// fish that count for an active, unfinished mission (spectral ones only while a current runs). All: both spots.
    /// </summary>
    public static IReadOnlyList<FishInfo> For(OceanData data, StopDef stop, FishTab tab, bool spectralActive,
                                              IReadOnlyList<(MissionRule Rule, int Progress)> missions)
    {
        if (!data.IkdSpots.TryGetValue(stop.IkdSpot, out var spot))
            return [];
        var normal = data.FishAt(spot.NormalSpot).Where(f => f.BitesAt(stop.Time));
        var spectral = data.FishAt(spot.SpectralSpot).Where(f => f.BitesAt(stop.Time));
        IEnumerable<FishInfo> list = tab switch
        {
            FishTab.Spectral => spectral,
            FishTab.Intuition => normal.Concat(spectral).Where(f => f.Intuition is not null),
            FishTab.Missions => (spectralActive ? normal.Concat(spectral) : normal)
                .Where(f => missions.Any(m => m.Progress < m.Rule.Total && m.Rule.Matches(f))),
            _ => normal.Concat(spectral),
        };
        return list.OrderByDescending(f => f.Stars).ThenByDescending(f => f.Points).ThenBy(f => f.Item).ToList();
    }

    /// <summary>The tab to open on: Spectral while a current runs, otherwise All.</summary>
    public static FishTab DefaultTab(bool spectralActive) => spectralActive ? FishTab.Spectral : FishTab.All;
}
