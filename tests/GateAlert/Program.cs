using System;
using System.Collections.Generic;
using System.Linq;
using KosHome.Apps.GateAlert.Core;

/// <summary>
/// Runnable checks for the announcement parser, the watch matcher, the slot schedule and the alert lifetime.
/// The attendant's real lines (NpcYell rows, verbatim from the installed client and xivapi) are the fixtures in
/// RealYellTests/LifecycleTests; the older samples above them are hand-written shapes.
/// Run: dotnet run --project GateAlert.Tests
/// </summary>
internal static class Program
{
    private const string Attendant = "Gold Saucer Attendant";

    private static int passed;
    private static int failed;

    private static int Main()
    {
        // ---- parsing: the shapes we expect to recognise ----
        Parses(Attendant, "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.",
            "Cliffhanger", "the Event Square");

        Parses(Attendant, "A limited-time event \"Any Way the Wind Blows\" is now underway in the Wonder Square.",
            "Any Way the Wind Blows", "the Wonder Square");

        Parses(Attendant, "A limited-time event \u201cAir Force One\u201d is now underway in the Airship Landing.",
            "Air Force One", "the Airship Landing");

        Parses(Attendant, "A limited-time event \u201cLeap of Faith\u201d is now underway in the Gold Saucer.",
            "Leap of Faith", "the Gold Saucer");

        Parses(Attendant, "The GATE \u201cThe Slice Is Right\u201d has begun in the Round Square.",
            "The Slice Is Right", "the Round Square");

        // No quotes at all, but the name is one we know and the line is a marker.
        Parses(Attendant, "A limited-time event, Cliffhanger, is now underway in the Event Square.",
            "Cliffhanger", "the Event Square");

        // Non-breaking space, the kind the client sprinkles into announcements.
        Parses(Attendant, "A limited-time\u00a0event \u201cCliffhanger\u201d is now underway in the Event Square.",
            "Cliffhanger", "the Event Square");

        // User-supplied GATE name, announced by the attendant without an announcement phrase.
        Parses(Attendant, "The \u201cBlunderville Sprint\u201d GATE is now open!",
            "Blunderville Sprint", string.Empty, ["Blunderville Sprint"]);

        // Attendant sender is matched exactly (trim + case-insensitive), not as a substring.
        Parses("  gold saucer attendant  ", "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.",
            "Cliffhanger", "the Event Square");

        // ---- parsing: what must NOT fire ----
        Rejects("Random Player", "That \"Cliffhanger\" was fun, eh?");
        Rejects(Attendant, "Please visit the \u201cPrize Claim\u201d counter when you have a moment.");
        Rejects(Attendant, "Speak with the \u201cGate Keeper\u201d for details on upcoming events.");
        Rejects(Attendant, string.Empty);
        Rejects(Attendant, "A limited-time event is now underway in the Event Square.");

        // Player spoof: same wording as a real announcement, wrong sender — must not parse.
        Rejects("Random Player", "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.");
        Rejects("Random Player", "A limited-time event \"Any Way the Wind Blows\" is now underway in the Wonder Square.");
        Rejects("Totally Not Gold Saucer Attendant", "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.");
        Rejects("Gold Saucer Attendant's Cousin", "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.");
        Rejects(string.Empty, "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.");
        Rejects(null!, "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.");

        // Doubled open curly quotes must not truncate via a bogus close-quote set.
        Parses(Attendant, "A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.",
            "Cliffhanger", "the Event Square");

        // Custom tokens match whole words only, and unquoted ones need an announcement line.
        Rejects(Attendant, "Welcome to the Gold Saucer!", ["the"]);
        Rejects(Attendant, "Please visit the \u201cPrize Claim\u201d counter when you have a moment.", ["rize"]);
        Parses(Attendant, "The \u201cBlunderville Sprint\u201d GATE is now open!",
            "Blunderville Sprint", string.Empty, ["sprint"]);
        Parses(Attendant, "A limited-time event, Blunderville Sprint, is now underway in the Event Square.",
            "Blunderville Sprint", "the Event Square", ["Blunderville Sprint"]);

        // ---- matching ----
        var cliffhanger = new GateAnnouncement("Cliffhanger", "the Event Square", Attendant, "x");
        var wind = new GateAnnouncement("Any Way the Wind Blows", "the Wonder Square", Attendant, "x");

        var inSaucer = GateCatalog.GoldSaucerTerritoryId;
        var elsewhere = 129u; // Limsa Lominsa Lower Decks

        Check("all gates watches Cliffhanger", GateMatcher.ShouldAnnounce(cliffhanger, new GateWatchSettings(true, true, inSaucer, true, [], string.Empty)));
        Check("all gates watches the wind", GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, true, [], string.Empty)));
        Check("paused plugin says nothing", !GateMatcher.ShouldAnnounce(cliffhanger, new GateWatchSettings(false, true, inSaucer, true, [], string.Empty)));
        Check("outside the saucer says nothing", !GateMatcher.ShouldAnnounce(cliffhanger, new GateWatchSettings(true, true, elsewhere, true, [], string.Empty)));
        Check("outside the saucer still fires when the guard is off", GateMatcher.ShouldAnnounce(cliffhanger, new GateWatchSettings(true, false, elsewhere, true, [], string.Empty)));
        Check("only the ticked gate fires", GateMatcher.ShouldAnnounce(cliffhanger, new GateWatchSettings(true, true, inSaucer, false, ["Cliffhanger"], string.Empty)));
        Check("a GATE that is not ticked stays quiet", !GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, false, ["Cliffhanger"], string.Empty)));
        Check("several ticked gates all fire", GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, false, ["Cliffhanger", "Any Way the Wind Blows"], string.Empty)));
        Check("custom comma list matches any token in it", GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, false, [], "cliffhanger, any way the wind")));
        Check("custom comma list matches the second token", GateMatcher.ShouldAnnounce(new GateAnnouncement("The Slice Is Right", "the Round Square", Attendant, "x"), new GateWatchSettings(true, true, inSaucer, false, [], "cliffhanger, the slice")));
        Check("an unlisted GATE stays quiet", !GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, false, [], "cliffhanger, the slice")));
        Check("custom list is case-insensitive substring", GateMatcher.ShouldAnnounce(new GateAnnouncement("Leap of Faith", "the Event Square", Attendant, "x"), new GateWatchSettings(true, true, inSaucer, false, [], "leap")));
        Check("semicolon separated customs drop short tokens", GateMatcher.CustomTokens("a; bee , ccc").SequenceEqual(["bee", "ccc"]));
        Check("no match is a no-op", !GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, false, ["Cliffhanger"], "cliffhanger")));
        Check("empty selected entry does not match everything", !GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, false, [""], string.Empty)));
        Check("single-char custom token is ignored", !GateMatcher.ShouldAnnounce(wind, new GateWatchSettings(true, true, inSaucer, false, [], "a")));
        Check("two-char custom token is ignored", !GateMatcher.ShouldAnnounce(new GateAnnouncement("Leap of Faith", "the Event Square", Attendant, "x"), new GateWatchSettings(true, true, inSaucer, false, [], "of")));
        Check("IsAttendant is exact", GateAnnouncementParser.IsAttendant(Attendant));
        Check("IsAttendant rejects substring spoof", !GateAnnouncementParser.IsAttendant("Not the Gold Saucer Attendant"));

        // ---- gaps: location fallback, whitespace handling, null names ----
        Check("missing location reads as the Gold Saucer", new GateAnnouncement("Cliffhanger", " ", Attendant, "x").DisplayLocation == "the Gold Saucer");
        Check("announced location is shown as-is", cliffhanger.DisplayLocation == "the Event Square");
        Parses(Attendant, "A limited-time event \u201c  Leap   of Faith \u201d is now underway in   the  Event Square!!",
            "Leap of Faith", "the Event Square");
        Parses(Attendant, "\u3000A limited-time event \u201cCliffhanger\u201d is now underway in the Event Square.\u3000",
            "Cliffhanger", "the Event Square");
        Check("selected entries are trimmed before comparing", GateMatcher.IsWatched("Cliffhanger", false, ["  cliffhanger "], null));
        Check("blank gate name is never watched, even with every GATE on", !GateMatcher.IsWatched("  ", true, null, null));
        Check("null selected list and csv are safe", !GateMatcher.IsWatched("Cliffhanger", false, null, null));
        Check("null announcement says nothing", !GateMatcher.ShouldAnnounce(null, new GateWatchSettings(true, false, inSaucer, true, [], string.Empty)));

        RealYellTests();
        LifecycleTests();
        DirectorTests();
        MapLinkTests();
        FixedPositionTests();

        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- game state: FFXIVClientStructs GoldSaucerManager.CurrentGFateDirector (GateType, GatePositionType, Flags) ----
    // Enum values from FFXIVClientStructs GFateDirector.cs; the same values in Saucy (Module.GateType/GatePositionType)
    // and Project GagSpeak (AchievementHelpers.GateType); IsJoined/IsFinished read the same way by Saucy and Umbra.
    private static GateDirectorSnapshot Director(byte type, byte position, uint flags = 0, uint level = 0) =>
        new(true, type, position, flags, 0, level);

    private static void DirectorTests()
    {
        Check("type 1 = Cliffhanger", GateDirectorReading.GateName(1) == "Cliffhanger");
        Check("type 5 = Any Way the Wind Blows", GateDirectorReading.GateName(5) == "Any Way the Wind Blows");
        Check("type 6 = Leap of Faith", GateDirectorReading.GateName(6) == "Leap of Faith");
        Check("type 7 = Air Force One", GateDirectorReading.GateName(7) == "Air Force One");
        Check("type 8 = The Slice Is Right", GateDirectorReading.GateName(8) == "The Slice Is Right");
        Check("every alerting type is a known GATE name",
            Enumerable.Range(0, 256).Select(t => GateDirectorReading.GateName((byte)t)).Where(n => n is not null).All(n => GateCatalog.KnownGates.Contains(n!)));
        Check("all five known GATEs have a type",
            GateCatalog.KnownGates.All(g => Enumerable.Range(0, 256).Any(t => GateDirectorReading.GateName((byte)t) == g)));
        Check("type 0 and the retired types 2-4 never alert", new byte[] { 0, 2, 3, 4, 9, 255 }.All(t => GateDirectorReading.GateName(t) is null));
        Check("retired type 3 still has a probe label", GateDirectorReading.TypeLabel(3).Contains("Skinchange"));
        Check("unknown type 42 has a probe label", GateDirectorReading.TypeLabel(42) == "unknown (42)");

        Check("position 1 = Wonder Square East", GateDirectorReading.Location(1) == "Wonder Square East");
        Check("position 2 = Event Square", GateDirectorReading.Location(2) == "Event Square");
        Check("position 3 = Round Square", GateDirectorReading.Location(3) == "Round Square");
        Check("position 4 = the Cactpot Board", GateDirectorReading.Location(4) == "the Cactpot Board");
        Check("position 0 / 5 = no place", GateDirectorReading.Location(0) is null && GateDirectorReading.Location(5) is null);
        Check("director places read like the attendant's places",
            new byte[] { 1, 2, 3, 4 }.All(p => GateAnnouncementParser.TryParse(Attendant,
                $"The limited-time event \u201cCliffhanger\u201d is now underway {(p == 4 ? "at" : "in")} {GateDirectorReading.Location(p)}. All guests are encouraged to participate!",
                out var a) && a.Location == GateDirectorReading.Location(p)));

        Check("no director is not open", !GateDirectorReading.IsOpen(default));
        Check("a running GATE nobody joined is open", GateDirectorReading.IsOpen(Director(7, 2)));
        Check("joined is not open", !GateDirectorReading.IsOpen(Director(7, 2, GateDirectorReading.FlagJoined)));
        Check("finished is not open", !GateDirectorReading.IsOpen(Director(7, 2, GateDirectorReading.FlagFinished)));
        Check("other flag bits do not close it", GateDirectorReading.IsOpen(Director(7, 2, 0b111100)));
        Check("type 0 is not open", !GateDirectorReading.IsOpen(Director(0, 2)));
        Check("a retired type is not open", !GateDirectorReading.IsOpen(Director(2, 1)));

        var a7 = GateDirectorReading.ToAnnouncement(Director(7, 4));
        Check("announcement: Air Force One @ the Cactpot Board, named", a7 is { GateName: "Air Force One", Location: "the Cactpot Board", IsGeneric: false });
        Check("unknown position gives an empty place (reads as the Gold Saucer)", GateDirectorReading.ToAnnouncement(Director(1, 9)) is { Location: "", DisplayLocation: "the Gold Saucer" });
        Check("no announcement for a closed director", GateDirectorReading.ToAnnouncement(Director(7, 4, GateDirectorReading.FlagJoined)) is null);

        var watch = new GateDirectorWatch();
        Check("nothing there: no change", watch.Observe(default, out _) == GateDirectorChange.None);
        Check("GATE appears: opened", watch.Observe(Director(6, 3), out var op) == GateDirectorChange.Opened && op is { GateName: "Leap of Faith", Location: "Round Square" });
        Check("same GATE next second: no second open", watch.Observe(Director(6, 3), out var again) == GateDirectorChange.None && again is null);
        Check("player joins: closed once", watch.Observe(Director(6, 3, GateDirectorReading.FlagJoined), out _) == GateDirectorChange.Closed);
        Check("still joined: no change", watch.Observe(Director(6, 3, GateDirectorReading.FlagJoined), out _) == GateDirectorChange.None);
        Check("joined flag clears in the same GATE: no re-open", watch.Observe(Director(6, 3), out _) == GateDirectorChange.None);
        Check("director gone: no change", watch.Observe(default, out _) == GateDirectorChange.None);
        Check("the next GATE opens again", watch.Observe(Director(6, 3), out _) == GateDirectorChange.Opened);
        Check("a different GATE without a gap opens", watch.Observe(Director(1, 1), out var op2) == GateDirectorChange.Opened && op2?.GateName == "Cliffhanger");

        watch = new GateDirectorWatch();
        Check("first seen already joined: no alert", watch.Observe(Director(5, 2, GateDirectorReading.FlagJoined), out _) == GateDirectorChange.None);
        Check("... and no later close for it", watch.Observe(Director(5, 2, GateDirectorReading.FlagFinished), out _) == GateDirectorChange.None);
        watch = new GateDirectorWatch();
        Check("first seen finished: no alert", watch.Observe(Director(5, 2, GateDirectorReading.FlagFinished), out _) == GateDirectorChange.None);
        Check("a retired type never opens", new GateDirectorWatch().Observe(Director(3, 1), out _) == GateDirectorChange.None);

        // One alert per slot whichever source speaks first.
        var tracker = new GateAlertTracker();
        var fromChat = new GateAnnouncement("Air Force One", "the Cactpot Board", Attendant, Row2450);
        Check("chat first, then the director in the same slot: one alert",
            a7 is not null && (tracker.TryStart(fromChat, At0000, 3, 45) & !tracker.TryStart(a7, At0000.AddSeconds(2), 3, 45)));
        tracker = new GateAlertTracker();
        Check("director first, then chat in the same slot: one alert",
            a7 is not null && (tracker.TryStart(a7, At0000, 3, 45) & !tracker.TryStart(fromChat, At0000.AddSeconds(2), 3, 45)));
        tracker = new GateAlertTracker();
        var genericLine = GateAnnouncement.Generic(GateSchedule.CandidatesAt(At0000), Attendant, Row2485);
        Check("generic chat line, then the director names it: the named alert still fires",
            a7 is not null && (tracker.TryStart(genericLine, At0000, 3, 45) & tracker.TryStart(a7, At0000.AddSeconds(2), 3, 45)));

        var lines = GateDirectorReading.Describe(new GateDirectorSnapshot(true, 7, 2, GateDirectorReading.FlagJoined, 1_000_090, 123), 1_000_000);
        Check("probe names the type, place, flags, time left and level",
            lines.Any(l => l.Contains("7") && l.Contains("Air Force One"))
            && lines.Any(l => l.Contains("Event Square"))
            && lines.Any(l => l.Contains("joined: yes") && l.Contains("finished: no"))
            && lines.Any(l => l.Contains("01:30"))
            && lines.Any(l => l.Contains("123")));
        Check("probe with no director says so", GateDirectorReading.Describe(default, 0).Any(l => l.Contains("no GATE director")));
        var past = GateDirectorReading.Describe(new GateDirectorSnapshot(true, 1, 1, 0, 4_910, 0), 5_000);
        Check("probe with a past end time shows 00:00 left", past.Any(l => l.StartsWith("time left 00:00 ")));
        var long_ = GateDirectorReading.Describe(new GateDirectorSnapshot(true, 1, 1, 0, 5_000 + 3_700, 0), 5_000);
        Check("probe over an hour keeps the hours (1:01:40)", long_.Any(l => l.StartsWith("time left 1:01:40 ")));

        // GA-2: the master switch stops the poll; the game-state options choose what it does when armed.
        Check("paused: no director poll even with both game-state options on", GateDirectorReading.PollMode(false, true, true) == DirectorPoll.Off);
        Check("paused with only the map link on: no poll", GateDirectorReading.PollMode(false, false, true) == DirectorPoll.Off);
        Check("armed + game state: full poll", GateDirectorReading.PollMode(true, true, false) == DirectorPoll.Full);
        Check("armed + map link only: map-only poll", GateDirectorReading.PollMode(true, false, true) == DirectorPoll.MapOnly);
        Check("armed, both options off: no poll", GateDirectorReading.PollMode(true, false, false) == DirectorPoll.Off);

        // GA-5: the map flag only points at a GATE you can still join; the probe keeps the raw level.
        Check("open GATE: map flag at its level", GateDirectorReading.MapLevel(Director(7, 2, 0, 123)) == 123);
        Check("joined GATE: no map flag", GateDirectorReading.MapLevel(Director(7, 2, GateDirectorReading.FlagJoined, 123)) == 0);
        Check("finished GATE: no map flag", GateDirectorReading.MapLevel(Director(7, 2, GateDirectorReading.FlagFinished, 123)) == 0);
        Check("no director: no map flag", GateDirectorReading.MapLevel(default) == 0);
        Check("joined GATE: the probe still prints the raw level",
            GateDirectorReading.Describe(Director(7, 2, GateDirectorReading.FlagJoined, 123), 0).Any(l => l == "map marker level 123"));
    }

    // ---- map flag: Level row of the director's map marker -> raw map link (world x/z * 1000, Dalamud MapLinkPayload) ----
    private static void MapLinkTests()
    {
        var gs = GateCatalog.GoldSaucerTerritoryId;
        Check("a Gold Saucer level builds a link", GateMapLink.TryBuild(gs, 196, 12.345f, -67.891f, out var p)
            && p == new GateMapPoint(gs, 196, 12345, -67891));
        Check("rounding, not truncation", GateMapLink.TryBuild(gs, 196, 0.0006f, -0.0006f, out var r) && r.RawX == 1 && r.RawY == -1);
        Check("a level outside the Gold Saucer is refused", !GateMapLink.TryBuild(132, 196, 1, 1, out _));
        Check("map 0 is refused", !GateMapLink.TryBuild(gs, 0, 1, 1, out _));
        Check("NaN is refused", !GateMapLink.TryBuild(gs, 196, float.NaN, 1, out _));
        Check("infinity is refused", !GateMapLink.TryBuild(gs, 196, 1, float.PositiveInfinity, out _));
        Check("a coordinate past the map edge is refused", !GateMapLink.TryBuild(gs, 196, 5000f, 1, out _) && !GateMapLink.TryBuild(gs, 196, 1, -5000f, out _));
        Check("refused gives no point", !GateMapLink.TryBuild(132, 196, 1, 1, out var none) && none == default);
    }

    // ---- chat-only map flag: fixed GATE markers (GFATE.GFATEParams[].LGBPopRange -> Level row, Map 196) ----
    // Map coordinate from a raw link, the way Dalamud's MapLinkPayload converts it: scale = SizeFactor / 100,
    // coord = 41 / scale * ((raw / 1000 + offset) * scale + 1024) / 2048 + 1. Map 196: SizeFactor 400, offsets 0.
    private static double MapCoordinate(int raw, double sizeFactor = 400, double offset = 0)
    {
        var scale = sizeFactor / 100.0;
        return 41.0 / scale * ((raw / 1000.0 + offset) * scale + 1024.0) / 2048.0 + 1.0;
    }

    private static bool Near(GateMapPoint p, double guideX, double guideY) =>
        Math.Abs(MapCoordinate(p.RawX) - guideX) <= 0.5 && Math.Abs(MapCoordinate(p.RawY) - guideY) <= 0.5;

    private static GateAnnouncement Line(string gate, string place) =>
        GateAnnouncementParser.TryParse(Attendant,
            $"The limited-time event \u201c{gate}\u201d is now underway {(place == "the Cactpot Board" ? "at" : "in")} {place}. All guests are encouraged to participate!",
            out var a) ? a : throw new InvalidOperationException("fixture did not parse");

    private static void FixedPositionTests()
    {
        // The guide's coordinates (Console Games Wiki NPC pages; The Slice Is Right also the Patch 5.1 notes).
        Check("Cliffhanger in Wonder Square East: a flag near (7.1, 7.0)",
            GatePositions.TryFind(Line("Cliffhanger", "Wonder Square East"), out var cl) && Near(cl, 7.1, 7.0));
        Check("Any Way the Wind Blows: a flag near (7.6, 4.7)",
            GatePositions.TryFind(Line("Any Way the Wind Blows", "Event Square"), out var wind) && Near(wind, 7.6, 4.7));
        Check("The Slice Is Right: a flag near (7.6, 4.7)",
            GatePositions.TryFind(Line("The Slice Is Right", "Event Square"), out var slice) && Near(slice, 7.6, 4.7));
        Check("Leap of Faith: a flag at the entry NPC near (4.9, 4.8)",
            GatePositions.TryFind(Line("Leap of Faith", "Round Square"), out var leap) && Near(leap, 4.9, 4.8));
        Check("Air Force One: a flag at the entry NPC near (4.9, 4.8)",
            GatePositions.TryFind(Line("Air Force One", "Round Square"), out var afo) && Near(afo, 4.9, 4.8));

        // Exact raw values: the Level rows' world X/Z through GateMapLink (x 1000, rounded).
        Check("Cliffhanger (Wonder Square East) raw = Level 4982059", cl == new GateMapPoint(144, 196, 49601, 45089));
        Check("Any Way the Wind Blows raw = Level 5126495", wind == new GateMapPoint(144, 196, 77593, -69821));
        Check("The Slice Is Right raw = Level 8138065", slice == new GateMapPoint(144, 196, 77893, -69821));
        Check("Leap of Faith raw = Level 7621822", leap == new GateMapPoint(144, 196, -57862, -65399));
        Check("Air Force One raw = Level 7773571", afo == new GateMapPoint(144, 196, -57862, -65399));

        Check("the attendant's real line (NpcYell 2450 case 0) gets a flag",
            GateAnnouncementParser.TryParse(Attendant, Row2450, out var real) && GatePositions.TryFind(real, out var realPoint) && realPoint == cl);
        Check("every table row builds through GateMapLink (Gold Saucer, map 196)",
            GatePositions.Table.Count > 0 && GatePositions.Table.All(t =>
                GateMapLink.TryBuild(GateCatalog.GoldSaucerTerritoryId, GatePositions.GoldSaucerMapId, t.WorldX, t.WorldZ, out var q) && q.MapId == 196));
        Check("every table row is a GATE the attendant can announce", GatePositions.Table.All(t => GateCatalog.KnownGates.Contains(t.GateName)));
        Check("every live GATE has a flag somewhere", GateCatalog.KnownGates.All(g => GatePositions.Table.Any(t => t.GateName == g)));
        Check("the GATE name matches case-insensitively",
            GatePositions.TryFind(new GateAnnouncement("the slice is right", "Event Square", Attendant, "x"), out var lower) && lower == slice);

        // Left out: single-sourced or unknown.
        Check("Cliffhanger in Round Square: no flag (only one precise source)", !GatePositions.TryFind(Line("Cliffhanger", "Round Square"), out _));
        Check("Cliffhanger with no place: no flag (two courses)", !GatePositions.TryFind(new GateAnnouncement("Cliffhanger", "", Attendant, "x"), out _));
        Check("Cliffhanger with a client-language place: no flag", !GatePositions.TryFind(new GateAnnouncement("Cliffhanger", "Wunderplatz Ost", Attendant, "x"), out _));
        Check("generic start (no GATE named): no flag",
            !GatePositions.TryFind(GateAnnouncement.Generic(["Cliffhanger", "Leap of Faith"], Attendant, Row2485), out _));
        Check("a custom name: no flag", !GatePositions.TryFind(new GateAnnouncement("Blunderville Sprint", "Event Square", Attendant, "x"), out _));
        Check("a retired GATE: no flag", !GatePositions.TryFind(new GateAnnouncement("Vase Off", "Wonder Square East", Attendant, "x"), out _));
        Check("null announcement: no flag", !GatePositions.TryFind(null, out var nothing) && nothing == default);

        // The alert's link: behind ShowMapLink; the game's own marker first; the table for chat-only alerts.
        var director = new GateMapPoint(144, 196, 1000, 2000);
        var sliceLine = Line("The Slice Is Right", "Event Square");
        Check("map link off: no link, even with a director point", GatePositions.ForAlert(false, director, sliceLine) is null);
        Check("map link off: no link from the table", GatePositions.ForAlert(false, null, sliceLine) is null);
        Check("map link on + director point: the director's point", GatePositions.ForAlert(true, director, sliceLine) == director);
        Check("map link on, chat only: the table's point", GatePositions.ForAlert(true, null, sliceLine) == slice);
        Check("map link on, chat only, unknown place: no link", GatePositions.ForAlert(true, null, Line("Cliffhanger", "Round Square")) is null);
        Check("map link on, nothing known: no link", GatePositions.ForAlert(true, null, null) is null);
    }

    // ---- the attendant's real lines (NpcYell sheet), verbatim from the installed client (Lumina) and xivapi v2 ----
    // Row 2450 is a template: switch(lnum2, <8 GATE names>) and switch(lnum1, <4 places>). xivapi shows case 0.
    internal const string Row2450 = "The limited-time event \u201cCliffhanger\u201d is now underway in Wonder Square East. All guests are encouraged to participate!";
    internal const string Row2451 = "The special limited-time event has concluded.\nWe look forward to your participation in events to come!";
    internal const string Row2452 = "Entries for the main stage event are now closed.\nThose wishing to observe the show are welcome in Event Square!";
    internal const string Row2485 = "Come one, come all!\nA special limited-time event has commenced in the halls of the Gold Saucer!";
    internal const string Row6891 = "Entries for the special limited-time event are now closed.\nWe look forward to your participation in events to come!";

    private static void RealYellTests()
    {
        // G1: the location stops at the end of the sentence; newlines never reach the alert.
        Parses(Attendant, Row2450, "Cliffhanger", "Wonder Square East");
        Parses(Attendant, Row2450.Replace(". All", ".\nAll"), "Cliffhanger", "Wonder Square East");
        Parses(Attendant, Row2450.Replace(". All", ".\r\nAll"), "Cliffhanger", "Wonder Square East");
        Parses(Attendant, "The limited-time event \u201cThe Slice Is Right\u201d is now underway in Event Square. All guests are encouraged to participate!",
            "The Slice Is Right", "Event Square");
        Parses(Attendant, "The limited-time event \u201cAir Force One\u201d is now underway at the Cactpot Board. All guests are encouraged to participate!",
            "Air Force One", "the Cactpot Board");

        // G2: typed extra names match whole words, the same rule the parser uses.
        Check("extra name 'ice' does not watch The Slice Is Right", !GateMatcher.IsWatched("The Slice Is Right", false, [], "ice"));
        Check("extra name 'slice' watches The Slice Is Right", GateMatcher.IsWatched("The Slice Is Right", false, [], "slice"));
        Check("extra name 'wind blows' watches Any Way the Wind Blows", GateMatcher.IsWatched("Any Way the Wind Blows", false, [], "wind blows"));
        Check("extra name 'liff' does not watch Cliffhanger", !GateMatcher.IsWatched("Cliffhanger", false, [], "liff"));

        // G3a: an extra name that occurs in the attendant's stock lines never turns them into a GATE start.
        Rejects(Attendant, Row2451, ["event"]);
        Rejects(Attendant, Row2451, ["events to come"]);
        Rejects(Attendant, Row6891, ["event"]);
        Rejects(Attendant, Row6891, ["limited-time event"]);
        Rejects(Attendant, Row2452, ["event"]);
        Rejects(Attendant, Row2485, ["Gold Saucer"]);
        Rejects(Attendant, Row2485, ["event"]);
        Rejects(Attendant, Row2451);
        Rejects(Attendant, Row6891);
        Rejects(Attendant, Row2485);
    }


    // ---- client-language data, verbatim from the installed client (Lumina) and xivapi v2 ----
    private const string JaAttendant = "お客様案内窓口"; // ENpcResident 1010448 Singular (ja)
    private const string Ja2450Macro = "<sound(1,51)>「<switch(lnum1,ワンダースクウェア東,イベントスクウェア,ラウンドスクウェア,くじテンダーボード)>」にて、ゴールドソーサー主催の、<br><switch(lnum2,「救出！ ミニオンレスキュー」,「激走！ ラプトル運送」,「追跡！ スキンチェンジャー」,「特訓！ ダンスマスター」,「暴風！ はないきフンガー」,「挑戦！ ジャンピングアスレチック」,「出撃！ エアフォースパイロット」,「一閃！ 斬魔・デ・三昧」)>が始まりました。<br>皆様のご参加を、お待ちしております！";
    private const string Ja2450 = "「ワンダースクウェア東」にて、ゴールドソーサー主催の、\n「救出！ ミニオンレスキュー」が始まりました。\n皆様のご参加を、お待ちしております！";
    private const string Ja2485 = "ゴールドソーサー主催の「限定イベント」を開始いたしました。\n皆様のご参加を、お待ちしております！";
    private const string Ja2451 = "ただいまを持ちまして、「限定イベント」を終了いたします。\nまたのご参加を、お待ちしております！";
    private const string Ja6891 = "「限定イベント」の受付を終了いたしました。\nまたのご参加を、お待ちしております！";
    private const string De2450Macro = @"<sound(1,51)><switch(lnum1,Auf dem Platz der Wunder \(Ost\),Im Varieté-Saal,Im Rondell,Am Glückskaktor-Schalter)> hat das GATE „<switch(lnum2,Rettet meinen Begleiter!,Achtung\, zerbrechlich!,Haltet den Imp!,Schwing dein Bein!,Hungaaa\, Hungaaa!,Kaktor-Kletterwand-Gekraxel,Luftwaffe\, Feuer frei!,Der große Yojinbo)>“ begonnen! Wir bitten um rege Teilnahme!";
    private const string Fr2450Macro = "<sound(1,51)>Nous avons le plaisir de vous annoncer que l'attraction <switch(lnum2,“Mascotte en détresse”,“Attention\\, fragile”,“Sus à l'imp-osteur”,“Voulez-vous danser<nbsp>?”,“Un sacré courant d'air”,“Haute voltige”,“As de l'air”,“La coupe est pleine”)> se déroule ac<->tu<->el<->le<->ment au <switch(lnum1,square des merveilles,square des spectacles,square du rond-point,comptoir du Méga Cactpot)>. Nous vous y attendons avec impatience<nbsp>!";
    private const string Fr2450 = "Nous avons le plaisir de vous annoncer que l'attraction “Mascotte en détresse” se déroule ac\u00adtu\u00adel\u00adle\u00adment au square des merveilles. Nous vous y attendons avec impatience\u00a0!";

    // GoldSaucerTextData rows 91/71/161/171/181 = Cliffhanger / Any Way the Wind Blows / Leap of Faith / Air Force One / The Slice Is Right.
    private static GateLexicon JaLexicon() => GateLexicon.WithClientText(
        JaAttendant,
        [new("Cliffhanger", "救出！ ミニオンレスキュー"), new("Any Way the Wind Blows", "暴風！ はないきフンガー"), new("Leap of Faith", "挑戦！ ジャンピングアスレチック"),
         new("Air Force One", "出撃！ エアフォースパイロット"), new("The Slice Is Right", "一閃！ 斬魔・デ・三昧")],
        [Ja2485],
        [Ja2451, Ja6891],
        GateLexicon.SwitchCases(Ja2450Macro, "lnum1"));

    private static GateLexicon DeLexicon() => GateLexicon.WithClientText(
        "Rezeptionist",
        [new("Cliffhanger", "Rettet meinen Begleiter!"), new("Any Way the Wind Blows", "Hungaaa, Hungaaa!"), new("Leap of Faith", "Kaktor-Kletterwand"),
         new("Air Force One", "Luftwaffe, Feuer frei!"), new("The Slice Is Right", "Der große Yojinbo")],
        ["Wieder haben wir ein spannendes GATE in den Haupthallen gestartet! Um rege Teilnahme wird gebeten!"],
        ["Das GATE ist beendet. Wir bedanken uns herzlich für das ent\u00adgegen\u00adge\u00adbrachte Interesse!"],
        GateLexicon.SwitchCases(De2450Macro, "lnum1"));

    private static GateLexicon FrLexicon() => GateLexicon.WithClientText(
        "réceptionniste",
        [new("Cliffhanger", "Mascotte en détresse"), new("Leap of Faith", "Haute voltige")],
        [], [],
        GateLexicon.SwitchCases(Fr2450Macro, "lnum1"));

    private static readonly DateTime At0000 = new(2026, 12, 3, 10, 0, 4, DateTimeKind.Utc);
    private static readonly DateTime At0020 = new(2026, 12, 3, 10, 20, 3, DateTimeKind.Utc);
    private static readonly DateTime At0040 = new(2026, 12, 3, 10, 40, 9, DateTimeKind.Utc);

    private static void LifecycleTests()
    {
        // ---- G4: the generic start line and the real-time slot schedule ----
        Check("schedule :00 = Air Force One / Cliffhanger / Leap of Faith",
            GateSchedule.CandidatesAt(At0000).SequenceEqual(["Air Force One", "Cliffhanger", "Leap of Faith"]));
        Check("schedule :20 = Any Way the Wind Blows / The Slice Is Right / Air Force One",
            GateSchedule.CandidatesAt(At0020).SequenceEqual(["Any Way the Wind Blows", "The Slice Is Right", "Air Force One"]));
        Check("schedule :40 = The Slice Is Right / Leap of Faith / Air Force One",
            GateSchedule.CandidatesAt(At0040).SequenceEqual(["The Slice Is Right", "Leap of Faith", "Air Force One"]));
        Check("a yell a few seconds early counts for the coming slot",
            GateSchedule.CandidatesAt(new DateTime(2026, 12, 3, 10, 59, 40, DateTimeKind.Utc)).SequenceEqual(GateSchedule.CandidatesAt(At0000)));
        Check("every schedule name is a known GATE",
            new[] { At0000, At0020, At0040 }.SelectMany(GateSchedule.CandidatesAt).All(n => GateCatalog.KnownGates.Contains(n)));

        Kind("generic line (2485) is a generic start", Attendant, Row2485, At0020, GateYellKind.GenericStart, out var generic);
        Check("generic start carries the :20 candidates", generic is not null
            && generic.Candidates.SequenceEqual(["Any Way the Wind Blows", "The Slice Is Right", "Air Force One"]));
        Check("generic alert text names the candidates", generic is not null
            && generic.ChatBody == "A GATE started: one of Any Way the Wind Blows / The Slice Is Right / Air Force One");
        Kind("generic line with CRLF is a generic start", Attendant, Row2485.Replace("\n", "\r\n"), At0020, GateYellKind.GenericStart, out _);
        Kind("generic line stays generic with extra name 'Gold Saucer'", Attendant, Row2485, At0020, GateYellKind.GenericStart, out _, ["Gold Saucer"]);
        Kind("generic line from a player is ignored", "Random Player", Row2485, At0020, GateYellKind.None, out _);
        Kind("named line (2450) is a named start", Attendant, Row2450, At0000, GateYellKind.NamedStart, out var named);
        Check("named start reads Cliffhanger @ Wonder Square East", named is { GateName: "Cliffhanger", Location: "Wonder Square East", IsGeneric: false });

        var inSaucer = GateCatalog.GoldSaucerTerritoryId;
        Check("generic fires when any candidate is watched", generic is not null
            && GateMatcher.ShouldAnnounce(generic, new GateWatchSettings(true, true, inSaucer, false, ["The Slice Is Right"], string.Empty)));
        Check("generic stays quiet when no candidate is watched", generic is not null
            && !GateMatcher.ShouldAnnounce(generic, new GateWatchSettings(true, true, inSaucer, false, ["Cliffhanger"], "leap")));
        Check("generic fires with Every GATE on", generic is not null
            && GateMatcher.ShouldAnnounce(generic, new GateWatchSettings(true, true, inSaucer, true, [], string.Empty)));
        Check("generic fires for an extra name matching a candidate", generic is not null
            && GateMatcher.ShouldAnnounce(generic, new GateWatchSettings(true, true, inSaucer, false, [], "wind blows")));

        // ---- G3b: end lines are recognised, reminders stop on them and never outlive the slot ----
        Kind("entries-closed line (6891) is an end", Attendant, Row6891, At0000, GateYellKind.End, out _);
        Kind("concluded line (2451) is an end", Attendant, Row2451, At0000, GateYellKind.End, out _);
        Kind("main-stage entries-closed line (2452) is an end", Attendant, Row2452, At0000, GateYellKind.End, out _);
        Kind("end line with extra name 'event' is still an end", Attendant, Row6891, At0000, GateYellKind.End, out _, ["event"]);
        Kind("end line from a player is ignored", "Random Player", Row6891, At0000, GateYellKind.None, out _);

        var cliff = new GateAnnouncement("Cliffhanger", "Wonder Square East", Attendant, Row2450);
        var tracker = new GateAlertTracker();
        Check("first start fires", tracker.TryStart(cliff, At0000, 5, 60));
        Check("first reminder after the interval", tracker.TryReminder(At0000.AddSeconds(61), _ => true, 60, out _, out var i2, out var t2) && i2 == 2 && t2 == 5);
        tracker.OnEnd();
        Check("an end line stops the reminders", !tracker.TryReminder(At0000.AddSeconds(200), _ => true, 60, out _, out _, out _) && tracker.RepeatsRemaining == 0);

        tracker = new GateAlertTracker();
        tracker.TryStart(cliff, At0000, 10, 300);
        var fired = 0;
        for (var t = At0000; t < At0000.AddHours(1); t = t.AddSeconds(1))
            if (tracker.TryReminder(t, _ => true, 300, out _, out _, out _))
                fired++;
        Check($"reminders stop at the next GATE slot (10 x 300 s from :00:04 gives 3 reminders, got {fired})", fired == 3);

        // ---- reminder / dedup decisions (moved out of GateWatcher) ----
        tracker = new GateAlertTracker();
        var genericCliff = new GateAnnouncement("a GATE", string.Empty, Attendant, Row2485) { Candidates = ["Air Force One", "Cliffhanger", "Leap of Faith"] };
        Check("same GATE repeated 11 s later in the same slot is not a second alert",
            tracker.TryStart(cliff, At0000, 3, 45) & !tracker.TryStart(cliff, At0000.AddSeconds(11), 3, 45));
        Check("a generic line after a named one in the same slot is dropped", !tracker.TryStart(genericCliff, At0000.AddSeconds(20), 3, 45));
        tracker = new GateAlertTracker();
        Check("a named line after a generic one in the same slot still fires",
            tracker.TryStart(genericCliff, At0020, 3, 45) & tracker.TryStart(cliff with { GateName = "The Slice Is Right" }, At0020.AddSeconds(5), 3, 45));
        Check("a second generic line in the same slot is dropped", !tracker.TryStart(genericCliff, At0020.AddSeconds(30), 3, 45));
        Check("the next slot fires again", tracker.TryStart(cliff, At0040, 3, 45));
        Check("a reminder stops when the GATE is no longer watched",
            !tracker.TryReminder(At0040.AddMinutes(1), _ => false, 45, out _, out _, out _) && tracker.RepeatsRemaining == 0);
        tracker = new GateAlertTracker();
        tracker.TryStart(cliff, At0000, 3, 45);
        tracker.Cancel();
        Check("stop nagging cancels the reminders", !tracker.TryReminder(At0000.AddMinutes(2), _ => true, 45, out _, out _, out _));

        // GA-4: from :18 a start line already counts for the next slot, so the old GATE's reminders end there.
        tracker = new GateAlertTracker();
        tracker.TryStart(cliff, new DateTime(2026, 12, 3, 10, 17, 0, DateTimeKind.Utc), 3, 60);
        Check("no reminder inside the next slot's early window (10:18:30)",
            !tracker.TryReminder(new DateTime(2026, 12, 3, 10, 18, 30, DateTimeKind.Utc), _ => true, 60, out _, out _, out _));
        tracker = new GateAlertTracker();
        tracker.TryStart(cliff, new DateTime(2026, 12, 3, 10, 16, 0, DateTimeKind.Utc), 3, 60);
        Check("a reminder just before the early window still fires (10:17:59)",
            tracker.TryReminder(new DateTime(2026, 12, 3, 10, 17, 59, DateTimeKind.Utc), _ => true, 60, out _, out _, out _));

        // ---- G5: client-language text from the game's own sheets ----
        Check("lnum1 cases of the Japanese 2450 template", GateLexicon.SwitchCases(Ja2450Macro, "lnum1").SequenceEqual(["ワンダースクウェア東", "イベントスクウェア", "ラウンドスクウェア", "くじテンダーボード"]));
        Check("lnum1 cases of the German 2450 template unescape \\( and \\)", GateLexicon.SwitchCases(De2450Macro, "lnum1").SequenceEqual(["Auf dem Platz der Wunder (Ost)", "Im Varieté-Saal", "Im Rondell", "Am Glückskaktor-Schalter"]));
        Check("lnum2 cases of the German 2450 template unescape \\,", GateLexicon.SwitchCases(De2450Macro, "lnum2").Count == 8 && GateLexicon.SwitchCases(De2450Macro, "lnum2")[1] == "Achtung, zerbrechlich!");
        Check("lnum2 cases of the French 2450 template resolve <nbsp>", GateLexicon.SwitchCases(Fr2450Macro, "lnum2")[3] == "“Voulez-vous danser ?”");
        Check("a missing switch gives no cases", GateLexicon.SwitchCases("plain text", "lnum1").Count == 0);
        Check("an unterminated switch gives no cases", GateLexicon.SwitchCases("<switch(lnum1,a,b", "lnum1").Count == 0);

        var ja = JaLexicon();
        Kind("Japanese named line reads with the Japanese lexicon", JaAttendant, Ja2450, At0000, GateYellKind.NamedStart, out var jaNamed, lexicon: ja);
        Check("Japanese named line: Cliffhanger @ ワンダースクウェア東 (the place quoted first is not the GATE)",
            jaNamed is { GateName: "Cliffhanger", Location: "ワンダースクウェア東" });
        Kind("Japanese generic line is a generic start", JaAttendant, Ja2485, At0040, GateYellKind.GenericStart, out _, lexicon: ja);
        Kind("Japanese entries-closed line is an end", JaAttendant, Ja6891, At0000, GateYellKind.End, out _, lexicon: ja);
        Kind("Japanese concluded line is an end", JaAttendant, Ja2451, At0000, GateYellKind.End, out _, lexicon: ja);
        Kind("Japanese line from an unknown sender is ignored", "冒険者", Ja2450, At0000, GateYellKind.None, out _, lexicon: ja);
        Kind("Japanese line without client text does not fire (safe)", JaAttendant, Ja2450, At0000, GateYellKind.None, out _);
        Kind("Japanese line from the English sender name does not fire falsely", Attendant, Ja2450, At0000, GateYellKind.None, out _);
        Kind("English lines still read with a Japanese lexicon", Attendant, Row2450, At0000, GateYellKind.NamedStart, out _, lexicon: ja);

        var de = DeLexicon();
        Kind("German named line reads", "Rezeptionist", "Im Rondell hat das GATE „Kaktor-Kletterwand-Gekraxel“ begonnen! Wir bitten um rege Teilnahme!", At0040, GateYellKind.NamedStart, out var deNamed, lexicon: de);
        Check("German named line: Leap of Faith @ Im Rondell", deNamed is { GateName: "Leap of Faith", Location: "Im Rondell" });
        Kind("German stage line naming the GATE unquoted (NpcYell 9320) is not a start", "Rezeptionist",
            "Wir bitten um Aufmerksamkeit! Das Warten hat ein Ende! Der große Yojinbo wird jeden Moment die Bühne betreten!", At0020, GateYellKind.None, out _, lexicon: de);
        Kind("German concluded line with soft hyphens is an end", "Rezeptionist", "Das GATE ist beendet. Wir bedanken uns herzlich für das entgegengebrachte Interesse!", At0000, GateYellKind.End, out _, lexicon: de);
        Kind("German generic line is a generic start", "Rezeptionist", "Wieder haben wir ein spannendes GATE in den Haupthallen gestartet! Um rege Teilnahme wird gebeten!", At0000, GateYellKind.GenericStart, out _, lexicon: de);

        Kind("French named line (soft hyphens, nbsp) reads", "Réceptionniste", Fr2450, At0000, GateYellKind.NamedStart, out var frNamed, lexicon: FrLexicon());
        Check("French named line: Cliffhanger @ square des merveilles", frNamed is { GateName: "Cliffhanger", Location: "square des merveilles" });

        // ---- G6: the text and number boxes save once, when the edit ends ----
        Check("typing in a box does not save", !EditCommit.ShouldSave(changed: true, itemActive: true, deactivatedAfterEdit: false));
        Check("leaving an edited box saves", EditCommit.ShouldSave(changed: false, itemActive: false, deactivatedAfterEdit: true));
        Check("a +/- step click saves", EditCommit.ShouldSave(changed: true, itemActive: false, deactivatedAfterEdit: false));
        Check("an idle frame does not save", !EditCommit.ShouldSave(changed: false, itemActive: false, deactivatedAfterEdit: false));
    }

    private static void Kind(string what, string sender, string message, DateTime now, GateYellKind expected, out GateAnnouncement? announcement,
        IReadOnlyCollection<string>? extra = null, GateLexicon? lexicon = null)
    {
        var got = GateAnnouncementParser.Read(sender, message, now, out announcement, extra, lexicon);
        Check($"{what} (got {got})", got == expected);
    }

    private static void Parses(string sender, string message, string expectedName, string expectedLocation, IReadOnlyCollection<string>? extra = null)
    {
        if (!GateAnnouncementParser.TryParse(sender, message, out var parsed, extra))
        {
            Fail($"parse \"{Shorten(message)}\" -> expected {expectedName}, got nothing");
            return;
        }

        var nameOk = parsed.GateName == expectedName;
        var locationOk = parsed.Location == expectedLocation;
        if (nameOk && locationOk)
            Pass($"parse \"{Shorten(message)}\" -> {parsed.GateName} @ {parsed.Location}");
        else
            Fail($"parse \"{Shorten(message)}\" -> got {parsed.GateName} @ \"{parsed.Location}\", wanted {expectedName} @ \"{expectedLocation}\"");
    }

    private static void Rejects(string sender, string message, IReadOnlyCollection<string>? extra = null)
    {
        if (GateAnnouncementParser.TryParse(sender, message, out var parsed, extra))
            Fail($"\"{Shorten(message)}\" from {sender ?? "(null)"} should be ignored, parsed as {parsed.GateName}");
        else
            Pass($"ignored \"{Shorten(message)}\" from {sender ?? "(null)"}");
    }

    private static void Check(string what, bool ok)
    {
        if (ok)
            Pass(what);
        else
            Fail(what);
    }

    private static void Pass(string what)
    {
        passed++;
        Console.WriteLine($"  ok   {what}");
    }

    private static void Fail(string what)
    {
        failed++;
        Console.WriteLine($"  FAIL {what}");
    }

    private static string Shorten(string value) => value.Length <= 58 ? value : value[..55] + "...";
}
