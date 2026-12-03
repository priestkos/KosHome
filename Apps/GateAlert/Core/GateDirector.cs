using System;
using System.Collections.Generic;

namespace KosHome.Apps.GateAlert.Core;

/// <summary>
/// A plain copy of the GATE director fields GateAlert reads, taken on the framework thread from
/// FFXIVClientStructs <c>GoldSaucerManager.Instance()-&gt;CurrentGFateDirector</c>. Values only: no pointer is kept.
/// <see cref="HasDirector"/> false means there was no manager, no director, or the read was skipped.
/// </summary>
public readonly record struct GateDirectorSnapshot(bool HasDirector, byte GateType, byte Position, uint Flags, int EndTimestamp, uint MapMarkerLevelId);

/// <summary>What the once-a-second director poll does with the current settings.</summary>
public enum DirectorPoll
{
    /// <summary>No read at all.</summary>
    Off,

    /// <summary>Read only for the map link; no alerts from the game state.</summary>
    MapOnly,

    /// <summary>Read for the map link and alert from the game state.</summary>
    Full,
}

/// <summary>What a new director reading means for the alert.</summary>
public enum GateDirectorChange
{
    /// <summary>Nothing new.</summary>
    None,

    /// <summary>A GATE appeared that you have not joined: alert.</summary>
    Opened,

    /// <summary>You joined, or the GATE finished: stop the reminders.</summary>
    Closed,
}

/// <summary>
/// The meaning of the GATE director's fields. Sourced twice:
///   - FFXIVClientStructs <c>Client/Game/GoldSaucer/GFateDirector.cs</c> (enums <c>GateType</c>, <c>GatePositionType</c>,
///     <c>GFateDirectorFlag</c>; fields at 0x79E, 0x79F, 0x7A4, 0x788, 0x688), in the local dev distrib's DLL.
///   - Saucy (PunishXIV, <c>Framework/Module.cs</c> + <c>GateDirector.cs</c>): the same enum values, and
///     "on stage" = IsJoined and not IsFinished; Project GagSpeak (<c>AchievementHelpers.cs</c>): Cliffhanger 1,
///     Any Way the Wind Blows 5, Leap of Faith 6, Air Force One 7, each described by its gameplay; Umbra
///     (<c>GATEMarkerFactory.cs</c>): no marker once IsJoined or IsFinished, marker at the Level row of MapMarkerLevelId.
/// Types 2-4 (Vase Off, Skinchange We Can Believe In, The Time of My Life) are retired GATEs and never alert.
/// </summary>
public static class GateDirectorReading
{
    public const uint FlagJoined = 1u << 0;
    public const uint FlagFinished = 1u << 1;

    /// <summary>The GATE name for a director type, as the attendant says it; null for none/retired/unknown.</summary>
    public static string? GateName(byte gateType) => gateType switch
    {
        1 => "Cliffhanger",
        5 => "Any Way the Wind Blows",
        6 => "Leap of Faith",
        7 => "Air Force One",
        8 => "The Slice Is Right",
        _ => null,
    };

    /// <summary>A label for the probe, including retired and unknown types.</summary>
    public static string TypeLabel(byte gateType) => GateName(gateType) ?? gateType switch
    {
        0 => "none",
        2 => "Vase Off (retired)",
        3 => "Skinchange We Can Believe In (retired)",
        4 => "The Time of My Life (retired)",
        _ => $"unknown ({gateType})",
    };

    /// <summary>The place, written the way the parser reads it from the attendant's start line; null when unknown.</summary>
    public static string? Location(byte position) => position switch
    {
        1 => "Wonder Square East",
        2 => "Event Square",
        3 => "Round Square",
        4 => "the Cactpot Board",
        _ => null,
    };

    public static bool IsJoined(GateDirectorSnapshot s) => (s.Flags & FlagJoined) != 0;

    public static bool IsFinished(GateDirectorSnapshot s) => (s.Flags & FlagFinished) != 0;

    /// <summary>A current GATE you have not joined and that has not finished.</summary>
    public static bool IsOpen(GateDirectorSnapshot s) =>
        s.HasDirector && GateName(s.GateType) is not null && !IsJoined(s) && !IsFinished(s);

    /// <summary>How the poll runs: nothing while paused or with both game-state options off.</summary>
    public static DirectorPoll PollMode(bool enabled, bool useGameState, bool showMapLink) =>
        !enabled ? DirectorPoll.Off : useGameState ? DirectorPoll.Full : showMapLink ? DirectorPoll.MapOnly : DirectorPoll.Off;

    /// <summary>The Level row to put the map flag on: only for a GATE you can still join (0 otherwise).</summary>
    public static uint MapLevel(GateDirectorSnapshot s) => IsOpen(s) ? s.MapMarkerLevelId : 0;

    /// <summary>The alert for an open GATE; null otherwise.</summary>
    public static GateAnnouncement? ToAnnouncement(GateDirectorSnapshot s) =>
        IsOpen(s) ? new GateAnnouncement(GateName(s.GateType)!, Location(s.Position) ?? string.Empty, "game state", "GATE director") : null;

    /// <summary>The probe's lines (local echo only).</summary>
    public static IReadOnlyList<string> Describe(GateDirectorSnapshot s, long nowUnixSeconds)
    {
        if (!s.HasDirector)
            return ["no GATE director right now (none running, or not readable)"];

        var left = s.EndTimestamp > nowUnixSeconds ? TimeSpan.FromSeconds(Math.Min(s.EndTimestamp - nowUnixSeconds, 86_400)) : TimeSpan.Zero;
        var leftText = left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left:mm\\:ss}" : $"{left:mm\\:ss}";
        return
        [
            $"GATE type {s.GateType}: {TypeLabel(s.GateType)}",
            $"place {s.Position}: {Location(s.Position) ?? "unknown"}",
            $"flags 0x{s.Flags:X} (joined: {(IsJoined(s) ? "yes" : "no")}, finished: {(IsFinished(s) ? "yes" : "no")})",
            $"time left {leftText} (end {s.EndTimestamp})",
            $"map marker level {s.MapMarkerLevelId}",
            $"would alert: {(IsOpen(s) ? "yes" : "no")}",
        ];
    }
}

/// <summary>
/// Turns director readings into alert events: one Opened per GATE (until the director goes away or names another
/// GATE), one Closed when you join it or it finishes. A GATE first seen already joined or finished never alerts.
/// </summary>
public sealed class GateDirectorWatch
{
    private (byte Type, byte Position)? current;
    private bool closed;

    public GateDirectorChange Observe(GateDirectorSnapshot s, out GateAnnouncement? opened)
    {
        opened = null;
        if (!s.HasDirector || GateDirectorReading.GateName(s.GateType) is null)
        {
            this.current = null;
            this.closed = false;
            return GateDirectorChange.None;
        }

        var key = (s.GateType, s.Position);
        if (this.current != key)
        {
            this.current = key;
            opened = GateDirectorReading.ToAnnouncement(s);
            this.closed = opened is null;
            return opened is null ? GateDirectorChange.None : GateDirectorChange.Opened;
        }

        if (!this.closed && !GateDirectorReading.IsOpen(s))
        {
            this.closed = true;
            return GateDirectorChange.Closed;
        }

        return GateDirectorChange.None;
    }
}

/// <summary>A map link target: territory, map and raw position (world x/z times 1000, Dalamud MapLinkPayload).</summary>
public readonly record struct GateMapPoint(uint TerritoryId, uint MapId, int RawX, int RawY);

/// <summary>
/// Builds the map flag for a GATE from the Level row the director's map marker points at. Raw position = world
/// coordinate x 1000: Dalamud <c>MapLinkPayload</c> (raw constructor; <c>ConvertRawPositionToMapCoordinate</c> divides
/// by 1000) and <c>GameGui.OpenMapWithMapLink(territory, map, worldPos)</c> (<c>worldPos.X * 1000</c>).
/// Only Gold Saucer levels with finite coordinates inside the map are accepted.
/// </summary>
public static class GateMapLink
{
    /// <summary>World coordinates past this are off any map (maps span roughly -1100..1100).</summary>
    public const float MaxWorldCoordinate = 2048f;

    public static bool TryBuild(uint levelTerritory, uint levelMap, float worldX, float worldZ, out GateMapPoint point)
    {
        point = default;
        if (levelTerritory != GateCatalog.GoldSaucerTerritoryId || levelMap == 0)
            return false;

        if (!float.IsFinite(worldX) || !float.IsFinite(worldZ)
            || Math.Abs(worldX) > MaxWorldCoordinate || Math.Abs(worldZ) > MaxWorldCoordinate)
            return false;

        point = new GateMapPoint(levelTerritory, levelMap, (int)Math.Round(worldX * 1000.0), (int)Math.Round(worldZ * 1000.0));
        return true;
    }
}
