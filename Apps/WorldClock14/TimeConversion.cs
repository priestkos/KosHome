using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace KosHome.Apps.WorldClock14;

/// <summary>
/// One entry in the user's zone list.
/// Deliberately free of every Dalamud type so this whole file compiles into the offline test harness
/// (tests/WorldClock14.LogicTests) and runs with no game, no Dalamud and no dev distrib.
/// </summary>
public sealed class TimeZoneEntry
{
    /// <summary>Shown in the window and copied into chat. E.g. "JST".</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>IANA ("Asia/Tokyo") or Windows ("Tokyo Standard Time") id. Ignored when IsFixed / IsLocal.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Fixed offset from UTC in minutes (IST = 330). Used when IsFixed.</summary>
    public int FixedOffsetMinutes { get; set; }

    /// <summary>Ignore the tz database and use a constant offset that never shifts for DST.</summary>
    public bool IsFixed { get; set; }

    /// <summary>Follow whatever timezone Windows is set to. The base zone defaults to this.</summary>
    public bool IsLocal { get; set; }

    public bool Enabled { get; set; } = true;

    public static TimeZoneEntry Iana(string label, string id) => new() { Label = label, Id = id };
    public static TimeZoneEntry Fixed(string label, int minutes) => new() { Label = label, IsFixed = true, FixedOffsetMinutes = minutes };
    public static TimeZoneEntry Local(string label) => new() { Label = label, IsLocal = true };

    public TimeZoneEntry Clone() => new()
    {
        Label = Label,
        Id = Id,
        FixedOffsetMinutes = FixedOffsetMinutes,
        IsFixed = IsFixed,
        IsLocal = IsLocal,
        Enabled = Enabled,
    };

    /// <summary>How this entry is resolved, for the config UI. E.g. "Asia/Kolkata (system zone)" or "+05:30 fixed".</summary>
    public string Describe()
    {
        if (IsLocal) return "system local";
        if (IsFixed)
        {
            return ZoneResolver.FormatOffset(ZoneResolver.ClampFixedOffset(FixedOffsetMinutes)) + " fixed";
        }
        return Id;
    }

    public string DisplayLabel => string.IsNullOrWhiteSpace(Label) ? Describe() : Label;
}

/// <summary>Turns a TimeZoneEntry into a real TimeZoneInfo, caching lookups. Never throws for a bad id.</summary>
public static class ZoneResolver
{
    private static readonly Dictionary<string, TimeZoneInfo?> IdCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, TimeZoneInfo> FixedCache = new();

    /// <summary>Null when the id is unknown - callers must handle that instead of crashing the window.</summary>
    public static TimeZoneInfo? Resolve(TimeZoneEntry? entry)
    {
        if (entry is null) return null;
        if (entry.IsLocal) return TimeZoneInfo.Local;
        if (entry.IsFixed) return FixedOffset(entry.FixedOffsetMinutes);
        return ResolveId(entry.Id);
    }

    /// <summary>Never-null resolution for the base zone: a broken base id falls back to system local.</summary>
    public static TimeZoneInfo ResolveBaseOrLocal(TimeZoneEntry? entry) => Resolve(entry) ?? TimeZoneInfo.Local;

    public const int MinFixedOffsetMinutes = -14 * 60;
    public const int MaxFixedOffsetMinutes = 14 * 60;

    public static int ClampFixedOffset(int minutes) =>
        Math.Clamp(minutes, MinFixedOffsetMinutes, MaxFixedOffsetMinutes);

    /// <summary>"+05:30" / "-05:00" for an offset in minutes.</summary>
    public static string FormatOffset(int minutes) =>
        (minutes < 0 ? "-" : "+") + TimeSpan.FromMinutes(Math.Abs(minutes)).ToString(@"hh\:mm");

    public static TimeZoneInfo FixedOffset(int minutes)
    {
        minutes = ClampFixedOffset(minutes);
        if (FixedCache.TryGetValue(minutes, out var cached)) return cached;

        var id = "WorldClock14/Fixed" + FormatOffset(minutes);
        var zone = TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromMinutes(minutes), id, id);
        FixedCache[minutes] = zone;
        return zone;
    }

    /// <summary>
    /// Accepts an IANA id or a Windows id on either platform. .NET resolves IANA ids on Windows through ICU,
    /// but the explicit conversions are kept as a fallback so a host with an odd ICU build still works.
    /// </summary>
    public static TimeZoneInfo? ResolveId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        id = id.Trim();
        if (IdCache.TryGetValue(id, out var cached)) return cached;

        TimeZoneInfo? zone = null;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var direct)) zone = direct;

        if (zone is null)
        {
            try
            {
                if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windowsId) &&
                    TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out var viaIana))
                {
                    zone = viaIana;
                }
            }
            catch (Exception) { /* ICU-less host: fall through to the Windows-id attempt */ }
        }

        if (zone is null)
        {
            try
            {
                if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var ianaId) &&
                    TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out var viaWindows))
                {
                    zone = viaWindows;
                }
            }
            catch (Exception) { }
        }

        // A miss is cached too: the tz database does not change while the game is running.
        IdCache[id] = zone;
        return zone;
    }

    /// <summary>Current instant as seen in a zone - the correct way to do "now", with no naive-time round trip.</summary>
    public static DateTimeOffset NowInZone(TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
}

/// <summary>How a short date with no year (07/10, 07-10) is read. Auto is 0, so a config saved before this setting
/// existed (or one holding an unknown number) reads as Auto.</summary>
public enum DateOrder
{
    /// <summary>Follow the short date pattern of the culture the game process runs under.</summary>
    Auto = 0,

    /// <summary>07/10 is 7 October.</summary>
    DayMonth = 1,

    /// <summary>07/10 is 10 July.</summary>
    MonthDay = 2,
}

public static class DateOrders
{
    /// <summary>A number this build does not know (hand-edited file, newer build) reads as Auto.</summary>
    public static DateOrder Normalize(DateOrder order) =>
        order is DateOrder.DayMonth or DateOrder.MonthDay ? order : DateOrder.Auto;

    /// <summary>Day/Month or Month/Day. Auto takes whichever of day and month comes first in the culture's short date
    /// pattern (en-IN dd/MM/yyyy: day first; en-US M/d/yyyy and ja-JP yyyy/MM/dd: month first).</summary>
    public static DateOrder Resolve(DateOrder order, CultureInfo culture)
    {
        order = Normalize(order);
        if (order != DateOrder.Auto) return order;

        var pattern = culture.DateTimeFormat.ShortDatePattern;
        var day = pattern.IndexOf('d');
        var month = pattern.IndexOf('M');
        return day >= 0 && month >= 0 && day < month ? DateOrder.DayMonth : DateOrder.MonthDay;
    }

    public static string Name(DateOrder order) => Normalize(order) switch
    {
        DateOrder.DayMonth => "Day/Month",
        DateOrder.MonthDay => "Month/Day",
        _ => "Auto",
    };

    /// <summary>What 07/10 means under this setting, for the settings window and /tz help.</summary>
    public static string Describe(DateOrder order, CultureInfo culture)
    {
        var resolved = Resolve(order, culture);
        var text = resolved == DateOrder.DayMonth
            ? "07/10 is read as 7 Oct (day/month)"
            : "07/10 is read as 10 Jul (month/day)";
        return Normalize(order) == DateOrder.Auto
            ? text + " - from your system date format " + culture.DateTimeFormat.ShortDatePattern
            : text;
    }

    internal static string Words(DateOrder resolved) => resolved == DateOrder.DayMonth ? "day/month" : "month/day";
}

/// <summary>A time the user typed: a naive wall-clock date+time, to be read as being in the base zone.</summary>
public sealed class ParsedTime
{
    public DateTime WallClock { get; init; }

    /// <summary>True when the user supplied a date, weekday or "tomorrow" - the UI can then echo it back.</summary>
    public bool HadDate { get; init; }

    /// <summary>Set for "in 2h" / "in 45m" / "in 1h30m": the time is this long after now, not a wall clock.</summary>
    public TimeSpan? FromNow { get; init; }
}

/// <summary>What a copy puts on the clipboard. ZoneLine is 0, so a config saved before this setting existed (or one
/// holding an unknown number) keeps copying the zone line.</summary>
public enum CopyStyle
{
    /// <summary>"20:00 IST | 23:30 JST" - the zones in your list.</summary>
    ZoneLine = 0,

    /// <summary>"&lt;t:1791370800:F&gt;" - one Discord timestamp, which Discord shows in each reader's own time.</summary>
    Discord = 1,
}

/// <summary>The Discord timestamp style letter (Discord's Message Formatting docs: t, F, R among others).</summary>
public enum DiscordStyle
{
    /// <summary>F: "Wednesday, 7 October 2026 16:30".</summary>
    LongDateTime = 0,

    /// <summary>t: "16:30".</summary>
    ShortTime = 1,

    /// <summary>R: "in 2 hours".</summary>
    Relative = 2,
}

/// <summary>How typed text is read. A struct so the window can pass it every frame without allocating.</summary>
public readonly struct InputOptions
{
    /// <summary>How a short date with no year (07/10) is read.</summary>
    public DateOrder Order { get; init; }

    /// <summary>A bare time that has already passed today means tomorrow. Off by default.</summary>
    public bool NextOccurrence { get; init; }
}

public enum InputKind
{
    /// <summary>A wall clock in a zone: 20:00, Wed 21:00, 8pm JST.</summary>
    WallClock,

    /// <summary>"in 2h": a span from now.</summary>
    FromNow,

    /// <summary>"ET 20:00": the next time the Eorzea clock shows it.</summary>
    Eorzea,
}

/// <summary>Everything one conversion produced: the rows, the instant, and how the input was read.</summary>
public sealed class ConvertResult
{
    public List<ConversionRow> Rows { get; init; } = new();

    /// <summary>The real instant the input names.</summary>
    public DateTimeOffset Instant { get; init; }

    /// <summary>That instant's wall clock in <see cref="ReadIn"/>.</summary>
    public DateTime WallClock { get; init; }

    public bool HadDate { get; init; }
    public bool Ambiguous { get; init; }

    /// <summary>The next-occurrence setting moved a time that had already passed today to tomorrow.</summary>
    public bool Rolled { get; init; }

    /// <summary>The zone the time was read in came from the input ("8pm JST") rather than the base zone.</summary>
    public bool ZoneFromInput { get; init; }

    /// <summary>The zone the time was read in: the base zone, or the one named after the time.</summary>
    public TimeZoneEntry ReadIn { get; init; } = TimeZoneEntry.Local("Local");

    public InputKind Kind { get; init; }
    public TimeSpan FromNow { get; init; }
    public int EorzeaHour { get; init; }
    public int EorzeaMinute { get; init; }

    /// <summary>How the input was read, for the /tz echo and the window: "Wed 07 Oct 2026 20:00 in JST",
    /// "in 2h = Wed 07 Oct 2026 13:30", "Eorzea 20:00 = Thu 03 Dec 2026 21:47", "... (already past today)".</summary>
    /// <summary>The zone the time was read in, as the echo names it: "JST", or "EST, UTC-05:00" for a fixed offset typed
    /// after the time.</summary>
    public string ZoneName => ZoneFromInput && ReadIn.IsFixed
        ? ReadIn.DisplayLabel + ", UTC" + ZoneResolver.FormatOffset(ZoneResolver.ClampFixedOffset(ReadIn.FixedOffsetMinutes))
        : ReadIn.DisplayLabel;

    /// <param name="withZone">Name a zone typed after the time (" in JST"); /tz leaves it to its own "(JST)".</param>
    public string Describe(bool use24Hour, bool withZone = true)
    {
        var text = TimeFmt.Echo(WallClock, use24Hour);
        text = Kind switch
        {
            InputKind.FromNow => "in " + RelativeText.Span((long)FromNow.TotalMinutes) + " = " + text,
            InputKind.Eorzea => "Eorzea " + EorzeaClock.FormatTime(EorzeaHour, EorzeaMinute, use24Hour) + " = " + text,
            _ => text,
        };

        if (ZoneFromInput && withZone) text += " in " + ZoneName;

        if (Rolled) text += " (already past today)";
        return text;
    }
}

/// <summary>
/// Lenient "what you'd type in chat" parser: 20:00, 8pm, 8:30pm, 2000, 20, Wed 21:00, tomorrow 20:00,
/// 2026-10-07 20:00, 07/10 20:00 (read in the chosen <see cref="DateOrder"/>), 2026-10-07T20:00.
/// </summary>
public static class TimeInput
{
    // [0-9], not \d: \d also matches fullwidth/Arabic-Indic digits, which int.Parse then throws on.
    private static readonly Regex RxIsoDate = new(@"^([0-9]{4})-([0-9]{1,2})-([0-9]{1,2})$", RegexOptions.Compiled);
    private static readonly Regex RxShortDate = new(@"^([0-9]{1,2})-([0-9]{1,2})$", RegexOptions.Compiled);
    // 20:00, 20.30, 8.30pm; seconds only after a colon.
    private static readonly Regex RxTimeColon = new(@"^([0-9]{1,2})[:.]([0-9]{2})(?::([0-9]{2}))?(am|pm)?$", RegexOptions.Compiled);
    // 8pm, and 830pm / 1145am packed like the military form.
    private static readonly Regex RxHourMeridiem = new(@"^([0-9]{1,4})(am|pm)$", RegexOptions.Compiled);
    // in 2h, in 45m, in 1h30m: hours up to 999, minutes alone up to 9999, minutes after hours up to 59.
    private static readonly Regex RxDuration = new(@"^(?:([0-9]{1,3})h)?(?:([0-9]{1,4})m)?$", RegexOptions.Compiled);
    private static readonly Regex RxDigits = new(@"^[0-9]{1,4}$", RegexOptions.Compiled);

    private static readonly Dictionary<string, DayOfWeek> Weekdays = new(StringComparer.Ordinal)
    {
        ["sun"] = DayOfWeek.Sunday, ["sunday"] = DayOfWeek.Sunday,
        ["mon"] = DayOfWeek.Monday, ["monday"] = DayOfWeek.Monday,
        ["tue"] = DayOfWeek.Tuesday, ["tues"] = DayOfWeek.Tuesday, ["tuesday"] = DayOfWeek.Tuesday,
        ["wed"] = DayOfWeek.Wednesday, ["weds"] = DayOfWeek.Wednesday, ["wednesday"] = DayOfWeek.Wednesday,
        ["thu"] = DayOfWeek.Thursday, ["thur"] = DayOfWeek.Thursday, ["thurs"] = DayOfWeek.Thursday, ["thursday"] = DayOfWeek.Thursday,
        ["fri"] = DayOfWeek.Friday, ["friday"] = DayOfWeek.Friday,
        ["sat"] = DayOfWeek.Saturday, ["saturday"] = DayOfWeek.Saturday,
    };

    /// <summary><paramref name="today"/> must be the current date *in the base zone*, so relative words land right.
    /// <paramref name="order"/> decides how a short date (07/10) is read; Auto follows CultureInfo.CurrentCulture.</summary>
    public static bool TryParse(string? raw, DateTime today, DateOrder order, out ParsedTime parsed, out string error)
    {
        parsed = new ParsedTime { WallClock = today.Date };
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Type a time - 20:00, 8pm, Wed 21:00 or 2026-10-07 20:00.";
            return false;
        }

        // Only an ISO date/time T between digits; a blanket Replace ate the T in "Tue", "Thu", "Today", "Tomorrow".
        var work = Regex.Replace(raw.Trim(), @"(?<=\d)[Tt](?=\d)", " ").Replace('/', '-');
        var tokens = MergeMeridiem(work.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));

        if (tokens.Length > 0 && tokens[0].Equals("in", StringComparison.OrdinalIgnoreCase))
        {
            if (tokens.Length != 2 || !TryDuration(tokens[1].ToLowerInvariant(), out var span))
            {
                error = "\"in\" takes one span and nothing else - e.g. in 2h, in 45m or in 1h30m.";
                return false;
            }

            parsed = new ParsedTime { WallClock = today.Date, FromNow = span };
            return true;
        }

        var dateOrder = DateOrders.Resolve(order, CultureInfo.CurrentCulture);
        DateTime? date = null;
        TimeSpan? time = null;
        string? timeToken = null;
        var hadDate = false;
        var nextWeek = false;
        var tonight = false;

        foreach (var rawToken in tokens)
        {
            var token = rawToken.ToLowerInvariant();
            if (token == "at") continue;
            if (token == "next")
            {
                nextWeek = true;
                continue;
            }

            if (time is null && TryTime(token, out var parsedTime))
            {
                time = parsedTime;
                timeToken = token;
                continue;
            }

            if (date is null && TryWeekday(token, today, nextWeek, out var weekdayDate))
            {
                date = weekdayDate;
                hadDate = true;
                nextWeek = false;
                continue;
            }

            if (date is null && !nextWeek && TryDate(token, today, dateOrder, out var calendarDate))
            {
                date = calendarDate;
                hadDate = true;
                tonight = token == "tonight";
                continue;
            }

            if (nextWeek)
            {
                error = NextNeedsWeekday;
                return false;
            }

            error = RxShortDate.IsMatch(token)
                ? $"\"{rawToken}\" isn't a date read as {DateOrders.Words(dateOrder)} - the order can be changed in /tzconfig."
                : $"I don't understand \"{rawToken}\".";
            return false;
        }

        // "next 8pm" used to drop the "next" silently and give today's 20:00.
        if (nextWeek)
        {
            error = NextNeedsWeekday;
            return false;
        }

        if (time is null)
        {
            error = hadDate
                ? "That's a date with no time - add one, e.g. 20:00."
                : "No time found in that.";
            return false;
        }

        var day = (date ?? today).Date;
        var timeOfDay = time.Value;
        if (tonight) (day, timeOfDay) = Tonight(day, timeOfDay, timeToken!);
        var wallClock = day.Add(timeOfDay);
        parsed = new ParsedTime
        {
            WallClock = wallClock,
            HadDate = hadDate,
        };
        return true;
    }

    /// <summary>
    /// The chosen rule for "tonight": it means the coming night of today, which runs past midnight. So "midnight" is
    /// 00:00 at the END of today (the start of tomorrow); a time with am, or 00:00-05:59 typed in 24-hour form, is in
    /// tomorrow's early hours; noon and 12:00-23:59 are today (06:00-11:59 in 24-hour form stays today too, as typed);
    /// and a bare hour 1-11 with no am/pm means pm ("tonight 9" is 21:00).
    /// </summary>
    private static (DateTime Day, TimeSpan Time) Tonight(DateTime day, TimeSpan time, string token)
    {
        if (token == "midnight") return (day.AddDays(1), time);
        if (token == "noon" || token.EndsWith("pm", StringComparison.Ordinal)) return (day, time);
        if (token.EndsWith("am", StringComparison.Ordinal)) return (day.AddDays(1), time);

        // A bare hour (no leading zero, so not "09") of 1-11 is an evening hour.
        if (token.Length <= 2 && token[0] != '0' && RxDigits.IsMatch(token) && time.Hours is >= 1 and <= 11)
            return (day, time.Add(TimeSpan.FromHours(12)));

        return time.Hours < 6 ? (day.AddDays(1), time) : (day, time);
    }

    /// <summary>"8 pm" arrives as two tokens; fold a standalone am/pm back onto the hour so both spellings work.</summary>
    private static string[] MergeMeridiem(string[] tokens)
    {
        var merged = new List<string>(tokens.Length);
        foreach (var token in tokens)
        {
            var lower = token.ToLowerInvariant();
            if (lower is "am" or "pm" or "a.m." or "p.m." && merged.Count > 0)
            {
                merged[^1] += lower[0] == 'a' ? "am" : "pm";
                continue;
            }

            merged.Add(token);
        }

        return merged.ToArray();
    }

    private static bool TryDuration(string token, out TimeSpan span)
    {
        span = default;
        var m = RxDuration.Match(token);
        if (!m.Success || (!m.Groups[1].Success && !m.Groups[2].Success)) return false;

        var hours = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var minutes = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        if (m.Groups[1].Success && minutes > 59) return false;
        span = new TimeSpan(hours, minutes, 0);
        return true;
    }

    /// <summary>
    /// True for a token the time grammar itself uses (a time, a date, a weekday, at/next/in/today, am/pm, a span), so a
    /// zone label spelled the same way can never swallow it: "8 pm" stays 20:00 even with a zone labelled "pm".
    /// </summary>
    public static bool IsTimeWord(string token)
    {
        var lower = token.ToLowerInvariant().Replace('/', '-');
        if (lower is "at" or "next" or "in" or "am" or "pm" or "a.m." or "p.m.") return true;
        if (Weekdays.ContainsKey(lower)) return true;
        if (TryTime(lower, out _) || TryDuration(lower, out _)) return true;
        return TryDate(lower, new DateTime(2000, 1, 1), DateOrder.MonthDay, out _) ||
               TryDate(lower, new DateTime(2000, 1, 1), DateOrder.DayMonth, out _) ||
               RxIsoDate.IsMatch(lower) || RxShortDate.IsMatch(lower);
    }

    /// <summary>
    /// True for a word that names a day but not a time (a weekday, today/tonight/tomorrow/yesterday, "next", a date), so
    /// a zone name may sit before it: "8pm JST tomorrow", "20:00 ET wed".
    /// </summary>
    public static bool IsDateWord(string token)
    {
        var lower = token.ToLowerInvariant().Replace('/', '-');
        if (lower == "next" || Weekdays.ContainsKey(lower)) return true;
        if (TryTime(lower, out _)) return false;
        return TryDate(lower, new DateTime(2000, 1, 1), DateOrder.MonthDay, out _) ||
               TryDate(lower, new DateTime(2000, 1, 1), DateOrder.DayMonth, out _) ||
               RxIsoDate.IsMatch(lower) || RxShortDate.IsMatch(lower);
    }

    /// <summary>"ET 20:00" / "eorzea 8pm": Eorzea input starts with ET or eorzea. A trailing ET ("20:00 ET") is a zone.</summary>
    public static bool IsEorzeaInput(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var first = raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0];
        return first.Equals("et", StringComparison.OrdinalIgnoreCase) || first.Equals("eorzea", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads "ET 20:00": exactly one time after the ET, hours and minutes only (no date, no zone, no span).</summary>
    public static bool TryParseEorzea(string raw, out int hour, out int minute, out string error)
    {
        hour = minute = 0;
        error = "Eorzea time is ET then a time - e.g. ET 20:00 or ET 8pm. It converts to the next time the Eorzea clock shows it.";
        var tokens = MergeMeridiem(raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        if (tokens.Length != 2 || !TryTime(tokens[1].ToLowerInvariant(), out var time) || time.Seconds != 0) return false;

        hour = time.Hours;
        minute = time.Minutes;
        error = string.Empty;
        return true;
    }

    private static bool TryTime(string token, out TimeSpan time)
    {
        time = default;

        switch (token)
        {
            case "noon":
                time = new TimeSpan(12, 0, 0);
                return true;
            case "midnight": // the start of the day, like 12am
                time = TimeSpan.Zero;
                return true;
        }

        var m = RxTimeColon.Match(token);
        if (m.Success)
        {
            var hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var minute = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var second = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            if (!ApplyMeridiem(ref hour, m.Groups[4].Value)) return false;
            if (hour > 23 || minute > 59 || second > 59) return false;
            time = new TimeSpan(hour, minute, second);
            return true;
        }

        m = RxHourMeridiem.Match(token);
        if (m.Success)
        {
            var digits = m.Groups[1].Value;
            var number = int.Parse(digits, CultureInfo.InvariantCulture);
            var hour = digits.Length <= 2 ? number : number / 100;
            var minute = digits.Length <= 2 ? 0 : number % 100;
            if (minute > 59 || !ApplyMeridiem(ref hour, m.Groups[2].Value)) return false;
            time = new TimeSpan(hour, minute, 0);
            return true;
        }

        if (!RxDigits.IsMatch(token)) return false;

        if (token.Length <= 2)
        {
            var hour = int.Parse(token, CultureInfo.InvariantCulture);
            if (hour > 23) return false;
            time = new TimeSpan(hour, 0, 0);
            return true;
        }

        // military / compact: 2000 -> 20:00, 930 -> 09:30
        var packed = int.Parse(token, CultureInfo.InvariantCulture);
        var packedHour = packed / 100;
        var packedMinute = packed % 100;
        if (packedHour > 23 || packedMinute > 59) return false;
        time = new TimeSpan(packedHour, packedMinute, 0);
        return true;
    }

    /// <summary>Empty meridiem means 24-hour input; otherwise the hour must be 1-12.</summary>
    private static bool ApplyMeridiem(ref int hour, string meridiem)
    {
        if (meridiem.Length == 0) return hour <= 23;
        if (hour is < 1 or > 12) return false;
        if (meridiem == "am") hour = hour == 12 ? 0 : hour;
        else hour = hour == 12 ? 12 : hour + 12;
        return true;
    }

    private static bool TryWeekday(string token, DateTime today, bool nextWeek, out DateTime date)
    {
        date = default;
        if (!Weekdays.TryGetValue(token, out var target)) return false;

        var ahead = ((int)target - (int)today.DayOfWeek + 7) % 7;
        // "next" always means the occurrence after this week's, including when that weekday is still ahead.
        if (nextWeek) ahead += 7;
        date = today.Date.AddDays(ahead);
        return true;
    }

    private const string NextNeedsWeekday = "\"next\" needs a weekday after it - e.g. next Wed 21:00.";

    private static bool TryDate(string token, DateTime today, DateOrder order, out DateTime date)
    {
        date = default;

        switch (token)
        {
            case "today":
            case "tonight":
                date = today.Date;
                return true;
            case "tomorrow":
            case "tmrw":
            case "tmw":
                date = today.Date.AddDays(1);
                return true;
            case "yesterday":
                date = today.Date.AddDays(-1);
                return true;
        }

        var m = RxIsoDate.Match(token);
        // Years 1 and 9999 sit on DateTime's edges, where zone conversion silently clamps instead of failing.
        if (m.Success && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is >= 2 and <= 9998 &&
            DateTime.TryParseExact(token, new[] { "yyyy-M-d", "yyyy-MM-dd" }, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
        {
            return true;
        }

        m = RxShortDate.Match(token);
        if (m.Success)
        {
            var first = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var second = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var (day, month) = order == DateOrder.DayMonth ? (first, second) : (second, first);
            if (month is < 1 or > 12 || day is < 1 or > 31) return false;
            try
            {
                date = new DateTime(today.Year, month, day);
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }

            // Bare day and month with no year: if that date already passed this year, take next year.
            if (date < today.Date)
            {
                try
                {
                    // Not AddYears: that turns 29 Feb into 28 Feb instead of refusing it.
                    date = new DateTime(today.Year + 1, month, day);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }
}

public static class TimeFmt
{
    public static string Time(DateTimeOffset local, bool use24Hour) =>
        use24Hour
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>Echo of a parsed naive wall clock, respecting the user's 12/24-hour preference.</summary>
    public static string Echo(DateTime wallClock, bool use24Hour) =>
        wallClock.ToString("ddd dd MMM yyyy", CultureInfo.InvariantCulture) + " " +
        (use24Hour
            ? wallClock.ToString("HH:mm", CultureInfo.InvariantCulture)
            : wallClock.ToString("h:mm tt", CultureInfo.InvariantCulture));

    /// <summary>Midnight-exact times read better with the date attached, so the UI uses this for the header.</summary>
    public static string Full(DateTimeOffset local, bool use24Hour) =>
        local.ToString("ddd dd MMM yyyy", CultureInfo.InvariantCulture) + " " + Time(local, use24Hour);

    public static string DayAbbr(DateTimeOffset local) => local.ToString("ddd", CultureInfo.InvariantCulture);

    public static string Date(DateTimeOffset local) => local.ToString("dd MMM", CultureInfo.InvariantCulture);

    /// <summary>Unambiguous wall clock for the offline harness's reference comparison.</summary>
    public static string Sortable(DateTimeOffset local) => local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"+1d" / "-1d" / "" - the cross-timezone detail that actually causes missed raids.</summary>
    public static string Delta(int dayDelta) =>
        dayDelta > 0 ? $"+{dayDelta}d" : dayDelta < 0 ? $"{dayDelta}d" : string.Empty;
}

public sealed class FormatOptions
{
    public bool Use24Hour { get; set; } = true;

    /// <summary>Append the weekday to a zone whose date has rolled over.</summary>
    public bool ShowDayWhenDifferent { get; set; } = true;

    /// <summary>Append "07 Oct" instead of the weekday when a date has rolled over.</summary>
    public bool ShowDateWhenDifferent { get; set; }

    /// <summary>One zone per line instead of a single joined line. FFXIV's chat box takes the single line best.</summary>
    public bool MultiLine { get; set; }

    public string Separator { get; set; } = " | ";

    public string Prefix { get; set; } = string.Empty;

    public string Suffix { get; set; } = string.Empty;

    /// <summary>Copy the zone line (default) or one Discord timestamp.</summary>
    public CopyStyle Copy { get; set; } = CopyStyle.ZoneLine;

    /// <summary>Which Discord timestamp style a Discord copy uses.</summary>
    public DiscordStyle Discord { get; set; } = DiscordStyle.LongDateTime;

    /// <summary>A number this build does not know reads as the zone line.</summary>
    public static CopyStyle NormalizeCopy(CopyStyle style) => style == CopyStyle.Discord ? style : CopyStyle.ZoneLine;

    /// <summary>A number this build does not know reads as full date and time.</summary>
    public static DiscordStyle NormalizeDiscord(DiscordStyle style) =>
        style is DiscordStyle.ShortTime or DiscordStyle.Relative ? style : DiscordStyle.LongDateTime;
}

/// <summary>One zone's line in the result. Error is set instead of throwing when a zone id is bad.</summary>
public sealed class ConversionRow
{
    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// The instant as seen in this zone. The time text is rendered from this on demand rather than stored,
    /// so whoever builds the line decides the clock format - a baked-in string silently ignores 12/24-hour later.
    /// </summary>
    public DateTimeOffset Local { get; init; }

    public string DayAbbr { get; init; } = string.Empty;
    public string DateText { get; init; } = string.Empty;
    public string DeltaText { get; init; } = string.Empty;
    public int DayDelta { get; init; }
    public string Error { get; init; } = string.Empty;
    public bool IsBase { get; init; }
    public bool Ok => Error.Length == 0;

    /// <summary>This zone's time, formatted with the caller's options.</summary>
    public string Time(FormatOptions options) => TimeFmt.Time(Local, options.Use24Hour);
}

public static class Converter
{
    /// <summary>
    /// Reads a naive wall clock as being in <paramref name="baseZone"/> and returns the real instant.
    /// Refuses (with an explanation) rather than guessing when the time does not exist in that zone -
    /// i.e. the hour a DST change skips.
    /// </summary>
    public static bool TryResolveInstant(DateTime wallClock, TimeZoneInfo baseZone, out DateTimeOffset instant, out bool ambiguous, out string error)
    {
        instant = default;
        ambiguous = false;
        error = string.Empty;

        var naive = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);

        if (baseZone.IsInvalidTime(naive))
        {
            error = string.Create(CultureInfo.InvariantCulture,
                $"{naive:HH:mm} on {naive:dd MMM} doesn't exist in {baseZone.Id} - the clocks jump forward that day.");
            return false;
        }

        ambiguous = baseZone.IsAmbiguousTime(naive);

        try
        {
            instant = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(naive, baseZone));
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// For a wall clock the fall-back hour repeats: which reading <see cref="TryResolveInstant"/> used (TimeZoneInfo takes
    /// standard time) and what the other one would have been, both in UTC. Empty when the time is not ambiguous.
    /// </summary>
    public static string AmbiguityWarning(DateTime wallClock, TimeZoneInfo zone, string zoneName)
    {
        var naive = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        if (!zone.IsAmbiguousTime(naive)) return string.Empty;

        var usedUtc = TimeZoneInfo.ConvertTimeToUtc(naive, zone);
        var usedOffset = naive - usedUtc;
        var otherOffset = usedOffset;
        foreach (var offset in zone.GetAmbiguousTimeOffsets(naive))
        {
            if (offset != usedOffset) otherOffset = offset;
        }

        var otherUtc = naive - otherOffset;
        var usedIsDaylight = zone.IsDaylightSavingTime(new DateTimeOffset(usedUtc, TimeSpan.Zero));
        var used = usedIsDaylight ? "daylight time" : "standard time";
        var other = usedIsDaylight ? "standard time" : "daylight time";
        return string.Create(CultureInfo.InvariantCulture,
            $"{naive:HH:mm} on {naive:dd MMM} happens twice in {zoneName}: used {used} (UTC{ZoneResolver.FormatOffset((int)usedOffset.TotalMinutes)}, {usedUtc:HH:mm} UTC); " +
            $"{other} (UTC{ZoneResolver.FormatOffset((int)otherOffset.TotalMinutes)}) would be {otherUtc:HH:mm} UTC.");
    }

    /// <summary>The same, naming the base entry by its label and the zone it resolved to, e.g. "ET (America/New_York)".</summary>
    public static string AmbiguityWarning(DateTime wallClock, TimeZoneEntry baseEntry)
    {
        var zone = ZoneResolver.ResolveBaseOrLocal(baseEntry);
        var label = baseEntry.DisplayLabel;
        var name = string.Equals(label, zone.Id, StringComparison.OrdinalIgnoreCase) ? label : $"{label} ({zone.Id})";
        return AmbiguityWarning(wallClock, zone, name);
    }

    /// <summary>Renders one instant across the enabled zones. Zones are taken in the user's order.</summary>
    public static List<ConversionRow> Convert(DateTimeOffset instant, TimeZoneInfo baseZone, IEnumerable<TimeZoneEntry> zones)
    {
        var baseLocal = TimeZoneInfo.ConvertTime(instant, baseZone);
        var rows = new List<ConversionRow>();

        foreach (var entry in zones)
        {
            if (entry is null || !entry.Enabled) continue;

            var zone = ZoneResolver.Resolve(entry);
            if (zone is null)
            {
                rows.Add(new ConversionRow { Label = entry.DisplayLabel, Error = $"unknown zone \"{entry.Id}\"" });
                continue;
            }

            var local = TimeZoneInfo.ConvertTime(instant, zone);
            var dayDelta = (local.Date - baseLocal.Date).Days;

            rows.Add(new ConversionRow
            {
                Label = entry.DisplayLabel,
                Local = local,
                DayAbbr = TimeFmt.DayAbbr(local),
                DateText = TimeFmt.Date(local),
                DeltaText = TimeFmt.Delta(dayDelta),
                DayDelta = dayDelta,
                IsBase = SameZone(zone, baseZone),
            });
        }

        return rows;
    }

    /// <summary>
    /// Reads typed text and converts it across the zones: "ET 20:00" (next Eorzea occurrence), "in 2h" (from now), or a
    /// wall clock read in the zone named after it ("8pm JST") or else the base zone, rolled to tomorrow when the
    /// next-occurrence setting is on and a bare time has already passed. Refuses with a message rather than guessing.
    /// </summary>
    public static bool TryConvert(string? input, DateTimeOffset now, TimeZoneEntry baseEntry, IReadOnlyList<TimeZoneEntry> zones,
        InputOptions options, out ConvertResult result, out string error)
    {
        result = new ConvertResult { ReadIn = baseEntry };
        input ??= string.Empty;
        var baseZone = ZoneResolver.ResolveBaseOrLocal(baseEntry);

        if (TimeInput.IsEorzeaInput(input))
        {
            if (!TimeInput.TryParseEorzea(input, out var hour, out var minute, out error)) return false;
            var next = EorzeaClock.NextOccurrence(hour, minute, now);
            result = new ConvertResult
            {
                Rows = Convert(next, baseZone, zones),
                Instant = next,
                WallClock = TimeZoneInfo.ConvertTime(next, baseZone).DateTime,
                ReadIn = baseEntry,
                Kind = InputKind.Eorzea,
                EorzeaHour = hour,
                EorzeaMinute = minute,
            };
            return true;
        }

        if (!ZoneLabels.TrySplit(input, zones, out var rest, out var named, out error)) return false;
        var readIn = named ?? baseEntry;
        var zone = named is null ? baseZone : ZoneResolver.Resolve(named);
        if (zone is null)
        {
            error = $"unknown zone \"{readIn.Id}\"";
            return false;
        }

        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        if (!TimeInput.TryParse(rest, today, options.Order, out var parsed, out error)) return false;

        if (parsed.FromNow is { } span)
        {
            var later = now + span;
            result = new ConvertResult
            {
                Rows = Convert(later, zone, zones),
                Instant = later,
                WallClock = TimeZoneInfo.ConvertTime(later, zone).DateTime,
                ReadIn = readIn,
                ZoneFromInput = named is not null,
                Kind = InputKind.FromNow,
                FromNow = span,
            };
            return true;
        }

        var wallClock = parsed.WallClock;
        var resolved = TryResolveInstant(wallClock, zone, out var instant, out var ambiguous, out error);

        // A bare time in today's spring-forward gap that is already behind the clock has passed too, so with next
        // occurrence on it rolls to tomorrow (where it exists) instead of being refused. One still ahead is refused.
        var passedGap = !resolved && options.NextOccurrence && !parsed.HadDate &&
                        zone.IsInvalidTime(DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified)) &&
                        wallClock < TimeZoneInfo.ConvertTime(now, zone).DateTime;
        if (!resolved && !passedGap) return false;

        // A bare time (no date, weekday or "today") that has already passed means the same time tomorrow - opt-in.
        var rolled = false;
        if (options.NextOccurrence && !parsed.HadDate && (passedGap || instant < now))
        {
            wallClock = wallClock.AddDays(1);
            if (!TryResolveInstant(wallClock, zone, out instant, out ambiguous, out error)) return false;
            rolled = true;
        }

        result = new ConvertResult
        {
            Rows = Convert(instant, zone, zones),
            Instant = instant,
            WallClock = wallClock,
            HadDate = parsed.HadDate,
            Ambiguous = ambiguous,
            Rolled = rolled,
            ReadIn = readIn,
            ZoneFromInput = named is not null,
            Kind = InputKind.WallClock,
        };
        return true;
    }

    /// <summary>Builds the rows for the given time text, or returns the parse error. The older entry point: same
    /// reading as <see cref="TryConvert"/> with next occurrence off.</summary>
    public static bool TryBuildRows(string input, DateTimeOffset now, TimeZoneEntry baseEntry, IEnumerable<TimeZoneEntry> zones,
        DateOrder order, out List<ConversionRow> rows, out ParsedTime parsed, out bool ambiguous, out string error)
    {
        var list = zones as IReadOnlyList<TimeZoneEntry> ?? zones.ToList();
        var ok = TryConvert(input, now, baseEntry, list, new InputOptions { Order = order }, out var result, out error);
        rows = ok ? result.Rows : new List<ConversionRow>();
        parsed = new ParsedTime { WallClock = result.WallClock, HadDate = result.HadDate };
        ambiguous = ok && result.Ambiguous;
        return ok;
    }

    /// <summary>
    /// True when two zones are the same database entry or carry identical rules — so system local
    /// matches its IANA equivalent even when the Ids differ (Windows id vs IANA id).
    /// </summary>
    public static bool SameZone(TimeZoneInfo a, TimeZoneInfo b) =>
        ReferenceEquals(a, b) ||
        string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase) ||
        a.HasSameRules(b);
}

public static class ChatFormatter
{
    /// <summary>One zone's copyable text, e.g. "20:00 JST" or "06:30 ET +1d".</summary>
    public static string RowText(ConversionRow row, FormatOptions options)
    {
        if (!row.Ok) return $"{row.Label} ?";
        if (FormatOptions.NormalizeCopy(options.Copy) == CopyStyle.Discord) return DiscordTimestamp(row.Local, options.Discord);

        var sb = new StringBuilder();
        sb.Append(row.Time(options)).Append(' ').Append(row.Label);

        if (row.DayDelta != 0)
        {
            if (options.ShowDateWhenDifferent) sb.Append(' ').Append(row.DateText);
            else if (options.ShowDayWhenDifferent) sb.Append(' ').Append(row.DayAbbr);
            sb.Append(' ').Append(row.DeltaText);
        }

        return sb.ToString();
    }

    /// <summary>"&lt;t:UNIX:F&gt;": Discord's timestamp markup, whole Unix seconds (Discord's Message Formatting docs).</summary>
    public static string DiscordTimestamp(DateTimeOffset instant, DiscordStyle style) =>
        "<t:" + instant.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + ":" + DiscordLetter(style) + ">";

    private static char DiscordLetter(DiscordStyle style) => FormatOptions.NormalizeDiscord(style) switch
    {
        DiscordStyle.ShortTime => 't',
        DiscordStyle.Relative => 'R',
        _ => 'F',
    };

    /// <summary>The settings picker's name for a style.</summary>
    public static string DiscordStyleName(DiscordStyle style) => FormatOptions.NormalizeDiscord(style) switch
    {
        DiscordStyle.ShortTime => "Short time (t)",
        DiscordStyle.Relative => "Relative (R)",
        _ => "Full date and time (F)",
    };

    /// <summary>The thing that actually gets pasted into chat.</summary>
    public static string Build(IReadOnlyList<ConversionRow> rows, FormatOptions options)
    {
        if (FormatOptions.NormalizeCopy(options.Copy) == CopyStyle.Discord)
        {
            // Every row is the same instant, so one timestamp says it all; Discord shows it in each reader's zone.
            foreach (var row in rows)
            {
                if (row.Ok) return (options.Prefix ?? string.Empty) + DiscordTimestamp(row.Local, options.Discord) + (options.Suffix ?? string.Empty);
            }

            return string.Empty;
        }

        var parts = rows.Where(r => r.Ok).Select(r => RowText(r, options)).ToList();
        if (parts.Count == 0) return string.Empty;

        var separator = string.IsNullOrEmpty(options.Separator) ? " | " : options.Separator;
        var body = options.MultiLine ? string.Join("\n", parts) : string.Join(separator, parts);
        return (options.Prefix ?? string.Empty) + body + (options.Suffix ?? string.Empty);
    }
}
