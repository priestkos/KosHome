using System.Collections.Generic;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>The voyage's phase, as ClientStructs names InstanceContentOceanFishing.Status.</summary>
public enum VoyagePhase : uint
{
    WaitingForPlayers = 0,
    SwitchingZone = 1,
    Fishing = 2,
    NewZone = 3,
    Finished = 4,
}

/// <summary>A voyage mission as the game reports it: an IKDPlayerMissionCondition row and the progress so far.</summary>
public readonly record struct MissionProgress(uint Row, int Progress);

/// <summary>
/// One frame's read of the boat, copied out of game memory by the app's reader so nothing here touches the game.
/// Null fields mean "not readable now".
/// </summary>
public sealed record BoatSnapshot(
    uint RouteId,
    int ZoneIndex,
    VoyagePhase Phase,
    float TimeLeftInZone,
    bool SpectralActive,
    uint? Points,
    IReadOnlyList<MissionProgress> Missions,
    uint? BaitItem,
    float? IntuitionSecondsLeft);

/// <summary>Which stop the overlay shows.</summary>
public static class StopChoice
{
    /// <summary>
    /// The stop index to show: the current one, or the next one while the boat sails between stops (phase SwitchingZone)
    /// when that preview is on. Whether the game has already moved its zone index during SwitchingZone is not verified in
    /// game; /ofish probe prints both so it can be checked.
    /// </summary>
    public static (int Index, bool Preview) Shown(BoatSnapshot s, bool previewNext)
    {
        var zone = s.ZoneIndex is >= 0 and <= 2 ? s.ZoneIndex : 0;
        if (previewNext && s.Phase == VoyagePhase.SwitchingZone && zone < 2)
            return (zone + 1, true);
        return (zone, false);
    }
}
