using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using KosHome.Apps.VenueLedger;

namespace KosHome.Apps.VenueLedger.LogicTests;

/// <summary>Regression checks for the 2026-12-04 review: listing-import timing, the 24:00 tooltip, the export Zone line
/// with one system zone, the delete confirmation, and the Next 12 hours boundary in real hours.</summary>
internal static partial class Program
{
    // ------------------------------------------------------------------ VL-R1

    private static void ListingBacktracking()
    {
        Section("import: pathological day lists stay fast");

        // Warm up: the first Preview pays for regex construction and JIT.
        Importer.Preview("Club Nebula - Fri 9pm-1am EST", new List<Venue>(), Now);

        // Lines whose day list cannot match at its end. Before the fix each one took seconds to minutes
        // on the game thread (measured here before the fix: 24 x "tues," and 12 x "tues-tues," took seconds each).
        var bad = new[]
        {
            "Club Q - " + string.Concat(Enumerable.Repeat("tues,", 24)) + " 9pm-1am ET",
            "Club R - " + string.Concat(Enumerable.Repeat("thurs/", 24)) + " 9pm-1am ET",
            "Club S - " + string.Concat(Enumerable.Repeat("tues-tues,", 12)) + " 9pm-1am ET",
        };

        foreach (var line in bad)
        {
            var clock = Stopwatch.StartNew();
            var preview = Importer.Preview(line, new List<Venue>(), Now);
            clock.Stop();
            Ok(clock.ElapsedMilliseconds < 200, $"'{line[..14]}...' ({line.Length} chars) is read in under 200 ms (took {clock.ElapsedMilliseconds} ms)");
            Ok(preview.Items.Count == 0 && preview.Problems.Count == 1, $"'{line[..14]}...' is refused, not imported");
        }

        // A long but valid list still reads, and the normal forms are unchanged (ImportListings covers the rest).
        var longList = "Club L - " + string.Join(", ", Enumerable.Repeat("Mon, Tues, Thurs, Sat-Sun", 40)) + " 9pm-1am ET";
        var clockLong = Stopwatch.StartNew();
        var ok = Importer.Preview(longList, new List<Venue>(), Now);
        clockLong.Stop();
        Ok(clockLong.ElapsedMilliseconds < 200, $"a long valid day list reads in under 200 ms (took {clockLong.ElapsedMilliseconds} ms)");
        Eq(ok.Items.Count == 1 ? Weekdays.Describe(ok.Items[0].Venue.Days) : "refused: " + string.Join(" / ", ok.Problems),
            "Mon, Tue, Thu, Sat, Sun", "a long valid day list still reads");
        var plural = Importer.Preview("Thursdays Club - Tuesdays, Thurs and Sundays 9pm-1am ET", new List<Venue>(), Now);
        Eq(plural.Items.Count == 1 ? Weekdays.Describe(plural.Items[0].Venue.Days) : "refused: " + string.Join(" / ", plural.Problems),
            "Tue, Thu, Sun", "plural and short day names still read");
    }

    // ------------------------------------------------------------------ VL-R2

    private static void TimeFieldErrors()
    {
        Section("time field tooltips");

        Eq(ClockText.FieldError("24:00", closing: true), null, "24:00 in the closing field shows no error (it is the end of the day)");
        Ok(ClockText.FieldError("24:00", closing: false) is { Length: > 0 }, "24:00 in the opening field shows an error");
        Eq(ClockText.FieldError("20:00", closing: false), null, "a normal opening time shows no error");
        Eq(ClockText.FieldError("2am", closing: true), null, "a normal closing time shows no error");
        Ok(ClockText.FieldError("whenever", closing: true) is { Length: > 0 }, "an unreadable closing time shows an error");
        Ok(ClockText.FieldError("24:00 pm", closing: true) is { Length: > 0 }, "24:00 pm is still an error");
    }

    // ------------------------------------------------------------------ VL-R4

    private static void ExportSystemZone()
    {
        Section("export: one system zone, one named zone");

        // Hours that cannot be converted export the zone ids as stored; "" means the system clock.
        var openSystem = new Venue { Name = "Half System", OpenTime = "whenever", CloseTime = "02:00", OpenZone = "", CloseZone = "Asia/Tokyo" };
        var closeSystem = new Venue { Name = "Other Half", OpenTime = "whenever", CloseTime = "02:00", OpenZone = "Asia/Tokyo", CloseZone = "" };
        var ledger = new List<Venue> { openSystem, closeSystem };
        var text = Exporter.Build(Board.Build(ledger, "Asia/Kolkata", Now, true), new ExportOptions());

        var back = Importer.Preview(text, new List<Venue>(), Now);
        Eq(back.Problems.Count, 0, "both venues read back: " + string.Join(" / ", back.Problems));
        Eq(back.Items.Count, 2, "two venues read back");
        for (var i = 0; i < Math.Min(ledger.Count, back.Items.Count); i++)
        {
            Eq(Fields(back.Items[i].Venue), Fields(ledger[i]), "round trip keeps the zones: " + ledger[i].Name);
            Ok(ZoneBook.ResolveOrNull(back.Items[i].Venue.OpenZone) is not null && ZoneBook.ResolveOrNull(back.Items[i].Venue.CloseZone) is not null,
                "both read-back zones resolve: " + ledger[i].Name);
        }

        Eq(Importer.Preview(text, ledger, Now).Items.Count(item => item.Kind == ImportKind.Duplicate), 2,
            "re-importing into the same ledger: duplicates, not changes");
    }

    // ------------------------------------------------------------------ VL-R5

    private static void DeleteConfirmation()
    {
        Section("delete confirmation");

        var a = new Venue { Name = "A" };
        var b = new Venue { Name = "B" };
        var config = new Configuration { Venues = new List<Venue> { a, b }, SelectedId = a.Id };
        var confirm = new DeleteConfirm();
        string Who(Venue? v) => v is null ? "nothing" : "'" + v.Name + "' (" + v.Id + ")";

        Ok(!confirm.IsArmed(config.SelectedId), "not armed at start");
        Eq(confirm.Take(config), null, "nothing to delete before Delete is pressed");

        confirm.Arm(a);
        Ok(confirm.IsArmed(config.SelectedId), "Delete arms the confirmation for the selected venue");
        Ok(ReferenceEquals(confirm.Take(config), a), "Confirm delete returns the armed venue");
        Ok(!confirm.IsArmed(config.SelectedId) && confirm.Take(config) is null, "a confirmation is used once");

        // New venue while armed: the new venue is selected, and must not be the one deleted.
        confirm.Arm(a);
        var added = config.AddVenue();
        Ok(!confirm.IsArmed(config.SelectedId), "New venue disarms the confirmation");
        Eq(Who(confirm.Take(config)), "nothing", "Confirm after New venue deletes nothing");
        Ok(config.Venues.Contains(added) && config.Venues.Contains(a), "both venues are still there after New venue");

        // Duplicate while armed.
        config.SelectedId = a.Id;
        confirm.Arm(a);
        var copyOf = a.Copy();
        config.Venues.Insert(config.Venues.IndexOf(a) + 1, copyOf);
        config.SelectedId = copyOf.Id;
        Ok(!confirm.IsArmed(config.SelectedId), "Duplicate disarms the confirmation");
        Eq(Who(confirm.Take(config)), "nothing", "Confirm after Duplicate deletes nothing");

        // Undo selecting a restored venue while armed.
        var undo = new DeleteUndo();
        undo.Delete(config, b);
        config.SelectedId = a.Id;
        confirm.Arm(a);
        undo.Restore(config);
        Ok(!confirm.IsArmed(config.SelectedId), "Undo delete (which selects the restored venue) disarms the confirmation");
        Eq(Who(confirm.Take(config)), "nothing", "Confirm after Undo deletes nothing");

        // Selecting away and back does not re-arm.
        config.SelectedId = a.Id;
        confirm.Arm(a);
        config.SelectedId = b.Id;
        Ok(!confirm.IsArmed(config.SelectedId), "selecting another venue disarms");
        config.SelectedId = a.Id;
        Ok(!confirm.IsArmed(config.SelectedId), "selecting the armed venue again does not re-arm");
        Eq(Who(confirm.Take(config)), "nothing", "nothing is deleted after the selection moved away and back");

        // Confirm pressed in the same frame the selection changed (no IsArmed call in between).
        config.SelectedId = a.Id;
        confirm.Arm(a);
        config.SelectedId = b.Id;
        Eq(Who(confirm.Take(config)), "nothing", "Confirm checks the armed venue itself, not whatever is selected now");
        Ok(config.Venues.Contains(b), "the newly selected venue is not deleted");

        // The armed venue removed some other way (an import overwrite never removes, but be safe).
        config.SelectedId = a.Id;
        confirm.Arm(a);
        config.Venues.Remove(a);
        Eq(Who(confirm.Take(config)), "nothing", "an armed venue that is gone is not replaced by another");
    }

    // ------------------------------------------------------------------ VL-K2

    private static void NextTwelveHoursBoundary()
    {
        Section("next 12 hours: boundary and real hours");

        string Kept(List<Venue> venues, string zone, DateTimeOffset now) =>
            string.Join(",", ListView.Apply(Board.Build(venues, zone, now, true).Rows, ShowFilter.Next12Hours, null, null, ListSort.Name, now)
                .Select(r => r.Venue.Name));

        Venue At(string name, string open, string close, string zone) =>
            new() { Name = name, OpenTime = open, CloseTime = close, OpenZone = zone, CloseZone = zone };

        // Exactly 12 hours away is in (inclusive), one minute more is out.
        var now = Jst(2026, 10, 27, 20, 12);
        Eq(Kept(new List<Venue> { At("Edge", "08:12", "12:00", "Asia/Tokyo"), At("Past", "08:13", "12:00", "Asia/Tokyo") }, "Asia/Tokyo", now),
            "Edge", "opening exactly 12 hours from now is kept; 12h01 is not");

        // Real hours across a clock change: on fall-back night 12 real hours after 00:00 EDT is 11:00 EST.
        var ny = ZoneBook.Resolve("America/New_York");
        var fallBack = ZoneBook.AtLocal(new DateTime(2026, 11, 1, 0, 0, 0), ny);
        Eq(Kept(new List<Venue> { At("Eleven", "11:00", "15:00", "America/New_York"), At("ElevenOne", "11:01", "15:00", "America/New_York") },
                "America/New_York", fallBack),
            "Eleven", "fall back: 11:00 EST (12 real hours after 00:00 EDT) is kept, 11:01 is not");

        // Spring forward: 12 real hours after 00:00 EST is 13:00 EDT.
        var springForward = ZoneBook.AtLocal(new DateTime(2027, 3, 14, 0, 0, 0), ny);
        Eq(Kept(new List<Venue> { At("One", "13:00", "15:00", "America/New_York"), At("OneOne", "13:01", "15:00", "America/New_York") },
                "America/New_York", springForward),
            "One", "spring forward: 13:00 EDT (12 real hours after 00:00 EST) is kept, 13:01 is not");
    }

    // ------------------------------------------------------------------ VL-R3 (user decision 2026-12-04: "Fix it")

    private static void AlertsSurviveRestart()
    {
        Section("alerts: a restart inside the warning window does not repeat");

        var fav = FavJst("Jade", "20:30");
        var venues = new List<Venue> { fav };
        var config = new Configuration();

        var first = new AlertPlanner(config.AlertedSessions);
        Eq(first.Check(venues, Jst(2026, 10, 27, 20, 15), 15, "", true).Count, 1, "first planner alerts at 15 min");
        Ok(first.Changed, "a fired alert marks the saved list changed, so the plugin saves it");

        // App switched off and on (or the game restarted): a new planner over the same saved list.
        var restarted = new AlertPlanner(config.AlertedSessions);
        Eq(restarted.Check(venues, Jst(2026, 10, 27, 20, 17), 15, "", true).Count, 0,
            "a restarted planner does not repeat a session already alerted");
        Ok(!restarted.Changed, "nothing new fired or expired: no save");

        Eq(restarted.Check(venues, Jst(2026, 10, 28, 20, 20), 15, "", true).Count, 1, "the next day's session still alerts");
        Eq(config.AlertedSessions.Count, 1, "the opened session's key was dropped, only the new one is kept");

        // Edited opening time = a different session: it alerts.
        fav.OpenTime = "20:40";
        Eq(new AlertPlanner(config.AlertedSessions).Check(venues, Jst(2026, 10, 28, 20, 30), 15, "", true).Count, 1,
            "a venue whose opening time was edited alerts for the new time");

        // An old config has no list; Normalize gives an empty one.
        var old = new Configuration { AlertedSessions = null! };
        old.Normalize();
        Ok(old.AlertedSessions is { Count: 0 }, "a config saved before this fix loads with an empty alerted list");

        // A hand-edited list with junk never throws and never blocks a real alert.
        var junk = new Configuration();
        junk.AlertedSessions["garbage"] = 0;
        junk.AlertedSessions[fav.Id + "|nonsense"] = long.MaxValue;
        Eq(new AlertPlanner(junk.AlertedSessions).Check(venues, Jst(2026, 10, 29, 20, 30), 15, "", true).Count, 1,
            "junk keys in the saved list do not block a real alert");
        Ok(!junk.AlertedSessions.ContainsKey("garbage"), "an expired junk key is dropped");
    }

    // ------------------------------------------------------------------ CST label (user, 2026-12-04: rename it)

    private static void ChinaTaiwanLabels()
    {
        Section("labels: China and Taiwan, not the ambiguous CST");

        var at = new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero);
        Eq(ZoneBook.Label(ZoneBook.Resolve("Asia/Shanghai"), at), "China", "Shanghai shows as China");
        Eq(ZoneBook.Label(ZoneBook.Resolve("Asia/Taipei"), at), "Taiwan", "Taipei shows as Taiwan");
        Eq(ZoneBook.Label(ZoneBook.Resolve("America/Chicago"), at), "CT", "US Central still shows as CT");
        Eq(ZoneBook.FromLabel("China"), "Asia/Shanghai", "an export's China label reads back as Shanghai");
        Eq(ZoneBook.FromLabel("Taiwan"), "Asia/Taipei", "an export's Taiwan label reads back as Taipei");
        Eq(ZoneBook.FromLabel("CST"), (string?)null, "CST still names no single zone");
        Ok(ZoneBook.LabelRoundTrips(ZoneBook.Resolve("Asia/Shanghai"), at), "the China label round-trips");
    }
}
