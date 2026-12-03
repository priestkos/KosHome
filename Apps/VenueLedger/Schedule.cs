using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace KosHome.Apps.VenueLedger;

/// <summary>
/// Timezone resolution and display. Dalamud-free: the harness exercises this on any host.
/// Ids are stored as IANA names when the platform can convert them, because those are portable
/// between machines; a Windows id still resolves, and an unreadable id falls back to system local
/// instead of throwing in the middle of a draw.
/// </summary>
public static class ZoneBook
{
    public static readonly string[] Common =
    {
        "UTC", "Europe/London", "Europe/Lisbon", "Europe/Paris", "Europe/Berlin", "Europe/Madrid",
        "Europe/Rome", "Europe/Stockholm", "Europe/Warsaw", "Europe/Athens", "Europe/Istanbul",
        "Europe/Moscow", "Asia/Dubai", "Asia/Karachi", "Asia/Kolkata", "Asia/Kathmandu", "Asia/Dhaka",
        "Asia/Bangkok", "Asia/Jakarta", "Asia/Singapore", "Asia/Manila", "Asia/Hong_Kong",
        "Asia/Shanghai", "Asia/Taipei", "Asia/Seoul", "Asia/Tokyo", "Australia/Perth",
        "Australia/Adelaide", "Australia/Brisbane", "Australia/Sydney", "Pacific/Auckland",
        "Pacific/Honolulu", "America/Anchorage", "America/Los_Angeles", "America/Denver",
        "America/Chicago", "America/New_York", "America/Halifax", "America/Sao_Paulo",
        "America/Argentina/Buenos_Aires", "Africa/Johannesburg", "Africa/Cairo", "Africa/Lagos",
    };

    /// <summary>Short labels for the zones people actually use in FFXIV, keyed by IANA id.</summary>
    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UTC"] = "UTC",
        ["Europe/London"] = "GMT",
        ["Europe/Lisbon"] = "WET",
        ["Europe/Paris"] = "CET",
        ["Europe/Berlin"] = "CET",
        ["Europe/Madrid"] = "CET",
        ["Europe/Rome"] = "CET",
        ["Europe/Stockholm"] = "CET",
        ["Europe/Warsaw"] = "CET",
        ["Europe/Athens"] = "EET",
        ["Europe/Istanbul"] = "TRT",
        ["Europe/Moscow"] = "MSK",
        ["Asia/Dubai"] = "GST",
        ["Asia/Karachi"] = "PKT",
        ["Asia/Kolkata"] = "IST",
        ["Asia/Kathmandu"] = "NPT",
        ["Asia/Dhaka"] = "BST",
        ["Asia/Bangkok"] = "ICT",
        ["Asia/Jakarta"] = "WIB",
        ["Asia/Singapore"] = "SGT",
        ["Asia/Manila"] = "PHT",
        ["Asia/Hong_Kong"] = "HKT",
        ["Asia/Shanghai"] = "CST",
        ["Asia/Taipei"] = "CST",
        ["Asia/Seoul"] = "KST",
        ["Asia/Tokyo"] = "JST",
        ["Australia/Perth"] = "AWST",
        ["Australia/Adelaide"] = "ACST",
        ["Australia/Brisbane"] = "AEST",
        ["Australia/Sydney"] = "AEST",
        ["Pacific/Auckland"] = "NZST",
        ["Pacific/Honolulu"] = "HST",
        ["America/Anchorage"] = "AKT",
        ["America/Los_Angeles"] = "PT",
        ["America/Denver"] = "MT",
        ["America/Chicago"] = "CT",
        ["America/New_York"] = "ET",
        ["America/Halifax"] = "AT",
        ["America/Sao_Paulo"] = "BRT",
        ["Africa/Johannesburg"] = "SAST",
        ["Africa/Cairo"] = "EET",
        ["Africa/Lagos"] = "WAT",
    };

    /// <summary>Summer labels for the table's fixed-standard entries; the generic US/Atlantic labels need none.</summary>
    private static readonly Dictionary<string, string> DaylightAbbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Europe/London"] = "BST",
        ["Europe/Lisbon"] = "WEST",
        ["Europe/Paris"] = "CEST",
        ["Europe/Berlin"] = "CEST",
        ["Europe/Madrid"] = "CEST",
        ["Europe/Rome"] = "CEST",
        ["Europe/Stockholm"] = "CEST",
        ["Europe/Warsaw"] = "CEST",
        ["Europe/Athens"] = "EEST",
        ["Africa/Cairo"] = "EEST",
        ["Australia/Adelaide"] = "ACDT",
        ["Australia/Sydney"] = "AEDT",
        ["Pacific/Auckland"] = "NZDT",
    };

    private static readonly Dictionary<string, TimeZoneInfo?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// .NET hands back the older IANA spellings through ICU ("Asia/Calcutta" for India). Those read as
    /// obsolete to anyone typing them, so display and persistence use the current name.
    /// </summary>
    private static readonly Dictionary<string, string> ModernIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Asia/Calcutta"] = "Asia/Kolkata",
        ["Asia/Katmandu"] = "Asia/Kathmandu",
        ["Asia/Saigon"] = "Asia/Ho_Chi_Minh",
        ["Asia/Rangoon"] = "Asia/Yangon",
        ["Asia/Chongqing"] = "Asia/Shanghai",
        ["Asia/Ashkhabad"] = "Asia/Ashgabat",
        ["Europe/Kiev"] = "Europe/Kyiv",
        ["America/Buenos_Aires"] = "America/Argentina/Buenos_Aires",
        ["America/Godthab"] = "America/Nuuk",
        ["Pacific/Ponape"] = "Pacific/Pohnpei",
        ["Pacific/Truk"] = "Pacific/Chuuk",
    };

    public static TimeZoneInfo System => TimeZoneInfo.Local;

    /// <summary>Empty/null means the system timezone. An unknown id also means the system timezone.</summary>
    public static TimeZoneInfo Resolve(string? id) => ResolveOrNull(id) ?? TimeZoneInfo.Local;

    public static TimeZoneInfo? ResolveOrNull(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Local;

        var key = id.Trim();
        if (Cache.TryGetValue(key, out var cached)) return cached;

        TimeZoneInfo? zone = null;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(key, out var direct)) zone = direct;

        if (zone is null)
        {
            try
            {
                if (TimeZoneInfo.TryConvertIanaIdToWindowsId(key, out var windowsId) &&
                    TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out var viaIana))
                {
                    zone = viaIana;
                }
            }
            catch (Exception)
            {
                // ICU-less host: fall through to the Windows-id attempt.
            }
        }

        if (zone is null)
        {
            try
            {
                if (TimeZoneInfo.TryConvertWindowsIdToIanaId(key, out var ianaId) &&
                    TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out var viaWindows))
                {
                    zone = viaWindows;
                }
            }
            catch (Exception)
            {
            }
        }

        Cache[key] = zone;
        return zone;
    }

    /// <summary>The portable IANA name for a zone, whichever id the platform handed us.</summary>
    public static string IanaId(TimeZoneInfo zone)
    {
        var candidate = zone.Id;

        if (!candidate.Contains('/'))
        {
            try
            {
                if (TimeZoneInfo.TryConvertWindowsIdToIanaId(candidate, out var ianaId) &&
                    !string.IsNullOrWhiteSpace(ianaId))
                {
                    candidate = ianaId;
                }
            }
            catch (Exception)
            {
            }
        }

        return ModernIds.TryGetValue(candidate, out var modern) ? modern : candidate;
    }

    /// <summary>Short label for the zone at <paramref name="at"/> (default: now), so London reads BST in summer.</summary>
    public static string Label(TimeZoneInfo zone, DateTimeOffset? at = null)
    {
        var iana = IanaId(zone);
        var key = Abbreviations.ContainsKey(iana) ? iana : zone.Id;
        if (Abbreviations.TryGetValue(key, out var abbr))
        {
            return zone.IsDaylightSavingTime(at ?? DateTimeOffset.UtcNow) &&
                   DaylightAbbreviations.TryGetValue(key, out var summer)
                ? summer
                : abbr;
        }

        var slashed = iana.LastIndexOf('/');
        return slashed >= 0 && slashed + 1 < iana.Length ? iana[(slashed + 1)..] : iana;
    }

    public static string OffsetText(TimeZoneInfo zone, DateTimeOffset at)
    {
        var offset = zone.GetUtcOffset(at);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return sign + abs.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>"JST · Asia/Tokyo UTC+09:00" - the label alone hides DST, so the offset is always shown.</summary>
    public static string Describe(TimeZoneInfo zone, DateTimeOffset at) =>
        Label(zone, at) + " · " + IanaId(zone) + " UTC" + OffsetText(zone, at);

    /// <summary>
    /// The instant a local wall-clock time names in <paramref name="zone"/>: a skipped time takes the standard
    /// offset (the first instant after the gap), a repeated one takes its first occurrence.
    /// </summary>
    public static DateTimeOffset AtLocal(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    /// <summary>
    /// The IANA id a label from this table names, or null when it names several (CET, BST, AEST, CST) or none.
    /// A full IANA id ("Europe/Berlin") resolves to itself. Used to read this app's own export back.
    /// </summary>
    public static string? FromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        label = label.Trim();

        if (label.Contains('/'))
            return ResolveOrNull(label) is { } named ? IanaId(named) : null;

        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, abbr) in Abbreviations)
        {
            if (string.Equals(abbr, label, StringComparison.OrdinalIgnoreCase)) matches.Add(id);
        }

        foreach (var (id, abbr) in DaylightAbbreviations)
        {
            if (string.Equals(abbr, label, StringComparison.OrdinalIgnoreCase)) matches.Add(id);
        }

        return matches.Count == 1 ? matches.First() : null;
    }

    /// <summary>True when <see cref="Label"/> at <paramref name="at"/> reads back to this very zone.</summary>
    public static bool LabelRoundTrips(TimeZoneInfo zone, DateTimeOffset at) =>
        FromLabel(Label(zone, at)) is { } id && ResolveOrNull(id) is { } back &&
        string.Equals(IanaId(back), IanaId(zone), StringComparison.OrdinalIgnoreCase);

    public static bool SameZone(TimeZoneInfo a, TimeZoneInfo b) =>
        string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>The system clock's own identity, for the header.</summary>
    public static string SystemDescription(DateTimeOffset at) =>
        Describe(TimeZoneInfo.Local, at) + (TimeZoneInfo.Local.IsDaylightSavingTime(at) ? " (DST)" : string.Empty);
}

/// <summary>Lenient wall-clock input: what you would actually type at a door.</summary>
public static class ClockText
{
    private static readonly Regex RxColon = new(@"^([0-9]{1,2}):([0-9]{2})(?::[0-9]{2})?\s*(am|pm)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RxMeridiem = new(@"^([0-9]{1,2})\s*(am|pm)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // [0-9], not \d: \d matches full-width and other-script digits that int.Parse then throws on.
    private static readonly Regex RxDigits = new(@"^[0-9]{1,4}$", RegexOptions.Compiled);

    public const string Hint = "20:00, 8pm, 8:30pm or 2000";

    /// <summary>"24:00": the end of the day, accepted only as a closing time.</summary>
    public const int EndOfDay = 1440;

    /// <summary>The error a time field's tooltip shows, or null when the text reads as a time. A closing field accepts
    /// "24:00", as the board does.</summary>
    public static string? FieldError(string? text, bool closing) =>
        TryParse(text, out _, out var error, allowEndOfDay: closing) ? null : error;

    /// <summary><paramref name="allowEndOfDay"/>: "24:00" is accepted (as 1440) - only a closing time may say it.</summary>
    public static bool TryParse(string? text, out int minutes, out string error, bool allowEndOfDay = false)
    {
        minutes = 0;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "no time given";
            return false;
        }

        // "8 p.m." / "7.05 a.m.": fold the dotted meridiem before dots become colons.
        var token = text.Trim().ToLowerInvariant()
            .Replace("a.m.", "am", StringComparison.Ordinal).Replace("p.m.", "pm", StringComparison.Ordinal)
            .Replace("a.m", "am", StringComparison.Ordinal).Replace("p.m", "pm", StringComparison.Ordinal);

        if (token == "noon")
        {
            minutes = 720;
            return true;
        }

        if (token == "midnight")
        {
            minutes = 0;
            return true;
        }

        token = token.Replace('.', ':');
        if (token.EndsWith(" am", StringComparison.Ordinal) || token.EndsWith(" pm", StringComparison.Ordinal))
            token = token[..^3] + token[^2..];

        var m = RxColon.Match(token);
        if (m.Success)
        {
            var hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var minute = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (allowEndOfDay && hour == 24 && minute == 0 && m.Groups[3].Value.Length == 0)
            {
                minutes = EndOfDay;
                return true;
            }

            if (!ApplyMeridiem(ref hour, m.Groups[3].Value) || hour > 23 || minute > 59)
            {
                error = Bad(text);
                return false;
            }

            minutes = hour * 60 + minute;
            return true;
        }

        m = RxMeridiem.Match(token);
        if (m.Success)
        {
            var hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (!ApplyMeridiem(ref hour, m.Groups[2].Value))
            {
                error = Bad(text);
                return false;
            }

            minutes = hour * 60;
            return true;
        }

        if (!RxDigits.IsMatch(token))
        {
            error = Bad(text);
            return false;
        }

        if (token.Length <= 2)
        {
            var bare = int.Parse(token, CultureInfo.InvariantCulture);
            if (bare > 23)
            {
                error = Bad(text);
                return false;
            }

            minutes = bare * 60;
            return true;
        }

        var packed = int.Parse(token, CultureInfo.InvariantCulture);
        var packedHour = packed / 100;
        var packedMinute = packed % 100;
        if (allowEndOfDay && packedHour == 24 && packedMinute == 0)
        {
            minutes = EndOfDay;
            return true;
        }

        if (packedHour > 23 || packedMinute > 59)
        {
            error = Bad(text);
            return false;
        }

        minutes = packedHour * 60 + packedMinute;
        return true;
    }

    private static string Bad(string? text) => "\"" + text + "\" is not a time - try " + Hint + ".";

    /// <summary>Empty meridiem means a 24-hour value; otherwise the hour must read as 1-12.</summary>
    private static bool ApplyMeridiem(ref int hour, string meridiem)
    {
        if (meridiem.Length == 0) return hour <= 23;
        if (hour is < 1 or > 12) return false;
        hour = meridiem.ToLowerInvariant() == "am" ? hour == 12 ? 0 : hour : hour == 12 ? 12 : hour + 12;
        return true;
    }

    /// <summary>Minutes since midnight -&gt; "20:00" or "8:00 PM". 1440 reads as "00:00" of the next day.</summary>
    public static string Format(int minutes, bool use24Hour)
    {
        minutes = ((minutes % 1440) + 1440) % 1440;
        var hour = minutes / 60;
        var minute = minutes % 60;

        if (use24Hour) return hour.ToString("00", CultureInfo.InvariantCulture) + ":" + minute.ToString("00", CultureInfo.InvariantCulture);

        var suffix = hour < 12 ? "AM" : "PM";
        var display = hour % 12;
        if (display == 0) display = 12;
        return display.ToString(CultureInfo.InvariantCulture) + ":" + minute.ToString("00", CultureInfo.InvariantCulture) + " " + suffix;
    }

    /// <summary>"4h 12m", "3d 2h", "12m". Never "00:12:44" - this is read at a glance, not audited.</summary>
    public static string Humanize(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = span.Negate();
        var days = (int)span.TotalDays;
        var hours = span.Hours;
        var minutes = span.Minutes;

        if (days > 0) return days.ToString(CultureInfo.InvariantCulture) + "d " + hours.ToString(CultureInfo.InvariantCulture) + "h";
        if (hours > 0) return hours.ToString(CultureInfo.InvariantCulture) + "h " + minutes.ToString(CultureInfo.InvariantCulture) + "m";
        if (minutes > 0) return minutes.ToString(CultureInfo.InvariantCulture) + "m";
        return span.Seconds.ToString(CultureInfo.InvariantCulture) + "s";
    }

    /// <summary>"6h" / "5h 30m" for a session length, with a zero-minute hour left bare.</summary>
    public static string Length(TimeSpan span)
    {
        var total = (int)Math.Round(span.TotalMinutes);
        var hours = total / 60;
        var minutes = total % 60;
        if (hours > 0 && minutes == 0) return hours.ToString(CultureInfo.InvariantCulture) + "h";
        if (hours > 0) return hours.ToString(CultureInfo.InvariantCulture) + "h " + minutes.ToString(CultureInfo.InvariantCulture) + "m";
        return minutes.ToString(CultureInfo.InvariantCulture) + "m";
    }
}

/// <summary>One open-to-close session as real instants.</summary>
public sealed class Session
{
    public DateTimeOffset Opens { get; init; }
    public DateTimeOffset Closes { get; init; }

    /// <summary>The wall clock landed in a DST spring-forward gap and was nudged forward an hour.</summary>
    public bool OpenShifted { get; init; }

    public bool CloseShifted { get; init; }

    public TimeSpan Length => Closes - Opens;
}

public enum VenueState
{
    Unknown,
    Open,
    Closed,
}

/// <summary>The answer to "is it on right now, and when is it next on".</summary>
public sealed class VenueStatus
{
    public VenueState State { get; init; } = VenueState.Unknown;
    public string Error { get; init; } = string.Empty;

    /// <summary>The session that is live now, or the next one to open.</summary>
    public Session? Session { get; init; }

    public TimeSpan Remaining { get; init; }

    public bool IsOpen => State == VenueState.Open;
    public bool Known => State != VenueState.Unknown;
}

public static class Scheduler
{
    /// <summary>Reads a venue's two wall clocks and two zones. Fails with a message, never throws.</summary>
    public static bool TryReadHours(Venue venue, out int openMinutes, out int closeMinutes,
        out TimeZoneInfo openZone, out TimeZoneInfo closeZone, out string error)
    {
        openMinutes = 0;
        closeMinutes = 0;
        openZone = ZoneBook.System;
        closeZone = ZoneBook.System;

        if (!ClockText.TryParse(venue.OpenTime, out openMinutes, out var openError))
        {
            error = "Opening time: " + openError;
            return false;
        }

        if (!ClockText.TryParse(venue.CloseTime, out closeMinutes, out var closeError, allowEndOfDay: true))
        {
            error = "Closing time: " + closeError;
            return false;
        }

        var openId = string.IsNullOrWhiteSpace(venue.OpenZone) ? string.Empty : venue.OpenZone.Trim();
        var closeId = string.IsNullOrWhiteSpace(venue.CloseZone) ? string.Empty : venue.CloseZone.Trim();

        var resolvedOpen = ZoneBook.ResolveOrNull(openId);
        if (resolvedOpen is null)
        {
            error = "Opening timezone \"" + venue.OpenZone + "\" is not a zone this system knows.";
            return false;
        }

        var resolvedClose = ZoneBook.ResolveOrNull(closeId);
        if (resolvedClose is null)
        {
            error = "Closing timezone \"" + venue.CloseZone + "\" is not a zone this system knows.";
            return false;
        }

        openZone = resolvedOpen;
        closeZone = resolvedClose;
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Every session within the window, one per opening day. A closing wall clock that resolves to
    /// before the opening instant is read as the next day - that is how "20:00 - 02:00" works.
    /// Opening days are dates in the opening zone, so a Fri 22:00-02:00 ET session is Friday's even
    /// where it is already Saturday.
    /// </summary>
    public static List<Session> Sessions(Venue venue, DateTimeOffset now, int daysBack = 1, int daysForward = 7)
    {
        var sessions = new List<Session>();
        if (!TryReadHours(venue, out var openMinutes, out var closeMinutes, out var openZone, out var closeZone, out _))
            return sessions;

        var anchor = TimeZoneInfo.ConvertTime(now, openZone).Date.AddDays(-daysBack);

        for (var i = 0; i <= daysBack + daysForward; i++)
        {
            var date = anchor.AddDays(i);
            if (!Weekdays.Includes(venue.Days, date.DayOfWeek)) continue;

            var open = ToInstant(date.AddMinutes(openMinutes), openZone, out var openShifted);
            var closeDate = TimeZoneInfo.ConvertTime(open, closeZone).Date;
            var close = ToInstant(closeDate.AddMinutes(closeMinutes), closeZone, out var closeShifted);

            var guard = 0;
            while (close <= open && guard++ < 3)
            {
                closeDate = closeDate.AddDays(1);
                close = ToInstant(closeDate.AddMinutes(closeMinutes), closeZone, out closeShifted);
            }

            if (close <= open)
            {
                // Both clocks land on the same minute in different zones: a one-hour door, not a crash.
                close = open.AddHours(1);
                closeShifted = true;
            }

            sessions.Add(new Session
            {
                Opens = open,
                Closes = close,
                OpenShifted = openShifted,
                CloseShifted = closeShifted,
            });
        }

        return sessions.OrderBy(s => s.Opens).ToList();
    }

    public static VenueStatus Status(Venue venue, DateTimeOffset now)
    {
        if (!TryReadHours(venue, out _, out _, out _, out _, out var hoursError))
            return new VenueStatus { Error = hoursError };

        return StatusFrom(venue, Sessions(venue, now), now);
    }

    public const string NoDaysError = "no opening days are ticked";

    /// <summary>Status from sessions already worked out, so the board reads each venue's hours once.</summary>
    internal static VenueStatus StatusFrom(Venue venue, List<Session> sessions, DateTimeOffset now)
    {
        if ((venue.Days & Weekdays.All) == 0)
            return new VenueStatus { Error = NoDaysError };

        foreach (var session in sessions)
        {
            if (session.Opens <= now && now < session.Closes)
            {
                return new VenueStatus
                {
                    State = VenueState.Open,
                    Session = session,
                    Remaining = session.Closes - now,
                };
            }
        }

        var next = sessions.FirstOrDefault(s => s.Opens > now);
        if (next is null)
            return new VenueStatus { Error = "no opening time within the next week" };

        return new VenueStatus
        {
            State = VenueState.Closed,
            Session = next,
            Remaining = next.Opens - now,
        };
    }

    /// <summary>
    /// A wall clock read as being in <paramref name="zone"/>. A time that does not exist there
    /// (the hour DST skips) moves forward instead of throwing; a time that happens twice (the hour
    /// DST repeats) is its first occurrence, the same reading <see cref="ZoneBook.AtLocal"/> gives the board.
    /// </summary>
    public static DateTimeOffset ToInstant(DateTime wallClock, TimeZoneInfo zone, out bool shifted)
    {
        var naive = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        shifted = false;

        for (var i = 0; i < 3 && zone.IsInvalidTime(naive); i++)
        {
            naive = naive.AddMinutes(30);
            shifted = true;
        }

        // GetUtcOffset alone picks the standard (second) occurrence of a repeated time, which made a
        // 20:00-01:30 ET session an hour longer on the fall-back night than the board's own day maths.
        return ZoneBook.AtLocal(naive, zone);
    }
}

/// <summary>Everything the UI and the exporter need about one venue, worked out once per frame.</summary>
public sealed class VenueRow
{
    public Venue Venue { get; init; } = new();
    public VenueStatus Status { get; init; } = new();

    public bool Known => Status.Known;
    public bool IsOpen => Status.IsOpen;
    public string Error => Status.Error;

    public string OwnOpenText { get; init; } = "-";
    public string OwnCloseText { get; init; } = "-";

    /// <summary>"JST" when both clocks share a zone, "JST -&gt; CET" when they do not.</summary>
    public string OwnZoneText { get; init; } = string.Empty;

    public string BoardOpenText { get; init; } = "-";
    public string BoardCloseText { get; init; } = "-";

    /// <summary>"+1d" when the session ends on another day in the board timezone.</summary>
    public string BoardDayText { get; init; } = string.Empty;

    /// <summary>The board zone's label at the session's opening, so a date past a DST change reads GMT, not BST.</summary>
    public string BoardLabel { get; init; } = string.Empty;

    public string LengthText { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public string Travel { get; init; } = string.Empty;

    /// <summary>The venue's opening days in its own zone: "every day", "Fri", "Mon-Fri".</summary>
    public string DaysText { get; init; } = string.Empty;

    /// <summary>Session pieces clipped to the board day, for the day strip.</summary>
    public IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> Segments { get; init; } =
        Array.Empty<(DateTimeOffset, DateTimeOffset)>();
}

/// <summary>The whole board: one shared clock, every venue projected onto it.</summary>
public sealed class BoardView
{
    public TimeZoneInfo BoardZone { get; init; } = TimeZoneInfo.Local;
    public DateTimeOffset Now { get; init; }
    public DateTimeOffset DayStart { get; init; }
    public DateTimeOffset DayEnd { get; init; }
    public List<VenueRow> Rows { get; init; } = new();

    public int OpenNow => Rows.Count(r => r.IsOpen);
    public int Unknown => Rows.Count(r => !r.Known);

    public string BoardZoneText => ZoneBook.Describe(BoardZone, Now);
}

public static class Board
{
    /// <summary>
    /// Builds the comparison view. Every venue's hours are projected into
    /// <paramref name="boardZoneId"/> (empty = system local) for the day that contains <paramref name="now"/>.
    /// </summary>
    public static BoardView Build(IReadOnlyList<Venue> venues, string? boardZoneId, DateTimeOffset now, bool use24Hour)
    {
        var boardZone = ZoneBook.Resolve(boardZoneId);
        var localNow = TimeZoneInfo.ConvertTime(now, boardZone);
        // Both ends from their own midnight: a DST change day is 23 or 25 hours long.
        var dayStart = ZoneBook.AtLocal(localNow.Date, boardZone);
        var dayEnd = ZoneBook.AtLocal(localNow.Date.AddDays(1), boardZone);

        var rows = new List<VenueRow>(venues.Count);
        foreach (var venue in venues)
        {
            rows.Add(BuildRow(venue, boardZone, now, dayStart, dayEnd, use24Hour));
        }

        return new BoardView
        {
            BoardZone = boardZone,
            Now = now,
            DayStart = dayStart,
            DayEnd = dayEnd,
            Rows = rows,
        };
    }

    private static VenueRow BuildRow(Venue venue, TimeZoneInfo boardZone, DateTimeOffset now,
        DateTimeOffset dayStart, DateTimeOffset dayEnd, bool use24Hour)
    {
        // Hours are read once here and the sessions worked out once; Status/Sessions used to re-read them five times a row.
        var readable = Scheduler.TryReadHours(venue, out var openMinutes, out var closeMinutes, out var openZone, out var closeZone, out var hoursError);
        var sessions = readable ? Scheduler.Sessions(venue, now) : new List<Session>();
        var status = readable ? Scheduler.StatusFrom(venue, sessions, now) : new VenueStatus { Error = hoursError };

        if (!status.Known)
        {
            return new VenueRow
            {
                Venue = venue,
                Status = status,
                StatusText = status.Error == Scheduler.NoDaysError ? Scheduler.NoDaysError : "hours unknown",
                Travel = Travel.Command(venue) ?? string.Empty,
                DaysText = Weekdays.Describe(venue.Days),
            };
        }

        var session = status.Session!;

        var boardOpen = TimeZoneInfo.ConvertTime(session.Opens, boardZone);
        var boardClose = TimeZoneInfo.ConvertTime(session.Closes, boardZone);
        var dayDelta = (boardClose.Date - boardOpen.Date).Days;

        var statusText = status.IsOpen
            ? "OPEN - closes in " + ClockText.Humanize(status.Remaining)
            : "closed - opens " + WhenText(session.Opens, boardZone, now, use24Hour, status.Remaining);

        var segments = new List<(DateTimeOffset, DateTimeOffset)>();
        foreach (var candidate in sessions)
        {
            if (candidate.Closes <= dayStart) continue;
            if (candidate.Opens >= dayEnd) break;

            var start = candidate.Opens < dayStart ? dayStart : candidate.Opens;
            var end = candidate.Closes > dayEnd ? dayEnd : candidate.Closes;
            if (end > start) segments.Add((start, end));
        }

        var ownZoneText = ZoneBook.SameZone(openZone, closeZone)
            ? ZoneBook.Label(openZone, session.Opens)
            : ZoneBook.Label(openZone, session.Opens) + " -> " + ZoneBook.Label(closeZone, session.Closes);

        return new VenueRow
        {
            Venue = venue,
            Status = status,
            OwnOpenText = ClockText.Format(openMinutes, use24Hour),
            OwnCloseText = ClockText.Format(closeMinutes, use24Hour),
            OwnZoneText = ownZoneText,
            BoardOpenText = ClockText.Format((int)boardOpen.TimeOfDay.TotalMinutes, use24Hour),
            BoardCloseText = ClockText.Format((int)boardClose.TimeOfDay.TotalMinutes, use24Hour),
            BoardDayText = dayDelta > 0 ? "+" + dayDelta.ToString(CultureInfo.InvariantCulture) + "d" : string.Empty,
            BoardLabel = ZoneBook.Label(boardZone, session.Opens),
            LengthText = ClockText.Length(session.Length),
            StatusText = statusText,
            Travel = Travel.Command(venue) ?? string.Empty,
            DaysText = DaysText(venue.Days, openZone, session.Opens),
            Segments = segments,
        };
    }

    /// <summary>"every day", or "Fri (ET)": the days are the opening zone's, so its label goes with them.</summary>
    public static string DaysText(int days, TimeZoneInfo openZone, DateTimeOffset at) =>
        (days & Weekdays.All) == Weekdays.All
            ? Weekdays.Describe(days)
            : Weekdays.Describe(days) + " (" + ZoneBook.Label(openZone, at) + ")";

    /// <summary>One /venue list line: board-clock hours, status and the venue's opening days.</summary>
    public static string ListLine(VenueRow row)
    {
        var hours = row.Known
            ? row.BoardOpenText + "-" + row.BoardCloseText + " " + row.BoardLabel + " (" + row.StatusText + ")"
            : row.Error;
        return row.Venue.DisplayName + " - " + hours + " - " + row.DaysText;
    }

    /// <summary>
    /// Whether a Today-bar segment takes the open colour: only the piece that contains now. An open venue's
    /// other piece (last night's tail, or tonight's session not yet started) stays grey.
    /// </summary>
    public static bool SegmentLive((DateTimeOffset Start, DateTimeOffset End) segment, DateTimeOffset now) =>
        segment.Start <= now && now < segment.End;

    /// <summary>"in 3h 12m" today, "Thu 20:00 (in 2d 4h)" when it is a later day.</summary>
    private static string WhenText(DateTimeOffset at, TimeZoneInfo boardZone, DateTimeOffset now, bool use24Hour, TimeSpan until)
    {
        var local = TimeZoneInfo.ConvertTime(at, boardZone);
        var today = TimeZoneInfo.ConvertTime(now, boardZone).Date;
        var clock = ClockText.Format((int)local.TimeOfDay.TotalMinutes, use24Hour);
        var human = "in " + ClockText.Humanize(until);

        if (local.Date == today) return "at " + clock + " (" + human + ")";

        var day = local.Date == today.AddDays(1)
            ? "tomorrow"
            : local.ToString("ddd dd MMM", CultureInfo.InvariantCulture);

        return day + " at " + clock + " (" + human + ")";
    }
}

/// <summary>
/// The board, its display order and its export text, rebuilt only when the second changes or the ledger is edited -
/// not every frame. The caller bumps <c>version</c> on every edit.
/// </summary>
public sealed class BoardCache
{
    private BoardView? board;
    private List<VenueRow>? sorted;
    private string? export;
    private (bool Travel, bool Notes) exportKey;

    private IReadOnlyList<Venue>? lastVenues;
    private int lastCount;
    private long lastSecond;
    private int lastVersion;
    private string lastZone = string.Empty;
    private bool lastUse24;

    public int Builds { get; private set; }

    public BoardView Get(IReadOnlyList<Venue> venues, string? boardZoneId, DateTimeOffset now, bool use24Hour, int version)
    {
        var second = now.ToUnixTimeSeconds();
        var zone = boardZoneId ?? string.Empty;

        if (board is not null && second == lastSecond && version == lastVersion && use24Hour == lastUse24 &&
            ReferenceEquals(venues, lastVenues) && venues.Count == lastCount &&
            string.Equals(zone, lastZone, StringComparison.Ordinal))
        {
            return board;
        }

        board = Board.Build(venues, boardZoneId, now, use24Hour);
        sorted = null;
        export = null;
        Builds++;

        lastVenues = venues;
        lastCount = venues.Count;
        lastSecond = second;
        lastVersion = version;
        lastZone = zone;
        lastUse24 = use24Hour;
        return board;
    }

    /// <summary>Open venues first, then by next opening.</summary>
    public IReadOnlyList<VenueRow> Sorted()
    {
        sorted ??= board is null
            ? new List<VenueRow>()
            : board.Rows.OrderByDescending(r => r.IsOpen).ThenBy(r => r.Status.Session?.Opens ?? DateTimeOffset.MaxValue).ToList();
        return sorted;
    }

    public string Export(ExportOptions options)
    {
        if (board is null) return string.Empty;

        var key = (options.IncludeTravel, options.IncludeNotes);
        if (export is null || key != exportKey)
        {
            export = Exporter.Build(board, options);
            exportKey = key;
        }

        return export;
    }
}

public sealed class ExportOptions
{
    public bool IncludeTravel { get; set; } = true;
    public bool IncludeNotes { get; set; } = true;
}

/// <summary>Turns the board into the text that gets pasted into Discord, a note or chat.</summary>
public static class Exporter
{
    public const string Title = "VENUE LEDGER";

    public static string Build(BoardView board, ExportOptions options)
    {
        var sb = new StringBuilder();
        var stamped = TimeZoneInfo.ConvertTime(board.Now, board.BoardZone);
        var venueCount = board.Rows.Count;

        sb.Append(Title).Append(" - ")
            .Append(venueCount.ToString(CultureInfo.InvariantCulture))
            .Append(venueCount == 1 ? " venue" : " venues")
            .AppendLine();

        sb.Append("Board clock: ").Append(board.BoardZoneText)
            .Append(" - exported ").Append(stamped.ToString("ddd dd MMM yyyy HH:mm", CultureInfo.InvariantCulture))
            .AppendLine();

        if (board.OpenNow > 0)
        {
            sb.Append("Open right now: ").Append(board.OpenNow.ToString(CultureInfo.InvariantCulture))
                .AppendLine(board.OpenNow == 1 ? " venue" : " venues");
        }

        sb.AppendLine();

        var index = 1;
        foreach (var row in board.Rows)
        {
            var venue = row.Venue;
            sb.Append(index.ToString(CultureInfo.InvariantCulture)).Append(". ").Append(venue.DisplayName);

            if (row.Known)
            {
                sb.Append("   [").Append(row.StatusText.ToUpperInvariant()).Append(']');
            }
            else if (row.Error.Length > 0)
            {
                sb.Append("   [").Append(row.Error).Append(']');
            }

            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(venue.Location))
                sb.Append("   Location  ").AppendLine(venue.Location.Trim());

            var address = Address.Describe(venue);
            if (address.Length > 0)
                sb.Append("   Address   ").AppendLine(address);

            if (options.IncludeTravel && row.Travel.Length > 0)
                sb.Append("   Travel    ").AppendLine(row.Travel);

            if (row.Known)
            {
                sb.Append("   Hours     ")
                    .Append(row.OwnOpenText).Append('-').Append(row.OwnCloseText).Append(' ').Append(row.OwnZoneText)
                    .Append("  ->  ")
                    .Append(row.BoardOpenText).Append('-').Append(row.BoardCloseText)
                    .Append(row.BoardDayText.Length > 0 ? " " + row.BoardDayText : string.Empty)
                    .Append(' ').Append(row.BoardLabel)
                    .Append("  (").Append(row.LengthText).Append(')')
                    .AppendLine();
            }
            else
            {
                sb.Append("   Hours     ")
                    .Append(venue.OpenTime).Append('-').Append(venue.CloseTime)
                    .Append(" (not converted: ").Append(row.Error).Append(')')
                    .AppendLine();
            }

            var zones = ZoneLine(row);
            if (zones.Length > 0)
                sb.Append("   Zone      ").AppendLine(zones);

            if (row.DaysText.Length > 0)
                sb.Append("   Days      ").AppendLine(row.DaysText);

            var tags = TagList.Parse(venue.Tags);
            if (tags.Count > 0)
                sb.Append("   Tags      ").AppendLine(TagList.Join(tags));

            if (!string.IsNullOrWhiteSpace(venue.Website))
                sb.Append("   Website   ").AppendLine(venue.Website.Trim());

            if (!string.IsNullOrWhiteSpace(venue.Discord))
                sb.Append("   Discord   ").AppendLine(venue.Discord.Trim());

            if (options.IncludeNotes && !string.IsNullOrWhiteSpace(venue.Notes))
                sb.Append("   Notes     ").AppendLine(OneLine(venue.Notes));

            sb.AppendLine();
            index++;
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    /// <summary>
    /// The zone ids, only where the Hours line's label would not read back to the same zone (CET names six; a zone
    /// outside the label table shows only its city), or where the hours could not be converted and so carry no label.
    /// "Europe/Berlin", or "Asia/Tokyo -> Europe/Paris" when the two clocks differ.
    /// </summary>
    public static string ZoneLine(VenueRow row)
    {
        var venue = row.Venue;
        if (!row.Known || row.Status.Session is null)
        {
            var open = venue.OpenZone?.Trim() ?? string.Empty;
            var close = venue.CloseZone?.Trim() ?? string.Empty;
            if (open.Length == 0 && close.Length == 0) return string.Empty;
            // An empty side is the system clock; the reader splits on "->" and reads it back as empty.
            return string.Equals(open, close, StringComparison.OrdinalIgnoreCase) ? open : (open + " -> " + close).Trim();
        }

        var openZone = ZoneBook.Resolve(venue.OpenZone);
        var closeZone = ZoneBook.Resolve(venue.CloseZone);
        var session = row.Status.Session;
        if (ZoneBook.LabelRoundTrips(openZone, session.Opens) && ZoneBook.LabelRoundTrips(closeZone, session.Closes))
            return string.Empty;

        return ZoneBook.SameZone(openZone, closeZone)
            ? ZoneBook.IanaId(openZone)
            : ZoneBook.IanaId(openZone) + " -> " + ZoneBook.IanaId(closeZone);
    }

    /// <summary>A note on one line: every break (CRLF, LF or a lone CR) reads " / ", blank lines dropped.</summary>
    public static string OneLine(string text) =>
        string.Join(" / ", text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
            .Select(part => part.Trim()).Where(part => part.Length > 0));

    /// <summary>File name for an export: sortable, no spaces, no colon (which Windows rejects).</summary>
    public static string FileName(DateTimeOffset now) =>
        "venues-" + TimeZoneInfo.ConvertTime(now, ZoneBook.System).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt";

    /// <summary><paramref name="fileName"/> in <paramref name="directory"/>, suffixed -2, -3... until no file has that name.</summary>
    public static string UniquePath(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        for (var n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(directory, Path.GetFileNameWithoutExtension(fileName) + "-" +
                                           n.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(fileName));
        }

        return path;
    }
}
