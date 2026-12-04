using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using KosHome.Apps.OceanFishing.Core;

/// <summary>
/// Runnable checks for the Ocean Fishing app's logic: the schedule against route.py, the card's display timing, the
/// alarm, the "worth boarding" tags, the fish tabs, the spectral-current clock and the overlay layout. No Dalamud, no game.
///
/// Run: dotnet run --project tests/OceanFishing -c Release
/// </summary>
internal static class Program
{
    private static int passed;
    private static int failed;

    // Item ids from the game's Item sheet (dumped offline with Lumina); names in comments.
    private const uint Sothis = 29788, Elasmosaurus = 29791, CoralManta = 29789, Stonescale = 29790;
    private const uint SeafaringToad = 32094, Hafgufa = 32074, Placodus = 32114;
    private const uint Taniwha = 40540, GlassDragon = 40560, JewelOfPlumSpring = 40600, HellsClaw = 40580;
    private const uint Manasvin = 51247, Akupara = 51228;
    private const uint GreatGrandmarlin = 29758, HiAetherlouse = 29761;
    private const uint Ragworm = 29714, Krill = 29715, PlumpWorm = 29716;
    private const uint GaladionChovy = 28938, Drunkfish = 29744, LeopardPrawn = 40543, SilentShark = 40548;

    private static int Main()
    {
        var dir = AppContext.BaseDirectory;
        var data = OceanData.Parse(File.ReadAllText(Path.Combine(dir, "ocean-fishing.json")));
        var schedule = new Schedule(data);

        DataSection(data);
        DataGapsSection(data);
        ScheduleSection(data, schedule, Path.Combine(dir, "route-py-schedule.json"));
        DisplaySection(data, schedule);
        AlarmSection(data, schedule);
        WorthSection(data);
        FishListSection(data);
        SpectralSection();
        StopChoiceSection();
        LayoutAndTextSection();

        Console.WriteLine();
        Console.WriteLine($"  {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---------------- helpers ----------------

    private static void Check(bool condition, string label)
    {
        if (condition)
        {
            passed++;
            Console.WriteLine($"  ok   {label}");
        }
        else
        {
            failed++;
            Console.WriteLine($"  FAIL {label}");
        }
    }

    private static void Equal<T>(T actual, T expected, string label)
        => Check(EqualityComparer<T>.Default.Equals(actual, expected), $"{label} (expected {expected}, got {actual})");

    private static long Utc(int y, int mo, int d, int h, int mi, int s = 0, int ms = 0)
        => new DateTimeOffset(y, mo, d, h, mi, s, ms, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static string TimeName(TimeOfDay t) => t.ToString();

    // ---------------- sections ----------------

    private static void DataSection(OceanData data)
    {
        Console.WriteLine("Data file");
        Equal(data.RouteTable.Count, 144, "route table has 144 rows (12 days of voyages)");
        Equal(data.Routes.Count, 21, "21 IKDRoute rows: 12 Indigo + 9 Ruby");
        Equal(data.Routes.Values.Count(r => r.Family == RouteFamily.Indigo), 12, "12 Indigo routes");
        Equal(data.Routes.Values.Count(r => r.Family == RouteFamily.Ruby), 9, "9 Ruby routes (post-7.5)");
        Equal(data.IkdSpots.Count, 13, "13 stops (IKDSpot rows)");
        Equal(data.Spots.Count, 26, "26 fishing spots: every stop's normal and spectral spot");
        Equal(data.Spots.Values.Sum(s => s.Count), 260, "260 fish rows");
        Check(data.IkdSpots.Values.All(s => data.Spots.ContainsKey(s.NormalSpot) && data.Spots.ContainsKey(s.SpectralSpot)),
            "every stop's two spots have fish");
        var thav = data.IkdSpots.Values.Where(s => s.NameEn is "Unnamed Island" or "Thavnair").ToList();
        Equal(thav.Count, 2, "Patch 7.5 stops present (Unnamed Island, Thavnair)");
        Check(thav.All(s => data.FishAt(s.NormalSpot).Count() == 10 && data.FishAt(s.SpectralSpot).Count() == 10),
            "the 7.5 stops carry 10 + 10 fish");
        Check(data.Spots.Values.SelectMany(s => s).All(f => f.Stars is >= 1 and <= 5 && f.Tug is >= 1 and <= 3 && f.Times.Length > 0),
            "every fish has stars 1-5, a tug and at least one time of day");
        var fabled = data.Spots.Values.SelectMany(s => s).Where(f => f.Stars == 5).ToList();
        Equal(fabled.Count, 13, "13 five-star fish (game OceanStars agrees)");
        Check(fabled.All(f => f.Spectral && f.Intuition is not null), "every five-star fish is a spectral-current intuition fish");
        Equal(data.Spots.Values.SelectMany(s => s).Count(f => f.Intuition is not null), 26, "26 intuition fish");
        var mm = data.Fish(SilentShark)!;
        Check(mm.MoochOnly && mm.MoochFrom.Contains(LeopardPrawn), "Silent Shark is mooch-only from Leopard Prawn");
        var drunk = data.Fish(Drunkfish)!;
        Check(drunk.Intuition is { Seconds: 60 } i && i.Needs.Single() == new IntuitionNeed(GaladionChovy, 3),
            "Drunkfish needs 3 Galadion Chovy, 60 s of intuition");
        Equal(data.Missions.Count, 35, "35 mission rules (4 untranslated sheet rows have no rule)");
        Check(data.Missions[7].Categories!.SequenceEqual(["Shark"]), "mission 7 'Catch sharks' counts sharks");
        Equal(data.Missions[2].MinStars, 3, "mission 2 counts 3-star fish and up");
        Equal(data.Missions[4].Tug, 1, "mission 4 counts weak bites (!)");
        Check(data.FishParameter.Count == 259 && data.FishParameter.Values.All(v => v is >= 828 and < 1522),
            "259 fish map to fish-guide rows inside the caught-fish bitmap (ClientStructs bitCount 1522)");
    }

    /// <summary>Values filled in from two independent sources (the community Ocean Fishing Spreadsheet and Teamcraft's
    /// crowd-sourced catch records), and the gaps that remain because the sources disagreed or one had too few samples.</summary>
    private static void DataGapsSection(OceanData data)
    {
        Console.WriteLine("Data gaps (hooksets, mooch bite times)");
        char HookAt(uint spot, uint item) => data.FishAt(spot).Single(f => f.Item == item).Hook;

        // Item ids from the game's Item sheet; spots are FishingSpot rows (334/335 Unnamed Island, 336/337 Thavnair).
        Equal(HookAt(334, 51209), 'P', "First Mate's Finger: Precision");
        Equal(HookAt(334, 51210), 'W', "Specterfish: Powerful");
        Equal(HookAt(334, 51217), 'P', "Spectral Starfish: Precision despite a heavy (!!!) bite");
        Equal(HookAt(335, Akupara), 'W', "Akupara: Powerful");
        Check(HookAt(336, 51687) == 'P' && HookAt(337, 51687) == 'P', "Junior Jinbei: Precision at both Thavnair spots");
        Equal(HookAt(337, 51243), 'W', "Satrapsaurus: Powerful");

        // Left empty: the sources disagree (Darpana, Pliosaurus) or Teamcraft has under 10 hookset samples.
        Check(new (uint Spot, uint Item)[] { (334, 51218), (337, 51241), (337, 51246), (337, Manasvin) }.All(x => HookAt(x.Spot, x.Item) == '\0'),
            "Frolicsome Fish, Darpana, Pliosaurus and Manasvin stay without a hookset");

        var grandmarlin = data.Fish(GreatGrandmarlin)!;
        Check(grandmarlin.Bites.SequenceEqual([new BiteInfo(HiAetherlouse, 2, 3, false)]),
            "Great Grandmarlin: 2-3 s on a Hi-aetherlouse mooch");

        var all = data.Spots.Values.SelectMany(s => s).ToList();
        var noHook = all.Count(f => f.Hook == '\0');
        var moochNoBite = all.Count(f => f.MoochFrom.Count > 0 && f.Bites.Count == 0);
        Equal(noHook, 4, "fish rows still without a hookset");
        Equal(moochNoBite, 6, "mooch fish still without a bite time");
        Check(all.All(f => f.Hook is 'P' or 'W' or '\0'), "every hookset is P, W or empty");
    }

    private static void ScheduleSection(OceanData data, Schedule schedule, string fixturePath)
    {
        Console.WriteLine("Schedule vs route.py");
        using var doc = JsonDocument.Parse(File.ReadAllText(fixturePath));
        var root = doc.RootElement;
        var rows = root.GetProperty("departures").EnumerateArray().ToList();
        Check(rows.Count >= 300, $"fixture has {rows.Count} departures");

        int indigoBad = 0, rubyBad = 0;
        var labelToRoute = new Dictionary<string, uint>();
        var labelConflict = 0;
        foreach (var row in rows)
        {
            var ms = row.GetProperty("ms").GetInt64();
            var v = schedule.At(Schedule.VoyageNumber(ms));
            if (v.DepartureMs != ms) indigoBad++;

            var last = v.Indigo.Stops[2];
            if (v.Indigo.NameEn != row.GetProperty("indigoDest").GetString() || TimeName(last.Time) != row.GetProperty("indigoTime").GetString())
                indigoBad++;

            var stops = row.GetProperty("rubyStops").EnumerateArray().ToList();
            for (var i = 0; i < 3; i++)
            {
                var s = v.Ruby.Stops[i];
                if (data.IkdSpots[s.IkdSpot].NameEn != stops[i][0].GetString() || TimeName(s.Time) != stops[i][1].GetString())
                {
                    rubyBad++;
                    break;
                }
            }

            var label = row.GetProperty("rubyName").GetString()!;
            if (labelToRoute.TryGetValue(label, out var seen) && seen != v.Ruby.Id) labelConflict++;
            labelToRoute[label] = v.Ruby.Id;
        }

        Equal(indigoBad, 0, $"Indigo: destination + time and departure match route.py on all {rows.Count} departures");
        Equal(rubyBad, 0, $"Ruby: all three stops and times match route.py on all {rows.Count} departures");
        Equal(labelConflict, 0, "each route.py Ruby name maps to one route");
        Equal(labelToRoute.Count, 9, "all nine Ruby routes appear");

        var now = root.GetProperty("now").GetInt64();
        Equal(schedule.Next(now).DepartureMs, root.GetProperty("nextVoyage").GetInt64(), "next departure = route.py next_voyage");
        Equal(schedule.Boardable(now).DepartureMs, rows[0].GetProperty("ms").GetInt64(), "the voyage in progress is still boardable at +7:30");

        var dep = rows[0].GetProperty("ms").GetInt64();
        Check(Schedule.BoardingOpen(dep), "boarding open at the departure time");
        Check(Schedule.BoardingOpen(dep + 15 * 60_000 - 1), "boarding open at +14:59.999");
        Check(!Schedule.BoardingOpen(dep + 15 * 60_000), "boarding closed at +15:00");
        Equal(schedule.Boardable(dep + 15 * 60_000).DepartureMs, dep + Schedule.VoyageMs, "at +15:00 the card moves to the next voyage");
        Equal(schedule.Boardable(dep - 1).DepartureMs, dep, "a millisecond before departure, that departure is next");
        Check(rows.All(r => DateTimeOffset.FromUnixTimeMilliseconds(r.GetProperty("ms").GetInt64()) is { Minute: 0, Second: 0 } u && u.Hour % 2 == 0), "fixture: every route.py departure is on an even UTC hour");
        var odd = now + 37 * 60_000 + 12_345; // not on any boundary
        var appDepartures = schedule.Upcoming(odd, 300).Select(v => v.DepartureMs)
            .Concat(Enumerable.Range(0, 300).Select(i => schedule.Next(odd + i * 1_234_567L).DepartureMs))
            .Concat(Enumerable.Range(-150, 300).Select(i => schedule.At(Schedule.VoyageNumber(now) + i).DepartureMs))
            .ToList();
        Check(appDepartures.All(ms => DateTimeOffset.FromUnixTimeMilliseconds(ms) is { Minute: 0, Second: 0, Millisecond: 0 } u && u.Hour % 2 == 0),
            $"every app departure (Upcoming / Next / At, {appDepartures.Count}) is on an even UTC hour");

        Equal(Schedule.VoyageNumber(-1), -1L, "voyage number floors before 1970");
        Equal(schedule.At(-1).DepartureMs, -Schedule.VoyageMs, "a negative voyage number still finds its route row");
        var up = schedule.Upcoming(now, 4).ToList();
        Check(up.Count == 4 && up[0].DepartureMs == dep && up.Zip(up.Skip(1)).All(p => p.Second.DepartureMs - p.First.DepartureMs == Schedule.VoyageMs),
            "Upcoming lists consecutive 2-hour departures starting with the boardable one");
    }

    private static void DisplaySection(OceanData data, Schedule schedule)
    {
        Console.WriteLine("Card timing (UTC maths, local clock alignment)");
        var zero = TimeSpan.Zero;
        var ist = TimeSpan.FromMinutes(330);
        var t = Utc(2026, 12, 3, 9, 0); // odd UTC hour: no boarding window anywhere near
        Check(DisplayRules.InPopupWindow(t, zero, 10, 20), "10-minute pop-up at :00 (UTC clock)");
        Check(DisplayRules.InPopupWindow(t + 19_999, zero, 10, 20), "still up at :00:19.999");
        Check(!DisplayRules.InPopupWindow(t + 20_000, zero, 10, 20), "down at :00:20");
        Check(!DisplayRules.InPopupWindow(t + 9 * 60_000 + 59_000, zero, 10, 20), "down at :09:59");
        Check(DisplayRules.InPopupWindow(t + 10 * 60_000, zero, 10, 20), "up again at :10:00");
        Check(DisplayRules.InPopupWindow(Utc(2026, 12, 3, 8, 30), ist, 60, 20), "60-minute pop-up follows the IST clock: 14:00 IST = 08:30 UTC");
        Check(!DisplayRules.InPopupWindow(Utc(2026, 12, 3, 9, 0), ist, 60, 20), "...and not at 09:00 UTC (14:30 IST)");
        Check(DisplayRules.InPopupWindow(Utc(2026, 12, 3, 9, 15), TimeSpan.FromMinutes(345), 30, 20), "a +5:45 zone aligns to its own :00/:30");
        Check(!DisplayRules.InPopupWindow(t, zero, 10, 0) && !DisplayRules.InPopupWindow(t, zero, 0, 20), "zero interval or zero seconds never shows");

        // A zone with DST: the pop-up follows the wall clock on both sides of the change because the offset is taken at the instant.
        var london = FindZone("GMT Standard Time", "Europe/London");
        if (london is not null)
        {
            var summer = Utc(2026, 7, 1, 11, 0); // 12:00 BST
            var winter = Utc(2026, 12, 1, 12, 0); // 12:00 GMT
            Check(DisplayRules.InPopupWindow(summer, london.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(summer)), 60, 20)
                  && DisplayRules.InPopupWindow(winter, london.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(winter)), 60, 20),
                "hourly pop-up at local 12:00 both in summer and winter (London)");
            Equal(Text.LocalClock(summer, london), "12:00", "departure clock shows local summer time");
            Equal(Text.LocalClock(winter, london), "12:00", "departure clock shows local winter time");
        }
        else
        {
            Check(false, "London time zone not found on this machine");
        }

        var dep = Utc(2026, 12, 3, 8, 0);
        Check(DisplayRules.CardVisible(DisplayMode.EveryNMinutes, dep + 14 * 60_000 + 59_000, zero, 10, 20), "boarding window keeps the card up at +14:59 (outside the pop-up)");
        Check(!DisplayRules.CardVisible(DisplayMode.EveryNMinutes, dep + 15 * 60_000 + 30_000, zero, 10, 20), "card goes at +15:30 (boarding closed, no pop-up)");
        Check(DisplayRules.CardVisible(DisplayMode.Always, t + 123_456, zero, 10, 20), "Always: card up any time");
        Check(!DisplayRules.CardVisible(DisplayMode.BoatOnly, dep, zero, 10, 20), "On the boat only: no card even while boarding");
        Check(!DisplayRules.CardVisible(DisplayMode.Off, dep, zero, 10, 20), "Off: no card");

        var land = new ScreenContext(false, false, false, false, false);
        var boat = land with { OnBoat = true };
        Equal(DisplayRules.Decide(DisplayMode.BoatOnly, boat, t, zero, 10, 20, true), (true, false), "on the boat, the default mode shows the overlay");
        Equal(DisplayRules.Decide(DisplayMode.EveryNMinutes, boat, t, zero, 10, 20, true), (true, false), "on the boat, the pop-up mode shows the overlay, not the card");
        Equal(DisplayRules.Decide(DisplayMode.Off, boat, t, zero, 10, 20, true), (false, false), "Off hides the overlay too");
        Equal(DisplayRules.Decide(DisplayMode.Always, boat with { InCutscene = true }, t, zero, 10, 20, true), (false, false), "cutscenes hide everything");
        Equal(DisplayRules.Decide(DisplayMode.Always, land with { UiHidden = true }, t, zero, 10, 20, true), (false, false), "a hidden game UI hides everything");
        Equal(DisplayRules.Decide(DisplayMode.Always, land with { InCombat = true }, t, zero, 10, 20, true), (false, false), "combat hides the card when that setting is on");
        Equal(DisplayRules.Decide(DisplayMode.Always, land with { InOtherDuty = true }, t, zero, 10, 20, false), (false, true), "with that setting off, the card stays in duties");
        Equal(DisplayRules.Decide(DisplayMode.Always, land, t, zero, 10, 20, true), (false, true), "Always: card on land");
        Equal(DisplayRules.NormalizeInterval(7), 5, "a hand-edited 7 minutes snaps to 5");
        Equal(DisplayRules.NormalizeInterval(45), 30, "45 snaps to 30 (ties go to the smaller)");
    }

    private static TimeZoneInfo? FindZone(params string[] ids)
    {
        foreach (var id in ids)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return null;
    }

    private static void AlarmSection(OceanData data, Schedule schedule)
    {
        Console.WriteLine("Alarm");
        var none = new HashSet<uint>();
        var all = new AlarmSettings(true, 5, AlarmFilter.All, AlarmFilter.All, none);
        var planner = new AlarmPlanner(schedule, data);
        var dep = Utc(2026, 12, 3, 10, 0);
        Equal(planner.Poll(dep - 5 * 60_000 - 1, all).Count, 0, "nothing before the lead window");
        var first = planner.Poll(dep - 5 * 60_000, all);
        Check(first.Count == 2 && first.All(c => c.Voyage.DepartureMs == dep), "both ships ring at exactly 5 minutes before");
        Equal(planner.Poll(dep - 4 * 60_000, all).Count, 0, "polling again in the window does not ring twice");
        Equal(planner.Poll(dep - 1, all).Count, 0, "...nor a millisecond before departure");
        Equal(planner.Poll(dep, all).Count, 0, "at departure the window has closed (the next one is 2 h away)");
        Equal(planner.Poll(dep + Schedule.VoyageMs - 5 * 60_000, all).Count, 2, "the next departure rings once more");

        var late = new AlarmPlanner(schedule, data);
        Equal(late.Poll(dep + 60_000, all).Count, 0, "a window that passed is not rung late");
        Equal(new AlarmPlanner(schedule, data).Poll(dep - 60_000, all with { Enabled = false }).Count, 0, "disabled: silent");
        Equal(new AlarmPlanner(schedule, data).Poll(dep - 60_000, all with { LeadMinutes = 0 }).Count, 0, "zero lead: silent");

        // Filters over a whole 12-day cycle: count rings per ship and compare with the tags directly.
        var worth = all with { Indigo = AlarmFilter.WorthOnly, Ruby = AlarmFilter.None };
        var picked = all with { Indigo = AlarmFilter.None, Ruby = AlarmFilter.Picked, PickedRoutes = new HashSet<uint> { 19 } };
        var pw = new AlarmPlanner(schedule, data);
        var pp = new AlarmPlanner(schedule, data);
        int worthRings = 0, worthExpected = 0, pickedRings = 0, pickedExpected = 0, wrongShip = 0;
        var start = Schedule.VoyageNumber(dep);
        for (var vn = start; vn < start + 144; vn++)
        {
            var v = schedule.At(vn);
            var at = v.DepartureMs - 60_000;
            foreach (var c in pw.Poll(at, worth))
            {
                worthRings++;
                if (c.Family != RouteFamily.Indigo || !c.Tags.Worth) wrongShip++;
            }

            foreach (var c in pp.Poll(at, picked))
            {
                pickedRings++;
                if (c.Family != RouteFamily.Ruby || c.Route.Id != 19) wrongShip++;
            }

            if (Worth.Tag(data, v.Indigo).Worth) worthExpected++;
            if (v.Ruby.Id == 19) pickedExpected++;
        }

        Equal(worthRings, worthExpected, $"'worth boarding only' rings for exactly the tagged Indigo departures ({worthExpected} of 144)");
        Equal(pickedRings, pickedExpected, $"a picked route rings for its departures only ({pickedExpected} of 144)");
        Equal(wrongShip, 0, "no ring for a ship or route that was filtered out");
        Check(worthExpected is > 0 and < 144 && pickedExpected is > 0 and < 144, "the filters actually filter (neither none nor all)");

        // OF-1: the even hour opens boarding; the ship sails when boarding closes 15 minutes later (the card's wording).
        var line = AlarmText.Line("Indigo", "Bloodbrine Sea", dep - 5 * 60_000, schedule.At(Schedule.VoyageNumber(dep)), TimeZoneInfo.Utc);
        Equal(line, "Indigo route: Bloodbrine Sea, boarding opens in 5 min (10:00, closes 10:15).", "alarm text: boarding opens at the even hour and closes 15 min later");
        Check(!line.Contains("leave"), "alarm text does not call the boarding time a departure");
        Equal(AlarmText.Line("Ruby", "x", dep - 1, schedule.At(Schedule.VoyageNumber(dep)), TimeZoneInfo.Utc),
            "Ruby route: x, boarding opens in 1 min (10:00, closes 10:15).", "alarm text never says 0 min");
    }

    private static void WorthSection(OceanData data)
    {
        Console.WriteLine("Worth boarding (hand-checked against the Ruby spreadsheet's route labels and the fish times)");
        // Ruby: label -> (route id, fabled, best-for). The label is the community spreadsheet's name for the route.
        var ruby = new (uint Route, string Label, uint[] Fabled, string[] Cats)[]
        {
            (13, "Shellfish / Taniwha", [Taniwha], ["Shellfish"]),
            (14, "Glass Dragon & Jewel", [GlassDragon, JewelOfPlumSpring], []),
            (15, "Shellfish / Shrimp", [], ["Shellfish", "Shrimp"]),
            (16, "Squid / Taniwha", [Taniwha], ["Squid"]),
            (17, "Squid / Glass Dragon", [GlassDragon], ["Squid"]),
            (18, "Shrimp / Hells' Claw (our rule adds Squid: 3 squid and 3 shrimp bite there)", [HellsClaw], ["Shrimp", "Squid"]),
            (19, "Mantis / Manasvin", [Manasvin], ["Mantis"]),
            (20, "Prehistoric / Akupara", [Akupara], ["Prehistoric"]),
            (21, "Mantis / Taniwha", [Taniwha], ["Mantis"]),
        };
        foreach (var (route, label, fab, cats) in ruby)
            Expect(data, route, label, fab, cats);

        // Indigo: the fabled fish follow from each blue fish's spectral time (Sothis Galadion Night, Elasmosaurus N. Merlthor
        // Day, Coral Manta S. Merlthor Night, Stonescale Rhotano Sunset, Hafgufa Cieldalaes Night, Seafaring Toad
        // Bloodbrine Day, Placodus Rothlyt Sunset).
        Expect(data, 1, "N. Merlthor Night", [], ["Shark"]);
        Expect(data, 2, "N. Merlthor Day", [Sothis, Elasmosaurus], []);
        Expect(data, 3, "N. Merlthor Sunset", [CoralManta], []);
        Expect(data, 4, "Rhotano Night", [], []);
        Expect(data, 5, "Rhotano Day", [CoralManta], ["Shark"]);
        Expect(data, 6, "Rhotano Sunset", [Sothis, Stonescale], []);
        Expect(data, 8, "Bloodbrine Day", [SeafaringToad], ["Crab"]);
        Expect(data, 9, "Bloodbrine Sunset", [Hafgufa, Elasmosaurus], []);
        Expect(data, 10, "Rothlyt Night", [Stonescale], ["Fugu"]);
        Expect(data, 12, "Rothlyt Sunset", [Hafgufa, Placodus], []);
        Check(!Worth.Tag(data, data.Routes[4]).Worth, "Rhotano Night is not worth boarding by this rule");
    }

    private static void Expect(OceanData data, uint route, string label, uint[] fabled, string[] cats)
    {
        var tags = Worth.Tag(data, data.Routes[route]);
        var gotFab = tags.Fabled.Select(f => f.Item).OrderBy(i => i).ToArray();
        var gotCats = tags.Categories.Select(c => c.Category).ToArray();
        Check(gotFab.SequenceEqual(fabled.OrderBy(i => i)) && gotCats.SequenceEqual(cats),
            $"route {route} {label}: fabled [{string.Join(",", gotFab)}] best for [{string.Join(",", gotCats)}]");
    }

    private static void FishListSection(OceanData data)
    {
        Console.WriteLine("Fish tabs");
        var route2 = data.Routes[2]; // S. Merlthor Sunset, Galadion Night, N. Merlthor Day
        var galadionNight = route2.Stops[1];
        var spectral = FishLists.For(data, galadionNight, FishTab.Spectral, true, []);
        Check(spectral.Any(f => f.Item == Sothis), "Galadion at Night: Sothis is in the spectral tab");
        Check(spectral.All(f => f.Spectral && f.BitesAt(TimeOfDay.Night)), "spectral tab: only spectral fish that bite at Night");
        Check(spectral.Zip(spectral.Skip(1)).All(p => p.First.Stars > p.Second.Stars || (p.First.Stars == p.Second.Stars && p.First.Points >= p.Second.Points)),
            "sorted by stars, then points");
        var galadionDay = data.Routes[4].Stops[0]; // Galadion Day
        Check(FishLists.For(data, galadionDay, FishTab.Spectral, true, []).All(f => f.Item != Sothis), "Galadion at Day: no Sothis");
        var intu = FishLists.For(data, galadionNight, FishTab.Intuition, false, []);
        Check(intu.Any(f => f.Item == Drunkfish) && intu.Any(f => f.Item == Sothis) && intu.All(f => f.Intuition is not null),
            "intuition tab: Drunkfish and Sothis, nothing without an intuition rule");
        var all = FishLists.For(data, galadionNight, FishTab.All, false, []);
        Check(all.Count == all.Distinct().Count() && all.Count > spectral.Count, "All tab: both spots, no duplicates");

        var sharks = data.Missions[7];
        var mission = FishLists.For(data, galadionNight, FishTab.Missions, false, [(sharks, 0)]);
        Check(mission.Count > 0 && mission.All(f => f.Categories.Contains("Shark") && !f.Spectral), "missions tab (no current): sharks from the normal spot only");
        var missionSpec = FishLists.For(data, galadionNight, FishTab.Missions, true, [(sharks, 0)]);
        Check(missionSpec.Count >= mission.Count, "missions tab (current up): spectral sharks join");
        Equal(FishLists.For(data, galadionNight, FishTab.Missions, false, [(sharks, sharks.Total)]).Count, 0, "a finished mission lists nothing");
        Equal(FishLists.DefaultTab(true), FishTab.Spectral, "a current opens the Spectral tab");
        Equal(FishLists.DefaultTab(false), FishTab.All, "no current opens All");
        Equal(FishLists.For(data, new StopDef(999, TimeOfDay.Day), FishTab.All, false, []).Count, 0, "unknown stop lists nothing");
        Check(data.Routes.Values.All(r => r.Stops.Count == 3), "routes have three stops");
    }

    private static void SpectralSection()
    {
        Console.WriteLine("Spectral current clock");
        var c = new SpectralClock();
        c.Observe(0, false, 420);
        Equal(c.NextLength, 120f, "first stop: a current lasts 2:00");
        c.Observe(0, true, 400);
        Equal(c.Remaining, 120f, "current starts: 2:00 left");
        c.Observe(0, true, 340);
        Equal(c.Remaining, 60f, "a minute later: 1:00 left");
        c.Observe(0, false, 280);
        Equal(c.Remaining, (float?)null, "current over: no timer");
        c.Observe(1, false, 420);
        Equal(c.NextLength, 120f, "stop 2 after a full current: 2:00");
        c.Observe(2, false, 420);
        Equal(c.NextLength, 180f, "stop 2 passed with no current: the next one is 3:00");
        c.Observe(2, true, 150);
        Equal(c.Remaining, 120f, "with 2:30 left at the stop it is cut to end at 0:30 (2:00 of 3:00)");
        Equal(c.NextLength, 180f, "the minute cut off carries to the next current, capped at 3:00");
        c.Observe(2, true, 30);
        Equal(c.Remaining, 0f, "at 0:30 left the current is out of time");

        var d = new SpectralClock();
        d.Observe(0, false, 101);
        d.Observe(0, true, 100);
        Equal(d.Remaining, 70f, "a current with 1:40 left at the stop runs 1:10");
        Equal(d.NextLength, 170f, "the 50 s cut off carries over (2:00 + 0:50)");
        d.Observe(1, false, 420);
        d.Observe(1, true, 400);
        Equal(d.Remaining, 170f, "...and the next current runs 2:50");
        d.Observe(1, true, float.NaN);
        Equal(d.Remaining, 170f, "a NaN reading is ignored");
        d.Reset();
        Equal(d.NextLength, 120f, "reset for a new voyage");

        // OF-2: a current already running at the first reading (app switched on, reload, transient null read) has an
        // unknown start, so it gets no countdown; a stop seen only part-way does not predict a 3:00 current.
        var e = new SpectralClock();
        e.Observe(1, true, 300); // the current really began at 360
        Equal(e.Remaining, (float?)null, "a current seen mid-way is not given a fresh 2:00");
        e.Observe(1, true, 280);
        Equal(e.Remaining, (float?)null, "...nor a countdown on the next reading");
        e.Observe(1, false, 240);
        Equal(e.Remaining, (float?)null, "it ends: no timer");
        e.Observe(2, false, 420);
        Equal(e.NextLength, 120f, "the stop had a current: the next one is 2:00, not 3:00");
        e.Observe(2, true, 400);
        Equal(e.Remaining, 120f, "the next current, seen from its start, counts down normally");

        var f = new SpectralClock();
        f.Observe(1, false, 200); // switched on mid-stop: a current may already have come and gone
        f.Observe(2, false, 420);
        Equal(f.NextLength, 120f, "a stop seen only part-way does not predict a 3:00 current");
        f.Observe(3, false, 420);
        Equal(f.NextLength, 180f, "a stop seen whole with no current still predicts 3:00");

        var g = new SpectralClock();
        g.Observe(0, false, 420);
        g.Observe(1, false, 420);
        Equal(g.NextLength, 180f, "voyage start: stop 1 seen from the start with no current predicts 3:00");
        g.Reset();
        g.Observe(1, true, 200);
        Equal(g.Remaining, (float?)null, "after a reset a running current has no countdown");
    }

    private static void StopChoiceSection()
    {
        Console.WriteLine("Stop shown");
        var s = new BoatSnapshot(1, 0, VoyagePhase.Fishing, 300, false, 0, [], null, null);
        Equal(StopChoice.Shown(s, true), (0, false), "fishing at stop 1 shows stop 1");
        Equal(StopChoice.Shown(s with { Phase = VoyagePhase.SwitchingZone }, true), (1, true), "sailing on: preview stop 2");
        Equal(StopChoice.Shown(s with { Phase = VoyagePhase.SwitchingZone }, false), (0, false), "preview off: stays on stop 1");
        Equal(StopChoice.Shown(s with { Phase = VoyagePhase.SwitchingZone, ZoneIndex = 2 }, true), (2, false), "after the last stop there is nothing to preview");
        Equal(StopChoice.Shown(s with { ZoneIndex = 7 }, true), (0, false), "an out-of-range zone index falls back to stop 1");
    }

    private static void LayoutAndTextSection()
    {
        Console.WriteLine("Layout and text");
        var (x, y) = OverlayLayout.TopLeft(0, 0, 1920, 1080, 420, 300, 16, 0.22f);
        Check(Math.Abs(x - 1484) < 0.01 && Math.Abs(y - 237.6) < 0.01, $"docked 16 px from the right edge, 22% down (got {x:0.0},{y:0.0})");
        var (gap, frac) = OverlayLayout.FromTopLeft(0, 0, 1920, 1080, 420, x, y);
        Check(Math.Abs(gap - 16) < 0.01 && Math.Abs(frac - 0.22f) < 0.001, "stored position round-trips");
        var (_, lowY) = OverlayLayout.TopLeft(0, 0, 1920, 1080, 420, 300, 16, 0.95f);
        Equal(lowY, 780f, "a window too low is pulled back on screen");
        var (bigX, _) = OverlayLayout.TopLeft(0, 0, 1920, 1080, 3000, 300, 16, 0.22f);
        Equal(bigX, 0f, "a window wider than the screen keeps its left edge visible");
        var (offGap, _) = OverlayLayout.FromTopLeft(0, 0, 1920, 1080, 420, 1800, 300);
        Equal(offGap, 0f, "dragged past the right edge stores a zero gap");
        var (vx, vy) = OverlayLayout.TopLeft(100, 50, 1920, 1080, 300, 200, 16, 0.22f);
        Check(Math.Abs(vx - 1704) < 0.01 && Math.Abs(vy - 287.6) < 0.01, "a viewport not at the origin is honoured");
        Equal(OverlayLayout.Width(true, OverlayDetail.Full, 1.5f), 630f, "full overlay width scales with the UI");
        Equal(OverlayLayout.Width(false, OverlayDetail.Full, 1f), OverlayLayout.CardWidth, "the card ignores the detail level");
        Equal(OverlayLayout.Width(true, OverlayDetail.Short, float.NaN), OverlayLayout.ShortWidth, "a bad scale falls back to 1");

        Equal(Text.Countdown(3725), "1:02:05", "countdown over an hour");
        Equal(Text.Countdown(65.2), "1:06", "countdown rounds up partial seconds");
        Equal(Text.Countdown(-3), "0:00", "negative countdown");
        Equal(Text.Countdown(double.NaN), "0:00", "NaN countdown");
        Equal(Text.Bite(new BiteInfo(Ragworm, 4, 8, true)), "4-8s", "bite range");
        Equal(Text.Bite(new BiteInfo(Krill, 5.5f, 0, false)), "5.5s+", "open-ended bite");
        Equal(Text.Bite(new BiteInfo(PlumpWorm, 3, 3, false)), "3s", "single bite value");
        Equal(Text.Yield(2, 3), "2-3", "double-hook range");
        Equal(Text.Stars(5), "\u2605\u2605\u2605\u2605\u2605", "five stars");
        Equal(Text.Times("DSN"), "any time", "all times");
        Equal(Text.Times("SN"), "Sunset/Night", "two times");
    }
}
