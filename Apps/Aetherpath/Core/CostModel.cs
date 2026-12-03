using System;
using System.Collections.Generic;
using System.Linq;

using Dalamud.Game.ClientState.Aetherytes;

using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace KosHome.Apps.Aetherpath.Core;

/// <summary>
/// Live prices, straight out of the game's teleport list.
///
/// Two layers of truth:
///  * <see cref="Entry.LiveCost"/> - exactly what the Teleport window would charge you right now,
///    with your current free/favored configuration already applied. Ground truth.
///  * <see cref="Entry.BaseCost"/> - the price with no free/favored discount, derived by inverting
///    the discount. Exact for un-discounted entries. For a favored entry the game charges 50% of
///    the fee, so we double it; the game's rounding is not documented, so a favored-derived base
///    can be off by 1 gil and is flagged as an estimate. (There is no fee cap any more: Endwalker
///    removed the old 999 gil cap, and long trips now cost well over 1,000.)
///    For a free destination the game reports 0, so the undiscounted price is unknown - we say so
///    instead of inventing a number.
///
/// Third layer, when it checks out: <see cref="TeleportFee"/> reproduces the game's fee formula from
/// the fee-map sheets. Each refresh it is checked against every undiscounted and favored live price;
/// only when all of them match are the full prices (the free destination's too) and favored prices
/// replaced with exact ones. Any mismatch (a housing interior, a patch that moved the sheets) keeps
/// the two layers above.
///
/// The >1000 gil "growth is halved" step belongs to the base distance curve, not to the discount,
/// so it is already inside whatever the game hands us here.
/// Free company actions and squadron manuals also move the live price; a base derived from a live
/// number inherits whatever modifiers were in force when it was read.
/// </summary>
public sealed class CostModel
{
    public sealed class Entry
    {
        public uint AetheryteId { get; init; }
        public byte SubIndex { get; init; }
        public uint TerritoryId { get; init; }
        public byte Ward { get; init; }
        public byte Plot { get; init; }

        /// <summary>What the game charges right now, free/favored applied.</summary>
        public uint LiveCost { get; init; }

        public bool IsFavourite { get; init; }

        /// <summary>Your one OTP free destination (not surfaced by Dalamud's aetheryte list - read from the client struct).</summary>
        public bool IsFreeAetheryte { get; init; }

        public bool IsSharedHouse { get; init; }
        public bool IsApartment { get; init; }

        public long? BaseCost { get; set; }
        public bool BaseIsExact { get; set; }

        /// <summary>The exact favored price, when the fee formula checked out against the live list.</summary>
        public long? FavoredCost { get; set; }

        public string Name { get; init; } = string.Empty;
        public string TerritoryName { get; init; } = string.Empty;
        public string ZoneName { get; init; } = string.Empty;
        public string RegionName { get; init; } = string.Empty;
        public int AetherstreamX { get; init; }
        public int AetherstreamY { get; init; }

        public bool IsEstate => this.IsSharedHouse || this.IsApartment || this.Ward > 0 || this.Plot > 0;

        public string KindTag
        {
            get
            {
                if (this.IsFreeAetheryte)
                    return "FREE";
                if (this.IsFavourite)
                    return "FAV";
                if (this.IsEstate)
                    return "ESTATE";
                return string.Empty;
            }
        }

        public string Label => this.ZoneName.Length > 0 && this.ZoneName != this.TerritoryName
            ? $"{this.Name} ({this.ZoneName})"
            : this.Name;

        public override string ToString() => this.Label;
    }

    private readonly Dictionary<uint, Entry> byAetheryteId = new();

    private DateTime lastRefresh;
    private int refreshCount;

    public List<Entry> Entries { get; } = new();

    /// <summary>True when the game's teleport list was readable (i.e. a character is logged in).</summary>
    public bool HasLiveData { get; private set; }

    /// <summary>How many of the entries we could price exactly, and how many are estimates - shown in diagnostics.</summary>
    public int ExactCount { get; private set; }

    public int EstimatedCount { get; private set; }

    public int UnknownCount { get; private set; }

    public int RefreshCount => this.refreshCount;

    /// <summary>
    /// True when Aetherpath's copy of the game's fee formula reproduced every undiscounted and favored live price
    /// this refresh; full prices (the free destination's too) and favored prices are then exact.
    /// </summary>
    public bool ExactPrices { get; private set; }

    /// <summary>How many live prices the formula was checked against this refresh.</summary>
    public int FormulaChecked { get; private set; }

    /// <summary>How many of those it got wrong (0 when <see cref="ExactPrices"/>).</summary>
    public int FormulaMismatches { get; private set; }

    /// <summary>The bonus percentage the live prices fit (100 = none).</summary>
    public int FeeMultiplier { get; private set; } = 100;

    /// <summary>Stand-in price for a destination whose full price is unknown; see <see cref="SlotLogic.UnknownCostEstimate"/>.</summary>
    public uint UnknownEstimate { get; private set; } = 1;

    public uint? CurrentFreeDestinationId => this.Entries.FirstOrDefault(e => e.IsFreeAetheryte)?.AetheryteId;

    public IReadOnlyList<Entry> CurrentFavoured => this.Entries.Where(e => e.IsFavourite).ToList();

    public Entry? Get(uint aetheryteId) => this.byAetheryteId.GetValueOrDefault(aetheryteId);

    /// <summary>Refresh at most once a second - the teleport list only changes when you move.</summary>
    public void Refresh(bool force = false)
    {
        if (!force && (DateTime.UtcNow - this.lastRefresh).TotalMilliseconds < 1000)
            return;

        this.lastRefresh = DateTime.UtcNow;
        this.refreshCount++;

        try
        {
            this.Rebuild();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Aetherpath] failed to read the live teleport list.");
            this.HasLiveData = false;
        }
    }

    private void Rebuild()
    {
        // Touching IAetheryteList first forces the game to rebuild Telepo.TeleportList for the
        // current territory; read the struct afterwards, never before.
        var length = Plugin.AetheryteList.Length;
        this.Entries.Clear();
        this.byAetheryteId.Clear();
        this.ExactCount = 0;
        this.EstimatedCount = 0;
        this.UnknownCount = 0;

        if (length <= 0 || !Plugin.PlayerState.IsLoaded)
        {
            this.HasLiveData = false;
            return;
        }

        var freeIds = ReadFreeDestinationFlags();
        var freeIdFromPlayer = ReadPlayerFreeAetheryteId();

        foreach (IAetheryteEntry source in Plugin.AetheryteList)
        {
            var id = source.AetheryteId;
            var sub = source.SubIndex;
            var info = Plugin.GameData.Get(id);

            // Prefer IPlayerState.FreeAetheryte; Telepo flags remain as a SubIndex-aware fallback.
            var isFree = (freeIdFromPlayer is { } fid && id == fid)
                         || freeIds.Contains((id, sub))
                         || freeIds.Contains((id, 0));
            var entry = new Entry
            {
                AetheryteId = id,
                SubIndex = sub,
                TerritoryId = source.TerritoryId,
                Ward = source.Ward,
                Plot = source.Plot,
                LiveCost = source.GilCost,
                IsFavourite = source.IsFavourite,
                IsFreeAetheryte = isFree,
                IsSharedHouse = source.IsSharedHouse,
                IsApartment = source.IsApartment,
                Name = info?.Name ?? $"Aetheryte {id}",
                TerritoryName = info?.TerritoryName ?? Plugin.GameData.TerritoryName(source.TerritoryId),
                ZoneName = info?.ZoneName ?? string.Empty,
                RegionName = info?.RegionName ?? string.Empty,
                AetherstreamX = info?.AetherstreamX ?? 0,
                AetherstreamY = info?.AetherstreamY ?? 0,
                BaseCost = SlotLogic.InvertBase(source.GilCost, source.IsFavourite, isFree, out var exact),
                BaseIsExact = exact,
            };

            if (entry.BaseCost == null)
                this.UnknownCount++;
            else if (entry.BaseIsExact)
                this.ExactCount++;
            else
                this.EstimatedCount++;

            this.Entries.Add(entry);
            // Prefer a non-estate row when the same aetheryte id appears with multiple SubIndex values.
            if (!this.byAetheryteId.TryGetValue(id, out var existing) || (existing.IsEstate && !entry.IsEstate))
                this.byAetheryteId[id] = entry;
        }

        this.ApplyFeeFormula();

        this.Entries.Sort((a, b) => Nullable.Compare(a.BaseCost, b.BaseCost));
        this.UnknownEstimate = SlotLogic.UnknownCostEstimate(this.Entries.Where(e => !e.IsEstate).Select(e => e.BaseCost));

        this.HasLiveData = true;
    }

    /// <summary>
    /// Check the fee formula against the live list; when every undiscounted and favored price matches, replace
    /// the derived full prices (and the free destination's unknown one) with exact ones. Any mismatch - a housing
    /// interior, a patch that moved the sheets - leaves the live-derived estimates untouched.
    /// </summary>
    private void ApplyFeeFormula()
    {
        this.ExactPrices = false;
        this.FormulaChecked = 0;
        this.FormulaMismatches = 0;
        this.FeeMultiplier = 100;

        var here = Plugin.ClientState.TerritoryType;
        if (here == 0 || !Plugin.GameData.HasFeeSheets)
            return;

        var priced = this.Entries
            .Where(e => !e.IsEstate)
            .Select(e => (Entry: e, Base: Plugin.GameData.TeleportBase(here, e.TerritoryId)))
            .ToList();
        var pairs = priced
            .Where(p => !p.Entry.IsFreeAetheryte)
            .Select(p => (p.Base, p.Entry.LiveCost, p.Entry.IsFavourite ? 2 : 1))
            .ToList();
        this.FormulaChecked = pairs.Count;

        // Needs at least one undiscounted price to pin the bonus percentage down.
        var fits = pairs.Any(p => p.Item3 == 1) ? TeleportFee.FittingMultipliers(pairs) : new List<int>();
        var agree = fits.Count > 0 && priced.All(p =>
            fits.All(m => TeleportFee.Charge(p.Base, 1, m) == TeleportFee.Charge(p.Base, 1, fits[0])
                          && TeleportFee.Charge(p.Base, 2, m) == TeleportFee.Charge(p.Base, 2, fits[0])));
        if (!agree)
        {
            this.FormulaMismatches = pairs.Count(p => TeleportFee.Charge(p.Base, p.Item3, 100) != p.LiveCost);
            return;
        }

        this.FeeMultiplier = fits[0];
        foreach (var (entry, fee) in priced)
        {
            entry.BaseCost = TeleportFee.Charge(fee, 1, this.FeeMultiplier);
            entry.FavoredCost = TeleportFee.Charge(fee, 2, this.FeeMultiplier);
            entry.BaseIsExact = true;
        }

        this.ExactCount = this.Entries.Count(e => e.BaseCost != null && e.BaseIsExact);
        this.EstimatedCount = this.Entries.Count(e => e.BaseCost != null && !e.BaseIsExact);
        this.UnknownCount = this.Entries.Count(e => e.BaseCost == null);
        this.ExactPrices = true;
    }

    /// <summary>Reads the free-destination aetheryte id from <c>IPlayerState</c> when available.</summary>
    private static uint? ReadPlayerFreeAetheryteId()
    {
        try
        {
            if (!Plugin.PlayerState.IsLoaded)
                return null;

            var rowId = Plugin.PlayerState.FreeAetheryte.RowId;
            return rowId == 0 ? null : rowId;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Aetherpath] could not read FreeAetheryte from IPlayerState.");
            return null;
        }
    }

    /// <summary>
    /// Reads the IsFreeAetheryte flag from Telepo.TeleportList as a SubIndex-aware fallback.
    /// Dalamud's <c>IAetheryteEntry</c> does not expose the flag; <c>IPlayerState.FreeAetheryte</c>
    /// is preferred when present.
    /// </summary>
    private static unsafe HashSet<(uint Id, byte Sub)> ReadFreeDestinationFlags()
    {
        var result = new HashSet<(uint, byte)>();

        var telepo = Telepo.Instance();
        if (telepo == null)
            return result;

        var list = telepo->TeleportList;
        var count = list.Count;
        if (count <= 0 || count > 4096)
            return result;

        for (var i = 0; i < count; i++)
        {
            var info = list[i];
            if (info.IsFreeAetheryte)
                result.Add((info.AetheryteId, info.SubIndex));
        }

        return result;
    }
}
