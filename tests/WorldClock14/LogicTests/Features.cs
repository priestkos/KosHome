using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KosHome.Apps.WorldClock14;

namespace KosHome.Apps.WorldClock14.LogicTests;

/// <summary>The approved feature set: a zone after the time, more time words, next occurrence, Eorzea time, Discord
/// timestamps, drag to reorder and the relative tooltip. Each section names the feature it proves.</summary>
internal static partial class Program
{
    private static readonly DateTimeOffset Morning = new(2026, 10, 7, 6, 0, 0, TimeSpan.Zero); // 11:30 IST, Wed

    private static TimeZoneEntry IstBase => TimeZoneEntry.Iana("IST", "Asia/Kolkata");

    private static string Utc(DateTimeOffset instant) => TimeFmt.Sortable(instant.ToUniversalTime());

    /// <summary>Runs the shipped pipeline and returns the instant in UTC, or "error: ..." when it refused.</summary>
    private static string Conv(string input, DateTimeOffset now, TimeZoneEntry? baseEntry = null, List<TimeZoneEntry>? zones = null,
        bool next = false, DateOrder order = DateOrder.MonthDay)
    {
        var ok = Converter.TryConvert(input, now, baseEntry ?? IstBase, zones ?? Defaults.CreateZones(),
            new InputOptions { Order = order, NextOccurrence = next }, out var result, out var error);
        return ok ? Utc(result.Instant) : "error: " + error;
    }

    private static ConvertResult? Result(string input, DateTimeOffset now, TimeZoneEntry? baseEntry = null, List<TimeZoneEntry>? zones = null,
        bool next = false, FormatOptions? format = null)
    {
        return Converter.TryConvert(input, now, baseEntry ?? IstBase, zones ?? Defaults.CreateZones(),
            new InputOptions { Order = DateOrder.MonthDay, NextOccurrence = next }, out var result, out _)
            ? result
            : null;
    }

    private static void RunFeatureSections()
    {
        Guarded("F1 a zone label after the time reads the time in that zone", ZoneSuffix);
        Guarded("F2 more time words", MoreTimeWords);
        Guarded("F3 next occurrence (off by default)", NextOccurrence);
        Guarded("F4 Eorzea time", EorzeaTime);
        Guarded("F5 Discord timestamp copy", DiscordCopy);
        Guarded("F6 drag to reorder zones", DragToReorder);
        Guarded("F7 relative tooltip for a typed time", RelativeTooltip);
        Guarded("R1 tonight means the coming night", TonightIsTheComingNight);
        Guarded("R2 a passed time in today's spring-forward gap rolls to tomorrow", PastGapRolls);
        Guarded("R3 a zone name may be followed by date words", ZoneThenDateWords);
    }

    /// <summary>An exception inside a section is one failure, not the end of the run.</summary>
    private static void Guarded(string name, Action section)
    {
        Section(name);
        try
        {
            section();
        }
        catch (Exception ex)
        {
            checks++;
            failures++;
            Console.WriteLine($"  FAIL section threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- F1

    private static void ZoneSuffix()
    {
        var zones = Defaults.CreateZones();
        Check("8pm JST is read in Tokyo", Conv("8pm JST", Morning), "2026-10-07 11:00");
        Check("lower case label matches", Conv("8pm jst", Morning), "2026-10-07 11:00");
        Check("8 pm JST (split meridiem)", Conv("8 pm JST", Morning), "2026-10-07 11:00");
        Check("tomorrow 8pm JST", Conv("tomorrow 8pm JST", Morning), "2026-10-08 11:00");
        Check("20:00 ET is New York (EDT, -4)", Conv("20:00 ET", Morning), "2026-10-08 00:00");

        var r = Result("8pm JST", Morning)!;
        Check("the line for 8pm JST", ChatFormatter.Build(r.Rows, new FormatOptions()), "16:30 IST | 20:00 JST | 11:00 UTC | 07:00 ET");
        Check("it was read in JST", r.ReadIn.DisplayLabel, "JST");
        Assert("and says so (zone came from the input)", r.ZoneFromInput);
        Assert("a bare time is read in the base zone", Result("20:00", Morning) is { ZoneFromInput: false } plain && plain.ReadIn.DisplayLabel == "IST");
        var etRows = Result("20:00 ET", Morning)!;
        Check("day markers count from the zone the time was read in", ChatFormatter.RowText(etRows.Rows[0], new FormatOptions()), "05:30 IST Thu +1d");

        // 20:00 UTC on the 7th is the 8th in India but still the 7th in New York.
        var late = new DateTimeOffset(2026, 10, 7, 20, 0, 0, TimeSpan.Zero);
        Check("today is taken in the typed zone, not the base zone", Conv("20:00 ET", late), "2026-10-08 00:00");

        // The small table, used only when no list label matches. Every meaning must resolve on this machine.
        foreach (var (abbreviation, meanings) in ZoneLabels.Abbreviations)
        {
            foreach (var meaning in meanings)
                Assert($"table {abbreviation} = {meaning.Describe()} resolves", ZoneResolver.Resolve(meaning.Entry) is not null);
            Assert($"table {abbreviation} is not a time word", !TimeInput.IsTimeWord(abbreviation));
        }

        // The small table, used only when no list label matches.
        Check("KST (not in the list) comes from the table", Conv("8pm KST", Morning), "2026-10-07 11:00");
        Check("EST is UTC-05:00 all year", Conv("8pm EST", Morning), "2026-10-08 01:00");
        Check("PT from the table follows Los Angeles (PDT; still 6 Oct there)", Conv("8am PT", Morning), "2026-10-06 15:00");

        var cst = Conv("8pm CST", Morning);
        Assert($"CST is refused, never guessed ({cst})", cst.StartsWith("error: ", StringComparison.Ordinal));
        Assert("the refusal lists US Central and China", cst.Contains("America/Chicago", StringComparison.Ordinal) && cst.Contains("Asia/Shanghai", StringComparison.Ordinal));
        var noIst = new List<TimeZoneEntry> { TimeZoneEntry.Iana("JST", "Asia/Tokyo") };
        var ist = Conv("8pm IST", Morning, TimeZoneEntry.Iana("JST", "Asia/Tokyo"), noIst);
        Assert($"IST with no IST in the list is refused ({ist})", ist.StartsWith("error: ", StringComparison.Ordinal) &&
            ist.Contains("Asia/Kolkata", StringComparison.Ordinal) && ist.Contains("Europe/Dublin", StringComparison.Ordinal));
        Check("IST in the user's list wins over the table", Conv("8pm IST", Morning), "2026-10-07 14:30");

        var withChina = Defaults.CreateZones();
        withChina.Add(Defaults.FromPreset(Defaults.Presets().Single(p => p.Id == "Asia/Shanghai")));
        Check("the China preset's label is understood", Conv("8pm China", Morning, zones: withChina), "2026-10-07 12:00");
        Assert("CST stays refused even with the China preset added", Conv("8pm CST", Morning, zones: withChina).StartsWith("error: ", StringComparison.Ordinal));

        var twoHomes = new List<TimeZoneEntry> { TimeZoneEntry.Iana("Home", "Asia/Tokyo"), TimeZoneEntry.Iana("home", "Europe/London") };
        var homes = Conv("8pm Home", Morning, zones: twoHomes);
        Assert($"one label on two different zones is refused ({homes})", homes.StartsWith("error: ", StringComparison.Ordinal) &&
            homes.Contains("Asia/Tokyo", StringComparison.Ordinal) && homes.Contains("Europe/London", StringComparison.Ordinal));
        var sameTwice = new List<TimeZoneEntry> { TimeZoneEntry.Iana("TYO", "Asia/Tokyo"), TimeZoneEntry.Iana("TYO", "Tokyo Standard Time") };
        Check("one label on the same zone twice is fine", Conv("8pm TYO", Morning, zones: sameTwice), "2026-10-07 11:00");

        var ny = new List<TimeZoneEntry> { TimeZoneEntry.Iana("New York", "America/New_York") };
        Check("a two-word label matches", Conv("9am new york", Morning, zones: ny), "2026-10-07 13:00");
        var off = new List<TimeZoneEntry> { new() { Label = "JST", Id = "Asia/Tokyo", Enabled = false } };
        Check("a switched-off zone's label still matches", Conv("8pm JST", Morning, zones: off), "2026-10-07 11:00");
        var mars = new List<TimeZoneEntry> { TimeZoneEntry.Iana("MARS", "Mars/Olympus_Mons") };
        var marsErr = Conv("8pm MARS", Morning, zones: mars);
        Assert($"a label with a broken id says so ({marsErr})", marsErr.Contains("unknown zone", StringComparison.Ordinal));

        var xyz = Conv("8pm XYZ", Morning);
        Assert($"an unknown word is still refused ({xyz})", xyz.StartsWith("error: ", StringComparison.Ordinal) && xyz.Contains("XYZ", StringComparison.Ordinal));
        var bare = Conv("JST", Morning);
        Assert($"a zone with no time asks for one ({bare})", bare.StartsWith("error: ", StringComparison.Ordinal) && bare.Contains("time", StringComparison.Ordinal));

        // A label spelled like a time word never eats the time word.
        var odd = new List<TimeZoneEntry> { TimeZoneEntry.Iana("pm", "Asia/Tokyo"), TimeZoneEntry.Iana("wed", "Asia/Tokyo") };
        Check("8 pm stays 20:00 even with a zone labelled pm", Conv("8 pm", Morning, zones: odd), "2026-10-07 14:30");
        Check("21:00 wed stays a weekday", Conv("21:00 wed", Morning, zones: odd), "2026-10-07 15:30");

        // Old entry point keeps working, and now understands the suffix too.
        Assert("TryBuildRows understands a zone suffix",
            Converter.TryBuildRows("8pm JST", Morning, IstBase, zones, DateOrder.Auto, out var rows, out _, out _, out _) &&
            rows[0].Time(new FormatOptions()) == "16:30");

        // The fall-back warning names the zone the time was read in.
        var autumn = new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);
        var amb = Result("2026-11-01 01:30 ET", autumn);
        Assert("an ambiguous time in the typed zone is flagged", amb is { Ambiguous: true });
        Assert("and the warning names that zone",
            amb is not null && Converter.AmbiguityWarning(amb.WallClock, amb.ReadIn).Contains("twice in ET (America/New_York)", StringComparison.Ordinal));
        var view = new ClockView();
        view.Update(Morning, false, "8pm JST", IstBase, zones, new FormatOptions(), new InputOptions { Order = DateOrder.MonthDay });
        Check("the window echo names the typed zone", view.Echo, "Wed 07 Oct 2026 20:00 in JST");
        var est = Result("8pm EST", Morning)!;
        Check("a fixed zone typed after the time shows its offset", est.Describe(true), "Wed 07 Oct 2026 20:00 in EST, UTC-05:00");
        Check("/tz echo for 8pm JST", CommandText.Result(r.Describe(true, withZone: false), r.ZoneName, ChatFormatter.Build(r.Rows, new FormatOptions()), true),
            "Wed 07 Oct 2026 20:00 (JST) - copied: 16:30 IST | 20:00 JST | 11:00 UTC | 07:00 ET");
    }

    // ---------------------------------------------------------------- F2

    private static void MoreTimeWords()
    {
        var today = new DateTime(2026, 10, 7);
        Check("noon", Wall("noon", today), "2026-10-07 12:00");
        Check("midnight is 00:00 of the day, like 12am", Wall("midnight", today), "2026-10-07 00:00");
        Check("tomorrow noon", Wall("tomorrow noon", today), "2026-10-08 12:00");
        Check("Fri midnight", Wall("Fri midnight", today), "2026-10-09 00:00");
        Check("Noon (capital)", Wall("Noon", today), "2026-10-07 12:00");
        Check("830pm", Wall("830pm", today), "2026-10-07 20:30");
        Check("830 pm", Wall("830 pm", today), "2026-10-07 20:30");
        Check("1230am", Wall("1230am", today), "2026-10-07 00:30");
        Check("1145am", Wall("1145am", today), "2026-10-07 11:45");
        Check("1200pm", Wall("1200pm", today), "2026-10-07 12:00");
        Check("8.30pm", Wall("8.30pm", today), "2026-10-07 20:30");
        Check("8.30 p.m.", Wall("8.30 p.m.", today), "2026-10-07 20:30");
        Check("20.30", Wall("20.30", today), "2026-10-07 20:30");
        Check("tomorrow 20.30", Wall("tomorrow 20.30", today), "2026-10-08 20:30");
        CheckReject("1360pm (hour 13 with pm)", "1360pm");
        CheckReject("860pm (minute 60, hour fine)", "860pm");
        CheckReject("1275am (minute 75, hour fine)", "1275am");
        CheckReject("1330pm (hour 13 with pm)", "1330pm");
        CheckReject("030pm (hour 0 with pm)", "030pm");
        CheckReject("13.30pm", "13.30pm");
        CheckReject("20.75", "20.75");
        CheckReject("24.00", "24.00");
        CheckReject("fullwidth 8.30pm", "\uFF18.\uFF13\uFF10pm");
        CheckReject("noon with a time", "noon 20:00");

        Assert("in 2h is two hours from now", TimeInput.TryParse("in 2h", today, DateOrder.Auto, out var p1, out _) && p1.FromNow == TimeSpan.FromHours(2));
        Assert("in 45m", TimeInput.TryParse("in 45m", today, DateOrder.Auto, out var p2, out _) && p2.FromNow == TimeSpan.FromMinutes(45));
        Assert("in 1h30m", TimeInput.TryParse("in 1h30m", today, DateOrder.Auto, out var p3, out _) && p3.FromNow == TimeSpan.FromMinutes(90));
        Assert("IN 2H (case)", TimeInput.TryParse("IN 2H", today, DateOrder.Auto, out var p4, out _) && p4.FromNow == TimeSpan.FromHours(2));
        Assert("in 90m", TimeInput.TryParse("in 90m", today, DateOrder.Auto, out var p5, out _) && p5.FromNow == TimeSpan.FromMinutes(90));
        CheckReject("in alone", "in");
        CheckReject("in 2 (no unit)", "in 2");
        CheckReject("in 1h75m", "in 1h75m");
        CheckReject("in -2h", "in -2h");
        CheckReject("in 2h tomorrow", "in 2h tomorrow");
        CheckReject("tomorrow in 2h", "tomorrow in 2h");
        CheckReject("in 2h at 20:00", "in 2h 20:00");
        CheckReject("in 1000h (bounded)", "in 1000h");
        CheckReject("fullwidth in ２h", "in \uFF12h");

        Check("in 2h through the pipeline", Conv("in 2h", Morning), "2026-10-07 08:00");
        Check("in 45m", Conv("in 45m", Morning), "2026-10-07 06:45");
        Check("in 1h30m", Conv("in 1h30m", Morning), "2026-10-07 07:30");
        var inRows = Result("in 2h", Morning)!;
        Check("in 2h echo", inRows.Describe(true), "in 2h = Wed 07 Oct 2026 13:30");

        // During the repeated hour the instant is exact; the wall-clock round trip would pick the wrong one.
        var et = TimeZoneEntry.Iana("ET", "America/New_York");
        var fallBack = new DateTimeOffset(2026, 11, 1, 5, 10, 0, TimeSpan.Zero); // 01:10 EDT
        var rel = Result("in 1h", fallBack, et);
        Check("in 1h across the fall-back hour is exactly one hour later", rel is null ? "failed" : Utc(rel.Instant), "2026-11-01 06:10");
        Assert("and is not flagged ambiguous", rel is { Ambiguous: false });

        Check("noon through the pipeline", Conv("noon", Morning), "2026-10-07 06:30");
        Check("830pm JST", Conv("830pm JST", Morning), "2026-10-07 11:30");
    }

    // ---------------------------------------------------------------- F3

    private static void NextOccurrence()
    {
        Assert("off by default", !new InputOptions().NextOccurrence);
        Check("off: 08:00 (already past) stays today", Conv("08:00", Morning), "2026-10-07 02:30");
        Check("on: 08:00 (already past) rolls to tomorrow", Conv("08:00", Morning, next: true), "2026-10-08 02:30");
        Assert("and says it rolled", Result("08:00", Morning, next: true) is { Rolled: true });
        Assert("off: never rolled", Result("08:00", Morning) is { Rolled: false });
        Check("on: the echo says why", Result("08:00", Morning, next: true)!.Describe(true), "Thu 08 Oct 2026 08:00 (already past today)");
        Check("on: noon (still ahead) stays today", Conv("noon", Morning, next: true), "2026-10-07 06:30");
        Check("on: midnight rolls to tonight's midnight", Conv("midnight", Morning, next: true), "2026-10-07 18:30");
        Check("on: an explicit today is kept", Conv("today 08:00", Morning, next: true), "2026-10-07 02:30");
        Check("on: an explicit weekday is kept", Conv("wed 08:00", Morning, next: true), "2026-10-07 02:30");
        Check("on: an explicit date is kept", Conv("2026-10-07 08:00", Morning, next: true), "2026-10-07 02:30");
        Check("on: exactly now is not past", Conv("11:30", Morning, next: true), "2026-10-07 06:00");
        Check("on: one minute ago rolls", Conv("11:29", Morning, next: true), "2026-10-08 05:59");
        Check("on: a typed zone rolls in that zone (08:00 JST passed)", Conv("8am JST", Morning, next: true), "2026-10-07 23:00");
        Check("on: in 2h is never rolled", Conv("in 2h", Morning, next: true), "2026-10-07 08:00");

        var et = TimeZoneEntry.Iana("ET", "America/New_York");
        var dayBeforeSpring = new DateTimeOffset(2026, 3, 7, 8, 0, 0, TimeSpan.Zero); // 03:00 EST on 7 Mar
        var gap = Conv("02:30", dayBeforeSpring, et, next: true);
        Assert($"on: rolling into the spring-forward gap is refused ({gap})", gap.Contains("doesn't exist", StringComparison.Ordinal));

        var view = new ClockView();
        var zones = Defaults.CreateZones();
        view.Update(Morning, false, "08:00", IstBase, zones, new FormatOptions(), new InputOptions { Order = DateOrder.MonthDay });
        var before = view.Rebuilds;
        view.Update(Morning, false, "08:00", IstBase, zones, new FormatOptions(), new InputOptions { Order = DateOrder.MonthDay, NextOccurrence = true });
        Check("switching it on rebuilds the window at once", view.Rebuilds, before + 1);
        Check("and the window shows tomorrow", view.Echo, "Thu 08 Oct 2026 08:00 (already past today)");
    }

    // ---------------------------------------------------------------- F4

    private static void EorzeaTime()
    {
        Check("unix 0 is Eorzea 00:00", EorzeaClock.TimeOf(DateTimeOffset.FromUnixTimeSeconds(0)), (0, 0));
        Check("175 real seconds is one Eorzean hour", EorzeaClock.TimeOf(DateTimeOffset.FromUnixTimeSeconds(175)), (1, 0));
        Check("4200 real seconds (70 min) is one Eorzean day", EorzeaClock.TimeOf(DateTimeOffset.FromUnixTimeSeconds(4200)), (0, 0));
        Check("Eorzea seconds = unix x 3600/175", EorzeaClock.EorzeaSeconds(DateTimeOffset.FromUnixTimeSeconds(175 * 7)), 3600L * 7);

        // Against the host's own clock card (Host/Motion.cs, compiled into this harness).
        var compared = 0;
        var mismatches = 0;
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        for (var i = 0; i < 200_000; i++)
        {
            var t = DateTimeOffset.FromUnixTimeMilliseconds(start + i * 997L);
            compared++;
            if (EorzeaClock.TimeOf(t) != KosHome.Motion.EorzeaTime(t)) mismatches++;
        }

        checks += compared;
        failures += mismatches;
        Console.WriteLine($"  {compared.ToString("N0", CultureInfo.InvariantCulture)} instants compared with the host clock card, {mismatches} mismatches");

        // Next occurrence: shows the target on the host clock, is not before now, is the first such instant, and is
        // within one Eorzean day.
        var tested = 0;
        var bad = 0;
        var nowBase = new DateTimeOffset(2026, 12, 3, 15, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        for (var n = 0; n < 40; n++)
        {
            var now = DateTimeOffset.FromUnixTimeMilliseconds(nowBase + n * 104_729L);
            for (var minuteOfDay = 0; minuteOfDay < 24 * 60; minuteOfDay += 7)
            {
                var (h, m) = (minuteOfDay / 60, minuteOfDay % 60);
                var next = EorzeaClock.NextOccurrence(h, m, now);
                tested++;
                var ok = KosHome.Motion.EorzeaTime(next) == (h, m) &&
                         next >= now &&
                         KosHome.Motion.EorzeaTime(next.AddMilliseconds(-1)) != (h, m) &&
                         next - now < TimeSpan.FromSeconds(4200);
                if (!ok)
                {
                    bad++;
                    if (bad <= 3) Console.WriteLine($"  FAIL next ET {h:00}:{m:00} after {now:O} gave {next:O}");
                }
            }
        }

        checks += tested;
        failures += bad;
        Console.WriteLine($"  {tested.ToString("N0", CultureInfo.InvariantCulture)} next-occurrence cases checked against the host clock, {bad} failures");

        var utc = TimeZoneEntry.Fixed("UTC", 0);
        var utcOnly = new List<TimeZoneEntry> { TimeZoneEntry.Fixed("UTC", 0) };
        Check("ET 20:00 after unix 0 is unix 3500 (20 x 175 s)", Conv("ET 20:00", DateTimeOffset.FromUnixTimeSeconds(0), utc, utcOnly), "1970-01-01 00:58");
        Check("at exactly that instant it is that instant", Conv("ET 20:00", DateTimeOffset.FromUnixTimeSeconds(3500), utc, utcOnly), "1970-01-01 00:58");
        Check("a second later it is one Eorzean day (70 min) later", Conv("ET 20:00", DateTimeOffset.FromUnixTimeSeconds(3501), utc, utcOnly), "1970-01-01 02:08");
        Check("ET 8pm", Conv("ET 8pm", DateTimeOffset.FromUnixTimeSeconds(0), utc, utcOnly), "1970-01-01 00:58");
        Check("eorzea 20:00", Conv("eorzea 20:00", DateTimeOffset.FromUnixTimeSeconds(0), utc, utcOnly), "1970-01-01 00:58");
        Check("lower-case et 20:00", Conv("et 20:00", DateTimeOffset.FromUnixTimeSeconds(0), utc, utcOnly), "1970-01-01 00:58");
        Check("ET 0:00 at unix 1 is the next Eorzean midnight", Conv("ET 0:00", DateTimeOffset.FromUnixTimeSeconds(1), utc, utcOnly), "1970-01-01 01:10");
        Check("20:00 ET (after the time) is still Eastern", Conv("20:00 ET", Morning), "2026-10-08 00:00");
        var etResult = Result("ET 20:00", DateTimeOffset.FromUnixTimeSeconds(0), utc, utcOnly)!;
        Check("Eorzea echo", etResult.Describe(true), "Eorzea 20:00 = Thu 01 Jan 1970 00:58");
        Assert("Eorzea input is never rolled or flagged", !etResult.Rolled && !etResult.Ambiguous);
        foreach (var bad2 in new[] { "ET", "ET tomorrow 20:00", "ET 20:00 JST", "ET in 2h", "ET 20:00:30", "ET wed 20:00", "ET banana" })
        {
            var e = Conv(bad2, Morning);
            Assert($"refused: {bad2} ({e})", e.StartsWith("error: ", StringComparison.Ordinal));
        }

        var view = new ClockView();
        view.Update(DateTimeOffset.FromUnixTimeSeconds(3500), true, string.Empty, utc, utcOnly, new FormatOptions(), new InputOptions());
        Check("the widget's Eorzea text", view.Eorzea, "20:00");
        view.Update(DateTimeOffset.FromUnixTimeSeconds(3500), true, string.Empty, utc, utcOnly, new FormatOptions { Use24Hour = false }, new InputOptions());
        Check("the widget's Eorzea text, 12-hour", view.Eorzea, "8:00 PM");
        var live = DateTimeOffset.FromUnixTimeSeconds(1_791_370_800);
        view.Update(live, true, string.Empty, utc, utcOnly, new FormatOptions(), new InputOptions());
        var (eh, em) = KosHome.Motion.EorzeaTime(live);
        Check("matches the clock card at a 2026 instant", view.Eorzea, $"{eh:00}:{em:00}");
    }

    // ---------------------------------------------------------------- F5

    private static void DiscordCopy()
    {
        var rows = Converter.Convert(new DateTimeOffset(2026, 10, 7, 11, 0, 0, TimeSpan.Zero), ZoneResolver.ResolveId("Asia/Tokyo")!, Defaults.CreateZones());
        Check("default copy is unchanged", ChatFormatter.Build(rows, new FormatOptions()), "16:30 IST | 20:00 JST | 11:00 UTC | 07:00 ET");
        Check("default copy style is the zone line", new FormatOptions().Copy, CopyStyle.ZoneLine);
        Check("Discord, full date and time", ChatFormatter.Build(rows, new FormatOptions { Copy = CopyStyle.Discord, Discord = DiscordStyle.LongDateTime }), "<t:1791370800:F>");
        Check("Discord, short time", ChatFormatter.Build(rows, new FormatOptions { Copy = CopyStyle.Discord, Discord = DiscordStyle.ShortTime }), "<t:1791370800:t>");
        Check("Discord, relative", ChatFormatter.Build(rows, new FormatOptions { Copy = CopyStyle.Discord, Discord = DiscordStyle.Relative }), "<t:1791370800:R>");
        Check("Discord keeps prefix and suffix", ChatFormatter.Build(rows, new FormatOptions { Copy = CopyStyle.Discord, Prefix = "Raid ", Suffix = " pls" }), "Raid <t:1791370800:F> pls");
        Check("Discord row copy is the same timestamp", ChatFormatter.RowText(rows[3], new FormatOptions { Copy = CopyStyle.Discord, Discord = DiscordStyle.ShortTime }), "<t:1791370800:t>");
        var broken = new List<ConversionRow> { new() { Label = "NOPE", Error = "unknown zone" } };
        Check("Discord with no good row copies nothing", ChatFormatter.Build(broken, new FormatOptions { Copy = CopyStyle.Discord }), "");
        Check("unknown copy style normalizes to the zone line", FormatOptions.NormalizeCopy((CopyStyle)9), CopyStyle.ZoneLine);
        Check("unknown Discord style normalizes to full date and time", FormatOptions.NormalizeDiscord((DiscordStyle)9), DiscordStyle.LongDateTime);
        Check("seconds are dropped, not rounded", ChatFormatter.DiscordTimestamp(DateTimeOffset.FromUnixTimeMilliseconds(1_791_370_800_999), DiscordStyle.Relative), "<t:1791370800:R>");
        Check("style names for the picker", string.Join(",", Enum.GetValues<DiscordStyle>().Select(ChatFormatter.DiscordStyleName)),
            "Full date and time (F),Short time (t),Relative (R)");

        Assert("8pm JST copies as one Discord timestamp",
            Result("8pm JST", Morning) is { } r && ChatFormatter.Build(r.Rows, new FormatOptions { Copy = CopyStyle.Discord }) == "<t:1791370800:F>");

        var view = new ClockView();
        var zones = Defaults.CreateZones();
        var format = new FormatOptions();
        var t = new DateTimeOffset(2026, 10, 7, 11, 0, 0, TimeSpan.Zero);
        view.Update(t, true, string.Empty, IstBase, zones, format, new InputOptions());
        format.Copy = CopyStyle.Discord;
        view.Update(t, true, string.Empty, IstBase, zones, format, new InputOptions());
        Check("switching to Discord rebuilds the copy line", view.Line, "<t:1791370800:F>");
        format.Discord = DiscordStyle.Relative;
        view.Update(t, true, string.Empty, IstBase, zones, format, new InputOptions());
        Check("changing the Discord style rebuilds too", view.Line, "<t:1791370800:R>");
    }

    // ---------------------------------------------------------------- F6

    private static void DragToReorder()
    {
        string Join(List<string> l) => string.Join("", l);
        var list = new List<string> { "A", "B", "C", "D" };
        Assert("move 0 -> 2", ListMove.Move(list, 0, 2) && Join(list) == "BCAD");
        list = new() { "A", "B", "C", "D" };
        Assert("move 3 -> 0", ListMove.Move(list, 3, 0) && Join(list) == "DABC");
        Assert("same index is a no-op", !ListMove.Move(list, 1, 1) && Join(list) == "DABC");
        Assert("out of range is a no-op", !ListMove.Move(list, -1, 2) && !ListMove.Move(list, 1, 4) && Join(list) == "DABC");

        var tops = new[] { 0f, 10f, 20f, 30f };
        var bottoms = new[] { 10f, 20f, 30f, 40f };
        list = new() { "A", "B", "C", "D" };
        var drag = new DragReorder();
        Assert("no drag: nothing moves", !drag.Update(list, 25, tops, bottoms) && Join(list) == "ABCD");
        drag.Begin(0, list.Count);
        Check("dragging row 0", drag.Dragging, 0);
        Assert("over row 2 moves A there", drag.Update(list, 25, tops, bottoms) && Join(list) == "BCAD" && drag.Dragging == 2);
        Assert("holding still does not move again (no swap-back)", !drag.Update(list, 25, tops, bottoms) && Join(list) == "BCAD");
        Assert("above the table goes to the top", drag.Update(list, -50, tops, bottoms) && Join(list) == "ABCD" && drag.Dragging == 0);
        Assert("below the table goes to the bottom", drag.Update(list, 999, tops, bottoms) && Join(list) == "BCDA" && drag.Dragging == 3);
        Assert("dropping reports a change to save", drag.End() && drag.Dragging == -1);
        Assert("after the drop nothing moves", !drag.Update(list, 5, tops, bottoms) && Join(list) == "BCDA");

        drag.Begin(1, list.Count);
        drag.Update(list, 15, tops, bottoms);
        Assert("a drag that ends where it began has nothing to save", !drag.End() && Join(list) == "BCDA");

        drag.Begin(9, list.Count);
        Check("a start index outside the list is ignored", drag.Dragging, -1);
        drag.Begin(3, list.Count);
        list.RemoveRange(1, 3); // the list shrank under the drag (reset, delete)
        Assert("a drag over a list that shrank is dropped, not applied", !drag.Update(list, 5, tops, bottoms) && drag.Dragging == -1 && Join(list) == "B");
        list = new() { "A", "B", "C", "D" };
        drag.Begin(0, list.Count);
        Assert("row geometry from another frame's list size is ignored", !drag.Update(list, 25, new[] { 0f, 10f }, new[] { 10f, 20f }) && Join(list) == "ABCD");
        drag.End();

        var zones = Defaults.CreateZones();
        var zoneDrag = new DragReorder();
        zoneDrag.Begin(3, zones.Count);
        zoneDrag.Update(zones, 1, tops, bottoms);
        Check("dragging ET to the top reorders the copied line",
            ChatFormatter.Build(Converter.Convert(new DateTimeOffset(2026, 10, 7, 11, 0, 0, TimeSpan.Zero), ZoneResolver.FixedOffset(0), zones), new FormatOptions()),
            "07:00 ET | 16:30 IST | 20:00 JST | 11:00 UTC");
    }

    // ---------------------------------------------------------------- F7

    private static void RelativeTooltip()
    {
        var now = new DateTimeOffset(2026, 10, 7, 17, 45, 0, TimeSpan.Zero);
        Check("in 2h 15m", RelativeText.Describe(now.AddMinutes(135), now), "in 2h 15m");
        Check("3h ago", RelativeText.Describe(now.AddHours(-3), now), "3h ago");
        Check("in 45m", RelativeText.Describe(now.AddMinutes(45), now), "in 45m");
        Check("45m ago", RelativeText.Describe(now.AddMinutes(-45), now), "45m ago");
        Check("under half a minute is now", RelativeText.Describe(now.AddSeconds(20), now), "now");
        Check("half a minute rounds up", RelativeText.Describe(now.AddSeconds(30), now), "in 1m");
        Check("in 1d 3h", RelativeText.Describe(now.AddHours(27).AddMinutes(10), now), "in 1d 3h");
        Check("2d ago", RelativeText.Describe(now.AddDays(-2), now), "2d ago");
        Check("in 1h (no 0m)", RelativeText.Describe(now.AddHours(1), now), "in 1h");

        var zones = Defaults.CreateZones();
        var jst = TimeZoneEntry.Iana("JST", "Asia/Tokyo");
        var t = new DateTimeOffset(2026, 10, 7, 11, 0, 0, TimeSpan.Zero); // 20:00 JST
        var view = new ClockView();
        view.Update(t, false, "22:15", jst, zones, new FormatOptions(), new InputOptions { Order = DateOrder.MonthDay });
        Check("a typed time gets the relative text", view.Relative, "in 2h 15m");
        view.Update(t, false, "17:00", jst, zones, new FormatOptions(), new InputOptions { Order = DateOrder.MonthDay });
        Check("and a past one says ago", view.Relative, "3h ago");
        view.Update(t.AddSeconds(1), true, string.Empty, jst, zones, new FormatOptions(), new InputOptions());
        Check("live rows have none", view.Relative, "");
        view.Update(t.AddSeconds(2), false, "banana", jst, zones, new FormatOptions(), new InputOptions());
        Check("a parse error has none", view.Relative, "");
    }

    // ---------------------------------------------------------------- review fixes R1-R3

    private static void TonightIsTheComingNight()
    {
        var today = new DateTime(2026, 10, 7);
        Check("midnight tonight is the end of today", Wall("midnight tonight", today), "2026-10-08 00:00");
        Check("tonight midnight is the end of today", Wall("tonight midnight", today), "2026-10-08 00:00");
        Check("tonight 1am is tomorrow's early hours", Wall("tonight 1am", today), "2026-10-08 01:00");
        Check("1am tonight (word after the time)", Wall("1am tonight", today), "2026-10-08 01:00");
        Check("tonight 12am is the end of today", Wall("tonight 12am", today), "2026-10-08 00:00");
        Check("tonight 1:30 am", Wall("tonight 1:30 am", today), "2026-10-08 01:30");
        Check("tonight 01:30 (24h, small hours) is tomorrow", Wall("tonight 01:30", today), "2026-10-08 01:30");
        Check("tonight 05:59 is still tomorrow", Wall("tonight 05:59", today), "2026-10-08 05:59");
        Check("tonight 0:00 is the end of today", Wall("tonight 0:00", today), "2026-10-08 00:00");
        Check("tonight 130 (packed) is tomorrow", Wall("tonight 130", today), "2026-10-08 01:30");
        Check("tonight 06:00 is today", Wall("tonight 06:00", today), "2026-10-07 06:00");
        Check("tonight 22:30 is today", Wall("tonight 22:30", today), "2026-10-07 22:30");
        Check("tonight 12:00 is today", Wall("tonight 12:00", today), "2026-10-07 12:00");
        Check("tonight 2100 (packed) is today", Wall("tonight 2100", today), "2026-10-07 21:00");
        Check("tonight noon is today", Wall("tonight noon", today), "2026-10-07 12:00");
        Check("tonight 9pm is today", Wall("tonight 9pm", today), "2026-10-07 21:00");
        Check("tonight 9 (bare hour) means 9pm", Wall("tonight 9", today), "2026-10-07 21:00");
        Check("9 tonight (bare hour first) means 9pm", Wall("9 tonight", today), "2026-10-07 21:00");
        Check("tonight 11 means 11pm", Wall("tonight 11", today), "2026-10-07 23:00");
        Check("tonight 12 (bare) is noon", Wall("tonight 12", today), "2026-10-07 12:00");
        Check("tonight 20 (bare, 24h) is today", Wall("tonight 20", today), "2026-10-07 20:00");
        Check("today midnight is still the start of today", Wall("today midnight", today), "2026-10-07 00:00");
        var alone = Wall("tonight", today);
        Assert($"tonight alone asks for a time ({alone})", alone.StartsWith("parse error: ", StringComparison.Ordinal) && alone.Contains("time", StringComparison.Ordinal));

        // Through the pipeline with next occurrence on: in the future, and not marked as rolled.
        Check("on: midnight tonight is the coming midnight (IST)", Conv("midnight tonight", Morning, next: true), "2026-10-07 18:30");
        Check("on: tonight 1am is tomorrow 01:00 IST", Conv("tonight 1am", Morning, next: true), "2026-10-07 19:30");
        Check("off: midnight tonight is the same", Conv("midnight tonight", Morning), "2026-10-07 18:30");
        Assert("tonight is never rolled", Result("tonight 1am", Morning, next: true) is { Rolled: false });
        Check("tonight 1am JST is read in Tokyo", Conv("tonight 1am JST", Morning), "2026-10-07 16:00");
    }

    private static void PastGapRolls()
    {
        var et = TimeZoneEntry.Iana("ET", "America/New_York");
        var springNoon = new DateTimeOffset(2026, 3, 8, 16, 0, 0, TimeSpan.Zero); // 12:00 EDT on 8 Mar, after the jump
        Check("on: 02:30 (in today's gap, already past) rolls to 9 Mar", Conv("02:30", springNoon, et, next: true), "2026-03-09 06:30");
        Assert("and says it rolled", Result("02:30", springNoon, et, next: true) is { Rolled: true });
        var off = Conv("02:30", springNoon, et);
        Assert($"off: still refused ({off})", off.Contains("doesn't exist", StringComparison.Ordinal));
        var dated = Conv("today 02:30", springNoon, et, next: true);
        Assert($"on: an explicit today in the gap is still refused ({dated})", dated.Contains("doesn't exist", StringComparison.Ordinal));
        var beforeJump = new DateTimeOffset(2026, 3, 8, 6, 30, 0, TimeSpan.Zero); // 01:30 EST, the gap is still ahead
        var ahead = Conv("02:30", beforeJump, et, next: true);
        Assert($"on: a gap time still ahead today is refused ({ahead})", ahead.Contains("doesn't exist", StringComparison.Ordinal));
    }

    private static void ZoneThenDateWords()
    {
        Check("8pm JST tomorrow", Conv("8pm JST tomorrow", Morning), "2026-10-08 11:00");
        Check("20:00 ET wed (New York's today)", Conv("20:00 ET wed", Morning), "2026-10-08 00:00");
        Check("20:00 ET thu", Conv("20:00 ET thu", Morning), "2026-10-09 00:00");
        Check("8pm JST next fri", Conv("8pm JST next fri", Morning), "2026-10-16 11:00");
        Check("9am new york tomorrow (two-word label)", Conv("9am new york tomorrow", Morning,
            zones: new List<TimeZoneEntry> { TimeZoneEntry.Iana("New York", "America/New_York") }), "2026-10-08 13:00");
        Check("8pm JST 10/09 (a date after the zone)", Conv("8pm JST 10/09", Morning), "2026-10-09 11:00");
        Assert("it was read in JST", Result("8pm JST tomorrow", Morning) is { ZoneFromInput: true } r && r.ReadIn.DisplayLabel == "JST");
        var cst = Conv("8pm CST tomorrow", Morning);
        Assert($"an ambiguous zone before a date word is still refused ({cst})", cst.Contains("Asia/Shanghai", StringComparison.Ordinal));
        var xyz = Conv("8pm XYZ tomorrow", Morning);
        Assert($"an unknown word before a date word is still named ({xyz})", xyz.StartsWith("error: ", StringComparison.Ordinal) && xyz.Contains("XYZ", StringComparison.Ordinal));
        var odd = new List<TimeZoneEntry> { TimeZoneEntry.Iana("wed", "Asia/Tokyo") };
        Check("a zone labelled wed still never eats a weekday", Conv("21:00 wed tomorrow", Morning, zones: odd), "error: I don't understand \"tomorrow\".");
        var noTime = Conv("JST tomorrow", Morning);
        Assert($"a zone and date with no time asks for one ({noTime})", noTime.StartsWith("error: ", StringComparison.Ordinal) && noTime.Contains("time", StringComparison.Ordinal));
    }
}
