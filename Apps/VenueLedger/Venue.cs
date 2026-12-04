using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KosHome.Apps.VenueLedger;

/// <summary>
/// One venue in the ledger. Deliberately free of every Dalamud type so this file compiles into the
/// offline harness (tools/LogicTests) and runs with no game, no Dalamud and no dev distrib.
/// </summary>
public sealed class Venue
{
    /// <summary>Stable across edits so the selected row survives a rename, reorder or reload.</summary>
    public string Id { get; set; } = NewId();

    public string Name { get; set; } = string.Empty;

    /// <summary>Free text shown to the reader, e.g. "Ward 12, Plot 30, Lavender Beds, Mateus".</summary>
    public string Location { get; set; } = string.Empty;

    // ---- optional structured address: this is what makes the /li command possible ----
    public string World { get; set; } = string.Empty;

    /// <summary>District display name, one of <see cref="Districts.Names"/>. Empty means unset.</summary>
    public string District { get; set; } = string.Empty;

    /// <summary>0 means unset.</summary>
    public int Ward { get; set; }

    /// <summary>0 means unset.</summary>
    public int Plot { get; set; }

    public string Website { get; set; } = string.Empty;
    public string Discord { get; set; } = string.Empty;

    /// <summary>Wall-clock text as typed ("20:00", "8pm", "2000"). Parsed on every read, never baked into a row.</summary>
    public string OpenTime { get; set; } = "20:00";

    /// <summary>IANA id when known ("Asia/Tokyo"), Windows id otherwise. Empty means the system timezone.</summary>
    public string OpenZone { get; set; } = string.Empty;

    public string CloseTime { get; set; } = "02:00";
    public string CloseZone { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// Opening weekdays as a <see cref="Weekdays"/> bitmask (bit n = <see cref="DayOfWeek"/> n), read in the opening
    /// time's zone: a Fri 22:00-02:00 ET session belongs to Friday ET. A config saved before this field existed has no
    /// value for it, so the initializer applies and the venue keeps opening every day.
    /// </summary>
    public int Days { get; set; } = Weekdays.All;

    /// <summary>Favourites can raise an "opens soon" alert. Absent in older configs, so false.</summary>
    public bool Favourite { get; set; }

    /// <summary>Free-form tags as typed, comma separated ("club, café"). A string, not a list, so a saved config
    /// can never grow duplicates on load (Json.NET appends to an initialised list).</summary>
    public string Tags { get; set; } = string.Empty;

    /// <summary>What the address points at: a house plot (the default for older configs), an apartment or an FC room.</summary>
    public PropertyKind Kind { get; set; } = PropertyKind.House;

    /// <summary>Apartment number or FC room number. 0 means unset.</summary>
    public int Unit { get; set; }

    /// <summary>The apartment building in the ward's subdivision.</summary>
    public bool Subdivision { get; set; }

    public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 10);

    /// <summary>Never blank, so an empty row is still selectable in the list.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Untitled venue" : Name.Trim();

    /// <summary>A copy gets a fresh id but keeps everything else, for "duplicate".</summary>
    public Venue Copy()
    {
        var copy = (Venue)MemberwiseClone();
        copy.Id = NewId();
        copy.Name = DisplayName + " (copy)";
        return copy;
    }
}

/// <summary>Saved as a number: values are pinned, append only.</summary>
public enum PropertyKind
{
    House = 0,
    Apartment = 1,
    FcRoom = 2,
}

/// <summary>Free-form venue tags kept as one comma-separated string.</summary>
public static class TagList
{
    private static readonly char[] Separators = { ',', ';' };

    /// <summary>Trimmed, empty pieces dropped, duplicates (any case) dropped; the first spelling wins.</summary>
    public static IReadOnlyList<string> Parse(string? text)
    {
        var tags = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return tags;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var piece in text.Split(Separators))
        {
            var tag = piece.Trim();
            if (tag.Length > 0 && seen.Add(tag)) tags.Add(tag);
        }

        return tags;
    }

    public static string Join(IEnumerable<string> tags) => string.Join(", ", tags);

    /// <summary>Whole-tag match, any case: "club" does not match "clubhouse".</summary>
    public static bool Has(string? tags, string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var needle = tag.Trim();
        foreach (var candidate in Parse(tags))
        {
            if (string.Equals(candidate, needle, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}

/// <summary>
/// The structured address as one line, for display and export: "World Mateus · Mist · Ward 5 · Apartment 12 (subdivision)".
/// Each part carries its own word, so the line reads back without guessing.
/// </summary>
public static class Address
{
    /// <summary>Upper bound for an apartment or room number; Lifestream's own address book clamps apartments to 1-9999.</summary>
    public const int MaxUnit = 9999;

    public const string Separator = " · ";

    public static string Describe(Venue venue)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(venue.World)) parts.Add("World " + venue.World.Trim());
        if (Districts.Keyword(venue.District) is not null) parts.Add(venue.District);
        if (venue.Ward is > 0 and <= Districts.MaxWard) parts.Add("Ward " + venue.Ward.ToString(CultureInfo.InvariantCulture));
        if (venue.Kind != PropertyKind.Apartment && venue.Plot is > 0 and <= Districts.MaxPlot)
            parts.Add("Plot " + venue.Plot.ToString(CultureInfo.InvariantCulture));

        var unit = venue.Unit is > 0 and <= MaxUnit ? " " + venue.Unit.ToString(CultureInfo.InvariantCulture) : string.Empty;
        switch (venue.Kind)
        {
            case PropertyKind.Apartment:
                parts.Add("Apartment" + unit + (venue.Subdivision ? " (subdivision)" : string.Empty));
                break;
            case PropertyKind.FcRoom:
                parts.Add("FC room" + unit);
                break;
        }

        return string.Join(Separator, parts);
    }

    /// <summary>Reads a <see cref="Describe"/> line into <paramref name="into"/>. False (and nothing written) on any unknown part.</summary>
    public static bool TryParse(string? line, Venue into)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;

        var world = string.Empty;
        var district = string.Empty;
        int ward = 0, plot = 0, unit = 0;
        var kind = PropertyKind.House;
        var subdivision = false;

        foreach (var raw in line.Split(Separator.Trim(), StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var part = raw;
            if (part.StartsWith("World ", StringComparison.OrdinalIgnoreCase))
            {
                world = part[6..].Trim();
                if (world.Length == 0) return false;
                continue;
            }

            if (Districts.Match(part) is { } matched)
            {
                district = matched;
                continue;
            }

            if (TryNumber(part, "Ward", 1, Districts.MaxWard, out var wardNumber))
            {
                ward = wardNumber;
                continue;
            }

            if (TryNumber(part, "Plot", 1, Districts.MaxPlot, out var plotNumber))
            {
                plot = plotNumber;
                continue;
            }

            if (part.StartsWith("Apartment", StringComparison.OrdinalIgnoreCase))
            {
                kind = PropertyKind.Apartment;
                part = part[9..].Trim();
                if (part.EndsWith("(subdivision)", StringComparison.OrdinalIgnoreCase))
                {
                    subdivision = true;
                    part = part[..^13].Trim();
                }

                if (part.Length > 0 && !TryUnit(part, out unit)) return false;
                continue;
            }

            if (part.StartsWith("FC room", StringComparison.OrdinalIgnoreCase))
            {
                kind = PropertyKind.FcRoom;
                part = part[7..].Trim();
                if (part.Length > 0 && !TryUnit(part, out unit)) return false;
                continue;
            }

            return false;
        }

        into.World = world;
        into.District = district;
        into.Ward = ward;
        into.Plot = plot;
        into.Kind = kind;
        into.Unit = unit;
        into.Subdivision = subdivision;
        return true;
    }

    private static bool TryNumber(string part, string word, int min, int max, out int value)
    {
        value = 0;
        if (!part.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase)) return false;
        var digits = part[(word.Length + 1)..].Trim();
        return digits.Length is > 0 and <= 4 && digits.All(c => c is >= '0' and <= '9') &&
               int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
    }

    private static bool TryUnit(string digits, out int value)
    {
        value = 0;
        return digits.Length is > 0 and <= 4 && digits.All(c => c is >= '0' and <= '9') &&
               int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= 1 and <= MaxUnit;
    }
}

/// <summary>A venue's opening days: bit n is <see cref="DayOfWeek"/> n (Sunday = bit 0, Saturday = bit 6).</summary>
public static class Weekdays
{
    public const int All = 0x7F;

    /// <summary>Monday first, the way a venue's schedule is usually written.</summary>
    public static readonly IReadOnlyList<DayOfWeek> Order = new[]
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
        DayOfWeek.Saturday, DayOfWeek.Sunday,
    };

    public static int Bit(DayOfWeek day) => 1 << (int)day;

    public static bool Includes(int days, DayOfWeek day) => (days & Bit(day)) != 0;

    public static int Set(int days, DayOfWeek day, bool on) => on ? days | Bit(day) : days & ~Bit(day);

    public static string Short(DayOfWeek day) => day.ToString().Substring(0, 3);

    /// <summary>"every day", "Fri", "Fri, Sat", "Mon-Fri", "no days". Runs of three or more collapse to a range.</summary>
    public static string Describe(int days)
    {
        days &= All;
        if (days == All) return "every day";
        if (days == 0) return "no days";

        var parts = new List<string>();
        var i = 0;
        while (i < Order.Count)
        {
            if (!Includes(days, Order[i]))
            {
                i++;
                continue;
            }

            var start = i;
            while (i + 1 < Order.Count && Includes(days, Order[i + 1])) i++;

            var run = i - start + 1;
            if (run >= 3) parts.Add(Short(Order[start]) + "-" + Short(Order[i]));
            else
            {
                for (var k = start; k <= i; k++) parts.Add(Short(Order[k]));
            }

            i++;
        }

        return string.Join(", ", parts);
    }
}

/// <summary>The five residential districts, and the keyword Lifestream expects for each.</summary>
public static class Districts
{
    public const string LavenderBeds = "Lavender Beds";
    public const string Goblet = "The Goblet";
    public const string Mist = "Mist";
    public const string Shirogane = "Shirogane";
    public const string Empyreum = "Empyreum";

    public static readonly IReadOnlyList<string> Names = new[] { LavenderBeds, Goblet, Mist, Shirogane, Empyreum };

    /// <summary>Wards per district and plots per ward (30 main + 30 subdivision) - the range the editor already allows.</summary>
    public const int MaxWard = 30;

    public const int MaxPlot = 60;

    /// <summary>
    /// Every spelling that names exactly one district: the display name with or without "The", and the Lifestream
    /// keyword. Nothing partial - "s" or "Beds" must not become a district, or /li builds a command for the wrong place.
    /// </summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lavender Beds"] = LavenderBeds,
        ["The Lavender Beds"] = LavenderBeds,
        ["lavender"] = LavenderBeds,
        ["The Goblet"] = Goblet,
        ["Goblet"] = Goblet,
        ["Mist"] = Mist,
        ["The Mist"] = Mist,
        ["Shirogane"] = Shirogane,
        ["Empyreum"] = Empyreum,
        ["The Empyreum"] = Empyreum,
    };

    /// <summary>
    /// Lifestream's own help documents "/li lavender 1 30", "/li goblet 1 30", "/li mist 1 30", so the
    /// keyword is the district name without its article. Null when the district is unset/unknown.
    /// </summary>
    public static string? Keyword(string? district) => district switch
    {
        LavenderBeds => "lavender",
        Goblet => "goblet",
        Mist => "mist",
        Shirogane => "shirogane",
        Empyreum => "empyreum",
        _ => null,
    };

    /// <summary>Maps a district name or known alias (any case, spaces collapsed) onto the canonical display name.</summary>
    public static string? Match(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed)) return null;
        var needle = string.Join(' ', typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return Aliases.TryGetValue(needle, out var name) ? name : null;
    }
}

/// <summary>Gatekeeper for the Open buttons: the result goes to shell execute, so only known schemes pass.</summary>
public static class Links
{
    /// <summary>A bare "venue.com" gains https://; anything that is not an absolute http, https or discord URL is null.</summary>
    public static string? Normalize(string? url)
    {
        var target = url?.Trim() ?? string.Empty;
        if (target.Length == 0) return null;
        if (!target.Contains("://", StringComparison.Ordinal)) target = "https://" + target;

        return Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "discord"
            ? uri.AbsoluteUri
            : null;
    }
}

/// <summary>Builds the Lifestream chat command for a venue's address.</summary>
public static class Travel
{
    /// <summary>
    /// Highest apartment number a /li command can carry: Lifestream's parser reads the number as "[0-9]{1,2}"
    /// (Utils.ReplaceAddressBookRegex, %numeric) and does not anchor the end, so "apartment 100" would be read as 10.
    /// </summary>
    public const int MaxApartment = 99;

    /// <summary>
    /// A house plot (or an FC room, which the command takes to its house) needs district, ward and plot; an apartment
    /// needs district, ward and an apartment number Lifestream can read (1 to <see cref="MaxApartment"/>).
    /// </summary>
    public static bool HasAddress(Venue venue) =>
        venue.Ward is > 0 and <= Districts.MaxWard &&
        Districts.Keyword(venue.District) is not null &&
        (venue.Kind == PropertyKind.Apartment
            ? venue.Unit is > 0 and <= MaxApartment
            : venue.Plot is > 0 and <= Districts.MaxPlot);

    /// <summary>
    /// Lifestream syntax. Houses, from the plugin's own /li help text (Lang.cs):
    ///   /li &lt;district&gt; &lt;ward&gt; &lt;plot&gt;              - current world
    ///   /li &lt;world&gt; &lt;district&gt; &lt;ward&gt; &lt;plot&gt;      - another world
    /// Apartments, from the parser /li runs (Utils.TryParseAddressBookEntry, Lifestream d4780877, Utils.cs:1163-1195),
    /// whose apartment patterns need the "W" and "apartment" words; the subdivision word sits between them:
    ///   /li [&lt;world&gt;] &lt;district&gt; w&lt;ward&gt; [subdivision ]apartment &lt;n&gt;
    /// The same words as the address Lifestream copies from its address book (AddressBookEntry.cs:64). Without a world,
    /// Lifestream retries with the current world, as for houses. Null when the address is incomplete: a wrong command is
    /// worse than none.
    /// </summary>
    public static string? Command(Venue venue)
    {
        if (!HasAddress(venue)) return null;

        var keyword = Districts.Keyword(venue.District)!;
        var parts = new List<string> { "/li" };

        var world = NormalizeWorld(venue.World);
        if (world.Length > 0) parts.Add(world);

        parts.Add(keyword);
        if (venue.Kind == PropertyKind.Apartment)
        {
            parts.Add("w" + venue.Ward.ToString(CultureInfo.InvariantCulture));
            if (venue.Subdivision) parts.Add("subdivision");
            parts.Add("apartment");
            parts.Add(venue.Unit.ToString(CultureInfo.InvariantCulture));
            return string.Join(' ', parts);
        }

        parts.Add(venue.Ward.ToString(CultureInfo.InvariantCulture));
        parts.Add(venue.Plot.ToString(CultureInfo.InvariantCulture));
        return string.Join(' ', parts);
    }

    /// <summary>"Mateus" -&gt; "mateus". Worlds have no spaces, so only case and strays need clearing.</summary>
    public static string NormalizeWorld(string? world)
    {
        if (string.IsNullOrWhiteSpace(world)) return string.Empty;

        var sb = new StringBuilder(world.Length);
        foreach (var c in world.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>The human line under the field: what the button will actually put on the clipboard.</summary>
    public static string Preview(Venue venue)
    {
        var command = Command(venue);
        if (command is not null) return command;

        if (!string.IsNullOrWhiteSpace(venue.Location)) return venue.Location.Trim();

        var address = Address.Describe(venue);
        if (venue.Kind == PropertyKind.Apartment && address.Length > 0) return address;

        return "Add a district, ward and plot (or just a location) to get a travel command.";
    }
}
