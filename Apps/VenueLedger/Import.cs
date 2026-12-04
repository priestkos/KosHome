using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace KosHome.Apps.VenueLedger;

public enum ImportFormat
{
    Listing = 0,
    Export = 1,
}

public enum ImportKind
{
    /// <summary>No venue of that name yet: added when ticked (ticked by default).</summary>
    New = 0,

    /// <summary>A venue of that name exists and a field differs: overwritten only when ticked (unticked by default).</summary>
    Changed = 1,

    /// <summary>Same name, nothing differs: never applied.</summary>
    Duplicate = 2,
}

/// <summary>Which fields the pasted text actually carried. Anything absent is left alone on apply - never cleared.</summary>
[Flags]
public enum ImportFields
{
    None = 0,
    Hours = 1,
    Days = 2,
    Location = 4,
    Address = 8,
    Website = 16,
    Discord = 32,
    Notes = 64,
    Tags = 128,
}

public sealed class ImportItem
{
    public Venue Venue { get; init; } = new();
    public ImportFields Present { get; init; }
    public ImportKind Kind { get; set; }
    public string? ExistingId { get; set; }
    public List<string> Changes { get; } = new();
    public bool Selected { get; set; }

    /// <summary>A reading the user should know about ("EST read as the US Eastern clock").</summary>
    public string Note { get; init; } = string.Empty;
}

public sealed class ImportPreview
{
    public ImportFormat Format { get; init; }
    public List<ImportItem> Items { get; } = new();

    /// <summary>Lines or venues that were refused, each "what  ->  why".</summary>
    public List<string> Problems { get; } = new();

    public int Count(ImportKind kind) => Items.Count(i => i.Kind == kind);
}

/// <summary>
/// Reads pasted text into a preview; nothing touches the ledger until <see cref="Apply"/>, which adds ticked New venues
/// and overwrites ticked Changed ones. Two inputs: this app's own Export text (recognised by its title line), and plain
/// listing lines such as "Club Nebula - Fri 9pm-1am EST", accepted only when every part reads one way.
/// </summary>
public static class Importer
{
    public const string ReasonSeparator = "  ->  ";

    public static ImportPreview Preview(string? text, IReadOnlyList<Venue> existing, DateTimeOffset now)
    {
        var lines = (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var first = lines.FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? string.Empty;
        var isExport = first.StartsWith(Exporter.Title + " - ", StringComparison.Ordinal);

        var preview = new ImportPreview { Format = isExport ? ImportFormat.Export : ImportFormat.Listing };
        var parsed = isExport ? ExportReader.Read(lines, preview.Problems) : ListingReader.Read(lines, preview.Problems);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in parsed)
        {
            var key = item.Venue.DisplayName;
            if (!seen.Add(key))
            {
                preview.Problems.Add(key + ReasonSeparator + "appears twice in the paste; only the first is used.");
                continue;
            }

            Classify(item, existing);
            preview.Items.Add(item);
        }

        return preview;
    }

    /// <summary>Adds ticked New venues (fresh ids) and copies the carried fields onto ticked Changed ones. Returns how many.</summary>
    public static int Apply(ImportPreview preview, Configuration config)
    {
        var applied = 0;
        foreach (var item in preview.Items)
        {
            if (!item.Selected) continue;

            switch (item.Kind)
            {
                case ImportKind.New:
                {
                    var venue = item.Venue;
                    venue.Id = Venue.NewId();
                    while (config.Venues.Any(v => v.Id == venue.Id)) venue.Id = Venue.NewId();
                    config.Venues.Add(venue);
                    applied++;
                    break;
                }

                case ImportKind.Changed:
                {
                    var target = config.Venues.FirstOrDefault(v => v.Id == item.ExistingId);
                    if (target is null) break;

                    CopyFields(item.Venue, target, item.Present);
                    applied++;
                    break;
                }
            }

            item.Selected = false;
        }

        return applied;
    }

    private static void Classify(ImportItem item, IReadOnlyList<Venue> existing)
    {
        var name = item.Venue.DisplayName;
        var match = existing.FirstOrDefault(v => string.Equals(v.DisplayName, name, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            item.Kind = ImportKind.New;
            item.Selected = true;
            return;
        }

        item.ExistingId = match.Id;
        item.Changes.AddRange(Differences(item.Venue, match, item.Present));
        item.Kind = item.Changes.Count == 0 ? ImportKind.Duplicate : ImportKind.Changed;
        item.Selected = false;
    }

    public static IEnumerable<string> Differences(Venue incoming, Venue current, ImportFields present)
    {
        if (present.HasFlag(ImportFields.Hours) && !SameHours(incoming, current)) yield return "hours";
        if (present.HasFlag(ImportFields.Days) && (incoming.Days & Weekdays.All) != (current.Days & Weekdays.All)) yield return "days";
        if (present.HasFlag(ImportFields.Location) && !SameText(incoming.Location, current.Location)) yield return "location";
        if (present.HasFlag(ImportFields.Address) && !SameAddress(incoming, current)) yield return "address";
        if (present.HasFlag(ImportFields.Website) && !SameText(incoming.Website, current.Website)) yield return "website";
        if (present.HasFlag(ImportFields.Discord) && !SameText(incoming.Discord, current.Discord)) yield return "discord";
        if (present.HasFlag(ImportFields.Notes) && !SameText(Exporter.OneLine(incoming.Notes), Exporter.OneLine(current.Notes))) yield return "notes";
        if (present.HasFlag(ImportFields.Tags) && TagList.Join(TagList.Parse(incoming.Tags)) != TagList.Join(TagList.Parse(current.Tags))) yield return "tags";
    }

    private static void CopyFields(Venue from, Venue to, ImportFields present)
    {
        if (present.HasFlag(ImportFields.Hours))
        {
            to.OpenTime = from.OpenTime;
            to.CloseTime = from.CloseTime;
            to.OpenZone = from.OpenZone;
            to.CloseZone = from.CloseZone;
        }

        if (present.HasFlag(ImportFields.Days)) to.Days = from.Days;
        if (present.HasFlag(ImportFields.Location)) to.Location = from.Location;

        if (present.HasFlag(ImportFields.Address))
        {
            to.World = from.World;
            to.District = from.District;
            to.Ward = from.Ward;
            to.Plot = from.Plot;
            to.Kind = from.Kind;
            to.Unit = from.Unit;
            to.Subdivision = from.Subdivision;
        }

        if (present.HasFlag(ImportFields.Website)) to.Website = from.Website;
        if (present.HasFlag(ImportFields.Discord)) to.Discord = from.Discord;
        if (present.HasFlag(ImportFields.Notes)) to.Notes = from.Notes;
        if (present.HasFlag(ImportFields.Tags)) to.Tags = from.Tags;
    }

    private static bool SameText(string? a, string? b) =>
        string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.Ordinal);

    private static bool SameAddress(Venue a, Venue b) =>
        string.Equals(Address.Describe(a), Address.Describe(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Same minutes (24:00 and 00:00 close alike) and the same zones once resolved ("" = this system's zone).</summary>
    private static bool SameHours(Venue a, Venue b) =>
        SameClock(a.OpenTime, b.OpenTime, false) && SameClock(a.CloseTime, b.CloseTime, true) &&
        SameZone(a.OpenZone, b.OpenZone) && SameZone(a.CloseZone, b.CloseZone);

    private static bool SameClock(string? a, string? b, bool closing)
    {
        if (ClockText.TryParse(a, out var x, out _, closing) && ClockText.TryParse(b, out var y, out _, closing))
            return x % ClockText.EndOfDay == y % ClockText.EndOfDay;

        return string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameZone(string? a, string? b)
    {
        var x = ZoneBook.ResolveOrNull(a);
        var y = ZoneBook.ResolveOrNull(b);
        if (x is not null && y is not null)
            return string.Equals(ZoneBook.IanaId(x), ZoneBook.IanaId(y), StringComparison.OrdinalIgnoreCase);

        return string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A clock read by <see cref="ClockText"/>, stored as "21:00"; unreadable text is kept as typed.</summary>
    internal static string Normal(string text, bool closing) =>
        ClockText.TryParse(text, out var minutes, out _, closing) ? ClockText.Format(minutes, true) : text.Trim();
}

/// <summary>Reads the text <see cref="Exporter.Build"/> writes.</summary>
internal static class ExportReader
{
    private static readonly Regex Header = new(@"^([0-9]{1,4})\. (.+)$", RegexOptions.Compiled);
    private static readonly Regex Field = new(@"^ {3}([A-Za-z]+) +(.*)$", RegexOptions.Compiled);

    private static readonly Regex KnownHours = new(
        @"^(?<open>[0-9]{1,2}:[0-9]{2}(?: [AP]M)?)-(?<close>[0-9]{1,2}:[0-9]{2}(?: [AP]M)?) (?<zone>.+?)  ->  ",
        RegexOptions.Compiled);

    private static readonly Regex Legacy = new(
        @"^/li (?:(?<world>[a-z0-9]+) )?(?<district>lavender|goblet|mist|shirogane|empyreum) (?<ward>[0-9]{1,2}) (?<plot>[0-9]{1,2})$",
        RegexOptions.Compiled);

    private const string NotConverted = " (not converted: ";

    public static List<ImportItem> Read(string[] lines, List<string> problems)
    {
        var items = new List<ImportItem>();
        string? name = null;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Flush()
        {
            if (name is null) return;
            var item = Build(name, fields, out var problem);
            if (item is null) problems.Add(name + Importer.ReasonSeparator + problem);
            else items.Add(item);
            name = null;
            fields.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            var header = Header.Match(line);
            if (header.Success)
            {
                Flush();
                name = StripStatus(header.Groups[2].Value);
                continue;
            }

            var field = Field.Match(line);
            if (name is not null && field.Success) fields.TryAdd(field.Groups[1].Value, field.Groups[2].Value.Trim());
        }

        Flush();
        return items;
    }

    /// <summary>"Jade Parlour   [OPEN - CLOSES IN 5H]" -&gt; "Jade Parlour".</summary>
    private static string StripStatus(string text)
    {
        var at = text.LastIndexOf("   [", StringComparison.Ordinal);
        return (at > 0 && text.EndsWith(']') ? text[..at] : text).Trim();
    }

    private static ImportItem? Build(string name, Dictionary<string, string> fields, out string problem)
    {
        problem = string.Empty;
        var venue = new Venue { Name = name == "Untitled venue" ? string.Empty : name };
        var present = ImportFields.None;

        if (!fields.TryGetValue("Hours", out var hours))
        {
            problem = "no Hours line.";
            return null;
        }

        fields.TryGetValue("Zone", out var zoneLine);
        if (!ReadHours(hours, zoneLine, venue, out problem)) return null;
        present |= ImportFields.Hours;

        if (fields.TryGetValue("Days", out var days))
        {
            if (!ReadDays(days, out var mask))
            {
                problem = "days \"" + days + "\" not understood.";
                return null;
            }

            venue.Days = mask;
            present |= ImportFields.Days;
        }

        if (fields.TryGetValue("Location", out var location))
        {
            venue.Location = location;
            present |= ImportFields.Location;
        }

        if (fields.TryGetValue("Address", out var address))
        {
            if (!Address.TryParse(address, venue))
            {
                problem = "address \"" + address + "\" not understood.";
                return null;
            }

            present |= ImportFields.Address;
        }
        else if (fields.TryGetValue("Travel", out var travel) && Legacy.Match(travel) is { Success: true } li)
        {
            // An export made before the Address line: the /li command still names the house.
            var world = li.Groups["world"].Value;
            venue.World = world.Length == 0 ? string.Empty : char.ToUpperInvariant(world[0]) + world[1..];
            venue.District = Districts.Match(li.Groups["district"].Value) ?? string.Empty;
            venue.Ward = int.Parse(li.Groups["ward"].Value, CultureInfo.InvariantCulture);
            venue.Plot = int.Parse(li.Groups["plot"].Value, CultureInfo.InvariantCulture);
            if (venue.Ward is < 1 or > Districts.MaxWard || venue.Plot is < 1 or > Districts.MaxPlot)
            {
                problem = "travel line \"" + travel + "\" is out of range.";
                return null;
            }

            present |= ImportFields.Address;
        }

        if (fields.TryGetValue("Website", out var website))
        {
            venue.Website = website;
            present |= ImportFields.Website;
        }

        if (fields.TryGetValue("Discord", out var discord))
        {
            venue.Discord = discord;
            present |= ImportFields.Discord;
        }

        if (fields.TryGetValue("Notes", out var notes))
        {
            venue.Notes = notes;
            present |= ImportFields.Notes;
        }

        if (fields.TryGetValue("Tags", out var tags))
        {
            venue.Tags = TagList.Join(TagList.Parse(tags));
            present |= ImportFields.Tags;
        }

        return new ImportItem { Venue = venue, Present = present };
    }

    private static bool ReadHours(string hours, string? zoneLine, Venue venue, out string problem)
    {
        problem = string.Empty;

        string? openZone = null, closeZone = null;
        if (!string.IsNullOrWhiteSpace(zoneLine))
        {
            // "->", not " -> ": an empty side (the system clock) leaves "-> Asia/Tokyo" or "Asia/Tokyo ->" once the
            // field is trimmed. An empty side reads back as "", the system clock, as it was saved.
            var parts = zoneLine.Split("->", StringSplitOptions.TrimEntries);
            openZone = parts[0];
            closeZone = parts.Length > 1 ? parts[1] : parts[0];
        }

        var notConverted = hours.IndexOf(NotConverted, StringComparison.Ordinal);
        if (notConverted >= 0)
        {
            // Hours the exporter could not convert are shown as typed.
            var raw = hours[..notConverted];
            var dash = raw.IndexOf('-');
            venue.OpenTime = dash < 0 ? raw.Trim() : raw[..dash].Trim();
            venue.CloseTime = dash < 0 ? string.Empty : raw[(dash + 1)..].Trim();
            venue.OpenZone = openZone ?? string.Empty;
            venue.CloseZone = closeZone ?? string.Empty;
            return true;
        }

        var known = KnownHours.Match(hours);
        if (!known.Success)
        {
            problem = "hours \"" + hours + "\" not understood.";
            return false;
        }

        if (openZone is null)
        {
            var labels = known.Groups["zone"].Value.Split(" -> ", StringSplitOptions.TrimEntries);
            openZone = ZoneBook.FromLabel(labels[0]);
            closeZone = ZoneBook.FromLabel(labels.Length > 1 ? labels[1] : labels[0]);
            if (openZone is null || closeZone is null)
            {
                problem = "zone label " + known.Groups["zone"].Value + " names more than one zone (or none) and the text has no Zone line; " +
                          "export it again with this version.";
                return false;
            }
        }

        if (!ClockText.TryParse(known.Groups["open"].Value, out var open, out _) ||
            !ClockText.TryParse(known.Groups["close"].Value, out var close, out _, allowEndOfDay: true))
        {
            problem = "hours \"" + hours + "\" not understood.";
            return false;
        }

        venue.OpenTime = ClockText.Format(open, true);
        venue.CloseTime = ClockText.Format(close, true);
        venue.OpenZone = openZone;
        venue.CloseZone = closeZone!;
        return true;
    }

    /// <summary>"every day", "no days", "Mon-Fri, Sun (ET)".</summary>
    internal static bool ReadDays(string text, out int mask)
    {
        mask = 0;
        var paren = text.IndexOf(" (", StringComparison.Ordinal);
        var body = (paren >= 0 ? text[..paren] : text).Trim();

        if (body.Equals("every day", StringComparison.OrdinalIgnoreCase))
        {
            mask = Weekdays.All;
            return true;
        }

        if (body.Equals("no days", StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var part in body.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length is < 1 or > 2 || !TryDay(ends[0], out var from)) return false;
            var to = from;
            if (ends.Length == 2 && !TryDay(ends[1], out to)) return false;

            mask |= DayRange(from, to);
        }

        return mask != 0;
    }

    internal static bool TryDay(string text, out DayOfWeek day)
    {
        foreach (var candidate in Weekdays.Order)
        {
            if (string.Equals(Weekdays.Short(candidate), text, StringComparison.OrdinalIgnoreCase))
            {
                day = candidate;
                return true;
            }
        }

        day = DayOfWeek.Sunday;
        return false;
    }

    /// <summary>Every day from <paramref name="from"/> to <paramref name="to"/> inclusive, wrapping past Sunday.</summary>
    internal static int DayRange(DayOfWeek from, DayOfWeek to)
    {
        var mask = 0;
        var day = (int)from;
        for (var guard = 0; guard < 7; guard++)
        {
            mask |= 1 << day;
            if (day == (int)to) break;
            day = (day + 1) % 7;
        }

        return mask;
    }
}

/// <summary>
/// Reads listing lines "Name - Fri/Sat 9pm-1am EST". Every part must read exactly one way: a clock without am/pm and
/// without a two-digit hour, a zone abbreviation that names several zones, a missing name, days or zone - each refuses
/// the line with its reason instead of guessing.
/// </summary>
internal static class ListingReader
{
    /// <summary>Abbreviations that name one clock. EST/PST and friends are read as the local US clock, which follows DST.</summary>
    private static readonly Dictionary<string, string> Zones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ET"] = "America/New_York",
        ["EST"] = "America/New_York",
        ["EDT"] = "America/New_York",
        ["CT"] = "America/Chicago",
        ["MT"] = "America/Denver",
        ["MDT"] = "America/Denver",
        ["PT"] = "America/Los_Angeles",
        ["PST"] = "America/Los_Angeles",
        ["PDT"] = "America/Los_Angeles",
        ["AKT"] = "America/Anchorage",
        ["AKST"] = "America/Anchorage",
        ["AKDT"] = "America/Anchorage",
        ["HST"] = "Pacific/Honolulu",
        ["UTC"] = "UTC",
        ["JST"] = "Asia/Tokyo",
        ["AEDT"] = "Australia/Sydney",
    };

    /// <summary>Abbreviations refused, with the readings that make them ambiguous.</summary>
    private static readonly Dictionary<string, string> Ambiguous = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CST"] = "US Central or China Standard Time - write CT or America/Chicago (US), Asia/Shanghai (China)",
        ["CDT"] = "US Central or Cuba Daylight Time - write CT or America/Chicago",
        ["MST"] = "Denver (which changes clocks) or Arizona (which does not) - write MT or America/Phoenix",
        ["IST"] = "India, Ireland or Israel - write Asia/Kolkata, Europe/Dublin or Asia/Jerusalem",
        ["BST"] = "British Summer Time or Bangladesh - write Europe/London or Asia/Dhaka",
        ["GMT"] = "UK clock or plain UTC+0 - write Europe/London or UTC",
        ["AEST"] = "Sydney (which changes clocks) or Brisbane (which does not) - write Australia/Sydney or Australia/Brisbane",
        ["AST"] = "Atlantic or Arabia Standard Time - write an IANA zone",
        ["CET"] = "several European zones - write an IANA zone such as Europe/Paris",
        ["CEST"] = "several European zones - write an IANA zone such as Europe/Paris",
        ["EET"] = "several zones with different clock changes - write an IANA zone",
        ["EEST"] = "several zones with different clock changes - write an IANA zone",
    };

    // Atomic: "tues" could otherwise also be "tue" + "s", "thurs" "thur" + "s", and every such choice is retried when
    // the end of a long day list fails to match - seconds to minutes per pasted line, on the game thread. Full names
    // come first in the alternation, so the atomic group still takes the longest name.
    private const string Day =
        "(?>(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tues|tue|wed|thurs|thur|thu|fri|sat|sun)s?)";

    /// <summary>Backstop only: no listing pattern should come near it. A line that hits it is refused.</summary>
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private const string Range = Day + @"(?:\s*(?:-|–|—|\bto\b)\s*" + Day + ")?";

    private static readonly Regex DaysAtEnd = new(
        @"(?<![A-Za-z])(?<days>daily|every\s*day|nightly|" + Range + @"(?:\s*(?:,|/|&|\+|\band\b)\s*" + Range + ")*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, MatchTimeout);

    private static readonly Regex DayToken = new(Day, RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Time = new(@"[0-9]{1,2}(?:[:.][0-9]{2})?\s*(?:[ap]\.?m\.?)?", RegexOptions.IgnoreCase);

    private static readonly Regex HoursAtEnd = new(
        @"(?<![0-9:.])(?<open>[0-9]{1,2}(?:[:.][0-9]{2})?\s*(?:[ap]\.?m\.?)?)\s*(?:-|–|—|\bto\b)\s*(?<close>[0-9]{1,2}(?:[:.][0-9]{2})?\s*(?:[ap]\.?m\.?)?)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase, MatchTimeout);

    private static readonly Regex Meridiem = new(@"[ap]\.?m\.?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static List<ImportItem> Read(string[] lines, List<string> problems)
    {
        var items = new List<ImportItem>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            var item = ReadLine(line, out var problem);
            if (item is null) problems.Add(line + Importer.ReasonSeparator + problem);
            else items.Add(item);
        }

        return items;
    }

    internal static ImportItem? ReadLine(string line, out string problem)
    {
        try
        {
            return ReadLineCore(line, out problem);
        }
        catch (RegexMatchTimeoutException)
        {
            problem = "line too long or too unusual to read - shorten the day list.";
            return null;
        }
    }

    private static ImportItem? ReadLineCore(string line, out string problem)
    {
        problem = string.Empty;

        // 1. The zone: the last word.
        var cut = line.LastIndexOf(' ');
        var zoneWord = (cut < 0 ? line : line[(cut + 1)..]).Trim().Trim('(', ')', '.', ',', ';');
        if (zoneWord.Length == 0 || zoneWord.Any(char.IsDigit) || cut < 0)
        {
            problem = "no timezone after the hours (like 9pm-1am ET).";
            return null;
        }

        if (Ambiguous.TryGetValue(zoneWord, out var why))
        {
            problem = zoneWord + " is ambiguous: " + why + ".";
            return null;
        }

        string zone;
        var note = string.Empty;
        if (Zones.TryGetValue(zoneWord, out var mapped))
        {
            zone = mapped;
            if (zoneWord.Length == 3 && zoneWord[1] is 'S' or 's' or 'D' or 'd' && mapped.StartsWith("America/", StringComparison.Ordinal))
                note = zoneWord.ToUpperInvariant() + " read as the local US clock (" + mapped + "), which follows daylight saving.";
        }
        else if (zoneWord.Contains('/') && ZoneBook.ResolveOrNull(zoneWord) is { } named)
        {
            zone = ZoneBook.IanaId(named);
        }
        else
        {
            problem = "unknown timezone \"" + zoneWord + "\" - use ET, CT, MT, PT, UTC, JST or an IANA zone like Europe/London.";
            return null;
        }

        // 2. The hours, right before the zone.
        var rest = line[..cut].TrimEnd();
        var hours = HoursAtEnd.Match(rest);
        if (!hours.Success)
        {
            problem = "no opening hours before the timezone (like 9pm-1am).";
            return null;
        }

        if (!ReadClock(hours.Groups["open"].Value, false, out var open, out problem) ||
            !ReadClock(hours.Groups["close"].Value, true, out var close, out problem))
        {
            return null;
        }

        // 3. The days, right before the hours.
        var head = rest[..hours.Index].TrimEnd();
        var days = DaysAtEnd.Match(head);
        if (!days.Success)
        {
            problem = "no opening days before the hours (like Fri, Fri/Sat, Mon-Thu or daily).";
            return null;
        }

        var mask = ReadDays(days.Groups["days"].Value);
        if (mask == 0)
        {
            problem = "days \"" + days.Groups["days"].Value + "\" not understood.";
            return null;
        }

        // 4. The name: everything before the days, without the separator.
        var name = head[..days.Index].Trim().TrimEnd('-', '–', '—', ':', '|', ',').Trim();
        if (name.Length == 0)
        {
            problem = "no venue name before the days.";
            return null;
        }

        var venue = new Venue
        {
            Name = name,
            OpenTime = ClockText.Format(open, true),
            CloseTime = ClockText.Format(close, true),
            OpenZone = zone,
            CloseZone = zone,
            Days = mask,
        };

        return new ImportItem { Venue = venue, Present = ImportFields.Hours | ImportFields.Days, Note = note };
    }

    /// <summary>A side with am/pm, or a two-digit 24-hour clock ("21:00", "09:30"). "9" or "9:00" could be either.</summary>
    private static bool ReadClock(string text, bool closing, out int minutes, out string problem)
    {
        minutes = 0;
        problem = string.Empty;
        var token = text.Trim();

        var hasMeridiem = Meridiem.IsMatch(token);
        var twoDigit24 = token.Length == 5 && token[2] is ':' or '.' && token.Take(2).All(char.IsAsciiDigit);
        if (!hasMeridiem && !twoDigit24)
        {
            problem = "\"" + token + "\" could be morning or evening - add am/pm, or write a 24-hour time like 21:00.";
            return false;
        }

        if (!ClockText.TryParse(token, out minutes, out var error, closing))
        {
            problem = error;
            return false;
        }

        return true;
    }

    private static int ReadDays(string text)
    {
        var lowered = text.Trim().ToLowerInvariant();
        if (lowered is "daily" or "nightly" || Regex.IsMatch(lowered, @"^every\s*day$")) return Weekdays.All;

        var mask = 0;
        var parts = Regex.Split(lowered, @"\s*(?:,|/|&|\+|\band\b)\s*");
        foreach (var part in parts)
        {
            if (part.Length == 0) continue;
            var ends = Regex.Split(part, @"\s*(?:-|–|—|\bto\b)\s*");
            if (ends.Length is < 1 or > 2 || !TryDay(ends[0], out var from)) return 0;
            var to = from;
            if (ends.Length == 2 && !TryDay(ends[1], out to)) return 0;
            mask |= ExportReader.DayRange(from, to);
        }

        return mask;
    }

    private static bool TryDay(string word, out DayOfWeek day)
    {
        day = DayOfWeek.Sunday;
        var w = word.Trim();
        if (w.Length < 3 || !DayToken.IsMatch(w)) return false;
        return ExportReader.TryDay(w[..3], out day);
    }
}
