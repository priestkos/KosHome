namespace KosHome.Apps.InventorySearchBar.Core;

/// <summary>Which display slots of one bag light up, in the order the game draws them (the bag's sort order, not its
/// storage order). Slot d sits in grid d / perGrid, cell d % perGrid.</summary>
public sealed class HitMap
{
    private readonly bool[] hits;

    private HitMap(bool[] hits, int perGrid)
    {
        this.hits = hits;
        PerGrid = perGrid;
    }

    public int PerGrid { get; }
    public int Count => hits.Length;
    public int Matches => hits.Count(h => h);

    /// <param name="itemAt">The item drawn at display slot d, or null for an empty slot.</param>
    public static HitMap Build(int count, int perGrid, Func<int, ItemFacts?> itemAt, SearchQuery query)
    {
        if (perGrid <= 0)
            throw new ArgumentOutOfRangeException(nameof(perGrid));
        var hits = new bool[Math.Max(0, count)];
        for (var d = 0; d < hits.Length; d++)
            hits[d] = query.Matches(itemAt(d));
        return new HitMap(hits, perGrid);
    }

    public bool IsHit(int grid, int cell) =>
        cell >= 0 && cell < PerGrid && grid >= 0 && grid * PerGrid + cell < hits.Length && hits[grid * PerGrid + cell];

    public bool GridHasHit(int grid)
    {
        for (var cell = 0; cell < PerGrid; cell++)
            if (IsHit(grid, cell))
                return true;
        return false;
    }

    /// <summary>A tab showing grids [first, first + span): lit when any of them holds a match.</summary>
    public bool TabHasHit(int first, int span)
    {
        for (var g = first; g < first + span; g++)
            if (GridHasHit(g))
                return true;
        return false;
    }
}
