using System;
using System.Globalization;

namespace KosHome.Apps.WorldClock14;

/// <summary>
/// Eorzea time (ET): one Eorzean hour is 175 real seconds, so Eorzea runs 3600/175 = 144/7 times as fast as real time,
/// counted from the Unix epoch (Eorzea seconds = unix seconds x 3600/175; one Eorzean day = 4,200 s = 70 real minutes).
/// Sources: the Tourist and EurekaHelper Dalamud plugins (unix ms x 144/7), eorzeatimers.com/methodology and
/// eorzea-weather.com's ET guide (3600/175). Same integer maths as the tablet's clock card (Host/Motion.cs), which the
/// offline harness compiles and compares against. Pure arithmetic: nothing is read from the game.
/// </summary>
public static class EorzeaClock
{
    private const long SecondsPerEorzeaDay = 24 * 3600;

    /// <summary>Whole Eorzea seconds since the epoch: floor(unix ms x 144 / 7 / 1000).</summary>
    public static long EorzeaSeconds(DateTimeOffset now) => now.ToUnixTimeMilliseconds() * 144 / 7 / 1000;

    public static (int Hour, int Minute) TimeOf(DateTimeOffset now)
    {
        var seconds = EorzeaSeconds(now);
        return ((int)(seconds / 3600 % 24), (int)(seconds / 60 % 60));
    }

    /// <summary>The first real instant at or after <paramref name="now"/> at which the Eorzea clock reads
    /// <paramref name="hour"/>:<paramref name="minute"/> (always within one Eorzean day, 70 real minutes).</summary>
    public static DateTimeOffset NextOccurrence(int hour, int minute, DateTimeOffset now)
    {
        hour = Math.Clamp(hour, 0, 23);
        minute = Math.Clamp(minute, 0, 59);
        var nowMs = now.ToUnixTimeMilliseconds();
        var target = hour * 3600L + minute * 60L;
        var day = Math.Max(0, EorzeaSeconds(now)) / SecondsPerEorzeaDay;
        var candidate = day * SecondsPerEorzeaDay + target;

        // Today's occurrence, or tomorrow's when today's has begun before now; the loop is bounded either way.
        for (var i = 0; i < 2 && StartMs(candidate) < nowMs; i++) candidate += SecondsPerEorzeaDay;
        return DateTimeOffset.FromUnixTimeMilliseconds(StartMs(candidate));
    }

    /// <summary>"20:00" or "8:00 PM", for the widget's ET row.</summary>
    public static string Format(DateTimeOffset now, bool use24Hour)
    {
        var (h, m) = TimeOf(now);
        return FormatTime(h, m, use24Hour);
    }

    /// <summary>An Eorzea hour and minute as "20:00" or "8:00 PM", the way the app writes real times.</summary>
    public static string FormatTime(int hour, int minute, bool use24Hour)
    {
        var mm = minute.ToString("00", CultureInfo.InvariantCulture);
        if (use24Hour) return hour.ToString("00", CultureInfo.InvariantCulture) + ":" + mm;
        var h12 = hour % 12 == 0 ? 12 : hour % 12;
        return h12.ToString(CultureInfo.InvariantCulture) + ":" + mm + (hour < 12 ? " AM" : " PM");
    }

    /// <summary>The first whole real millisecond whose Eorzea second is <paramref name="eorzeaSeconds"/>:
    /// ceil(eorzeaSeconds x 7000 / 144), the inverse of <see cref="EorzeaSeconds"/>.</summary>
    private static long StartMs(long eorzeaSeconds)
    {
        var numerator = eorzeaSeconds * 7000;
        var ms = numerator / 144;
        if (ms * 144 < numerator) ms++;
        return ms;
    }
}
