using System;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>When the off-boat "next voyage" card shows. On the boat every mode but Off shows the fishing overlay.</summary>
public enum DisplayMode
{
    /// <summary>Nothing on screen, on the boat or off it.</summary>
    Off = 0,

    /// <summary>The fishing overlay on the boat; nothing off it (the default).</summary>
    BoatOnly = 1,

    /// <summary>The next-voyage card stays on screen off the boat.</summary>
    Always = 2,

    /// <summary>The card pops up every N minutes on the clock for a few seconds, and stays up while boarding is open.</summary>
    EveryNMinutes = 3,
}

/// <summary>What the game is doing right now, as far as hiding goes.</summary>
public readonly record struct ScreenContext(bool OnBoat, bool InCutscene, bool InCombat, bool InOtherDuty, bool UiHidden);

/// <summary>Pure display decisions, tested offline. Times are UTC milliseconds; the local offset only shifts the clock
/// the pop-up aligns to, and is taken at the instant being judged, so a DST change moves it with the wall clock.</summary>
public static class DisplayRules
{
    /// <summary>Pop-up intervals offered in settings: each divides an hour, so ":00, :10, :20 ..." is well defined.</summary>
    public static readonly int[] Intervals = [5, 10, 15, 20, 30, 60];

    public const int DefaultInterval = 10;
    public const int DefaultShowSeconds = 20;

    /// <summary>
    /// True while the pop-up is up: during the first <paramref name="showSeconds"/> of every
    /// <paramref name="intervalMinutes"/> block of the local wall clock (so :00, :10, :20 ... for 10).
    /// </summary>
    public static bool InPopupWindow(long utcMs, TimeSpan localOffset, int intervalMinutes, int showSeconds)
    {
        if (intervalMinutes <= 0 || showSeconds <= 0)
            return false;
        var period = intervalMinutes * 60_000L;
        var local = utcMs + (long)localOffset.TotalMilliseconds;
        var phase = ((local % period) + period) % period;
        return phase < Math.Min(showSeconds * 1000L, period);
    }

    /// <summary>Whether the off-boat card shows now (context hiding is applied separately).</summary>
    public static bool CardVisible(DisplayMode mode, long utcMs, TimeSpan localOffset, int intervalMinutes, int showSeconds) => mode switch
    {
        DisplayMode.Always => true,
        DisplayMode.EveryNMinutes => Schedule.BoardingOpen(utcMs) || InPopupWindow(utcMs, localOffset, intervalMinutes, showSeconds),
        _ => false,
    };

    /// <summary>
    /// Everything at once: the fishing overlay on the boat (any mode but Off), the card off it per the mode. Cutscenes and a
    /// hidden game UI always hide; combat and other duties hide the card only, and only when that setting is on.
    /// </summary>
    public static (bool Boat, bool Card) Decide(DisplayMode mode, ScreenContext ctx, long utcMs, TimeSpan localOffset,
                                                int intervalMinutes, int showSeconds, bool hideInCombatAndDuties)
    {
        if (mode == DisplayMode.Off || ctx.InCutscene || ctx.UiHidden)
            return (false, false);
        if (ctx.OnBoat)
            return (true, false);
        if (hideInCombatAndDuties && (ctx.InCombat || ctx.InOtherDuty))
            return (false, false);
        return (false, CardVisible(mode, utcMs, localOffset, intervalMinutes, showSeconds));
    }

    /// <summary>Snaps a saved interval to the nearest offered one (a hand-edited 7 becomes 5).</summary>
    public static int NormalizeInterval(int minutes)
    {
        var best = DefaultInterval;
        var bestDiff = int.MaxValue;
        foreach (var i in Intervals)
        {
            var d = Math.Abs(i - minutes);
            if (d < bestDiff)
            {
                best = i;
                bestDiff = d;
            }
        }

        return best;
    }
}
