using System;
using System.Collections.Generic;
using System.Globalization;

namespace KosHome.Apps.WorldClock14;

// Decisions the windows and the /tz command make, kept free of Dalamud and ImGui so the offline harness
// (tests/WorldClock14/LogicTests) compiles this file and tests them.

/// <summary>Choosing the base zone ("the time I type is read in") from the zone list.</summary>
public static class BaseChoice
{
    /// <summary>A copy of the list entry, so editing one later cannot move the other. A system-local entry stays
    /// local: clearing the flag left a base with no id that showed as "Label  ()".</summary>
    public static TimeZoneEntry FromListEntry(TimeZoneEntry zone)
    {
        var copy = zone.Clone();
        if (copy.IsFixed) copy.FixedOffsetMinutes = ZoneResolver.ClampFixedOffset(copy.FixedOffsetMinutes);
        return copy;
    }

    /// <summary>The picker's closed text: "JST  (Asia/Tokyo)", "UTC  (+00:00 fixed)", or just the label when local.</summary>
    public static string Preview(TimeZoneEntry baseZone)
    {
        var preview = baseZone.DisplayLabel;
        var how = baseZone.Describe();
        if (!baseZone.IsLocal && how.Trim().Length > 0) preview += $"  ({how})";
        return preview;
    }

    /// <summary>
    /// Repairs a base saved by the old picker: not local, not fixed and no id. Such a base already resolved to the
    /// system zone (ResolveBaseOrLocal falls back to it), so marking it local changes no conversion, only the text.
    /// Returns true when it changed something.
    /// </summary>
    public static bool Repair(TimeZoneEntry baseZone)
    {
        if (baseZone.IsLocal || baseZone.IsFixed || !string.IsNullOrWhiteSpace(baseZone.Id)) return false;
        baseZone.IsLocal = true;
        return true;
    }
}

/// <summary>A destructive button that needs a second, confirming click (the first only arms it).</summary>
public sealed class TwoStepConfirm
{
    public bool Armed { get; private set; }

    /// <summary>True when this click is the confirming one and the action should run now.</summary>
    public bool Click()
    {
        if (!Armed)
        {
            Armed = true;
            return false;
        }

        Armed = false;
        return true;
    }

    public void Cancel() => Armed = false;
}

/// <summary>Fitting text into a width the caller measures (ImGui.CalcTextSize in the widget).</summary>
public static class TextFit
{
    private const string Dots = "...";

    /// <summary>The text itself when it fits (same instance, no allocation), else the longest prefix plus "..." that
    /// fits, "..." alone, or empty when not even that fits.</summary>
    public static string Ellipsize(string text, float maxWidth, Func<string, float> measure)
    {
        if (measure(text) <= maxWidth) return text;
        if (measure(Dots) > maxWidth) return string.Empty;

        // Longest prefix that still fits once "..." is added; a prefix's width grows with its length.
        int lo = 0, hi = text.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (measure(text[..mid].TrimEnd() + Dots) <= maxWidth) lo = mid;
            else hi = mid - 1;
        }

        return text[..lo].TrimEnd() + Dots;
    }

    /// <summary>Width left for a widget row's label: from the row's left edge to the large time, less a gap, and less
    /// the day marker ("+1d") and its gap when there is one. Never negative.</summary>
    public static float LabelRoom(float rowLeft, float timeLeft, float deltaWidth, float gap)
    {
        var room = timeLeft - gap - rowLeft;
        if (deltaWidth > 0) room -= deltaWidth + gap;
        return MathF.Max(0, room);
    }
}

/// <summary>Lines /tz prints in the local chat log (never sent), so a misread date is visible where it was typed.</summary>
public static class CommandText
{
    public static string[] Help(DateOrder resolved) => new[]
    {
        "/tz opens the converter. /tz <time> converts it and copies the line. /tz now converts this instant. /tzconfig opens settings.",
        "Times: 20:00, 8pm, 8:30pm, 2000, 20, Wed 21:00, next Wed 21:00, tomorrow 20:00, 2026-10-07 20:00, 07/10 20:00. " +
        (resolved == DateOrder.DayMonth ? "07/10 is read as 7 Oct (day/month)" : "07/10 is read as 10 Jul (month/day)") +
        "; the order is set in /tzconfig.",
    };

    /// <summary>"Wed 07 Oct 2026 20:00 (IST) - copied: 20:00 IST | 23:30 JST". A multi-line copy is shown on one line.</summary>
    public static string Result(string when, string baseLabel, string line, bool copied) =>
        $"{when} ({baseLabel}) - {(copied ? "copied" : "converted")}: {line.Replace("\n", " / ", StringComparison.Ordinal)}";

    public static string ParseError(string input, string error) => $"Couldn't read \"{input}\": {error}";

    public const string NothingToConvert = "Nothing to convert - every zone is switched off or has an unknown id.";
}

/// <summary>
/// What the main window and the home widget draw: the rows, their text and the copy line. Rebuilt when the second
/// changes, the typed text changes or the settings change (by a non-allocating fingerprint), not every frame: the
/// per-frame rebuild allocated a few KB each frame (LINQ + string.Join for the line, a regex parse of the typed time).
/// A cache hit allocates nothing.
/// </summary>
public sealed class ClockView
{
    private bool built;
    private long second;
    private bool live;
    private string input = string.Empty;
    private int fingerprint;

    public List<ConversionRow> Rows { get; private set; } = new();

    /// <summary>Per row: the time as shown ("8:00 PM"), split for the widget into the large part and the suffix.</summary>
    public string[] Times { get; private set; } = Array.Empty<string>();
    public string[] TimeMain { get; private set; } = Array.Empty<string>();
    public string[] TimeSuffix { get; private set; } = Array.Empty<string>();
    public string[] Tooltips { get; private set; } = Array.Empty<string>();

    /// <summary>The line "Copy for chat" puts on the clipboard; empty when no row converted.</summary>
    public string Line { get; private set; } = string.Empty;
    public string Note { get; private set; } = string.Empty;
    public string Echo { get; private set; } = string.Empty;
    public bool Copyable { get; private set; }

    /// <summary>How many times the view was rebuilt; the harness uses it to prove the cache holds.</summary>
    public int Rebuilds { get; private set; }

    /// <summary>Brings the view up to date for this frame. Returns true when it was rebuilt.</summary>
    public bool Update(DateTimeOffset now, bool live, string input, TimeZoneEntry baseEntry, IReadOnlyList<TimeZoneEntry> zones,
        FormatOptions format, DateOrder order)
    {
        input ??= string.Empty;
        var nowSecond = now.ToUnixTimeSeconds();
        var print = Fingerprint(baseEntry, zones, format, order);
        if (built && nowSecond == second && live == this.live && print == fingerprint &&
            (live || string.Equals(input, this.input, StringComparison.Ordinal)))
        {
            return false;
        }

        built = true;
        second = nowSecond;
        this.live = live;
        this.input = input;
        fingerprint = print;
        Rebuilds++;
        Build(now, live, input, baseEntry, zones, format, order);
        return true;
    }

    private void Build(DateTimeOffset now, bool live, string input, TimeZoneEntry baseEntry, IReadOnlyList<TimeZoneEntry> zones,
        FormatOptions format, DateOrder order)
    {
        var baseZone = ZoneResolver.ResolveBaseOrLocal(baseEntry);
        if (live)
        {
            Note = string.Empty;
            Echo = TimeFmt.Full(TimeZoneInfo.ConvertTime(now, baseZone), format.Use24Hour);
            Rows = Converter.Convert(now, baseZone, zones);
        }
        else if (!Converter.TryBuildRows(input, now, baseEntry, zones, order, out var rows, out var parsed, out var ambiguous, out var error))
        {
            Note = error;
            Echo = string.Empty;
            Rows = new List<ConversionRow>();
        }
        else
        {
            Note = ambiguous ? Converter.AmbiguityWarning(parsed.WallClock, baseEntry) : string.Empty;
            Echo = TimeFmt.Echo(parsed.WallClock, format.Use24Hour);
            Rows = rows;
        }

        var count = Rows.Count;
        Times = new string[count];
        TimeMain = new string[count];
        TimeSuffix = new string[count];
        Tooltips = new string[count];
        for (var i = 0; i < count; i++)
        {
            var row = Rows[i];
            if (!row.Ok)
            {
                Times[i] = TimeMain[i] = TimeSuffix[i] = string.Empty;
                Tooltips[i] = row.Error;
                continue;
            }

            // 12-hour times draw "3:15" large and "PM" at text size beside it.
            var time = row.Time(format);
            var space = time.IndexOf(' ');
            Times[i] = time;
            TimeMain[i] = space > 0 ? time[..space] : time;
            TimeSuffix[i] = space > 0 ? time[(space + 1)..] : string.Empty;
            Tooltips[i] = $"{row.DayAbbr} {row.DateText}  -  click to copy for chat";
        }

        Copyable = Rows.Exists(static r => r.Ok);
        Line = Copyable ? ChatFormatter.Build(Rows, format) : string.Empty;
    }

    /// <summary>Everything the view depends on besides the clock and the typed text, hashed without allocating.
    /// A collision could leave a stale view for at most the rest of the current second.</summary>
    public static int Fingerprint(TimeZoneEntry baseEntry, IReadOnlyList<TimeZoneEntry> zones, FormatOptions format, DateOrder order)
    {
        var hash = new HashCode();
        Add(ref hash, baseEntry);
        hash.Add(zones.Count);
        for (var i = 0; i < zones.Count; i++) Add(ref hash, zones[i]);
        hash.Add(format.Use24Hour);
        hash.Add(format.ShowDayWhenDifferent);
        hash.Add(format.ShowDateWhenDifferent);
        hash.Add(format.MultiLine);
        hash.Add(format.Separator);
        hash.Add(format.Prefix);
        hash.Add(format.Suffix);
        hash.Add((int)order);
        return hash.ToHashCode();
    }

    private static void Add(ref HashCode hash, TimeZoneEntry? entry)
    {
        if (entry is null)
        {
            hash.Add(0);
            return;
        }

        hash.Add(entry.Label);
        hash.Add(entry.Id);
        hash.Add(entry.FixedOffsetMinutes);
        hash.Add(entry.IsFixed);
        hash.Add(entry.IsLocal);
        hash.Add(entry.Enabled);
    }
}
