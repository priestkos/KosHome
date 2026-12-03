using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using KosHome.Apps.OceanFishing.Core;
using Lumina.Excel.Sheets;

namespace KosHome.Apps.OceanFishing;

/// <summary>
/// Read-only reads of the boat. No hooks, no signatures, nothing written back. Every pointer is fetched fresh on each call
/// (never cached across frames) and null-checked, and the director is read only while the territory is an ocean-fishing
/// one, so a stale or foreign director is never interpreted as the boat.
///
/// Sources, two per fact:
/// - Territory: TerritoryType.TerritoryIntendedUse 46 — ClientStructs enum <c>TerritoryIntendedUse.OceanFishing = 46</c>;
///   DistantSeas' state tracker uses the same test; the game sheet lists 900 and 1163, both "The Endeavor".
/// - <c>EventFramework.GetInstanceContentOceanFishing()</c> fields CurrentRoute (an IKDRoute row), CurrentZone (0-2),
///   Status, SpectralCurrentActive, TimeOffset, Mission1-3Type/Progress — ClientStructs (InstanceContentOceanFishing.cs)
///   and both DistantSeas and AutoHook (WorldStateUpdater.CollectOceanFishing) read them.
/// - Time left at the stop = ContentDirector.ContentTimeLeft - TimeOffset — ClientStructs' own comment; DistantSeas and
///   AutoHook compute it the same way.
/// - Points: AgentIKDFishingLog.Points — ClientStructs; DistantSeas reads it.
/// - Current bait: PlayerState.FishingBait — ClientStructs; AutoHook reads it.
/// - Fisher's Intuition: status 568 — the game's Status sheet ("Fisher's Intuition") and AutoHook's IDs.Status.FishersIntuition.
/// - Caught fish: PlayerState.IsFishCaught(FishParameter row) — ClientStructs (bit array of 1522 bits); AutoHook calls it
///   and GatherBuddy Reborn reads the same bit array. All 259 ocean fish are IsInLog FishParameter rows (828-1511).
///   Whether the ocean fish guide sets these bits is not verified in game: /ofish probe prints the count.
/// </summary>
internal sealed unsafe class GameReader
{
    public const uint FishersIntuitionStatus = 568;
    public const ushort OceanFishingIntendedUse = 46;

    /// <summary>ClientStructs PlayerState: <c>_caughtFish</c> holds 1522 bits; IsFishCaught throws past it.</summary>
    private const uint CaughtFishBits = 1522;

    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly HashSet<uint> oceanTerritories;

    public GameReader(IClientState clientState, IObjectTable objectTable, IDataManager dataManager)
    {
        this.clientState = clientState;
        this.objectTable = objectTable;
        oceanTerritories = dataManager.GetExcelSheet<TerritoryType>()
            .Where(t => t.TerritoryIntendedUse.RowId == OceanFishingIntendedUse)
            .Select(t => t.RowId)
            .ToHashSet();
    }

    public bool OnBoat => clientState.TerritoryType != 0 && oceanTerritories.Contains(clientState.TerritoryType);

    private static InstanceContentOceanFishing* Director()
    {
        var ef = EventFramework.Instance();
        return ef == null ? null : ef->GetInstanceContentOceanFishing();
    }

    /// <summary>The boat's state, or null off the boat or while the director is not there yet.</summary>
    public BoatSnapshot? Read()
    {
        if (!OnBoat)
            return null;
        var of = Director();
        if (of == null || of->CurrentRoute == 0)
            return null;

        var timeLeft = of->InstanceContentDirector.ContentDirector.ContentTimeLeft - of->TimeOffset;
        uint? points = null;
        var agents = AgentModule.Instance();
        if (agents != null)
        {
            var log = agents->GetAgentIKDFishingLog();
            if (log != null)
                points = log->Points;
        }

        var missions = new List<MissionProgress>(3);
        if (of->Mission1Type != 0) missions.Add(new MissionProgress(of->Mission1Type, of->Mission1Progress));
        if (of->Mission2Type != 0) missions.Add(new MissionProgress(of->Mission2Type, of->Mission2Progress));
        if (of->Mission3Type != 0) missions.Add(new MissionProgress(of->Mission3Type, of->Mission3Progress));

        var ps = PlayerState.Instance();
        uint? bait = ps == null || ps->FishingBait == 0 ? null : ps->FishingBait;

        return new BoatSnapshot(of->CurrentRoute, (int)of->CurrentZone, (VoyagePhase)(uint)of->Status,
            float.IsFinite(timeLeft) ? timeLeft : 0f, of->SpectralCurrentActive, points, missions, bait, IntuitionLeft());
    }

    /// <summary>Seconds left on Fisher's Intuition, or null without it.</summary>
    public float? IntuitionLeft()
    {
        var me = objectTable.LocalPlayer;
        if (me is null)
            return null;
        foreach (var status in me.StatusList)
        {
            if (status.StatusId == FishersIntuitionStatus)
                return Math.Max(0f, status.RemainingTime);
        }

        return null;
    }

    /// <summary>
    /// The voyage's catch count of one fish at a stop (NQ + HQ from the director's fish table). Used only by the
    /// experimental chain progress and the probe: whose catches these are (yours or the boat's) is not verified in game.
    /// </summary>
    public int? Caught(int zone, uint item)
    {
        if (!OnBoat || zone is < 0 or > 2)
            return null;
        var of = Director();
        if (of == null)
            return null;
        var table = zone switch
        {
            0 => of->FirstZoneFishData,
            1 => of->SecondZoneFishData,
            _ => of->ThirdZoneFishData,
        };
        foreach (var row in table)
        {
            if (row.ItemId == item)
                return row.NqAmount + row.HqAmount;
        }

        return 0;
    }

    /// <summary>Whether your fish guide has this FishParameter row, or null when it cannot be read.</summary>
    public static bool? InFishGuide(uint fishParameter)
    {
        if (fishParameter == 0 || fishParameter >= CaughtFishBits)
            return null;
        var ps = PlayerState.Instance();
        return ps == null ? null : ps->IsFishCaught(fishParameter);
    }

    /// <summary>One read-only line for /ofish probe: everything the overlay relies on, raw.</summary>
    public string Probe(OceanData data)
    {
        var sb = new StringBuilder();
        sb.Append($"territory={clientState.TerritoryType} onBoat={OnBoat}");
        var guide = data.FishParameter.Values.Count(fp => InFishGuide(fp) == true);
        sb.Append($" fishGuide={guide}/{data.FishParameter.Count}");
        sb.Append($" intuition={(IntuitionLeft() is { } s ? s.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "none")}");
        var ps = PlayerState.Instance();
        sb.Append($" bait={(ps == null ? 0 : ps->FishingBait)}");
        if (!OnBoat)
            return sb.Append(" (director not read off the boat)").ToString();

        var of = Director();
        if (of == null)
            return sb.Append(" director=null").ToString();
        sb.Append($" route={of->CurrentRoute} zone={of->CurrentZone} status={of->Status} spectral={of->SpectralCurrentActive}");
        sb.Append($" contentTimeLeft={of->InstanceContentDirector.ContentDirector.ContentTimeLeft:0.0} timeOffset={of->TimeOffset}");
        sb.Append($" missions={of->Mission1Type}:{of->Mission1Progress},{of->Mission2Type}:{of->Mission2Progress},{of->Mission3Type}:{of->Mission3Progress}");
        var zone = (int)Math.Min(of->CurrentZone, 2u);
        var table = zone switch
        {
            0 => of->FirstZoneFishData,
            1 => of->SecondZoneFishData,
            _ => of->ThirdZoneFishData,
        };
        var caught = new List<string>();
        foreach (var row in table)
        {
            if (row.ItemId != 0 && row.NqAmount + row.HqAmount > 0)
                caught.Add($"{row.ItemId}x{row.NqAmount + row.HqAmount}");
        }

        sb.Append($" zoneCatches=[{string.Join(",", caught)}]");
        return sb.ToString();
    }
}
