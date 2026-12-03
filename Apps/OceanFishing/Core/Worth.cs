using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>A fabled (five-star) fish this voyage can reach: it bites in a stop's spectral current at that stop's time.</summary>
public sealed record FabledChance(uint Item, int StopIndex);

/// <summary>A content-bonus kind of fish ("Shark", "Squid" ...) this voyage is best for, with how many such fish bite
/// in its spectral currents at its stops' times.</summary>
public sealed record CategoryChance(string Category, int SpectralFish);

/// <summary>The "worth boarding?" line for one route.</summary>
public sealed record RouteTags(IReadOnlyList<FabledChance> Fabled, IReadOnlyList<CategoryChance> Categories)
{
    public bool Worth => Fabled.Count > 0 || Categories.Count > 0;
}

/// <summary>
/// Tags a route from our data alone. Fabled: every five-star fish in a stop's spectral current whose times include the
/// stop's time. Best for: the fish kind with the most spectral-current fish across the three stops at their times, when
/// that is at least <see cref="MinCategoryFish"/> (ties all count). On the nine Ruby routes this reproduces the
/// spreadsheet's route labels except one extra (Squid next to Shrimp on the Shrimp / Hells' Claw route); the harness
/// checks every route against that hand-checked list.
/// </summary>
public static class Worth
{
    public const int MinCategoryFish = 3;

    public static RouteTags Tag(OceanData data, RouteDef route)
    {
        var fabled = new List<FabledChance>();
        var counts = new Dictionary<string, int>();
        for (var i = 0; i < route.Stops.Count; i++)
        {
            var stop = route.Stops[i];
            if (!data.IkdSpots.TryGetValue(stop.IkdSpot, out var spot))
                continue;
            foreach (var fish in data.FishAt(spot.SpectralSpot).Where(f => f.BitesAt(stop.Time)))
            {
                if (fish.Stars >= 5)
                    fabled.Add(new FabledChance(fish.Item, i));
                foreach (var c in fish.Categories)
                    counts[c] = counts.GetValueOrDefault(c) + 1;
            }
        }

        var max = counts.Count == 0 ? 0 : counts.Values.Max();
        var cats = max < MinCategoryFish
            ? []
            : counts.Where(kv => kv.Value == max).Select(kv => new CategoryChance(kv.Key, kv.Value))
                    .OrderBy(c => c.Category, System.StringComparer.Ordinal).ToList();
        return new RouteTags(fabled, cats);
    }
}
