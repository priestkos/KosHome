using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KosHome.Apps.WorldClock14;

namespace KosHome.Apps.WorldClock14.LogicTests;

/// <summary>
/// Runs WorldClock14's real logic (TimeConversion.cs, compiled straight out of the plugin) with no game
/// running. Two jobs: a self-checking assertion suite, and --dump, which writes a grid another timezone
/// implementation can be compared against.
/// </summary>
internal static partial class Program
{
    private static int checks;
    private static int failures;

    private static int Main(string[] args)
    {
        var dumpIndex = Array.IndexOf(args, "--dump");
        if (dumpIndex >= 0 && dumpIndex + 1 < args.Length)
        {
            DumpGrid(args[dumpIndex + 1]);
            return 0;
        }

        var today = new DateTime(2026, 10, 7);
        Check("sanity: 2026-10-07 is a Wednesday", today.DayOfWeek.ToString(), "Wednesday");

        Section("zone resolution");
        ZoneResolution();
        Section("time parsing");
        TimeParsing(today);
        Section("parse rejections");
        ParseRejections(today);
        Section("instant resolution and DST edges");
        InstantResolution();
        Section("conversion across zones");
        Conversion();
        Section("chat line formatting");
        Formatting();
        Section("build rows end to end");
        BuildRowsEndToEnd();
        Section("offset formatting, old vs new");
        OffsetFormatOldVsNew();
        Section("round trip, 3 years of wall clocks x 17 zones");
        RoundTrip();
        Section("W1 short-date order setting");
        DateOrderSetting(today);
        Section("W2 /tz chat echo text");
        CommandEcho();
        Section("W3 ambiguous fall-back hour names both readings");
        AmbiguityNamed();
        Section("W4 next needs a weekday");
        NextNeedsWeekday();
        Section("W5 base zone chosen from a system-local entry");
        BaseChoiceKeepsLocal();
        Section("W6 reset needs a second click");
        ResetConfirm();
        Section("W7 view is rebuilt per second / per change, not per frame");
        ViewCache();
        Section("W8 long labels are ellipsized");
        LabelFit();
        RunFeatureSections();

        Console.WriteLine();
        Console.WriteLine($"{checks} checks, {failures} failures");
        return failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ sections

    private static readonly HashSet<string> SeasonalLabels = new()
    {
        "GMT", "BST", "CET", "CEST", "EET", "EEST", "EST", "EDT", "CST", "CDT", "MST", "MDT", "PST", "PDT",
        "AKST", "AKDT", "AEST", "AEDT", "ACST", "ACDT", "NZST", "NZDT",
    };

    private static bool HasDaylightSavingIn2026(TimeZoneInfo zone)
    {
        var start = new DateTime(2026, 1, 1);
        for (var day = 0; day < 365; day++)
            if (zone.IsDaylightSavingTime(start.AddDays(day))) return true;
        return false;
    }

    private static void ZoneResolution()
    {
        foreach (var preset in Defaults.Presets())
        {
            if (preset.IsFixed)
            {
                Assert($"preset {preset.Label} is a fixed offset",
                    ZoneResolver.FixedOffset(preset.FixedMinutes).GetUtcOffset(DateTimeOffset.UtcNow) == TimeSpan.FromMinutes(preset.FixedMinutes));
                continue;
            }

            Assert($"preset {preset.Label} resolves ({preset.Id})", ZoneResolver.ResolveId(preset.Id) is not null);

            // SupportsDaylightSavingTime includes historical rules on some platforms.
            // Check the year under test so a historical transition does not mislabel today's preset.
            if (ZoneResolver.ResolveId(preset.Id) is { } zone && HasDaylightSavingIn2026(zone))
                Assert($"DST preset {preset.Label} has a season-neutral label", !SeasonalLabels.Contains(preset.Label));
        }

        var china = Defaults.Presets().Single(p => p.Id == "Asia/Shanghai");
        Check("China preset is labelled China, not the ambiguous CST", china.Label, "China");
        Assert("China preset remains an IANA zone", !china.IsFixed);
        var chinaZone = ZoneResolver.ResolveId(china.Id)!;
        Assert("China does not observe DST in 2026", !HasDaylightSavingIn2026(chinaZone));
        Assert("New York observes DST in 2026", HasDaylightSavingIn2026(ZoneResolver.ResolveId("America/New_York")!));
        Check("China offset in January", chinaZone.GetUtcOffset(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero)), TimeSpan.FromHours(8));
        Check("China offset in July", chinaZone.GetUtcOffset(new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero)), TimeSpan.FromHours(8));

        Check("IANA id resolves", ZoneResolver.ResolveId("Asia/Tokyo")?.Id, "Asia/Tokyo");
        Assert("Windows id resolves too", ZoneResolver.ResolveId("Tokyo Standard Time") is not null);
        var tokyoIana = ZoneResolver.ResolveId("Asia/Tokyo");
        var tokyoWindows = ZoneResolver.ResolveId("Tokyo Standard Time");
        Assert("SameZone matches IANA and Windows ids for Tokyo",
            tokyoIana is not null && tokyoWindows is not null && Converter.SameZone(tokyoIana, tokyoWindows));
        Assert("unknown id is null, not an exception", ZoneResolver.ResolveId("Mars/Olympus_Mons") is null);
        Assert("empty id is null", ZoneResolver.ResolveId("") is null);
        Assert("null id is null", ZoneResolver.ResolveId(null) is null);

        var ist = ZoneResolver.ResolveId("Asia/Kolkata")!;
        Check("IST is +05:30", ist.GetUtcOffset(new DateTimeOffset(2026, 10, 7, 0, 0, 0, TimeSpan.Zero)).ToString(), "05:30:00");

        var fixedIst = ZoneResolver.FixedOffset(330);
        Check("fixed +330", fixedIst.GetUtcOffset(DateTimeOffset.UtcNow).ToString(), "05:30:00");
        Check("fixed -300", ZoneResolver.FixedOffset(-300).GetUtcOffset(DateTimeOffset.UtcNow).ToString(), "-05:00:00");
        Assert("fixed offset is clamped to +-14h", ZoneResolver.FixedOffset(99999).GetUtcOffset(DateTimeOffset.UtcNow) == TimeSpan.FromHours(14));
    }

    private static void TimeParsing(DateTime today)
    {
        Check("20:00", Wall("20:00", today), "2026-10-07 20:00");
        Check("20:00:45 keeps seconds", Wall("20:00:45", today, format: "yyyy-MM-dd HH:mm:ss"), "2026-10-07 20:00:45");
        Check("8pm", Wall("8pm", today), "2026-10-07 20:00");
        Check("8 pm", Wall("8 pm", today), "2026-10-07 20:00");
        Check("8:30pm", Wall("8:30pm", today), "2026-10-07 20:30");
        Check("12am is midnight", Wall("12am", today), "2026-10-07 00:00");
        Check("12pm is noon", Wall("12pm", today), "2026-10-07 12:00");
        Check("2000 military", Wall("2000", today), "2026-10-07 20:00");
        Check("930 military", Wall("930", today), "2026-10-07 09:30");
        Check("bare hour 20", Wall("20", today), "2026-10-07 20:00");
        Check("tomorrow 20:00", Wall("tomorrow 20:00", today), "2026-10-08 20:00");
        Check("tonight 22:30", Wall("tonight 22:30", today), "2026-10-07 22:30");
        Check("2026-10-07 20:00", Wall("2026-10-07 20:00", today), "2026-10-07 20:00");
        Check("ISO T separator", Wall("2026-10-07T20:00", today), "2026-10-07 20:00");
        Check("single digit ISO", Wall("2026-1-7 20:00", today), "2026-01-07 20:00");
        Check("Month/Day: 10-07 20:00 uses the current year", Wall("10-07 20:00", today, DateOrder.MonthDay), "2026-10-07 20:00");
        Check("Month/Day: slashes work", Wall("10/07 20:00", today, DateOrder.MonthDay), "2026-10-07 20:00");
        Check("time first, date second", Wall("20:00 2026-12-24", today), "2026-12-24 20:00");
        Check("at is ignored", Wall("22:00 at night".Replace("night", ""), today), "2026-10-07 22:00");
        Check("wed 21:00 (today is Wed)", Wall("wed 21:00", today), "2026-10-07 21:00");
        Check("thursday 19:00", Wall("thursday 19:00", today), "2026-10-08 19:00");
        Check("mon 09:00", Wall("mon 09:00", today), "2026-10-12 09:00");
        Check("next wed rolls a full week", Wall("next wed 21:00", today), "2026-10-14 21:00");
        Check("next mon skips this week's Monday", Wall("next mon 09:00", today), "2026-10-19 09:00");
        Check("Tomorrow 8pm keeps its T", Wall("Tomorrow 8pm", today), "2026-10-08 20:00");
        Check("Tue 20:00 keeps its T", Wall("Tue 20:00", today), "2026-10-13 20:00");
        Check("Thu 19:00 keeps its T", Wall("Thu 19:00", today), "2026-10-08 19:00");
        Check("Today 20:00 keeps its T", Wall("Today 20:00", today), "2026-10-07 20:00");
        Check("Tonight 9pm keeps its T", Wall("Tonight 9pm", today), "2026-10-07 21:00");
        Check("ISO T separator, uppercase", Wall("2026-10-07T20:00", today), "2026-10-07 20:00");
        Check("ISO t separator, lowercase", Wall("2026-10-07t20:00", today), "2026-10-07 20:00");
        Check("year 9998 still parses", Wall("9998-12-30 20:00", today), "9998-12-30 20:00");
        Check("year 0002 still parses", Wall("0002-01-02 20:00", today), "0002-01-02 20:00");
        Check("Month/Day: 01-05 after October rolls to next year", Wall("01-05 20:00", today, DateOrder.MonthDay), "2027-01-05 20:00");

        Check("echo respects 12-hour", TimeFmt.Echo(new DateTime(2026, 10, 7, 20, 0, 0), use24Hour: false), "Wed 07 Oct 2026 8:00 PM");
        Assert("HadDate is false for a bare time", TimeInput.TryParse("20:00", today, DateOrder.Auto, out var p2, out _) && !p2.HadDate);
        Assert("HadDate is true for tomorrow", TimeInput.TryParse("tomorrow 20:00", today, DateOrder.Auto, out var p3, out _) && p3.HadDate);

        Check("fixed Describe clamps to +14:00", TimeZoneEntry.Fixed("X", 99999).Describe(), "+14:00 fixed");
        Check("fixed Describe clamps to -14:00", TimeZoneEntry.Fixed("Y", -99999).Describe(), "-14:00 fixed");
    }

    private static void ParseRejections(DateTime today)
    {
        CheckReject("empty", "");
        CheckReject("whitespace", "   ");
        CheckReject("nonsense", "banana");
        CheckReject("hour 25", "25:00");
        CheckReject("hour 13 with pm", "13pm");
        CheckReject("minute 70", "20:70");
        CheckReject("date only", "tomorrow");
        CheckReject("month 13", "2026-13-01 20:00");
        CheckReject("day 40", "2026-01-40 20:00");
        CheckReject("military minute 99", "2099");
        CheckReject("am on a 24h hour", "20am");
        CheckReject("year 9999 (DateTime edge clamps)", "9999-12-31 23:00");
        CheckReject("year 0001 (DateTime edge clamps)", "0001-01-01 01:00");
        // \d matches every Unicode digit, but int.Parse only reads ASCII ones: these used to throw.
        CheckReject("fullwidth digits (JP IME)", "\uFF12\uFF10:\uFF10\uFF10");
        CheckReject("fullwidth military", "\uFF12\uFF10\uFF10\uFF10");
        CheckReject("fullwidth hour with pm", "\uFF18pm");
        CheckReject("Arabic-Indic digits", "\u0662\u0660:\u0660\u0660");
        CheckReject("fullwidth ISO year", "\uFF12\uFF10\uFF12\uFF16-10-07 20:00");
        CheckReject("fullwidth month-day (Month/Day)", "\uFF11\uFF10-07 20:00", DateOrder.MonthDay);
        CheckReject("fullwidth day-month (Day/Month)", "\uFF11\uFF10-07 20:00", DateOrder.DayMonth);
        Check("Month/Day: 29 Feb after it passed is refused, not moved to 28 Feb",
            Wall("02-29 20:00", new DateTime(2028, 3, 1), DateOrder.MonthDay).StartsWith("parse error", StringComparison.Ordinal), true);
        Check("Month/Day: 29 Feb still ahead this leap year", Wall("02-29 20:00", new DateTime(2028, 2, 1), DateOrder.MonthDay), "2028-02-29 20:00");
        Check("Month/Day: passed month-day rolls a full year", Wall("03-01 20:00", new DateTime(2028, 3, 2), DateOrder.MonthDay), "2029-03-01 20:00");
    }

    private static void InstantResolution()
    {
        var jst = ZoneResolver.ResolveId("Asia/Tokyo")!;
        var ist = ZoneResolver.ResolveId("Asia/Kolkata")!;
        var et = ZoneResolver.ResolveId("America/New_York")!;
        var pt = ZoneResolver.ResolveId("America/Los_Angeles")!;
        var utc = ZoneResolver.FixedOffset(0);

        Assert("JST 20:00 -> 11:00 UTC",
            Converter.TryResolveInstant(new DateTime(2026, 10, 7, 20, 0, 0), jst, out var a, out _, out _) &&
            a.UtcDateTime.TimeOfDay == new TimeSpan(11, 0, 0) && a.UtcDateTime.Day == 7);

        // JST has no DST; ET was still on EDT (-4) on 7 Oct 2026.
        Assert("that instant is 07:00 in ET",
            Converter.TryResolveInstant(new DateTime(2026, 10, 7, 20, 0, 0), jst, out var b, out _, out _) &&
            TimeZoneInfo.ConvertTime(b, et).TimeOfDay == new TimeSpan(7, 0, 0));

        Assert("that instant is 16:30 in IST",
            TimeZoneInfo.ConvertTime(b, ist).TimeOfDay == new TimeSpan(16, 30, 0));

        // Winter: ET is EST (-5), so the same JST hour is an hour earlier.
        Assert("winter JST 20:00 is 06:00 ET",
            Converter.TryResolveInstant(new DateTime(2026, 1, 15, 20, 0, 0), jst, out var c, out _, out _) &&
            TimeZoneInfo.ConvertTime(c, et).TimeOfDay == new TimeSpan(6, 0, 0));

        // 2026 US spring forward: Sunday 8 March. 02:30 does not exist in ET.
        var gap = Converter.TryResolveInstant(new DateTime(2026, 3, 8, 2, 30, 0), et, out _, out _, out var gapError);
        Assert("DST gap is refused, not guessed", !gap);
        Assert($"DST gap says why (\"{gapError}\")", gapError.Contains("doesn't exist", StringComparison.Ordinal));
        var savedCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fi-FI");
        Converter.TryResolveInstant(new DateTime(2026, 3, 8, 2, 30, 0), et, out _, out _, out var fiError);
        CultureInfo.CurrentCulture = savedCulture;
        Check("DST gap message ignores the host culture", fiError, gapError);
        Assert("DST gap message names 02:30 on 08 Mar", gapError.StartsWith("02:30 on 08 Mar", StringComparison.Ordinal));

        // 02:00:00 is also inside the gap; 01:59 and 03:00 are fine.
        Assert("01:59 ET resolves", Converter.TryResolveInstant(new DateTime(2026, 3, 8, 1, 59, 0), et, out _, out _, out _));
        Assert("03:00 ET resolves", Converter.TryResolveInstant(new DateTime(2026, 3, 8, 3, 0, 0), et, out _, out _, out _));
        Assert("02:30 ET on the 9th resolves", Converter.TryResolveInstant(new DateTime(2026, 3, 9, 2, 30, 0), et, out _, out _, out _));

        // 2026 US fall back: Sunday 1 November. 01:30 happens twice.
        var ambiguous = Converter.TryResolveInstant(new DateTime(2026, 11, 1, 1, 30, 0), et, out _, out var isAmbiguous, out _);
        Assert("fall-back hour is flagged ambiguous", ambiguous && isAmbiguous);
        Assert("01:30 on 2 November is not ambiguous",
            Converter.TryResolveInstant(new DateTime(2026, 11, 2, 1, 30, 0), et, out _, out var notAmbiguous, out _) && !notAmbiguous);

        // JST and IST never have DST, so nothing there is ever invalid or ambiguous.
        var oddities = 0;
        foreach (var zone in new[] { jst, ist, utc })
        {
            for (var day = 0; day < 366 * 3; day++)
            {
                var probe = new DateTime(2024, 1, 1).AddDays(day);
                foreach (var hour in new[] { 0, 1, 2, 3, 4, 12, 23 })
                {
                    if (zone.IsInvalidTime(probe.AddHours(hour))) oddities++;
                    if (zone.IsAmbiguousTime(probe.AddHours(hour))) oddities++;
                }
            }
        }
        Check("no DST oddities in JST/IST/UTC over 3 years", oddities, 0);

        Assert("PT 20:00 lands on the next day in JST",
            Converter.TryResolveInstant(new DateTime(2026, 10, 7, 20, 0, 0), pt, out var d, out _, out _) &&
            TimeZoneInfo.ConvertTime(d, jst).Date > TimeZoneInfo.ConvertTime(d, pt).Date);
    }

    private static void Conversion()
    {
        var zones = Defaults.CreateZones();
        var baseZone = ZoneResolver.ResolveId("Asia/Tokyo")!;
        var stamp = new DateTimeOffset(2026, 10, 7, 11, 0, 0, TimeSpan.Zero);

        var opts = new FormatOptions();
        var rows = Converter.Convert(stamp, baseZone, zones);
        Check("four rows", rows.Count, 4);
        Check("IST row", rows[0].Time(opts), "16:30");
        Check("JST row", rows[1].Time(opts), "20:00");
        Check("UTC row", rows[2].Time(opts), "11:00");
        Check("ET row", rows[3].Time(opts), "07:00");
        Check("the same rows render as 12-hour when asked", rows[1].Time(new FormatOptions { Use24Hour = false }), "8:00 PM");
        Assert("JST is flagged as the base zone", rows[1].IsBase);
        Assert("no day deltas for this instant", rows.All(r => r.DayDelta == 0 && r.DeltaText.Length == 0));

        // An instant where the Americas have already rolled over.
        var roll = new DateTimeOffset(2026, 10, 8, 2, 0, 0, TimeSpan.Zero);
        var rollRows = Converter.Convert(roll, baseZone, zones);
        Check("JST 11:00 on the 8th", rollRows[1].Time(opts), "11:00");
        Assert("ET is a day behind", rollRows[3].DayDelta == -1 && rollRows[3].DeltaText == "-1d");
        Assert("UTC is on the same date as the base zone", rollRows[2].DayDelta == 0);
        Assert("IST is not", rollRows[0].DayDelta == 0);

        // Disabled zones drop out, and a broken id becomes a row with an error rather than an exception.
        var mixed = new List<TimeZoneEntry>
        {
            new TimeZoneEntry { Label = "JST", Id = "Asia/Tokyo", Enabled = false },
            TimeZoneEntry.Iana("NOPE", "Mars/Olympus_Mons"),
            TimeZoneEntry.Iana("ET", "America/New_York"),
        };
        var mixedRows = Converter.Convert(stamp, baseZone, mixed);
        Check("disabled zone is skipped", mixedRows.Count, 2);
        Assert("bad id becomes an error row", !mixedRows[0].Ok && mixedRows[0].Error.Contains("unknown zone", StringComparison.Ordinal));
        Assert("good zone still renders", mixedRows[1].Ok && mixedRows[1].Time(opts) == "07:00");

        var withNull = new List<TimeZoneEntry?>
        {
            null,
            TimeZoneEntry.Iana("ET", "America/New_York"),
        };
        var nullSafe = Converter.Convert(stamp, baseZone, withNull!);
        Check("null zone entries are skipped", nullSafe.Count, 1);
        Assert("row after null still renders", nullSafe[0].Ok && nullSafe[0].Time(opts) == "07:00");
    }

    private static void Formatting()
    {
        var zones = Defaults.CreateZones();
        var baseZone = ZoneResolver.ResolveId("Asia/Tokyo")!;

        var rows = Converter.Convert(new DateTimeOffset(2026, 10, 7, 11, 0, 0, TimeSpan.Zero), baseZone, zones);
        Check("default single line", ChatFormatter.Build(rows, new FormatOptions()),
            "16:30 IST | 20:00 JST | 11:00 UTC | 07:00 ET");

        var opts24 = new FormatOptions { Use24Hour = false };
        Check("12-hour line", ChatFormatter.Build(rows, opts24),
            "4:30 PM IST | 8:00 PM JST | 11:00 AM UTC | 7:00 AM ET");

        var rollRows = Converter.Convert(new DateTimeOffset(2026, 10, 8, 2, 0, 0, TimeSpan.Zero), baseZone, zones);
        Check("roll-over line gets weekday and delta", ChatFormatter.Build(rollRows, new FormatOptions()),
            "07:30 IST | 11:00 JST | 02:00 UTC | 22:00 ET Wed -1d");

        var dateOpts = new FormatOptions { ShowDateWhenDifferent = true };
        Check("date instead of weekday", ChatFormatter.Build(rollRows, dateOpts),
            "07:30 IST | 11:00 JST | 02:00 UTC | 22:00 ET 07 Oct -1d");

        var decorated = new FormatOptions { Prefix = "Raid ", Suffix = " (please confirm)", Separator = " / " };
        Check("prefix, suffix and separator", ChatFormatter.Build(rows, decorated),
            "Raid 16:30 IST / 20:00 JST / 11:00 UTC / 07:00 ET (please confirm)");

        var multiline = new FormatOptions { MultiLine = true };
        Check("multi-line block", ChatFormatter.Build(rows, multiline),
            "16:30 IST\n20:00 JST\n11:00 UTC\n07:00 ET");

        Check("single row text", ChatFormatter.RowText(rows[1], new FormatOptions()), "20:00 JST");

        var broken = new List<ConversionRow>
        {
            rows[0],
            new ConversionRow { Label = "NOPE", Error = "unknown zone \"x\"" },
        };
        Check("error rows are left out of the copied line", ChatFormatter.Build(broken, new FormatOptions()), "16:30 IST");
        Check("all-broken line is empty", ChatFormatter.Build(broken.Skip(1).ToList(), new FormatOptions()), "");
    }

    private static void BuildRowsEndToEnd()
    {
        var jstBase = TimeZoneEntry.Iana("JST", "Asia/Tokyo");
        var zones = Defaults.CreateZones();
        var opts = new FormatOptions();

        // 20:00 UTC on the 7th is already 05:00 on the 8th in Tokyo, so "20:00" and "tomorrow" count from the 8th.
        var lateUtc = new DateTimeOffset(2026, 10, 7, 20, 0, 0, TimeSpan.Zero);
        Assert("today is taken in the base zone, not UTC",
            Converter.TryBuildRows("20:00", lateUtc, jstBase, zones, DateOrder.Auto, out var rows, out _, out _, out _) &&
            TimeFmt.Sortable(rows[1].Local) == "2026-10-08 20:00");
        Assert("tomorrow is relative to the base zone's date",
            Converter.TryBuildRows("tomorrow 20:00", lateUtc, jstBase, zones, DateOrder.Auto, out var tRows, out _, out _, out _) &&
            TimeFmt.Sortable(tRows[1].Local) == "2026-10-09 20:00");

        var etBase = TimeZoneEntry.Iana("ET", "America/New_York");
        var autumn = new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);
        Assert("fall-back hour comes back ambiguous through TryBuildRows",
            Converter.TryBuildRows("2026-11-01 01:30", autumn, etBase, zones, DateOrder.Auto, out _, out _, out var amb, out _) && amb);
        Assert("spring-forward gap comes back as an error through TryBuildRows",
            !Converter.TryBuildRows("2026-03-08 02:30", autumn, etBase, zones, DateOrder.Auto, out var gapRows, out _, out _, out var gapErr) &&
            gapRows.Count == 0 && gapErr.Contains("doesn't exist", StringComparison.Ordinal));

        // The row offset is the one in force at the instant shown, not today's.
        var london = new List<TimeZoneEntry> { TimeZoneEntry.Iana("UK", "Europe/London") };
        var utc = ZoneResolver.FixedOffset(0);
        Check("London in January is UTC+0",
            Converter.Convert(new DateTimeOffset(2026, 1, 15, 11, 0, 0, TimeSpan.Zero), utc, london)[0].Time(opts), "11:00");
        Check("London in July is UTC+1",
            Converter.Convert(new DateTimeOffset(2026, 7, 15, 11, 0, 0, TimeSpan.Zero), utc, london)[0].Time(opts), "12:00");

        var unlabelled = Converter.Convert(lateUtc, utc, new List<TimeZoneEntry> { TimeZoneEntry.Fixed("", 330) });
        Check("an empty label falls back to the offset", unlabelled[0].Label, "+05:30 fixed");
        Check("empty separator falls back to \" | \", null prefix is tolerated",
            ChatFormatter.Build(rows.Take(2).ToList(), new FormatOptions { Separator = "", Prefix = null! }), "16:30 IST | 20:00 JST");
        Check("8 a.m. folds onto the hour", Wall("8 a.m.", new DateTime(2026, 10, 7)), "2026-10-07 08:00");
    }

    /// <summary>The three hand-rolled copies FormatOffset replaced, kept verbatim to prove the merge changed nothing.</summary>
    private static string OldOffset(int minutes) =>
        (minutes < 0 ? "-" : "+") + TimeSpan.FromMinutes(Math.Abs(minutes)).ToString(@"hh\:mm");

    private static void OffsetFormatOldVsNew()
    {
        var compared = 0;
        var mismatches = 0;
        for (var m = -100_000; m <= 100_000; m++)
        {
            compared++;
            if (new ZonePreset("X", string.Empty, true, m).Describe() != OldOffset(m) + " fixed") mismatches++;
            compared++;
            if (TimeZoneEntry.Fixed("X", m).Describe() != OldOffset(ZoneResolver.ClampFixedOffset(m)) + " fixed") mismatches++;
        }

        for (var m = ZoneResolver.MinFixedOffsetMinutes - 60; m <= ZoneResolver.MaxFixedOffsetMinutes + 60; m++)
        {
            compared++;
            if (ZoneResolver.FixedOffset(m).Id != "WorldClock14/Fixed" + OldOffset(ZoneResolver.ClampFixedOffset(m))) mismatches++;
        }

        checks += compared;
        failures += mismatches;
        Console.WriteLine($"  {compared.ToString("N0", CultureInfo.InvariantCulture)} old-vs-new offset strings compared, {mismatches} mismatches");
    }

    private static void RoundTrip()
    {
        var ids = new[]
        {
            "Asia/Kolkata", "Asia/Tokyo", "Asia/Seoul", "Asia/Shanghai", "Asia/Singapore", "Asia/Kathmandu",
            "America/New_York", "America/Chicago", "America/Denver", "America/Los_Angeles", "America/Sao_Paulo",
            "Europe/London", "Europe/Berlin", "Europe/Athens", "Australia/Sydney", "Australia/Adelaide",
            "Pacific/Auckland",
        };

        var tested = 0;
        var mismatches = 0;
        var invalidSkipped = 0;
        var ambiguousSkipped = 0;

        foreach (var id in ids)
        {
            var zone = ZoneResolver.ResolveId(id);
            if (zone is null)
            {
                Console.WriteLine($"  FAIL zone {id} did not resolve");
                failures++;
                continue;
            }

            for (var day = 0; day < 365 * 3; day++)
            {
                var date = new DateTime(2024, 1, 1).AddDays(day);
                foreach (var hour in new[] { 0, 1, 2, 3, 6, 12, 18, 23 })
                {
                    var naive = DateTime.SpecifyKind(date.AddHours(hour), DateTimeKind.Unspecified);
                    if (zone.IsInvalidTime(naive))
                    {
                        invalidSkipped++;
                        continue;
                    }

                    if (zone.IsAmbiguousTime(naive))
                    {
                        ambiguousSkipped++;
                        continue;
                    }

                    tested++;
                    if (!Converter.TryResolveInstant(naive, zone, out var instant, out _, out _))
                    {
                        mismatches++;
                        continue;
                    }

                    var back = TimeZoneInfo.ConvertTime(instant, zone);
                    if (back.DateTime != naive) mismatches++;
                }
            }
        }

        checks += tested;
        failures += mismatches;
        Console.WriteLine($"  {tested.ToString("N0", CultureInfo.InvariantCulture)} wall clocks round-tripped across {ids.Length} zones, {mismatches} mismatches");
        Console.WriteLine($"  skipped {invalidSkipped} DST-gap times and {ambiguousSkipped} ambiguous times (by design)");
    }

    // ------------------------------------------------------------- review fixes

    private static string ParseError(string input, DateTime today, DateOrder order) =>
        TimeInput.TryParse(input, today, order, out _, out var error) ? "<parsed>" : error;

    private static void DateOrderSetting(DateTime today)
    {
        // The user writes day-first: 07/10 is 7 October under Day/Month.
        Check("Day/Month: 07/10 20:00 is 7 Oct", Wall("07/10 20:00", today, DateOrder.DayMonth), "2026-10-07 20:00");
        Check("Month/Day: 07/10 20:00 is 10 Jul, already passed, so next year", Wall("07/10 20:00", today, DateOrder.MonthDay), "2027-07-10 20:00");
        Check("Day/Month: 25/12 20:00", Wall("25/12 20:00", today, DateOrder.DayMonth), "2026-12-25 20:00");
        Check("Day/Month: 10-07 is 10 Jul, already passed, so next year", Wall("10-07 20:00", today, DateOrder.DayMonth), "2027-07-10 20:00");
        Check("Day/Month: 05/01 after October rolls to next year", Wall("05/01 20:00", today, DateOrder.DayMonth), "2027-01-05 20:00");
        Check("Day/Month: 29/02 still ahead this leap year", Wall("29/02 20:00", new DateTime(2028, 2, 1), DateOrder.DayMonth), "2028-02-29 20:00");
        Check("Day/Month: 29/02 after it passed is refused, not moved to 28 Feb",
            Wall("29/02 20:00", new DateTime(2028, 3, 1), DateOrder.DayMonth).StartsWith("parse error", StringComparison.Ordinal), true);
        Check("Day/Month: date after the time", Wall("20:00 07/10", today, DateOrder.DayMonth), "2026-10-07 20:00");
        Check("Day/Month leaves ISO dates alone", Wall("2026-10-07 20:00", today, DateOrder.DayMonth), "2026-10-07 20:00");
        Check("Day/Month: tomorrow is unaffected", Wall("tomorrow 20:00", today, DateOrder.DayMonth), "2026-10-08 20:00");
        CheckReject("Day/Month: 12/25 has no month 25", "12/25 20:00", DateOrder.DayMonth);
        CheckReject("Month/Day: 25/12 has no month 25", "25/12 20:00", DateOrder.MonthDay);
        var dmError = ParseError("12/25 20:00", today, DateOrder.DayMonth);
        Assert($"Day/Month refusal names the order (\"{dmError}\")", dmError.Contains("day/month", StringComparison.Ordinal));
        var mdError = ParseError("25/12 20:00", today, DateOrder.MonthDay);
        Assert($"Month/Day refusal names the order (\"{mdError}\")", mdError.Contains("month/day", StringComparison.Ordinal));

        // Auto follows the short date pattern of the culture.
        foreach (var (name, expected) in new[]
                 {
                     ("en-IN", DateOrder.DayMonth), ("en-GB", DateOrder.DayMonth), ("de-DE", DateOrder.DayMonth),
                     ("fr-FR", DateOrder.DayMonth), ("en-US", DateOrder.MonthDay), ("ja-JP", DateOrder.MonthDay),
                     ("zh-CN", DateOrder.MonthDay),
                 })
        {
            var culture = CultureInfo.GetCultureInfo(name);
            Check($"Auto under {name} ({culture.DateTimeFormat.ShortDatePattern})", DateOrders.Resolve(DateOrder.Auto, culture), expected);
        }

        Check("Auto under the invariant culture", DateOrders.Resolve(DateOrder.Auto, CultureInfo.InvariantCulture), DateOrder.MonthDay);
        Check("explicit Day/Month ignores the culture", DateOrders.Resolve(DateOrder.DayMonth, CultureInfo.GetCultureInfo("en-US")), DateOrder.DayMonth);
        Check("explicit Month/Day ignores the culture", DateOrders.Resolve(DateOrder.MonthDay, CultureInfo.GetCultureInfo("en-IN")), DateOrder.MonthDay);

        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-IN");
            Check("Auto with en-IN: 07/10 is 7 Oct", Wall("07/10 20:00", today, DateOrder.Auto), "2026-10-07 20:00");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Check("Auto with en-US: 07/10 is 10 Jul", Wall("07/10 20:00", today, DateOrder.Auto), "2027-07-10 20:00");
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }

        Check("a config saved before the setting existed reads as Auto", default(DateOrder), DateOrder.Auto);
        Check("an unknown stored number normalizes to Auto", DateOrders.Normalize((DateOrder)7), DateOrder.Auto);
        Check("Day/Month survives Normalize", DateOrders.Normalize(DateOrder.DayMonth), DateOrder.DayMonth);
        Check("Month/Day survives Normalize", DateOrders.Normalize(DateOrder.MonthDay), DateOrder.MonthDay);

        var enUs = CultureInfo.GetCultureInfo("en-US");
        var enIn = CultureInfo.GetCultureInfo("en-IN");
        Check("settings text, Day/Month", DateOrders.Describe(DateOrder.DayMonth, enUs), "07/10 is read as 7 Oct (day/month)");
        Check("settings text, Month/Day", DateOrders.Describe(DateOrder.MonthDay, enIn), "07/10 is read as 10 Jul (month/day)");
        var autoText = DateOrders.Describe(DateOrder.Auto, enIn);
        Assert($"settings text, Auto names the order it chose (\"{autoText}\")",
            autoText.StartsWith("07/10 is read as 7 Oct (day/month)", StringComparison.Ordinal) &&
            autoText.Contains(enIn.DateTimeFormat.ShortDatePattern, StringComparison.Ordinal));
        Check("combo names", string.Join(",", Enum.GetValues<DateOrder>().Select(DateOrders.Name)), "Auto,Day/Month,Month/Day");
    }

    private static void CommandEcho()
    {
        Check("result echo: full date, base zone and copied line",
            CommandText.Result("Wed 07 Oct 2026 20:00", "IST", "16:30 IST | 20:00 JST", copied: true),
            "Wed 07 Oct 2026 20:00 (IST) - copied: 16:30 IST | 20:00 JST");
        Check("result echo when copying is off",
            CommandText.Result("Wed 07 Oct 2026 20:00", "IST", "16:30 IST", copied: false),
            "Wed 07 Oct 2026 20:00 (IST) - converted: 16:30 IST");
        Check("a multi-line copy is echoed on one chat line",
            CommandText.Result("Wed 07 Oct 2026 20:00", "IST", "16:30 IST\n20:00 JST", copied: true),
            "Wed 07 Oct 2026 20:00 (IST) - copied: 16:30 IST / 20:00 JST");
        Check("parse error echo quotes the input",
            CommandText.ParseError("07/13 20:00", "\"07-13\" isn't a date read as day/month."),
            "Couldn't read \"07/13 20:00\": \"07-13\" isn't a date read as day/month.");
        var help = string.Join(" ", CommandText.Help(DateOrder.DayMonth));
        Assert($"help names the date order ({help})", help.Contains("07/10 is read as 7 Oct", StringComparison.Ordinal));
        Assert("help names /tzconfig and /tz now", help.Contains("/tzconfig", StringComparison.Ordinal) && help.Contains("/tz now", StringComparison.Ordinal));

        // End to end: what /tz 07/10 20:00 would print for a day-first user in IST.
        var istBase = TimeZoneEntry.Iana("IST", "Asia/Kolkata");
        var now = new DateTimeOffset(2026, 10, 1, 6, 0, 0, TimeSpan.Zero);
        Assert("end to end: /tz 07/10 20:00 under Day/Month",
            Converter.TryBuildRows("07/10 20:00", now, istBase, Defaults.CreateZones(), DateOrder.DayMonth,
                out var rows, out var parsed, out _, out _) &&
            CommandText.Result(TimeFmt.Echo(parsed.WallClock, true), istBase.DisplayLabel, ChatFormatter.Build(rows, new FormatOptions()), true)
            == "Wed 07 Oct 2026 20:00 (IST) - copied: 20:00 IST | 23:30 JST | 14:30 UTC | 10:30 ET");
    }

    private static void AmbiguityNamed()
    {
        var et = ZoneResolver.ResolveId("America/New_York")!;
        var wall = new DateTime(2026, 11, 1, 1, 30, 0);
        Check("the pick is unchanged: standard time, 06:30 UTC",
            Converter.TryResolveInstant(wall, et, out var used, out _, out _) ? TimeFmt.Sortable(used.ToUniversalTime()) : "failed",
            "2026-11-01 06:30");
        Check("New York warning names both readings", Converter.AmbiguityWarning(wall, et, "ET"),
            "01:30 on 01 Nov happens twice in ET: used standard time (UTC-05:00, 06:30 UTC); daylight time (UTC-04:00) would be 05:30 UTC.");

        var syd = ZoneResolver.ResolveId("Australia/Sydney")!;
        var sydWall = new DateTime(2026, 4, 5, 2, 30, 0);
        Check("Sydney pick is standard time too",
            Converter.TryResolveInstant(sydWall, syd, out var sydUsed, out var sydAmb, out _) && sydAmb ? TimeFmt.Sortable(sydUsed.ToUniversalTime()) : "failed",
            "2026-04-04 16:30");
        Check("Sydney warning (southern hemisphere)", Converter.AmbiguityWarning(sydWall, syd, "AET"),
            "02:30 on 05 Apr happens twice in AET: used standard time (UTC+10:00, 16:30 UTC); daylight time (UTC+11:00) would be 15:30 UTC.");

        var london = ZoneResolver.ResolveId("Europe/London")!;
        Check("London warning", Converter.AmbiguityWarning(new DateTime(2026, 10, 25, 1, 30, 0), london, "UK"),
            "01:30 on 25 Oct happens twice in UK: used standard time (UTC+00:00, 01:30 UTC); daylight time (UTC+01:00) would be 00:30 UTC.");

        Check("no warning for a normal hour", Converter.AmbiguityWarning(new DateTime(2026, 11, 2, 1, 30, 0), et, "ET"), "");

        var savedCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fi-FI");
        var fi = Converter.AmbiguityWarning(wall, et, "ET");
        CultureInfo.CurrentCulture = savedCulture;
        Check("warning ignores the host culture", fi, Converter.AmbiguityWarning(wall, et, "ET"));

        var etEntry = TimeZoneEntry.Iana("ET", "America/New_York");
        var entryText = Converter.AmbiguityWarning(wall, etEntry);
        Assert($"entry overload names label and id ({entryText})", entryText.Contains("twice in ET (America/New_York):", StringComparison.Ordinal));

        var view = new ClockView();
        view.Update(new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero), false, "2026-11-01 01:30", etEntry,
            Defaults.CreateZones(), new FormatOptions(), DateOrder.Auto);
        Check("the window's note is that warning", view.Note, entryText);
    }

    private static void NextNeedsWeekday()
    {
        CheckReject("next with no weekday", "next 8pm");
        CheckReject("next after the time", "8pm next");
        CheckReject("next before tomorrow", "next tomorrow 20:00");
        var error = ParseError("next 8pm", new DateTime(2026, 10, 7), DateOrder.Auto);
        Assert($"the refusal says a weekday is needed (\"{error}\")", error.Contains("weekday", StringComparison.Ordinal));
        Check("next wed still works", Wall("next wed 21:00", new DateTime(2026, 10, 7)), "2026-10-14 21:00");
        Check("time before next wed", Wall("21:00 next wed", new DateTime(2026, 10, 7)), "2026-10-14 21:00");
    }

    private static void BaseChoiceKeepsLocal()
    {
        var home = TimeZoneEntry.Local("Home");
        var chosen = BaseChoice.FromListEntry(home);
        Assert("a system-local list entry stays local as base", chosen.IsLocal);
        Assert("the base is a copy, not the list entry", !ReferenceEquals(chosen, home));
        Check("its preview has no empty brackets", BaseChoice.Preview(chosen), "Home");
        Assert("it resolves to the system zone", ReferenceEquals(ZoneResolver.Resolve(chosen), TimeZoneInfo.Local));
        Check("an IANA choice keeps its id in the preview", BaseChoice.Preview(BaseChoice.FromListEntry(TimeZoneEntry.Iana("JST", "Asia/Tokyo"))), "JST  (Asia/Tokyo)");
        Check("a fixed choice is clamped", BaseChoice.FromListEntry(TimeZoneEntry.Fixed("X", 99999)).FixedOffsetMinutes, 840);

        var broken = new TimeZoneEntry { Label = "Home" }; // what the old picker saved for a local entry
        Assert("a saved empty-id base is repaired to local", BaseChoice.Repair(broken) && broken.IsLocal);
        Check("the repaired base previews as its label", BaseChoice.Preview(broken), "Home");
        var jst = TimeZoneEntry.Iana("JST", "Asia/Tokyo");
        Assert("a valid IANA base is left alone", !BaseChoice.Repair(jst) && !jst.IsLocal);
        var utc = TimeZoneEntry.Fixed("UTC", 0);
        Assert("a fixed base is left alone", !BaseChoice.Repair(utc) && utc.IsFixed && !utc.IsLocal);

        var entries = Defaults.Presets().Select(Defaults.FromPreset).Concat(Defaults.CreateZones()).Append(TimeZoneEntry.Local("Local")).ToList();
        Check("no base preview has empty brackets", entries.Count(e => BaseChoice.Preview(BaseChoice.FromListEntry(e)).Contains("()", StringComparison.Ordinal)), 0);
    }

    private static void ResetConfirm()
    {
        var confirm = new TwoStepConfirm();
        Assert("the first click only arms", !confirm.Click() && confirm.Armed);
        Assert("the second click confirms and disarms", confirm.Click() && !confirm.Armed);
        confirm.Click();
        confirm.Cancel();
        Assert("cancel disarms", !confirm.Armed);
        Assert("after cancel one click does not reset", !confirm.Click());
    }

    private static void ViewCache()
    {
        var zones = Defaults.CreateZones();
        var jst = TimeZoneEntry.Iana("JST", "Asia/Tokyo");
        var format = new FormatOptions();
        var t0 = new DateTimeOffset(2026, 10, 7, 11, 0, 0, TimeSpan.Zero);
        var view = new ClockView();

        view.Update(t0, true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("live line", view.Line, "16:30 IST | 20:00 JST | 11:00 UTC | 07:00 ET");
        Check("live echo", view.Echo, "Wed 07 Oct 2026 20:00");
        Check("first frame builds", view.Rebuilds, 1);
        for (var frame = 1; frame < 60; frame++)
            view.Update(t0.AddMilliseconds(frame * 16), true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("59 more frames in the same second: no rebuild", view.Rebuilds, 1);
        view.Update(t0.AddSeconds(1), true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("the next second rebuilds", view.Rebuilds, 2);

        var t1 = t0.AddSeconds(1);
        zones[1].Label = "Tokyo";
        view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("a label edit rebuilds at once", view.Line, "16:30 IST | 20:00 Tokyo | 11:00 UTC | 07:00 ET");
        format.Use24Hour = false;
        view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("12-hour switch rebuilds the row text", view.Times[1] + "|" + view.TimeMain[1] + "|" + view.TimeSuffix[1], "8:00 PM|8:00|PM");
        format.Use24Hour = true;
        format.Separator = " / ";
        view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("separator edit rebuilds", view.Line, "16:30 IST / 20:00 Tokyo / 11:00 UTC / 07:00 ET");
        format.Separator = " | ";
        zones[0].Enabled = false;
        view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("switching a zone off rebuilds", view.Rows.Count, 3);
        zones[0].Enabled = true;
        (zones[0], zones[1]) = (zones[1], zones[0]);
        view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        Check("reordering rebuilds", view.Line, "20:00 Tokyo | 16:30 IST | 11:00 UTC | 07:00 ET");
        (zones[0], zones[1]) = (zones[1], zones[0]);
        view.Update(t1, true, string.Empty, TimeZoneEntry.Fixed("UTC", 0), zones, format, DateOrder.Auto);
        Check("changing the base rebuilds", view.Echo, "Wed 07 Oct 2026 11:00");
        Check("tooltip text is cached per row", view.Tooltips[1], "Wed 07 Oct  -  click to copy for chat");

        var before = view.Rebuilds;
        view.Update(t1, false, "20:00", jst, zones, format, DateOrder.Auto);
        view.Update(t1.AddMilliseconds(500), false, "20:00", jst, zones, format, DateOrder.Auto);
        Check("custom input parses once per second, not per frame", view.Rebuilds, before + 1);
        Check("custom echo", view.Echo, "Wed 07 Oct 2026 20:00");
        view.Update(t1.AddMilliseconds(500), false, "20:01", jst, zones, format, DateOrder.Auto);
        Check("an input edit rebuilds", view.Rows[1].Time(format), "20:01");
        view.Update(t1.AddMilliseconds(500), false, "07/10 20:00", jst, zones, format, DateOrder.MonthDay);
        view.Update(t1.AddMilliseconds(600), false, "07/10 20:00", jst, zones, format, DateOrder.DayMonth);
        Check("a date-order change rebuilds", view.Echo, "Wed 07 Oct 2026 20:00");
        view.Update(t1, false, "banana", jst, zones, format, DateOrder.Auto);
        Assert("a parse error leaves nothing to copy", !view.Copyable && view.Line.Length == 0 && view.Note.Contains("banana", StringComparison.Ordinal));
        view.Update(t1, false, "  ", jst, zones, format, DateOrder.Auto);
        Check("empty custom input prompts", view.Note, "Type a time - 20:00, 8pm, Wed 21:00 or 2026-10-07 20:00.");

        // A cache hit must not allocate: that is the whole point of the cache.
        view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        // Measured over 10,000 frames: a one-off runtime allocation (tiered JIT) can add a few bytes once; a per-frame
        // allocation of even one object (24 bytes) would come to 240,000.
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) view.Update(t1, true, string.Empty, jst, zones, format, DateOrder.Auto);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Console.WriteLine($"  10,000 cache-hit frames allocated {allocated} bytes");
        Assert("10,000 cache-hit frames allocate under 1 KB in total (nothing per frame)", allocated < 1024);
    }

    private static void LabelFit()
    {
        Func<string, float> measure = s => s.Length * 7f;
        const string label = "America/Argentina/Buenos"; // 24 characters, the label limit
        var fit = TextFit.Ellipsize(label, 100, measure);
        Check("a long label is cut to fit", fit, "America/Arg...");
        Assert("the cut label fits", measure(fit) <= 100);
        Assert("a label that fits is returned as is", ReferenceEquals(TextFit.Ellipsize("JST", 100, measure), "JST"));
        Check("a trailing space is not kept before the dots", TextFit.Ellipsize("Los Angeles", 49, measure), "Los...");
        Check("room for the dots only", TextFit.Ellipsize(label, 21, measure), "...");
        Check("no room at all", TextFit.Ellipsize(label, 10, measure), "");
        Check("label room, no day marker", TextFit.LabelRoom(0, 200, 0, 8), 192f);
        Check("label room leaves space for the day marker", TextFit.LabelRoom(0, 200, 20, 8), 164f);
        Check("label room never goes negative", TextFit.LabelRoom(0, 10, 20, 8), 0f);
    }

    // ------------------------------------------------------------------- helpers

    private static string Wall(string input, DateTime today, DateOrder order = DateOrder.MonthDay, string format = "yyyy-MM-dd HH:mm")
    {
        if (!TimeInput.TryParse(input, today, order, out var parsed, out var error))
        {
            return "parse error: " + error;
        }

        return parsed.WallClock.ToString(format, CultureInfo.InvariantCulture);
    }

    private static void CheckReject(string what, string input, DateOrder order = DateOrder.MonthDay)
    {
        checks++;
        bool ok;
        string error;
        try
        {
            ok = !TimeInput.TryParse(input, new DateTime(2026, 10, 7), order, out _, out error);
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine($"  FAIL reject {what}: threw {ex.GetType().Name}");
            return;
        }

        if (ok)
        {
            Console.WriteLine($"  ok   reject {what} (\"{error}\")");
            return;
        }

        failures++;
        Console.WriteLine($"  FAIL reject {what}: it parsed");
    }

    private static void Section(string name) => Console.WriteLine($"\n== {name}");

    private static void Check(string what, object? actual, object? expected)
    {
        checks++;
        var a = Text(actual);
        var e = Text(expected);
        if (a == e)
        {
            Console.WriteLine($"  ok   {what}: {a}");
            return;
        }

        failures++;
        Console.WriteLine($"  FAIL {what}: got {a}, expected {e}");
    }

    private static void Assert(string what, bool condition)
    {
        checks++;
        if (condition)
        {
            Console.WriteLine($"  ok   {what}");
            return;
        }

        failures++;
        Console.WriteLine($"  FAIL {what}");
    }

    private static string Text(object? value) => value switch
    {
        null => "<null>",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "<null>",
    };

    /// <summary>
    /// Writes zone / unix-second / local wall clock / offset minutes as TSV, straight through the shipped
    /// resolver, for comparison against another timezone implementation (tools/reference.mjs).
    /// </summary>
    private static void DumpGrid(string path)
    {
        var ids = new[]
        {
            "Asia/Kolkata", "Asia/Tokyo", "Asia/Seoul", "Asia/Shanghai", "Asia/Singapore", "Asia/Kathmandu",
            "America/New_York", "America/Chicago", "America/Denver", "America/Los_Angeles", "America/Sao_Paulo",
            "Europe/London", "Europe/Berlin", "Europe/Athens", "Australia/Sydney", "Australia/Adelaide",
            "Pacific/Auckland", "Pacific/Honolulu",
        };

        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var lines = 0;

        using var writer = new StreamWriter(path);
        foreach (var id in ids)
        {
            var zone = ZoneResolver.ResolveId(id);
            if (zone is null)
            {
                Console.WriteLine($"UNRESOLVED {id}");
                continue;
            }

            for (var instant = start; instant < end; instant = instant.AddHours(1))
            {
                var local = TimeZoneInfo.ConvertTime(instant, zone);
                writer.Write(id);
                writer.Write('\t');
                writer.Write(instant.ToUnixTimeSeconds());
                writer.Write('\t');
                writer.Write(TimeFmt.Sortable(local));
                writer.Write('\t');
                writer.Write((int)local.Offset.TotalMinutes);
                writer.Write('\n');
                lines++;
            }
        }

        Console.WriteLine($"wrote {lines:N0} rows for {ids.Length} zones to {path}");
    }
}
