using System;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>
/// How long the current (or next) spectral current lasts, worked out from what the game shows: the stop index, the
/// spectral flag and the time left at the stop. No wall clock: elapsed time is the drop in the stop's time left.
///
/// Rules (Teamcraft's ocean-fishing points guide, also the ffxiv-ocean-fishing notes): a current lasts 2:00; a stop
/// passed with no current makes the next one 3:00 (this does not stack); a current always ends with 0:30 left at the
/// stop, and the part cut off is added to the next current, up to 3:00.
///
/// The clock only knows what it has watched. After a reset (app switched on, reload, a transient null read) a current
/// already running at the first reading has an unknown start, so it gets no countdown; and the first stop is trusted
/// as "no current here" only when it was seen from the voyage start (stop 1, no current running).
/// </summary>
public sealed class SpectralClock
{
    public const float Normal = 120f;
    public const float Max = 180f;
    public const float CutOffAt = 30f;

    private int zone = -1;
    private bool hadCurrentThisZone;
    private bool zoneSeenWhole;
    private bool active;
    private bool unknownStart;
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
        zoneSeenWhole = false;
        active = false;
        unknownStart = false;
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
            // Leaving a stop where no current happened makes the next one long. The very first stop has no "previous",
            // and a stop watched only part-way may have had a current before we looked.
            var first = zone < 0;
            if (!first && zoneSeenWhole && !hadCurrentThisZone)
                NextLength = Max;
            // A later stop is watched from its start; the first one only when it is stop 1 with no current running.
            zoneSeenWhole = !first || (zoneIndex == 0 && !spectralActive);
            zone = zoneIndex;
            hadCurrentThisZone = false;
            active = false;
            unknownStart = false;
            Remaining = null;

            if (first && spectralActive)
            {
                // Already running at the first reading: start unknown, so no countdown and no carry-over guess.
                active = true;
                unknownStart = true;
                hadCurrentThisZone = true;
                return;
            }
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
            unknownStart = false;
            Remaining = null;
            return;
        }

        if (active && !unknownStart)
            Remaining = Math.Max(0f, duration - (startTimeLeft - timeLeft));
    }
}
