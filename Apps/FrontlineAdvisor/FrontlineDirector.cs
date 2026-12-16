using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using KosHome.Apps.FrontlineAdvisor.Core;

namespace KosHome.Apps.FrontlineAdvisor;

/// <summary>
/// A read-only overlay on the Frontline instance-content director.
///
/// The three team scores and the local player's Battle High live at fixed offsets inside the director
/// object that <see cref="EventFramework.GetInstanceContentDirector"/> returns. The offsets match the ones a
/// maintained Frontline statistics plugin (PvpStats) reads against the same Dalamud build, and every read is
/// range-checked before it is trusted - a stale offset fails the sanity check rather than showing a wrong number.
/// This is a pure read: no signatures, no hooks, nothing is written back to the game.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
internal unsafe struct FrontlineScores
{
    private const int Base = 0x24D2;

    [FieldOffset(Base + 0x000)] public short Maelstrom;
    [FieldOffset(Base + 0x020)] public short TwinAdder;
    [FieldOffset(Base + 0x040)] public short ImmortalFlames;
    [FieldOffset(Base + 0xEE5)] public byte PlayerBattleHigh;
}

internal readonly record struct DirectorSnapshot(
    bool Ok,
    int Maelstrom,
    int TwinAdder,
    int ImmortalFlames,
    int BattleHigh,
    uint DutyId,
    int ContentTimeMax,
    string? Note,
    double? TimeLeftSeconds = null,
    float TimeLeftRaw = float.NaN)
{
    public static DirectorSnapshot Unavailable(uint dutyId, int timeMax, string note)
        => new(false, 0, 0, 0, 0, dutyId, timeMax, note);

    /// <summary>Minutes left on the match clock, or null with no plausible reading.</summary>
    public double? TimeLeftMinutes => TimeLeftSeconds / 60.0;
}

/// <summary>Reads the live Frontline scores. Read-only, defensive, never throws into the game loop.</summary>
internal static unsafe class FrontlineReader
{
    private const int SanityCap = 9999;

    // Battle High points: PvpStats treats >= 100 as Battle High V, the top tier; above that the offset is stale.
    private const int BattleHighCap = 100;

    internal static nint DirectorAddress()
    {
        var framework = EventFramework.Instance();
        if (framework == null) return 0;
        return (nint)framework->GetInstanceContentDirector();
    }

    internal static uint CurrentDutyId()
    {
        var gameMain = GameMain.Instance();
        return gameMain == null ? 0u : (uint)gameMain->CurrentContentFinderConditionId;
    }

    internal static int ContentTimeMax(nint director)
    {
        if (director == 0) return 0;
        return (int)((InstanceContentDirector*)director)->ContentTimeMax;
    }

    /// <summary>
    /// The raw match clock (ClientStructs <c>ContentDirector.ContentTimeLeft</c>). Read as seconds: that unit is an
    /// assumption until a probe line is compared with the game's own timer. ClientStructs notes the field may first be a
    /// countdown to the start (Frontline is its example) and then the time left.
    /// </summary>
    internal static float ContentTimeLeftRaw(nint director)
    {
        if (director == 0) return float.NaN;
        return (float)((InstanceContentDirector*)director)->ContentTimeLeft;
    }

    /// <summary>A plausible clock reading in seconds, or null. ContentTimeMax is in minutes (ClientStructs doc).</summary>
    internal static double? PlausibleSeconds(float raw, int timeMaxMinutes)
    {
        if (float.IsNaN(raw) || float.IsInfinity(raw) || raw <= 0) return null;
        var cap = (timeMaxMinutes > 0 ? timeMaxMinutes : 20) * 60.0 + 120.0;
        return raw > cap ? null : raw;
    }

    /// <summary>
    /// What team detection reads, from the object table only (no hooks): your <c>Battalion</c>, and how many of your
    /// party/alliance members in view carry the same value. Called from the framework thread, where the table is live.
    /// </summary>
    internal static (int? Local, int AlliesSeen, int AlliesAgreeing) TeamInputs(IObjectTable objects)
    {
        var local = objects.LocalPlayer;
        if (local is null || local.Address == 0) return (null, 0, 0);
        int mine = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)local.Address)->Battalion;

        int seen = 0, agree = 0;
        foreach (var obj in objects)
        {
            if (obj is null || obj.ObjectKind != ObjectKind.Pc || obj.Address == 0 || obj.Address == local.Address) continue;
            var c = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)obj.Address;
            if (!c->IsPartyMember && !c->IsAllianceMember) continue;
            seen++;
            if (c->Battalion == mine) agree++;
        }

        return (mine, seen, agree);
    }

    /// <summary>Your enlisted Grand Company (1 Maelstrom, 2 Twin Adder, 3 Immortal Flames; 0 none). Probe output only.</summary>
    internal static int EnlistedGrandCompany()
    {
        var ps = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        return ps == null ? -1 : ps->GrandCompany;
    }

    /// <summary>
    /// Read-only probe for live team detection. Prints the local player's <c>Character.Battalion</c>, the allies that
    /// agree with it, how many visible players carry each value, and the team that reading maps to - compare the last
    /// with the company the game shows you in the match.
    /// </summary>
    internal static string Probe(IObjectTable objects)
    {
        var (mine, seen, agree) = TeamInputs(objects);

        var counts = new SortedDictionary<int, int>();
        foreach (var obj in objects)
        {
            if (obj is null || obj.ObjectKind != ObjectKind.Pc || obj.Address == 0) continue;
            int b = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)obj.Address)->Battalion;
            counts[b] = counts.TryGetValue(b, out var n) ? n + 1 : 1;
        }

        var groups = counts.Count == 0 ? "none" : string.Join(" ", counts.Select(kv => $"{kv.Key}={kv.Value}"));
        var read = TeamDetect.Read(mine, seen, agree);
        var director = DirectorAddress();
        return $"battalion you={(mine?.ToString() ?? "none")} -> {(read?.Name() ?? "no team")}; allies agreeing {agree}/{seen}; " +
               $"visible players by battalion: {groups}; enlisted GC={EnlistedGrandCompany()}; " +
               $"clockRaw={ContentTimeLeftRaw(director):0.0} timeMax={ContentTimeMax(director)}";
    }

    /// <summary>
    /// Reads all three scores. When the values fail the range check the result is not Ok, so the caller can
    /// show "no reading" instead of a wrong scoreboard (and /fla dump lets the offset be re-derived).
    /// </summary>
    internal static DirectorSnapshot Read()
    {
        var director = DirectorAddress();
        var dutyId = CurrentDutyId();
        var timeMax = ContentTimeMax(director);

        if (director == 0)
            return DirectorSnapshot.Unavailable(dutyId, timeMax, "no instance-content director");

        // The score offsets are only valid in a Frontline director; gate here too so no caller can bypass it.
        if (MapCatalog.ByDutyId(dutyId) is null)
            return DirectorSnapshot.Unavailable(dutyId, timeMax, "not a Frontline duty");

        var scores = (FrontlineScores*)director;
        var mael = scores->Maelstrom;
        var adder = scores->TwinAdder;
        var flame = scores->ImmortalFlames;

        if (mael < 0 || adder < 0 || flame < 0 || mael > SanityCap || adder > SanityCap || flame > SanityCap)
            return DirectorSnapshot.Unavailable(dutyId, timeMax,
                "scores out of range - the score offset may need re-deriving for this patch");

        // An implausible Battle High is reported as -1 (no reading) without discarding good scores.
        var bh = scores->PlayerBattleHigh;
        var rawLeft = ContentTimeLeftRaw(director);
        return new DirectorSnapshot(true, mael, adder, flame, bh <= BattleHighCap ? bh : -1, dutyId, timeMax, null,
            PlausibleSeconds(rawLeft, timeMax), rawLeft);
    }
}
