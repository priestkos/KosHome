using System;
using System.Collections.Generic;
using System.Globalization;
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
    public static bool HasAddress(Venue venue) =>
        venue.Ward is > 0 and <= Districts.MaxWard && venue.Plot is > 0 and <= Districts.MaxPlot &&
        Districts.Keyword(venue.District) is not null;

    /// <summary>
    /// Lifestream syntax, taken from the plugin's own /li help text:
    ///   /li &lt;district&gt; &lt;ward&gt; &lt;plot&gt;              - current world
    ///   /li &lt;world&gt; &lt;district&gt; &lt;ward&gt; &lt;plot&gt;      - another world
    /// Null when the address is incomplete: a wrong command is worse than none.
    /// </summary>
    public static string? Command(Venue venue)
    {
        if (!HasAddress(venue)) return null;

        var keyword = Districts.Keyword(venue.District)!;
        var parts = new List<string> { "/li" };

        var world = NormalizeWorld(venue.World);
        if (world.Length > 0) parts.Add(world);

        parts.Add(keyword);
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

        if (string.IsNullOrWhiteSpace(venue.Location))
            return "Add a district, ward and plot (or just a location) to get a travel command.";

        return venue.Location.Trim();
    }
}
