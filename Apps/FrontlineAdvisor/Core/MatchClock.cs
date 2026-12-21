using System;

namespace KosHome.Apps.FrontlineAdvisor.Core;

/// <summary>
/// Separates the pre-start countdown from the match clock. Pure.
///
/// The game's clock field (<c>ContentDirector.ContentTimeLeft</c>) first counts down to the gates opening and only
/// then shows the time left in the match (ClientStructs' note on the field, which names Frontline). Measured in game on
/// 2026-12-22: 30 s after entering Onsal Hakair the field read 25.1 (timeMax 20 min). That cannot be the time left in
/// the match; that it is the gate countdown is inferred from the ClientStructs note. Taken as the match clock it reads
/// as 25 s left, and the Danshig Naadam call opened the match with "Late game".
///
/// So the clock only counts once the match has visibly begun: any team has scored, or the reading jumped up (the
/// countdown ended and the field restarted at the match length). Until then <see cref="Observe"/> returns null and
/// <see cref="Started"/> is false. The jump is inferred from the field's doc, not yet seen in a log; the
/// <see cref="StartReason"/> line the plugin logs on the first start is the evidence to check.
/// </summary>
public sealed class MatchClock
{
    /// <summary>A rise larger than this (seconds) means the countdown ended and the match clock began.</summary>
    public const double RiseSeconds = 60;

    private double? lastRaw;

    /// <summary>True once the match has begun (a score or the clock restarting).</summary>
    public bool Started { get; private set; }

    /// <summary>When <see cref="Started"/> became true, for the elapsed-time fallback.</summary>
    public DateTime? StartedAtUtc { get; private set; }

    /// <summary>Why the clock was taken as started, for the log line. Null before.</summary>
    public string? StartReason { get; private set; }

    public void Reset()
    {
        lastRaw = null;
        Started = false;
        StartedAtUtc = null;
        StartReason = null;
    }

    /// <summary>Seconds left in the match, or null during the countdown or without a reading.</summary>
    /// <param name="rawSeconds">The plausible clock reading in seconds, or null.</param>
    /// <param name="anyScore">True when any team's score is above zero.</param>
    public double? Observe(DateTime nowUtc, double? rawSeconds, bool anyScore)
    {
        if (!Started)
        {
            string? reason = null;
            if (anyScore) reason = "a team has scored";
            else if (rawSeconds is { } r && lastRaw is { } p && r > p + RiseSeconds) reason = $"clock rose {p:0.0} -> {r:0.0}";

            if (reason is not null)
            {
                Started = true;
                StartedAtUtc = nowUtc;
                StartReason = reason;
            }
        }

        if (rawSeconds is { } x) lastRaw = x;
        return Started ? rawSeconds : null;
    }

    /// <summary>Seconds since the match began, 0 before it did.</summary>
    public double ElapsedSeconds(DateTime nowUtc)
        => StartedAtUtc is { } s ? Math.Max(0, (nowUtc - s).TotalSeconds) : 0;
}
