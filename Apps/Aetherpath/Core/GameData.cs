using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Plugin.Services;

using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel.Sheets;

namespace KosHome.Apps.Aetherpath.Core;

/// <summary>
/// Sheet-level lookups: aetheryte names, the zone/region a territory belongs to, which
/// aetherytes sit in which zone, and which zones touch. Everything here is static game data -
/// no memory reads.
/// </summary>
public sealed class GameData : IDisposable
{
    private static readonly IReadOnlyCollection<byte> NoGroups = Array.Empty<byte>();

    private readonly Dictionary<uint, AetheryteInfo> byId = new();
    private readonly Dictionary<uint, ZoneInfo> zonesByTerritory = new();
    private readonly List<AetheryteInfo> all = new();
    private readonly List<ZoneInfo> zones = new();

    private readonly Dictionary<uint, string> territoryNames = new();
    private readonly Dictionary<ushort, string> zoneNamesByTerritory = new();
    private readonly Dictionary<uint, string> regionNamesByTerritory = new();
    private readonly Dictionary<uint, HashSet<byte>> aethernetGroupsByTerritory = new();

    private readonly CancellationTokenSource cancel = new();

    /// <summary>Zone exits as (from territory, to territory), read from each zone's planmap.lgb. Null until loaded.</summary>
    private volatile HashSet<(uint From, uint To)>? exits;

    public IReadOnlyList<AetheryteInfo> AllAetherytes => this.all;
    public IReadOnlyList<ZoneInfo> AllZones => this.zones;

    /// <summary>True once the zone exits have been read; until then only same-zone and aethernet links count.</summary>
    public bool ExitsReady => this.exits != null;

    public int ExitLinkCount => this.exits?.Count ?? 0;

    public GameData()
    {
        this.EnsureLoaded();
    }

    private bool built;
    private bool exitsStarted;

    /// <summary>
    /// Sheet data may not be readable the instant the plugin loads, so this retries on demand
    /// instead of leaving an empty index for the rest of the session.
    /// </summary>
    public void EnsureLoaded()
    {
        if (!this.built)
        {
            try
            {
                this.Build();
                this.built = true;
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Aetherpath] Failed to build sheet index; will retry.");
            }
        }

        if (this.built && !this.exitsStarted)
        {
            this.exitsStarted = true;
            var token = this.cancel.Token;
            Task.Run(() => this.LoadExits(token), token);
        }
    }

    public void Dispose()
    {
        this.cancel.Cancel();
        this.cancel.Dispose();
    }

    public AetheryteInfo? Get(uint aetheryteId) => this.byId.GetValueOrDefault(aetheryteId);

    public string TerritoryName(uint territoryId) => this.territoryNames.GetValueOrDefault(territoryId, $"Territory {territoryId}");

    public string ZoneName(uint territoryId) => this.zoneNamesByTerritory.GetValueOrDefault((ushort)territoryId, this.TerritoryName(territoryId));

    public bool ExitBetween(uint from, uint to) => this.exits?.Contains((from, to)) ?? false;

    public IReadOnlyCollection<byte> AethernetGroups(uint territoryId)
        => this.aethernetGroupsByTerritory.TryGetValue(territoryId, out var groups) ? groups : NoGroups;

    /// <summary>Same territory, one zone exit apart, or on one aethernet network.</summary>
    public bool WalkLinked(uint fromTerritory, uint toTerritory)
        => SlotLogic.WalkLinked(fromTerritory, toTerritory, this.ExitBetween, this.AethernetGroups);

    /// <summary>Main aetherytes you can teleport to and then walk / take the aethernet into this territory from.</summary>
    public HashSet<uint> WalkInCandidates(uint territoryId)
        => SlotLogic.WalkInCandidateIds(
            territoryId,
            this.all.Select(a => (a.Id, a.TerritoryId, a.IsAetheryte, a.Invisible)),
            this.ExitBetween,
            this.AethernetGroups);

    /// <summary>Other main aetherytes from which this one is a walk or an aethernet hop away.</summary>
    public IEnumerable<uint> WalkNeighbours(uint aetheryteId)
    {
        var self = this.Get(aetheryteId);
        if (self == null || self.TerritoryId == 0)
            return Array.Empty<uint>();

        return this.WalkInCandidates(self.TerritoryId).Where(id => id != aetheryteId);
    }

    private void Build()
    {
        this.all.Clear();
        this.byId.Clear();
        this.zones.Clear();
        this.zonesByTerritory.Clear();
        this.aethernetGroupsByTerritory.Clear();

        var aetheryteSheet = Plugin.DataManager.GetExcelSheet<Aetheryte>();
        var zoneOfTerritory = new Dictionary<uint, string>();
        var regionOfTerritory = new Dictionary<uint, string>();

        // 1. territory -> names. PlaceNameZone is the broad region ("La Noscea", "Norvrandt"), not
        //    the map zone; it is used for labels only, never to decide what is walkable.
        var territorySheet = Plugin.DataManager.GetExcelSheet<TerritoryType>();
        foreach (var tt in territorySheet)
        {
            var tId = tt.RowId;
            var tName = SafeName(tt.PlaceName);
            var zoneName = SafeName(tt.PlaceNameZone);
            var regionName = SafeName(tt.PlaceNameRegion);

            if (tName.Length > 0)
                this.territoryNames[tId] = tName;
            if (zoneName.Length > 0)
                zoneOfTerritory[tId] = zoneName;
            if (regionName.Length > 0)
                regionOfTerritory[tId] = regionName;

            this.zoneNamesByTerritory[(ushort)tId] = zoneName.Length > 0 ? zoneName : tName;
            this.regionNamesByTerritory[tId] = regionName;
        }

        // 2. aetherytes and aethernet shards
        foreach (var row in aetheryteSheet)
        {
            if (row.RowId == 0)
                continue;

            var territory = row.Territory;
            var territoryId = territory.RowId;
            // Aethernet shards carry their name in AethernetName; PlaceName is empty for them.
            var name = SafeName(row.PlaceName);
            if (name.Length == 0 && !row.IsAetheryte)
                name = SafeName(row.AethernetName);
            if (name.Length == 0)
                continue;

            var info = new AetheryteInfo
            {
                Id = row.RowId,
                Name = name,
                TerritoryId = territoryId,
                TerritoryName = territoryId != 0 ? this.TerritoryName(territoryId) : string.Empty,
                ZoneName = territoryId != 0 ? zoneOfTerritory.GetValueOrDefault(territoryId, string.Empty) : string.Empty,
                RegionName = territoryId != 0 ? regionOfTerritory.GetValueOrDefault(territoryId, string.Empty) : string.Empty,
                IsAetheryte = row.IsAetheryte,
                Invisible = row.Invisible,
                AetherstreamX = row.AetherstreamX,
                AetherstreamY = row.AetherstreamY,
                IsCityAetheryte = row.AethernetGroup != 0,
                AethernetGroup = row.AethernetGroup,
            };

            this.byId[row.RowId] = info;
            this.all.Add(info);

            if (info.Invisible || territoryId == 0)
                continue;

            if (info.AethernetGroup != 0)
            {
                if (!this.aethernetGroupsByTerritory.TryGetValue(territoryId, out var groups))
                    this.aethernetGroupsByTerritory[territoryId] = groups = new HashSet<byte>();
                groups.Add(info.AethernetGroup);
            }

            if (!info.IsAetheryte)
                continue;

            this.ZoneFor(territoryId).AetheryteIds.Add(row.RowId);
        }

        // 3. city districts with only aethernet shards (Limsa Upper Decks, Old Gridania, ...):
        //    pickable as destinations, reached through the city aetheryte on the same network.
        foreach (var shard in this.all.Where(a => !a.IsAetheryte && !a.Invisible && a.TerritoryId != 0 && a.AethernetGroup != 0))
        {
            if (this.zonesByTerritory.ContainsKey(shard.TerritoryId))
                continue;

            var hasCityAetheryte = this.all.Any(a => a.IsAetheryte && !a.Invisible && a.AethernetGroup == shard.AethernetGroup);
            if (hasCityAetheryte)
                this.ZoneFor(shard.TerritoryId).HasAetheryte = false;
        }

        this.zones.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        Plugin.Log.Debug($"[Aetherpath] indexed {this.all.Count} aetheryte rows across {this.zones.Count} zones.");
    }

    private ZoneInfo ZoneFor(uint territoryId)
    {
        if (!this.zonesByTerritory.TryGetValue(territoryId, out var zone))
        {
            zone = new ZoneInfo
            {
                TerritoryId = territoryId,
                Name = this.TerritoryName(territoryId),
                RegionName = this.regionNamesByTerritory.GetValueOrDefault(territoryId, string.Empty),
            };
            this.zonesByTerritory[territoryId] = zone;
            this.zones.Add(zone);
        }

        return zone;
    }

    /// <summary>
    /// Reads every zone's planmap.lgb once (off the framework thread) and keeps each ExitRange's
    /// destination territory. Several TerritoryType rows can share one map; each gets the links.
    /// </summary>
    private void LoadExits(CancellationToken token)
    {
        try
        {
            var byLevel = new Dictionary<string, List<uint>>(StringComparer.Ordinal);
            foreach (var tt in Plugin.DataManager.GetExcelSheet<TerritoryType>())
            {
                var bg = tt.Bg.ToString();
                var cut = bg.IndexOf("/level/", StringComparison.Ordinal);
                if (cut < 0)
                    continue;

                var path = $"bg/{bg[..(cut + 7)]}planmap.lgb";
                if (!byLevel.TryGetValue(path, out var rows))
                    byLevel[path] = rows = new List<uint>();
                rows.Add(tt.RowId);
            }

            var found = new HashSet<(uint, uint)>();
            foreach (var (path, rows) in byLevel)
            {
                token.ThrowIfCancellationRequested();

                LgbFile? lgb;
                try
                {
                    lgb = Plugin.DataManager.GetFile<LgbFile>(path);
                }
                catch
                {
                    continue;
                }

                if (lgb == null)
                    continue;

                foreach (var layer in lgb.Layers)
                {
                    foreach (var obj in layer.InstanceObjects)
                    {
                        if (obj.AssetType != LayerEntryType.ExitRange || obj.Object is not LayerCommon.ExitRangeInstanceObject exit || exit.TerritoryType == 0)
                            continue;

                        foreach (var from in rows)
                        {
                            if (from != exit.TerritoryType)
                                found.Add((from, exit.TerritoryType));
                        }
                    }
                }
            }

            this.exits = found;
            Plugin.Log.Debug($"[Aetherpath] read {found.Count} zone exit links from {byLevel.Count} maps.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Aetherpath] could not read zone exits; walk-ins limited to same zone and aethernet.");
            this.exits = new HashSet<(uint, uint)>();
        }
    }

    private static string SafeName(Lumina.Excel.RowRef<PlaceName> reference)
    {
        try
        {
            var row = reference.ValueNullable;
            return row?.Name.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
