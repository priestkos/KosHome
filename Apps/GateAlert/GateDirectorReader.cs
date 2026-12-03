using System;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using KosHome.Apps.GateAlert.Core;
using Lumina.Excel.Sheets;

namespace KosHome.Apps.GateAlert;

/// <summary>
/// Read-only access to the Gold Saucer's GATE director (FFXIVClientStructs). Every call resolves
/// <c>GoldSaucerManager.Instance()</c> and <c>CurrentGFateDirector</c> afresh and null-checks both; nothing native is
/// kept, only the copied values. Callers run it on the framework thread and only inside the Gold Saucer.
/// Field meanings and their sources: see <see cref="GateDirectorReading"/>.
/// </summary>
internal static unsafe class GateDirectorReader
{
    public static GateDirectorSnapshot Read(IClientState clientState, IPluginLog log)
    {
        if (clientState.TerritoryType != GateCatalog.GoldSaucerTerritoryId)
            return default;

        try
        {
            var manager = GoldSaucerManager.Instance();
            if (manager == null)
                return default;

            var director = manager->CurrentGFateDirector;
            if (director == null)
                return default;

            return new GateDirectorSnapshot(
                true,
                (byte)director->GateType,
                (byte)director->GatePositionType,
                (uint)director->Flags,
                director->EndTimestamp,
                director->MapMarkerLevelId);
        }
        catch (Exception ex)
        {
            // An unresolved static address throws here (InteropGenerator ThrowNullAddress); treat it as "no director".
            log.Debug(ex, "GateAlert: GATE director not readable");
            return default;
        }
    }

    /// <summary>The map point of the director's map marker (Level sheet row), when it is a Gold Saucer level.</summary>
    public static bool TryMapPoint(GateDirectorSnapshot snapshot, IDataManager data, out GateMapPoint point)
    {
        point = default;
        var levelId = GateDirectorReading.MapLevel(snapshot);
        if (levelId == 0)
            return false;

        if (!data.GetExcelSheet<Level>().TryGetRow(levelId, out var level))
            return false;

        return GateMapLink.TryBuild(level.Territory.RowId, level.Map.RowId, level.X, level.Z, out point);
    }

    public static MapLinkPayload Payload(GateMapPoint point) => new(point.TerritoryId, point.MapId, point.RawX, point.RawY);

    /// <summary>The chat link the game draws for a map position (arrow, place and coordinates); clicking it sets the flag.</summary>
    public static SeString ChatLink(GateMapPoint point) => SeString.CreateMapLink(point.TerritoryId, point.MapId, point.RawX, point.RawY);
}
