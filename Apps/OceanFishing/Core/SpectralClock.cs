using System;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>
/// How long the current (or next) spectral current lasts, worked out from what the game shows: the stop index, the
/// spectral flag and the time left at the stop. No wall clock: elapsed time is the drop in the stop's time left.
///
/// Rules (Teamcraft's ocean-fishing points guide, also the ffxiv-ocean-fishing notes): a current lasts 2:00; a stop
/// passed with no current makes the next one 3:00 (this does not stack); a current always ends with 0:30 left at the
/// stop, and the part cut off is added to the next current, up to 3:00.
/// </summary>
public sealed class SpectralClock
{
    public const float Normal = 120f;
    public const float Max = 180f;
    public const float CutOffAt = 30f;

    private int zone = -1;
    private bool hadCurrentThisZone;
    private bool active;
    private float startTimeLeft;
    private float duration;

    /// <summary>Length of the next current at this point (2:00 to 3:00).</summary>
    public float NextLength { get; private set; } = Normal;

    /// <summary>Seconds left on the running current, or null when none is running.</summary>
    public float? Remaining { get; private set; }

    public void Reset()
    {
        zone = -1;
        hadCurrentThisZone = false;
        active = false;
        NextLength = Normal;
        Remaining = null;
    }

    /// <summary>Feed one reading. <paramref name="timeLeft"/> is the seconds left at the current stop.</summary>
    public void Observe(int zoneIndex, bool spectralActive, float timeLeft)
    {
        if (!float.IsFinite(timeLeft))
            return;

        if (zoneIndex != zone)
        {
            // Leaving a stop where no current happened makes the next one long. The very first stop has no "previous".
            if (zone >= 0 && !hadCurrentThisZone)
                NextLength = Max;
            zone = zoneIndex;
            hadCurrentThisZone = false;
            active = false;
            Remaining = null;
        }

        if (spectralActive && !active)
        {
            active = true;
            hadCurrentThisZone = true;
            startTimeLeft = timeLeft;
            var room = Math.Max(0f, timeLeft - CutOffAt);
            duration = Math.Min(NextLength, room);
            // Whatever the 0:30 cut-off takes is carried to the next current, up to 3:00.
            NextLength = Math.Min(Normal + (NextLength - duration), Max);
        }
        else if (!spectralActive && active)
        {
            active = false;
            Remaining = null;
            return;
        }

        if (active)
            Remaining = Math.Max(0f, duration - (startTimeLeft - timeLeft));
    }
}
