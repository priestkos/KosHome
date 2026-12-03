using System;
using System.Collections.Generic;

namespace KosHome.Apps.GateAlert.Core;

/// <summary>
/// When each GATE can run. A GATE starts every 20 minutes of Earth time; at each slot one of three is picked.
///
/// Sources (both read 2026-12-03, and they agree):
///   - Final Fantasy XIV Online Wiki, "GATEs": https://ffxiv.consolegameswiki.com/wiki/GATEs
///   - Gamer Escape, "Category:Gold Saucer Active Time Events": https://ffxiv.gamerescape.com/wiki/GATE
/// :00  Air Force One (The Cieldalaes), Cliffhanger, Leap of Faith
/// :20  Any Way the Wind Blows, The Slice Is Right, Air Force One (The Gold Saucer)
/// :40  The Slice Is Right, Leap of Faith, Air Force One (The Cieldalaes)
///
/// Unverified: both sources say "Earth Time" without a zone. The minutes are taken as UTC minutes (the same as
/// local minutes in whole-hour zones); in a half-hour zone such as India that is an inference, not checked in game.
/// </summary>
public static class GateSchedule
{
    public static readonly TimeSpan SlotLength = TimeSpan.FromMinutes(20);

    /// <summary>A start line this early still belongs to the coming slot (clock drift between client and server).</summary>
    public static readonly TimeSpan EarlyTolerance = TimeSpan.FromMinutes(2);

    private static readonly string[][] Slots =
    [
        ["Air Force One", "Cliffhanger", "Leap of Faith"],                  // :00
        ["Any Way the Wind Blows", "The Slice Is Right", "Air Force One"],  // :20
        ["The Slice Is Right", "Leap of Faith", "Air Force One"],           // :40
    ];

    /// <summary>Number of the 20-minute slot a moment belongs to (UTC ticks; slot 0 starts at 0001-01-01 00:00).</summary>
    public static long SlotIndex(DateTime utc) => (utc.Ticks + EarlyTolerance.Ticks) / SlotLength.Ticks;

    public static DateTime SlotStart(long index) => new(index * SlotLength.Ticks, DateTimeKind.Utc);

    /// <summary>The GATEs that can run in the slot of <paramref name="utc"/>.</summary>
    public static IReadOnlyList<string> CandidatesAt(DateTime utc) => Slots[(int)(SlotIndex(utc) % Slots.Length)];
}
