using System;

namespace KosHome.Apps.GateAlert.Core;

/// <summary>
/// The alert's lifetime, without Dalamud: one alert per GATE slot, reminders on an interval, stopped by the
/// attendant's end lines, by "stop nagging", when the GATE is no longer watched, and at the next GATE slot at the
/// latest (a GATE never outlives its 20-minute slot).
/// </summary>
public sealed class GateAlertTracker
{
    private long slot = long.MinValue;
    private bool slotNamed;
    private DateTime nextRepeatAt = DateTime.MaxValue;
    private DateTime nagUntil = DateTime.MinValue;

    public GateAnnouncement? Last { get; private set; }

    public int RepeatsRemaining { get; private set; }

    /// <summary>Fixed at fire time so a mid-nag RepeatCount change can't print "-4/3".</summary>
    public int RepeatTotal { get; private set; } = 1;

    /// <summary>
    /// True when this start line should alert. A slot alerts once; a named line may still follow a generic one in
    /// the same slot (it says which GATE it is), but a generic line never follows anything, and a named line never
    /// follows a named one.
    /// </summary>
    public bool TryStart(GateAnnouncement announcement, DateTime nowUtc, int repeatCount, int intervalSeconds)
    {
        var current = GateSchedule.SlotIndex(nowUtc);
        if (current == this.slot && (announcement.IsGeneric || this.slotNamed))
            return false;

        if (current != this.slot)
        {
            this.slot = current;
            this.slotNamed = false;
        }

        this.slotNamed |= !announcement.IsGeneric;
        this.Last = announcement;
        this.RepeatTotal = Math.Clamp(repeatCount, 1, 10);
        this.RepeatsRemaining = this.RepeatTotal - 1;
        this.nextRepeatAt = nowUtc.AddSeconds(Math.Clamp(intervalSeconds, 5, 300));
        // The next slot already claims start lines from EarlyTolerance before it, so the reminders stop there.
        this.nagUntil = GateSchedule.SlotStart(current + 1) - GateSchedule.EarlyTolerance;
        return true;
    }

    /// <summary>The attendant said entries closed or the GATE ended.</summary>
    public void OnEnd() => this.RepeatsRemaining = 0;

    public void Cancel() => this.RepeatsRemaining = 0;

    /// <summary>True when a reminder is due now; <paramref name="index"/> of <paramref name="total"/> for the headline.</summary>
    public bool TryReminder(DateTime nowUtc, Func<GateAnnouncement, bool> stillWatched, int intervalSeconds, out GateAnnouncement announcement, out int index, out int total)
    {
        announcement = null!;
        index = total = 0;
        if (this.RepeatsRemaining <= 0 || nowUtc < this.nextRepeatAt)
            return false;

        if (this.Last is null || nowUtc >= this.nagUntil || !stillWatched(this.Last))
        {
            this.RepeatsRemaining = 0;
            return false;
        }

        announcement = this.Last;
        total = this.RepeatTotal;
        index = total - this.RepeatsRemaining + 1;
        this.RepeatsRemaining--;
        this.nextRepeatAt = nowUtc.AddSeconds(Math.Clamp(intervalSeconds, 5, 300));
        return true;
    }
}
