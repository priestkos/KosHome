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

    private readonly Dictionary<uint, TelepoPoint> telepoPoints = new();
    private readonly Dictionary<byte, TelepoRelayRow> telepoRelays = new();

    private readonly CancellationTokenSource cancel = new();

    /// <summary>Zone exits as (from territory, to territory), read from each zone's planmap.lgb. Null until loaded.</summary>
    private volatile HashSet<(uint From, uint To)>? exits;

    /// <summary>Where each exit stands and where it drops you, by (from, to). Set together with <see cref="exits"/>.</summary>
    private volatile Dictionary<(uint From, uint To), List<ExitLink>>? exitLinks;

    /// <summary>Aetheryte and aethernet shard positions (planmap.lgb Aetheryte objects, keyed by Aetheryte row).</summary>
    private volatile Dictionary<uint, Pos>? aetherytePositions;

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

    /// <summary>True when the fee sheets were read, so <see cref="TeleportBase"/> can be tried.</summary>
    public bool HasFeeSheets => this.telepoPoints.Count > 0 && this.telepoRelays.Count > 0;

    /// <summary>The game's undiscounted teleport fee between two territories (see <see cref="TeleportFee"/>).</summary>
    public long? TeleportBase(uint fromTerritory, uint toTerritory)
        => TeleportFee.Base(
            fromTerritory,
            toTerritory,
            t => this.telepoPoints.TryGetValue(t, out var p) ? p : null,
            r => this.telepoRelays.GetValueOrDefault(r));

    /// <summary>Where an aetheryte or shard stands, once the maps are read.</summary>
    public Pos? PositionOf(uint aetheryteId)
        => this.aetherytePositions is { } positions && positions.TryGetValue(aetheryteId, out var p) ? p : null;

    /// <summary>
    /// Straight-line walk from a point in one zone to a goal in another (null goal = just get into the zone),
    /// through a zone exit or the aethernet. See <see cref="TravelTime.Walk"/>.
    /// </summary>
    public (double? Yalms, int ExtraLoads) Walk(uint fromTerritory, Pos? start, uint toTerritory, Pos? goal)
    {
        var links = this.exitLinks;
        IReadOnlyList<ExitLink> forward = links != null && links.TryGetValue((fromTerritory, toTerritory), out var f) ? f : Array.Empty<ExitLink>();
        IReadOnlyList<ExitLink> back = links != null && links.TryGetValue((toTerritory, fromTerritory), out var b) ? b : Array.Empty<ExitLink>();

        var fromGroups = this.AethernetGroups(fromTerritory);
        var shared = this.AethernetGroups(toTerritory).Any(g => g != 0 && fromGroups.Contains(g));
        var shards = shared
            ? this.all
                .Where(a => a.TerritoryId == toTerritory && a.AethernetGroup != 0 && fromGroups.Contains(a.AethernetGroup) && !a.Invisible)
                .Select(a => this.PositionOf(a.Id))
                .Where(p => p != null)
                .Select(p => p!.Value)
                .ToList()
            : new List<Pos>();

        return TravelTime.Walk(fromTerritory, start, toTerritory, goal, forward, back, shards, shared);
    }

    /// <summary>"Western Thanalan (12.3, 14.5)": a map-flag label in the game's map coordinates.</summary>
    public string FlagLabel(uint territoryId, uint mapId, Pos position)
    {
        var name = this.TerritoryName(territoryId);
        try
        {
            var map = mapId != 0
                ? Plugin.DataManager.GetExcelSheet<Map>().GetRowOrDefault(mapId)
                : Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId)?.Map.ValueNullable;
            if (map is { } m)
            {
                var coords = Dalamud.Utility.MapUtil.WorldToMap(new System.Numerics.Vector2(position.X, position.Z), m);
                return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name} ({coords.X:0.0}, {coords.Y:0.0})");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Aetherpath] could not convert the flag to map coordinates.");
        }

        return name;
    }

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

        // 4. the teleport fee map (TerritoryTypeTelepo) and its cross-region hops (TelepoRelay).
        //    Optional: without them prices fall back to the estimates, so a failure here stays here.
        this.telepoPoints.Clear();
        this.telepoRelays.Clear();
        try
        {
            foreach (var row in Plugin.DataManager.GetExcelSheet<TerritoryTypeTelepo>())
                this.telepoPoints[row.RowId] = new TelepoPoint(row.X, row.Y, row.Expansion, (byte)row.Relay.RowId);
            foreach (var row in Plugin.DataManager.GetExcelSheet<TelepoRelay>())
            {
                this.telepoRelays[(byte)row.RowId] = new TelepoRelayRow
                {
                    Wrap = row.Unknown_70,
                    Hops = row.Relays.Select(h => new TelepoHop(h.EnterTerritory.RowId, h.ExitTerritory.RowId, h.Cost)).ToList(),
                };
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Aetherpath] could not read the teleport fee sheets; prices stay estimates.");
            this.telepoPoints.Clear();
            this.telepoRelays.Clear();
        }

        Plugin.Log.Debug($"[Aetherpath] indexed {this.all.Count} aetheryte rows across {this.zones.Count} zones; fee map {this.telepoPoints.Count} territories, {this.telepoRelays.Count} regions.");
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
            var positions = new Dictionary<uint, Pos>();
            var popsByPath = new Dictionary<string, Dictionary<uint, Pos>>(StringComparer.Ordinal);
            var rawExits = new List<(List<uint> Rows, uint To, Pos At, uint Dest)>();
            var pathOfTerritory = new Dictionary<uint, string>();
            foreach (var (path, rows) in byLevel)
            {
                foreach (var row in rows)
                    pathOfTerritory[row] = path;
            }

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

                var pops = new Dictionary<uint, Pos>();
                popsByPath[path] = pops;
                foreach (var layer in lgb.Layers)
                {
                    foreach (var obj in layer.InstanceObjects)
                    {
                        var at = new Pos(obj.Transform.Translation.X, obj.Transform.Translation.Z);
                        switch (obj.AssetType)
                        {
                            case LayerEntryType.PopRange:
                                pops.TryAdd(obj.InstanceId, at);
                                break;
                            case LayerEntryType.Aetheryte when obj.Object is LayerCommon.AetheryteInstanceObject aetheryte:
                                positions.TryAdd(aetheryte.ParentData.BaseId, at);
                                break;
                            case LayerEntryType.ExitRange when obj.Object is LayerCommon.ExitRangeInstanceObject exit && exit.TerritoryType != 0:
                                rawExits.Add((rows, exit.TerritoryType, at, exit.DestInstanceId));
                                foreach (var from in rows)
                                {
                                    if (from != exit.TerritoryType)
                                        found.Add((from, exit.TerritoryType));
                                }

                                break;
                        }
                    }
                }
            }

            // Where each exit drops you: the PopRange it names in the destination zone's map.
            var links = new Dictionary<(uint, uint), List<ExitLink>>();
            foreach (var (rows, to, at, dest) in rawExits)
            {
                Pos? arrival = pathOfTerritory.TryGetValue(to, out var destPath)
                               && popsByPath.TryGetValue(destPath, out var destPops)
                               && destPops.TryGetValue(dest, out var landing)
                    ? landing
                    : null;
                foreach (var from in rows)
                {
                    if (from == to)
                        continue;
                    if (!links.TryGetValue((from, to), out var list))
                        links[(from, to)] = list = new List<ExitLink>();
                    list.Add(new ExitLink(from, to, at, arrival));
                }
            }

            this.aetherytePositions = positions;
            this.exitLinks = links;
            this.exits = found;
            Plugin.Log.Debug($"[Aetherpath] read {found.Count} zone exit links and {positions.Count} aetheryte positions from {byLevel.Count} maps.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Aetherpath] could not read zone exits; walk-ins limited to same zone and aethernet.");
            this.aetherytePositions ??= new Dictionary<uint, Pos>();
            this.exitLinks ??= new Dictionary<(uint, uint), List<ExitLink>>();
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
