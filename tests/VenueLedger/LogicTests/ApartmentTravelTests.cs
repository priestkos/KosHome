using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KosHome.Apps.VenueLedger;

namespace KosHome.Apps.VenueLedger.LogicTests;

/// <summary>
/// Apartment travel commands, checked against a copy of the parser Lifestream's /li command runs.
/// Source: github.com/NightmareXIV/Lifestream @ d4780877826ab1042f6a587f94236bbd523a7aa0
///   Lifestream/Lifestream.cs:474        /li falls through to Utils.TryParseAddressBookEntry(arguments, ...)
///   Lifestream/Utils.cs:1148-1214       TryParseAddressBookEntry: five patterns tried in order, then a retry with
///                                       "&lt;current world&gt;, " prepended when the first pass fails
///   Lifestream/Utils.cs:1216-1226       ReplaceAddressBookRegex: the %worlds/%city/%delimiter/%numeric expansions
/// Agreeing second place: Lifestream/Data/AddressBookEntry.cs:64, the address string Lifestream copies from its address
/// book (TabAddressBook.cs:216): "{World}, {District}, W{Ward}[ subdivision], Apartment {n}".
/// </summary>
internal static partial class Program
{
    private sealed record LsEntry(string World, string City, int Ward, int Number, bool IsApartment, bool IsSubdivision);

    // Lifestream's public world list goes into %worlds; two are enough here because "[a-z]{3,30}" follows it anyway.
    private static string LsExpand(string pattern)
    {
        const string cities = "goblet|the goblet|lavender beds|the lavender beds|lavender|lb|empy|empyreum|shiro|shirogane|mist";
        const string worlds = "Mateus|Siren|[a-z]{3,30}";
        return pattern.Replace("%worlds", worlds)
            .Replace("%delimiter", @"[\s\.\,\-\(\)\t]{1,10}")
            .Replace("%optDelimiter", @"[\s\.\,\-\(\)\t]{0,10}")
            .Replace("%city", cities)
            .Replace("%shortDelimiter", @"[\s\.\-\t]{0,3}")
            .Replace("%numeric", "([0-9]{1,2})");
    }

    // (pattern, number group, isApartment, isSubdivision) in Lifestream's order.
    private static readonly (string Pattern, int Number, bool Apartment, bool Sub)[] LsPatterns =
    {
        (@"(%worlds)%delimiter(%city)%delimiter(W|ward)%shortDelimiter%numeric%delimiter(P|plot)%shortDelimiter%numeric", 6, false, false),
        (@"(%worlds)%delimiter(%city)%delimiter(W|ward)%shortDelimiter%numeric%optDelimiter(s|sub|subdivision)%delimiter(A|apartment)%shortDelimiter%numeric", 7, true, true),
        (@"(%worlds)%delimiter(%city)%delimiter(W|ward)%shortDelimiter%numeric%delimiter(A|apartment)%shortDelimiter%numeric%optDelimiter(s|sub|subdivision)", 6, true, true),
        (@"(%worlds)%delimiter(%city)%delimiter(W|ward)%shortDelimiter%numeric%delimiter(A|apartment)%shortDelimiter%numeric", 6, true, false),
        (@"(%worlds)%delimiter(%city)%delimiter(W|ward|)%shortDelimiter%numeric%delimiter(P|plot|)%shortDelimiter%numeric", 6, false, false),
    };

    /// <summary>What Lifestream's /li makes of a command; null if it would not parse an address at all.</summary>
    private static LsEntry? LifestreamParse(string command, string currentWorld = "Mateus")
    {
        var arguments = command.StartsWith("/li ", StringComparison.Ordinal) ? command[4..] : command;
        return LsTry(arguments) ?? LsTry(currentWorld + ", " + arguments);
    }

    private static LsEntry? LsTry(string s)
    {
        foreach (var (pattern, number, apartment, sub) in LsPatterns)
        {
            var m = Regex.Match(s, LsExpand(pattern), RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            var city = LsCity(m.Groups[2].Value);
            if (city is null) continue; // BuildAddressBookEntry returns null and the next pattern is tried
            return new LsEntry(m.Groups[1].Value, city, int.Parse(m.Groups[4].Value), int.Parse(m.Groups[number].Value), apartment, sub);
        }

        return null;
    }

    // Utils.ParseResidentialAetheryteKind, same order and substrings.
    private static string? LsCity(string s)
    {
        bool Has(params string[] keys) => keys.Any(k => s.Contains(k, StringComparison.OrdinalIgnoreCase));
        if (Has("mist")) return Districts.Mist;
        if (Has("goblet")) return Districts.Goblet;
        if (Has("empy")) return Districts.Empyreum;
        if (Has("shiro")) return Districts.Shirogane;
        if (Has("lavender", "beds", "lb")) return Districts.LavenderBeds;
        return null;
    }

    private static string Show(LsEntry? e) =>
        e is null ? "(no parse)" : $"{e.World}|{e.City}|W{e.Ward}|{(e.IsApartment ? "A" : "P")}{e.Number}|{(e.IsSubdivision ? "sub" : "main")}";

    private static void ApartmentTravel()
    {
        Section("apartment travel commands (Lifestream syntax)");

        // The harness itself: Lifestream's own copied address string parses the way its fields say.
        Eq(Show(LifestreamParse("Mateus, Mist, W5 subdivision, Apartment 12")), "Mateus|Mist|W5|A12|sub", "harness: Lifestream's copied address string");
        Eq(Show(LifestreamParse("Mateus, Mist, W5, Apartment 12")), "Mateus|Mist|W5|A12|main", "harness: main-building address string");
        Eq(Show(LifestreamParse("/li lavender 1 30")), "Mateus|Lavender Beds|W1|P30|main", "harness: Lifestream's help example, current world");

        // Main building, current world.
        var flat = new Venue { District = Districts.Mist, Ward = 5, Kind = PropertyKind.Apartment, Unit = 12 };
        Eq(Travel.Command(flat), "/li mist w5 apartment 12", "main building, current world");
        Eq(Show(LifestreamParse(Travel.Command(flat) ?? "")), "Mateus|Mist|W5|A12|main", "Lifestream reads it as ward 5, apartment 12");

        // Subdivision.
        flat.Subdivision = true;
        Eq(Travel.Command(flat), "/li mist w5 subdivision apartment 12", "subdivision building");
        Eq(Show(LifestreamParse(Travel.Command(flat) ?? "")), "Mateus|Mist|W5|A12|sub", "Lifestream reads the subdivision flag");

        // Another world: lowercased and trimmed exactly like the house form.
        var away = new Venue { World = " Siren ", District = Districts.LavenderBeds, Ward = 12, Kind = PropertyKind.Apartment, Unit = 3 };
        Eq(Travel.Command(away), "/li siren lavender w12 apartment 3", "another world");
        Eq(Show(LifestreamParse(Travel.Command(away) ?? "")), "siren|Lavender Beds|W12|A3|main", "Lifestream reads the world");
        away.Subdivision = true;
        away.District = Districts.Goblet;
        Eq(Travel.Command(away), "/li siren goblet w12 subdivision apartment 3", "another world, subdivision");
        Eq(Show(LifestreamParse(Travel.Command(away) ?? "")), "siren|The Goblet|W12|A3|sub", "Lifestream reads world + subdivision");

        // Every district and both buildings parse back to what was asked, for the full ward range and 1-99.
        var mismatches = 0;
        foreach (var district in Districts.Names)
        foreach (var world in new[] { "", "Mateus" })
        foreach (var sub in new[] { false, true })
        for (var ward = 1; ward <= Districts.MaxWard; ward++)
        foreach (var unit in new[] { 1, 9, 10, 42, 90, 99 })
        {
            var v = new Venue { World = world, District = district, Ward = ward, Kind = PropertyKind.Apartment, Unit = unit, Subdivision = sub };
            var got = LifestreamParse(Travel.Command(v) ?? "");
            if (got is null || got.City != district || got.Ward != ward || got.Number != unit || !got.IsApartment || got.IsSubdivision != sub)
                mismatches++;
        }

        Eq(mismatches, 0, "every district x world x building x ward x room parses back unchanged");

        // Plot plays no part in an apartment.
        Eq(Travel.Command(new Venue { District = Districts.Mist, Ward = 5, Plot = 0, Kind = PropertyKind.Apartment, Unit = 12 }),
            "/li mist w5 apartment 12", "an apartment needs no plot");

        // Incomplete or unreadable: no command rather than a wrong one.
        Ok(Travel.Command(new Venue { District = Districts.Mist, Ward = 5, Kind = PropertyKind.Apartment }) is null, "no apartment number: no command");
        Ok(Travel.Command(new Venue { District = Districts.Mist, Ward = 0, Kind = PropertyKind.Apartment, Unit = 12 }) is null, "no ward: no command");
        Ok(Travel.Command(new Venue { District = "", Ward = 5, Kind = PropertyKind.Apartment, Unit = 12 }) is null, "no district: no command");
        Ok(Travel.Command(new Venue { District = Districts.Mist, Ward = 5, Kind = PropertyKind.Apartment, Unit = Travel.MaxApartment + 1 }) is null,
            "an apartment number Lifestream reads only two digits of: no command");
        Eq(Show(LifestreamParse("/li mist w5 apartment 100")), "Mateus|Mist|W5|A10|main", "why: Lifestream would read 100 as 10");
        Eq(Travel.MaxApartment, 99, "Lifestream's %numeric is [0-9]{1,2}");

        // Houses and FC rooms are untouched and still parse as plots.
        var house = new Venue { World = "Mateus", District = Districts.LavenderBeds, Ward = 12, Plot = 30 };
        Eq(Travel.Command(house), "/li mateus lavender 12 30", "house command unchanged");
        Eq(Show(LifestreamParse(Travel.Command(house) ?? "")), "mateus|Lavender Beds|W12|P30|main", "house still parses as a plot");
        Eq(Show(LifestreamParse(Travel.Command(new Venue { District = Districts.Mist, Ward = 5, Plot = 10, Kind = PropertyKind.FcRoom, Unit = 4 }) ?? "")),
            "Mateus|Mist|W5|P10|main", "FC room still goes to its plot");

        // The export carries the apartment command and still reads back through the Address line.
        var ledger = ImportLedger();
        var text = Exporter.Build(Board.Build(ledger, "Asia/Kolkata", Now, true), new ExportOptions());
        Ok(text.Contains("Travel    /li mist w5 subdivision apartment 12", StringComparison.Ordinal), "export: apartment travel line");
        var back = Importer.Preview(text, new List<Venue>(), Now);
        var flat12 = back.Items.FirstOrDefault(i => i.Venue.Name == "Flat 12")?.Venue;
        Ok(flat12 is not null && flat12.Kind == PropertyKind.Apartment && flat12.Unit == 12 && flat12.Subdivision && flat12.Ward == 5 &&
           flat12.District == Districts.Mist, "export: the apartment reads back");
        Eq(flat12 is null ? null : Travel.Command(flat12), "/li mist w5 subdivision apartment 12", "export: same command after the round trip");
    }
}
