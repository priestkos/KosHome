using System;
using System.Globalization;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>Formatting for the card and overlay. Invariant culture, so a German client does not print "4,5s".</summary>
public static class Text
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"1:05:09" over an hour, "12:05" under it, "0:00" for anything not positive or not finite.</summary>
    public static string Countdown(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0)
            return "0:00";
        var total = (long)Math.Ceiling(seconds);
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        return h > 0 ? string.Create(Inv, $"{h}:{m:00}:{s:00}") : string.Create(Inv, $"{m}:{s:00}");
    }

    /// <summary>"4-8s", "5.5s+" (open-ended), "3s" (one value).</summary>
    public static string Bite(BiteInfo b)
    {
        if (b.Min < 0 || !float.IsFinite(b.Min) || !float.IsFinite(b.Max))
            return "?s";
        var min = b.Min.ToString("0.#", Inv);
        if (b.Max <= 0)
            return min + "s+";
        var max = b.Max.ToString("0.#", Inv);
        return min == max ? min + "s" : $"{min}-{max}s";
    }

    /// <summary>"2" or "2-3".</summary>
    public static string Yield(int min, int max) => min == max ? min.ToString(Inv) : string.Create(Inv, $"{min}-{max}");

    public static string Stars(int n) => new('\u2605', Math.Clamp(n, 0, 5));

    public static string Tug(int tug) => tug switch
    {
        1 => "!",
        2 => "!!",
        3 => "!!!",
        _ => "?",
    };

    public static string Hook(char hook) => hook switch
    {
        'P' => "Precision",
        'W' => "Powerful",
        _ => "-",
    };

    public static string Time(TimeOfDay t) => t.ToString();

    /// <summary>A UTC instant as local wall-clock time, "HH:mm", using the offset in force at that instant.</summary>
    public static string LocalClock(long utcMs, TimeZoneInfo zone)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(utcMs);
        return TimeZoneInfo.ConvertTime(utc, zone).ToString("HH:mm", Inv);
    }

    /// <summary>"Day" letters to words for a fish's times: "DSN" is "any time".</summary>
    public static string Times(string letters)
    {
        if (letters.Length == 0)
            return "never";
        if (letters.Contains('D') && letters.Contains('S') && letters.Contains('N'))
            return "any time";
        var parts = new System.Collections.Generic.List<string>();
        if (letters.Contains('D')) parts.Add("Day");
        if (letters.Contains('S')) parts.Add("Sunset");
        if (letters.Contains('N')) parts.Add("Night");
        return string.Join("/", parts);
    }
}
