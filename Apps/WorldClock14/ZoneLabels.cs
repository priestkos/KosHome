using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.WorldClock14;

/// <summary>
/// "/tz 8pm JST": a zone named after the time reads the time in that zone. The user's own zone labels are tried first
/// (case-insensitive, multi-word labels too), then a small table of common abbreviations. A name that could mean more
/// than one zone (CST, IST, ...) is refused with the options listed, never guessed.
/// </summary>
public static class ZoneLabels
{
    /// <summary>One meaning of an abbreviation: who uses it, and the zone it stands for.</summary>
    public sealed record Meaning(string Who, TimeZoneEntry Entry)
    {
        public string Describe() => $"{Who} ({Entry.Describe()})";
    }

    // Season-neutral names follow the region's clock (ET is EST or EDT as the date needs). A seasonal name (EST, PDT)
    // means its fixed offset all year, which is what it says, and the echo shows the offset.
    private static readonly Dictionary<string, Meaning[]> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UTC"] = One("Coordinated Universal Time", TimeZoneEntry.Fixed("UTC", 0)),
        ["GMT"] = One("Greenwich Mean Time", TimeZoneEntry.Fixed("GMT", 0)),
        ["JST"] = One("Japan", TimeZoneEntry.Iana("JST", "Asia/Tokyo")),
        ["KST"] = One("Korea", TimeZoneEntry.Iana("KST", "Asia/Seoul")),
        ["HKT"] = One("Hong Kong", TimeZoneEntry.Iana("HKT", "Asia/Hong_Kong")),
        ["SGT"] = One("Singapore", TimeZoneEntry.Iana("SGT", "Asia/Singapore")),
        ["AET"] = One("Australia East", TimeZoneEntry.Iana("AET", "Australia/Sydney")),
        ["NZT"] = One("New Zealand", TimeZoneEntry.Iana("NZT", "Pacific/Auckland")),
        ["UK"] = One("United Kingdom", TimeZoneEntry.Iana("UK", "Europe/London")),
        ["CE"] = One("Central Europe", TimeZoneEntry.Iana("CE", "Europe/Berlin")),
        ["ET"] = One("US Eastern", TimeZoneEntry.Iana("ET", "America/New_York")),
        ["CT"] = One("US Central", TimeZoneEntry.Iana("CT", "America/Chicago")),
        ["MT"] = One("US Mountain", TimeZoneEntry.Iana("MT", "America/Denver")),
        ["PT"] = One("US Pacific", TimeZoneEntry.Iana("PT", "America/Los_Angeles")),
        ["EST"] = One("US Eastern Standard", TimeZoneEntry.Fixed("EST", -5 * 60)),
        ["EDT"] = One("US Eastern Daylight", TimeZoneEntry.Fixed("EDT", -4 * 60)),
        ["CDT"] = One("US Central Daylight", TimeZoneEntry.Fixed("CDT", -5 * 60)),
        ["MDT"] = One("US Mountain Daylight", TimeZoneEntry.Fixed("MDT", -6 * 60)),
        ["PST"] = One("US Pacific Standard", TimeZoneEntry.Fixed("PST", -8 * 60)),
        ["PDT"] = One("US Pacific Daylight", TimeZoneEntry.Fixed("PDT", -7 * 60)),
        ["CET"] = One("Central European Standard", TimeZoneEntry.Fixed("CET", 60)),
        ["CEST"] = One("Central European Summer", TimeZoneEntry.Fixed("CEST", 120)),
        ["IST"] = new[]
        {
            new Meaning("India", TimeZoneEntry.Iana("IST", "Asia/Kolkata")),
            new Meaning("Ireland", TimeZoneEntry.Iana("IST", "Europe/Dublin")),
            new Meaning("Israel", TimeZoneEntry.Iana("IST", "Asia/Jerusalem")),
        },
        ["CST"] = new[]
        {
            new Meaning("US Central", TimeZoneEntry.Iana("CST", "America/Chicago")),
            new Meaning("China", TimeZoneEntry.Iana("China", "Asia/Shanghai")),
            new Meaning("Cuba", TimeZoneEntry.Iana("CST", "America/Havana")),
        },
        ["MST"] = new[]
        {
            new Meaning("US Mountain Standard", TimeZoneEntry.Fixed("MST", -7 * 60)),
            new Meaning("Malaysia", TimeZoneEntry.Iana("MST", "Asia/Kuala_Lumpur")),
        },
        ["BST"] = new[]
        {
            new Meaning("British Summer Time", TimeZoneEntry.Fixed("BST", 60)),
            new Meaning("Bangladesh", TimeZoneEntry.Iana("BST", "Asia/Dhaka")),
        },
        ["AST"] = new[]
        {
            new Meaning("Atlantic", TimeZoneEntry.Fixed("AST", -4 * 60)),
            new Meaning("Arabia", TimeZoneEntry.Iana("AST", "Asia/Riyadh")),
        },
    };

    private static Meaning[] One(string who, TimeZoneEntry entry) => new[] { new Meaning(who, entry) };

    /// <summary>Every abbreviation the table knows and what it may mean, for the harness and /tz help.</summary>
    public static IReadOnlyDictionary<string, Meaning[]> Abbreviations => Table;

    /// <summary>
    /// Splits a zone name off <paramref name="input"/>: the last word(s), or the words just before trailing date words
    /// ("8pm JST tomorrow", "20:00 ET wed"). True with <paramref name="entry"/> null when there is none (the whole input
    /// is the time); true with an entry (a copy) and the input without the zone name in <paramref name="rest"/>; false
    /// with a message when the name is ambiguous, has a broken id, or has no time before it.
    /// </summary>
    public static bool TrySplit(string input, IReadOnlyList<TimeZoneEntry> zones, out string rest, out TimeZoneEntry? entry, out string error)
    {
        rest = input ?? string.Empty;
        entry = null;
        error = string.Empty;

        var all = rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        // Trailing date words stay with the time; the zone name may end just before them.
        var end = all.Length;
        while (end > 0 && TimeInput.IsDateWord(all[end - 1])) end--;
        var tail = all[end..];
        var tokens = all[..end];
        if (tokens.Length == 0 || TimeInput.IsTimeWord(tokens[^1])) return true;

        // The user's own labels: the longest one the input ends with.
        var bestLength = 0;
        List<TimeZoneEntry>? matches = null;
        foreach (var zone in zones)
        {
            if (zone is null || string.IsNullOrWhiteSpace(zone.Label)) continue;
            var words = zone.Label.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words.Length > tokens.Length || words.Length < bestLength) continue;
            if (!EndsWith(tokens, words)) continue;

            if (words.Length > bestLength)
            {
                bestLength = words.Length;
                matches = new List<TimeZoneEntry>();
            }

            matches!.Add(zone);
        }

        string name;
        if (matches is not null)
        {
            name = string.Join(" ", tokens[^bestLength..]);
            if (!FromList(name, matches, out entry, out error)) return false;
        }
        else
        {
            name = tokens[^1];
            if (!Table.TryGetValue(name, out var meanings)) return true; // not a zone name: the parser explains
            bestLength = 1;
            if (meanings.Length > 1)
            {
                error = Ambiguous(name, meanings);
                return false;
            }

            entry = meanings[0].Entry.Clone();
        }

        if (tokens.Length == bestLength)
        {
            entry = null;
            error = $"Add a time before {name} - e.g. 8pm {name}.";
            return false;
        }

        rest = string.Join(" ", tokens[..^bestLength].Concat(tail));
        return true;
    }

    private static bool EndsWith(string[] tokens, string[] words)
    {
        var offset = tokens.Length - words.Length;
        for (var i = 0; i < words.Length; i++)
        {
            if (!string.Equals(tokens[offset + i], words[i], StringComparison.OrdinalIgnoreCase)) return false;
        }

        return true;
    }

    /// <summary>One label may sit on several list entries; that is fine only while they are all the same zone.</summary>
    private static bool FromList(string name, List<TimeZoneEntry> matches, out TimeZoneEntry? entry, out string error)
    {
        entry = null;
        error = string.Empty;
        var distinct = new List<(TimeZoneEntry Entry, TimeZoneInfo Zone)>();
        foreach (var match in matches)
        {
            var zone = ZoneResolver.Resolve(match);
            if (zone is null)
            {
                error = $"{name} is in your zones but its id \"{match.Id}\" is an unknown zone - fix it in /tzconfig.";
                return false;
            }

            if (!distinct.Exists(d => Converter.SameZone(d.Zone, zone))) distinct.Add((match, zone));
        }

        if (distinct.Count > 1)
        {
            error = $"\"{name}\" is the label of more than one zone in your list: " +
                    string.Join(", ", distinct.Select(d => d.Entry.Describe())) + " - give them different labels in /tzconfig.";
            return false;
        }

        entry = BaseChoice.FromListEntry(distinct[0].Entry);
        return true;
    }

    private static string Ambiguous(string name, Meaning[] meanings) =>
        $"\"{name}\" could mean " + JoinOr(meanings.Select(m => m.Describe()).ToList()) +
        $", so it isn't guessed - add the one you mean to your zones with its own label in /tzconfig, then use that label.";

    private static string JoinOr(List<string> parts) => parts.Count switch
    {
        0 => string.Empty,
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + " or " + parts[^1],
    };
}
