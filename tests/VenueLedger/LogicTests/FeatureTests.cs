using System;
using System.Collections.Generic;
using System.Linq;
using KosHome.Apps.VenueLedger;

namespace KosHome.Apps.VenueLedger.LogicTests;

/// <summary>Checks for the favourites/alerts, world picker, import, filter/tags, undo and address features.</summary>
internal static partial class Program
{
    private static readonly TimeZoneInfo Tokyo = ZoneBook.Resolve("Asia/Tokyo");

    private static DateTimeOffset Jst(int y, int mo, int d, int h, int mi = 0) =>
        ZoneBook.AtLocal(new DateTime(y, mo, d, h, mi, 0), Tokyo);

    // ------------------------------------------------------------------ defaults

    private static void FeatureDefaults()
    {
        Section("feature defaults");

        var config = new Configuration();
        Eq(config.AlertsEnabled, false, "alerts are off until the user turns them on");
        Eq(config.AlertMinutes, 15, "alert lead defaults to 15 minutes");
        Eq(config.AlertChannel, AlertChannel.Toast, "alerts default to a toast");

        var venue = new Venue();
        Eq(venue.Favourite, false, "a venue is not a favourite by default");
        Eq(venue.Tags, string.Empty, "a venue has no tags by default");
        Eq(venue.Kind, PropertyKind.House, "a venue is a house plot by default");
        Eq(venue.Unit, 0, "no apartment/room number by default");
        Eq(venue.Subdivision, false, "not a subdivision apartment by default");
        Eq((int)PropertyKind.House, 0, "PropertyKind.House is pinned to 0 (saved configs)");
        Eq((int)PropertyKind.Apartment, 1, "PropertyKind.Apartment is pinned to 1");
        Eq((int)PropertyKind.FcRoom, 2, "PropertyKind.FcRoom is pinned to 2");
        Eq((int)AlertChannel.Both, 2, "AlertChannel.Both is pinned to 2");

        var broken = new Configuration
        {
            AlertMinutes = 0,
            AlertChannel = (AlertChannel)9,
            Venues = new List<Venue> { new() { Tags = null!, Kind = (PropertyKind)7, Unit = -3 }, new() { Unit = 100000 } },
        };
        broken.Normalize();
        Eq(broken.AlertMinutes, 1, "a lead below 1 minute is raised to 1");
        Eq(broken.AlertChannel, AlertChannel.Toast, "an unknown alert channel falls back to a toast");
        Eq(broken.Venues[0].Tags, string.Empty, "null tags are repaired");
        Eq(broken.Venues[0].Kind, PropertyKind.House, "an unknown property kind is read as a house");
        Eq(broken.Venues[0].Unit, 0, "a negative unit number is cleared");
        Eq(broken.Venues[1].Unit, 0, "an out-of-range unit number is cleared");

        var big = new Configuration { AlertMinutes = 5000 };
        big.Normalize();
        Eq(big.AlertMinutes, AlertPlanner.MaxLeadMinutes, "a lead above the maximum is lowered to it");
    }

    // ------------------------------------------------------------------ favourites + alerts

    private static Venue FavJst(string name, string open, bool favourite = true) => new()
    {
        Name = name,
        OpenTime = open,
        CloseTime = "02:00",
        OpenZone = "Asia/Tokyo",
        CloseZone = "Asia/Tokyo",
        Favourite = favourite,
    };

    private static void Alerts()
    {
        Section("alerts");

        var fav = FavJst("Jade", "20:30");
        var other = FavJst("Other", "20:30", favourite: false);
        var venues = new List<Venue> { fav, other };
        var planner = new AlertPlanner();

        Eq(planner.Check(venues, Jst(2026, 10, 27, 20, 12), 15, "Asia/Kolkata", true).Count, 0, "18 minutes out: nothing yet");

        var due = planner.Check(venues, Jst(2026, 10, 27, 20, 15), 15, "Asia/Kolkata", true);
        Eq(due.Count, 1, "15 minutes out: one alert");
        Ok(due.Count == 1 && due[0].VenueId == fav.Id, "the alert is for the favourite, not the other venue");
        Ok(due.Count == 1 && due[0].Text.Contains("Jade", StringComparison.Ordinal) &&
           due[0].Text.Contains("15 min", StringComparison.Ordinal), "alert text names the venue and the lead: " +
                                                                    (due.Count == 1 ? due[0].Text : "-"));
        Ok(due.Count == 1 && due[0].Text.Contains("17:00", StringComparison.Ordinal), "alert gives the opening on the board clock (IST)");

        Eq(planner.Check(venues, Jst(2026, 10, 27, 20, 16), 15, "Asia/Kolkata", true).Count, 0, "same session never fires twice");
        Eq(planner.Check(venues, Jst(2026, 10, 27, 20, 29), 15, "Asia/Kolkata", true).Count, 0, "still once just before opening");
        Eq(planner.Check(venues, Jst(2026, 10, 27, 20, 31), 15, "Asia/Kolkata", true).Count, 0, "after opening: nothing");
        Eq(planner.Check(venues, Jst(2026, 10, 28, 20, 20), 15, "Asia/Kolkata", true).Count, 1, "the next day's session fires again");

        var late = new AlertPlanner();
        Eq(late.Check(venues, Jst(2026, 10, 27, 20, 31), 15, "Asia/Kolkata", true).Count, 0, "started after opening: no alert");

        var noDays = FavJst("Closed", "20:30");
        noDays.Days = 0;
        Eq(new AlertPlanner().Check(new List<Venue> { noDays }, Jst(2026, 10, 27, 20, 20), 15, "", true).Count, 0,
            "a favourite with no opening days never alerts");

        var badHours = FavJst("Bad", "whenever");
        Eq(new AlertPlanner().Check(new List<Venue> { badHours }, Jst(2026, 10, 27, 20, 20), 15, "", true).Count, 0,
            "a favourite with unreadable hours never alerts");

        var wide = new AlertPlanner();
        var five = wide.Check(venues, Jst(2026, 10, 27, 20, 25), 15, "Asia/Kolkata", true);
        Ok(five.Count == 1 && five[0].Text.Contains("5 min", StringComparison.Ordinal),
            "joined mid-window: fires with the real minutes left");

        // 1 Hz gate: the frame handler does nothing on most frames.
        var gate = new AlertPlanner();
        var t0 = new DateTimeOffset(2026, 10, 27, 11, 0, 0, TimeSpan.Zero);
        var checks = 0;
        for (var ms = 0; ms < 3000; ms += 16)
        {
            if (gate.ShouldCheck(t0.AddMilliseconds(ms))) checks++;
        }

        Eq(checks, 3, "60 fps for 3 s: exactly three checks (1 Hz)");
        Eq(AlertPlanner.ClampLead(0), 1, "lead clamp low");
        Eq(AlertPlanner.ClampLead(15), 15, "lead clamp keeps 15");
        Eq(AlertPlanner.ClampLead(9999), AlertPlanner.MaxLeadMinutes, "lead clamp high");
    }

    // ------------------------------------------------------------------ world picker

    private static void Worlds()
    {
        Section("world picker");

        var book = WorldBook.From(new[]
        {
            new WorldRow(37, "Mateus", true, 8, "Crystal"),
            new WorldRow(36, "Lich", true, 7, "Light"),
            new WorldRow(91, "Balmung", true, 8, "Crystal"),
            new WorldRow(25, "Chaos", false, 0, "Unknown"),
            new WorldRow(3, "c-whiteae", false, 1, "Elemental"),
            new WorldRow(999, "", true, 8, "Crystal"),
            new WorldRow(998, "Nowhere", true, 0, ""),
        });

        Eq(book.Worlds.Count, 3, "only public, named worlds with a data centre are offered");
        Eq(string.Join(",", book.Worlds.Select(w => w.Name)), "Balmung,Mateus,Lich", "grouped by data centre, then by name");
        Eq(book.Find(" mateus ")?.DataCentre, "Crystal", "find is case- and space-insensitive");
        Ok(book.Find("Chaos") is null, "a non-public world is not found");
        Ok(book.Find("Mateus2") is null, "free text that is not a world is not found");
        Eq(book.Find("Lich")?.Label, "Lich (Light)", "label shows the data centre");

        Ok(book.DataCentreWarning("Mateus", "Lich") is { } w1 && w1.Contains("Crystal", StringComparison.Ordinal) &&
           w1.Contains("Light", StringComparison.Ordinal), "a venue on Crystal seen from Light warns, naming both");
        Ok(book.DataCentreWarning("Mateus", "Balmung") is null, "same data centre: no warning");
        Ok(book.DataCentreWarning("Mateus2", "Lich") is null, "unknown free-text world: no warning");
        Ok(book.DataCentreWarning("Mateus", null) is null, "not logged in: no warning");
        Ok(book.DataCentreWarning("", "Lich") is null, "no venue world: no warning");
    }

    // ------------------------------------------------------------------ address + travel

    private static void Addresses()
    {
        Section("address kinds");

        var house = new Venue { World = "Mateus", District = Districts.LavenderBeds, Ward = 12, Plot = 30 };
        Eq(Address.Describe(house), "World Mateus · Lavender Beds · Ward 12 · Plot 30", "house address");
        Eq(Travel.Command(house), "/li mateus lavender 12 30", "house still builds its command");

        var apartment = new Venue { District = Districts.Mist, Ward = 5, Plot = 10, Kind = PropertyKind.Apartment, Unit = 12 };
        Eq(Address.Describe(apartment), "Mist · Ward 5 · Apartment 12", "apartment address (plot not shown)");
        Ok(Travel.Command(apartment) is null, "apartments build no /li command (syntax not in Lifestream's help)");
        Eq(Travel.Preview(apartment), "Mist · Ward 5 · Apartment 12", "apartment preview falls back to the address");

        apartment.Subdivision = true;
        Eq(Address.Describe(apartment), "Mist · Ward 5 · Apartment 12 (subdivision)", "subdivision apartment address");

        var room = new Venue { District = Districts.Mist, Ward = 5, Plot = 10, Kind = PropertyKind.FcRoom, Unit = 4 };
        Eq(Address.Describe(room), "Mist · Ward 5 · Plot 10 · FC room 4", "FC room address");
        Eq(Travel.Command(room), "/li mist 5 10", "FC room: the command goes to the house plot");

        Eq(Address.Describe(new Venue()), string.Empty, "no structured address: empty");
        Eq(Address.Describe(new Venue { Kind = PropertyKind.Apartment }), "Apartment", "bare kind still described");

        var parsed = new Venue();
        Ok(Address.TryParse("World Mateus · Mist · Ward 5 · Apartment 12 (subdivision)", parsed), "address line parses");
        Eq(parsed.World + "|" + parsed.District + "|" + parsed.Ward + "|" + parsed.Kind + "|" + parsed.Unit + "|" + parsed.Subdivision,
            "Mateus|Mist|5|Apartment|12|True", "address line round trip");
        Ok(!Address.TryParse("World Mateus · Somewhere · Ward 5", new Venue()), "an unknown address part is refused");
    }

    // ------------------------------------------------------------------ tags + filters

    private static void TagsAndFilters()
    {
        Section("tags + filters");

        Eq(string.Join("|", TagList.Parse(" club, Café ;club , bathhouse,, ")), "club|Café|bathhouse", "tags split, trimmed, deduplicated");
        Ok(TagList.Has("club, café", "CAFÉ"), "tag match ignores case");
        Ok(!TagList.Has("clubhouse", "club"), "tag match is whole-tag, not substring");

        var a = FavJst("Alpha", "20:00", favourite: false);
        a.Tags = "club";
        var b = FavJst("Bravo", "23:00", favourite: false);
        b.CloseTime = "03:00";
        b.Tags = "café";
        var c = FavJst("Charlie", "20:00");
        c.Days = Weekdays.Bit(DayOfWeek.Wednesday);
        c.Tags = "club, bathhouse";
        var venues = new List<Venue> { c, b, a };

        var now = Jst(2026, 10, 27, 20, 12); // Tuesday
        var board = Board.Build(venues, "Asia/Tokyo", now, true);

        string Names(ShowFilter show, string? tag = null, string? text = null, ListSort sort = ListSort.Ledger) =>
            string.Join(",", ListView.Apply(board.Rows, show, tag, text, sort, now, Tokyo).Select(r => r.Venue.Name));

        Eq(Names(ShowFilter.All), "Charlie,Bravo,Alpha", "all, ledger order");
        Eq(Names(ShowFilter.OpenNow), "Alpha", "open now");
        Eq(Names(ShowFilter.Next12Hours, sort: ListSort.Name), "Alpha,Bravo", "next 12 hours: open now or opening within 12 hours");
        Eq(Names(ShowFilter.Favourites), "Charlie", "favourites");
        Eq(Names(ShowFilter.All, "CLUB", sort: ListSort.Name), "Alpha,Charlie", "tag filter, any case");
        Eq(Names(ShowFilter.All, text: "bath"), "Charlie", "text filter also reads tags");
        Eq(Names(ShowFilter.All, sort: ListSort.Name), "Alpha,Bravo,Charlie", "sort by name");
        Eq(Names(ShowFilter.All, sort: ListSort.OpensNext), "Alpha,Bravo,Charlie", "sort: open first, then next opening");
        Eq(Names(ShowFilter.Favourites, "café"), string.Empty, "filters combine (AND)");

        Eq(ListView.WindowEnd(now), now.AddHours(12), "the window ends 12 hours from now, whatever the board clock");

        // The user's choice (2026-12-04): a fixed 06:00 cut-off on the board clock hid US evenings for someone in IST.
        // 20:12 JST now: 08:00 next morning is 11h48 away (in), 09:00 is 12h48 away (out), 06:00 has no say.
        var morning = FavJst("Delta", "08:00", favourite: false);
        morning.CloseTime = "12:00"; // FavJst closes at 02:00, which would make it open at 20:12
        var late = FavJst("Echo", "09:00", favourite: false);
        late.CloseTime = "13:00";
        var near = Board.Build(new List<Venue> { morning, late }, "Asia/Tokyo", now, true);
        Eq(string.Join(",", ListView.Apply(near.Rows, ShowFilter.Next12Hours, null, null, ListSort.Name, now, Tokyo).Select(r => r.Venue.Name)),
            "Delta", "next 12 hours: 08:00 tomorrow (11h48) is in, 09:00 (12h48) is out");
        Eq(string.Join(",", ListView.AllTags(venues)), "bathhouse,café,club", "tag list for the picker");
    }

    // ------------------------------------------------------------------ undo delete

    private static void UndoDelete()
    {
        Section("undo delete");

        var x = new Venue { Name = "X" };
        var y = new Venue { Name = "Y" };
        var z = new Venue { Name = "Z" };
        var config = new Configuration { Venues = new List<Venue> { x, y, z } };
        var undo = new DeleteUndo();

        Ok(!undo.CanUndo, "nothing to undo at start");
        undo.Delete(config, y);
        Eq(config.Venues.Count, 2, "delete removes the venue");
        Ok(undo.CanUndo && undo.Name == "Y", "undo remembers the deleted venue");
        var back = undo.Restore(config);
        Ok(ReferenceEquals(back, y), "restore returns the same venue");
        Eq(string.Join(",", config.Venues.Select(v => v.Name)), "X,Y,Z", "restored at its old place");
        Eq(config.SelectedId, y.Id, "restored venue is selected");
        Ok(!undo.CanUndo && undo.Restore(config) is null, "undo is one step");

        undo.Delete(config, z);
        undo.Delete(config, x);
        undo.Restore(config);
        Eq(string.Join(",", config.Venues.Select(v => v.Name)), "X,Y", "only the last delete is restored");

        undo.Delete(config, y);
        config.Venues.Clear();
        undo.Restore(config);
        Eq(string.Join(",", config.Venues.Select(v => v.Name)), "Y", "index clamps when the ledger shrank");

        var dup = new Venue { Name = "Dup" };
        var c2 = new Configuration { Venues = new List<Venue> { dup } };
        var u2 = new DeleteUndo();
        u2.Delete(c2, dup);
        var clash = new Venue { Name = "Other", Id = dup.Id };
        c2.Venues.Add(clash);
        u2.Restore(c2);
        Eq(c2.Venues.Select(v => v.Id).Distinct().Count(), 2, "a restored venue never shares an id");
    }

    // ------------------------------------------------------------------ import: own export

    private static List<Venue> ImportLedger()
    {
        var jade = JstVenue();
        jade.Name = "Jade Parlour";
        jade.Location = "Ward 12, Plot 30, Lavender Beds, Mateus";
        jade.World = "Mateus";
        jade.District = Districts.LavenderBeds;
        jade.Ward = 12;
        jade.Plot = 30;
        jade.Website = "https://jade.example";
        jade.Discord = "https://discord.gg/jade";
        jade.Notes = "Live music.\nNo cover.";
        jade.Tags = "club, café";

        var berlin = new Venue
        {
            Name = "Berliner",
            OpenTime = "21:00",
            CloseTime = "24:00",
            OpenZone = "Europe/Berlin",
            CloseZone = "Europe/Berlin",
        };

        var friday = EtVenue("Friday Club", Weekdays.Bit(DayOfWeek.Friday) | Weekdays.Bit(DayOfWeek.Saturday), "9pm", "1am");
        friday.CloseZone = "America/Los_Angeles";

        var flat = new Venue
        {
            Name = "Flat 12",
            OpenTime = "20:00",
            CloseTime = "23:00",
            OpenZone = "Asia/Tokyo",
            CloseZone = "Asia/Tokyo",
            District = Districts.Mist,
            Ward = 5,
            Kind = PropertyKind.Apartment,
            Unit = 12,
            Subdivision = true,
            Days = Weekdays.All & ~Weekdays.Bit(DayOfWeek.Monday),
        };

        var vague = new Venue { Name = "Vague", OpenTime = "whenever", CloseTime = "late", OpenZone = "Europe/Paris", CloseZone = "Europe/Paris" };

        return new List<Venue> { jade, berlin, friday, flat, vague };
    }

    private static string Fields(Venue v)
    {
        ClockText.TryParse(v.OpenTime, out var open, out _);
        ClockText.TryParse(v.CloseTime, out var close, out _, allowEndOfDay: true);
        string Zone(string id) => ZoneBook.ResolveOrNull(id) is { } z ? ZoneBook.IanaId(z) : id;
        var hours = ClockText.TryParse(v.OpenTime, out _, out _) ? open + "-" + close % 1440 : v.OpenTime + "-" + v.CloseTime;
        return string.Join("|", v.DisplayName, hours, Zone(v.OpenZone), Zone(v.CloseZone), v.Days, v.Location, v.World, v.District,
            v.Ward, v.Plot, v.Kind, v.Unit, v.Subdivision, v.Website, v.Discord, Exporter.OneLine(v.Notes), TagList.Join(TagList.Parse(v.Tags)));
    }

    private static void ImportExport()
    {
        Section("import: own export");

        var ledger = ImportLedger();
        var text = Exporter.Build(Board.Build(ledger, "Asia/Kolkata", Now, true), new ExportOptions());

        Ok(!text.Contains("Zone      Asia/Tokyo", StringComparison.Ordinal), "a zone its label names uniquely (JST) adds no Zone line");
        Ok(text.Contains("Zone      Europe/Berlin", StringComparison.Ordinal), "CET names several zones, so the export carries the id");
        Ok(text.Contains("Zone      Europe/Paris", StringComparison.Ordinal), "an unconvertible row still carries its zone");
        Ok(text.Contains("Address   World Mateus · Lavender Beds · Ward 12 · Plot 30", StringComparison.Ordinal), "address line in the export");
        Ok(text.Contains("Tags      club, café", StringComparison.Ordinal), "tags line in the export");

        var fresh = Importer.Preview(text, new List<Venue>(), Now);
        Eq(fresh.Format, ImportFormat.Export, "recognised as this app's export");
        Eq(fresh.Items.Count, 5, "five venues read back");
        Eq(fresh.Items.Count(i => i.Kind == ImportKind.New), 5, "all new against an empty ledger");
        Eq(fresh.Problems.Count, 0, "no problems: " + string.Join(" / ", fresh.Problems));
        for (var i = 0; i < Math.Min(ledger.Count, fresh.Items.Count); i++)
            Eq(Fields(fresh.Items[i].Venue), Fields(ledger[i]), "round trip keeps every field: " + ledger[i].Name);

        var same = Importer.Preview(text, ledger, Now);
        Eq(same.Items.Count(i => i.Kind == ImportKind.Duplicate), 5, "re-importing into the same ledger: all duplicates");

        // 12-hour export reads back too.
        var twelve = Exporter.Build(Board.Build(ledger, "Asia/Kolkata", Now, false), new ExportOptions());
        Eq(Importer.Preview(twelve, ledger, Now).Items.Count(i => i.Kind == ImportKind.Duplicate), 5, "12-hour export: all duplicates");

        // A changed venue is listed, unticked, and only applied once ticked.
        var edited = ImportLedger();
        edited[1].CloseTime = "23:00";
        var mine = ImportLedger();
        var preview = Importer.Preview(Exporter.Build(Board.Build(edited, "Asia/Kolkata", Now, true), new ExportOptions()), mine, Now);
        var changed = preview.Items.Where(i => i.Kind == ImportKind.Changed).ToList();
        Eq(changed.Count, 1, "one changed venue");
        Ok(changed.Count == 1 && changed[0].Changes.Contains("hours") && !changed[0].Selected, "changed lists 'hours' and starts unticked");

        var config = new Configuration { Venues = mine };
        Importer.Apply(preview, config);
        Eq(config.Venues[1].CloseTime, "24:00", "unticked change: existing venue untouched");
        Eq(config.Venues.Count, 5, "duplicates are not added");

        foreach (var item in changed) item.Selected = true;
        var applied = Importer.Apply(preview, config);
        Eq(applied, 1, "one venue applied");
        Eq(config.Venues[1].CloseTime, "23:00", "ticked change overwrites the hours");
        Eq(config.Venues[1].Id, mine[1].Id, "an overwrite keeps the venue's id");

        // Absent notes never clear the user's notes.
        var edited2 = ImportLedger();
        edited2[0].OpenTime = "19:00";
        var noNotes = Exporter.Build(Board.Build(edited2, "Asia/Kolkata", Now, true), new ExportOptions { IncludeNotes = false, IncludeTravel = false });
        var keep = ImportLedger();
        var p2 = Importer.Preview(noNotes, keep, Now);
        Ok(p2.Items.Count > 0 && p2.Items[0].Kind == ImportKind.Changed && !p2.Items[0].Changes.Contains("notes"), "absent notes are not a change");
        foreach (var item in p2.Items) item.Selected = true;
        Importer.Apply(p2, new Configuration { Venues = keep });
        Eq(keep[0].OpenTime, "19:00", "the ticked change landed");
        Eq(keep[0].Notes, "Live music.\nNo cover.", "notes left out of the export are not wiped");
        Eq(keep[0].World, "Mateus", "the address survives an export without travel lines");

        // New venues are added with ids of their own.
        var target = new Configuration { Venues = new List<Venue>() };
        var p3 = Importer.Preview(text, target.Venues, Now);
        Eq(Importer.Apply(p3, target), 5, "new venues are ticked by default and added");
        Eq(target.Venues.Select(v => v.Id).Distinct().Count(), 5, "added venues have distinct ids");
        Ok(target.Venues.All(v => ledger.All(o => o.Id != v.Id)), "added venues get fresh ids");

        // An export made before the Address line existed still yields the address from the Travel line.
        var legacy = "VENUE LEDGER - 1 venue\nBoard clock: IST · Asia/Kolkata UTC+05:30 - exported Tue 27 Oct 2026 16:42\n\n" +
                     "1. Old Jade   [CLOSED]\n   Travel    /li mateus lavender 12 30\n   Hours     20:00-02:00 JST  ->  16:30-22:30 IST  (6h)\n   Days      every day\n";
        var old = Importer.Preview(legacy, new List<Venue>(), Now);
        Ok(old.Items.Count == 1 && old.Items[0].Venue.World == "Mateus" && old.Items[0].Venue.District == Districts.LavenderBeds &&
           old.Items[0].Venue.Ward == 12 && old.Items[0].Venue.Plot == 30, "legacy export: address from the Travel line");

        // A legacy export whose label names several zones is refused, not guessed.
        var ambiguous = legacy.Replace("1. Old Jade", "1. Old Berliner").Replace("20:00-02:00 JST", "21:00-00:00 CET");
        var amb = Importer.Preview(ambiguous, new List<Venue>(), Now);
        Ok(amb.Items.Count == 0 && amb.Problems.Count == 1 && amb.Problems[0].Contains("CET", StringComparison.Ordinal),
            "an ambiguous zone label without a Zone line is refused");

        var twice = text + "\n6. Jade Parlour\n   Hours     20:00-02:00 JST  ->  16:30-22:30 IST  (6h)\n   Days      every day\n";
        var t2 = Importer.Preview(twice, new List<Venue>(), Now);
        Ok(t2.Items.Count == 5 && t2.Problems.Any(p => p.Contains("twice", StringComparison.Ordinal)), "a name repeated in the paste is refused once");
    }

    // ------------------------------------------------------------------ import: listing lines

    private static void ImportListings()
    {
        Section("import: listing lines");

        var lines = string.Join("\n",
            "Club Nebula - Fri 9pm-1am EST",
            "Café Lune: Fri/Sat 21:00-01:00 PT",
            "",
            "Moonlit | Mon-Wed 8:30 PM - 12 AM ET",
            "Weekenders - Fri-Sun 10pm-2am EDT",
            "Late Show - daily 11pm-3am PST",
            "Fridays Only - Fridays 9pm-1am EST",
            "Wrap Club - Sat-Mon 22:00-02:00 Europe/London",
            "Club X - Fri 9pm-1am CST",
            "Club Y - Fri 9-1 EST",
            "Club Z - Fri 9pm-1am",
            "Club W - 9pm-1am EST",
            "Fri 9pm-1am EST",
            "Club V - Fri 9:00-1:00 EST",
            "Club M - Fri 9pm-1am MST",
            "Club I - Fri 9pm-1am IST",
            "Club B - Fri 9pm-1am BST",
            "Club G - Fri 9pm-1am GMT",
            "Club A - Fri 9pm-1am AEST");

        var preview = Importer.Preview(lines, new List<Venue>(), Now);
        Eq(preview.Format, ImportFormat.Listing, "plain lines are read as listings");
        Eq(preview.Items.Count, 7, "seven unambiguous lines");
        Eq(preview.Problems.Count, 11, "eleven refused lines: " + string.Join(" / ", preview.Problems));

        Venue? Get(string name) => preview.Items.FirstOrDefault(i => i.Venue.Name == name)?.Venue;
        string Shape(Venue? v) => v is null ? "missing" : v.OpenTime + "-" + v.CloseTime + " " + v.OpenZone + "/" + v.CloseZone + " " + Weekdays.Describe(v.Days);

        Eq(Shape(Get("Club Nebula")), "21:00-01:00 America/New_York/America/New_York Fri", "EST is the US Eastern clock");
        Eq(Shape(Get("Café Lune")), "21:00-01:00 America/Los_Angeles/America/Los_Angeles Fri, Sat", "slash-separated days, PT");
        Eq(Shape(Get("Moonlit")), "20:30-00:00 America/New_York/America/New_York Mon-Wed", "day range with spaced 12-hour times");
        Eq(Shape(Get("Weekenders")), "22:00-02:00 America/New_York/America/New_York Fri-Sun", "Fri-Sun range");
        Eq(Shape(Get("Late Show")), "23:00-03:00 America/Los_Angeles/America/Los_Angeles every day", "daily");
        Eq(Shape(Get("Fridays Only")), "21:00-01:00 America/New_York/America/New_York Fri", "plural day name, day word in the venue name");
        Eq(Shape(Get("Wrap Club")), "22:00-02:00 Europe/London/Europe/London Mon, Sat, Sun", "a range that wraps the week, IANA zone");

        bool Refused(string start, string word) =>
            preview.Problems.Any(p => p.StartsWith(start, StringComparison.Ordinal) &&
                                      p[(p.LastIndexOf(Importer.ReasonSeparator, StringComparison.Ordinal) + Importer.ReasonSeparator.Length)..]
                                          .Contains(word, StringComparison.OrdinalIgnoreCase));

        Ok(Refused("Club X", "CST is ambiguous: US Central or China"), "CST is refused as ambiguous, with both readings");
        Ok(Refused("Club Y", "am"), "times with no am/pm are refused");
        Ok(Refused("Club Z", "timezone"), "a line with no zone is refused");
        Ok(Refused("Club W", "day"), "a line with no days is refused");
        Ok(Refused("Fri 9pm", "name"), "a line with no venue name is refused");
        Ok(Refused("Club V", "am"), "a one-digit 24-hour clock is refused as ambiguous");
        Ok(Refused("Club M", "MST"), "MST is refused (Denver or Arizona)");
        Ok(Refused("Club I", "IST"), "IST is refused (India, Ireland or Israel)");
        Ok(Refused("Club B", "BST"), "BST is refused");
        Ok(Refused("Club G", "GMT"), "GMT is refused");
        Ok(Refused("Club A", "AEST"), "AEST is refused (Sydney or Brisbane)");

        // Listings never overwrite silently: a known name comes back as Changed, unticked.
        var mine = new List<Venue> { new() { Name = "club nebula", OpenTime = "20:00", CloseTime = "01:00", OpenZone = "America/New_York", CloseZone = "America/New_York", Location = "Mist 5/10" } };
        var p = Importer.Preview("Club Nebula - Fri 9pm-1am EST", mine, Now);
        Ok(p.Items.Count == 1 && p.Items[0].Kind == ImportKind.Changed && !p.Items[0].Selected, "a known venue name is Changed and unticked");
        Ok(p.Items.Count == 1 && p.Items[0].Changes.Contains("hours") && p.Items[0].Changes.Contains("days") &&
           !p.Items[0].Changes.Contains("location"), "only the fields a listing carries are compared");
        foreach (var item in p.Items) item.Selected = true;
        Importer.Apply(p, new Configuration { Venues = mine });
        Eq(mine[0].Location, "Mist 5/10", "a listing never wipes fields it does not carry");
        Eq(mine[0].OpenTime, "21:00", "the ticked listing updates the hours");
    }
}
