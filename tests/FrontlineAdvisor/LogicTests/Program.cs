using System;
using System.Collections.Generic;
using System.Linq;
using KosHome.Apps.FrontlineAdvisor.Core;

/// <summary>
/// Runnable checks for the Frontline Advisor logic. The score-reading layer needs the game, but everything
/// that decides who is leading, who to focus and who is the threat runs here with no Dalamud and no client.
///
/// Run: dotnet run --project tests/LogicTests -c Release
/// </summary>
internal static class Program
{
    private static int passed;
    private static int failed;

    private static readonly DateTime Base = new(2026, 10, 9, 12, 0, 0, DateTimeKind.Utc);

    private static int Main()
    {
        Sections.MapsSection();
        Sections.TeamsSection();
        Sections.AnalyzerSection();
        Sections.AdvisorSection();
        Sections.TrackerSection();
        Sections.FullMatch();
        Sections.ReworkSection();
        OwnTeamAndPlayTests.Run();
        LocalOnlySection();

        Console.WriteLine();
        Console.WriteLine($"  {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // Source guard: every chat line the app prints goes through Notifier.Local, which picks Echo or Debug only.
    // A bare IChatGui.Print follows Dalamud's General chat type setting (any channel), so it is not allowed, and the
    // app may name no chat type besides Echo and Debug. No send path (chat box, command) at all.
    private static void LocalOnlySection()
    {
        Console.WriteLine("== chat output is Echo or Debug only");
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "Apps", "FrontlineAdvisor")))
            dir = dir.Parent;
        Check(dir is not null, "found Apps/FrontlineAdvisor above the test binary");
        if (dir is null) return;

        var app = System.IO.Path.Combine(dir.FullName, "Apps", "FrontlineAdvisor");
        var sends = new[] { ".Print(", ".PrintError(", "PrintChat", "ProcessChatBox", "SendMessage", "ExecuteCommand" };
        var calls = new List<string>();
        var types = new SortedSet<string>();
        foreach (var file in System.IO.Directory.GetFiles(app, "*.cs", System.IO.SearchOption.AllDirectories))
        {
            if (file.Contains($"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}")) continue;
            var lines = System.IO.File.ReadAllLines(file);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(string.Join("\n", lines), @"XivChatType\.(\w+)"))
                types.Add(m.Groups[1].Value);
            for (var i = 0; i < lines.Length; i++)
                if (sends.Any(s => lines[i].Contains(s, StringComparison.Ordinal)) && !lines[i].TrimStart().StartsWith("//"))
                    calls.Add($"{System.IO.Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
        }

        Equal(calls.Count, 1, "exactly one chat print in the app: " + string.Join(" | ", calls));
        Check(calls.Count == 1 && calls[0].StartsWith("Notifier.cs:") && calls[0].Contains("Type = echo ? XivChatType.Echo : XivChatType.Debug"),
            "that one print is Notifier.Local and picks Echo or Debug");
        Check(types.SetEquals(new[] { "Debug", "Echo" }), "the app names no chat type but Echo and Debug: " + string.Join(", ", types));
    }

    // ---------------- helpers ----------------

    internal static void Check(bool condition, string label)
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

    internal static void Equal<T>(T actual, T expected, string label)
        => Check(EqualityComparer<T>.Default.Equals(actual, expected), $"{label} (expected {expected}, got {actual})");

    internal static void Contains(string haystack, string needle, string label)
        => Check(haystack.Contains(needle, StringComparison.OrdinalIgnoreCase), $"{label} [\"{needle}\" in \"{haystack}\"]");

    internal static ScoreSample At(double seconds, int mael, int adder, int flame)
        => ScoreSample.Of(Base.AddSeconds(seconds), mael, adder, flame);

    internal static List<ScoreSample> Ramp(double from, double to, double step, int m0, int a0, int f0, int mRate, int aRate, int fRate)
    {
        var list = new List<ScoreSample>();
        for (var t = from; t <= to + 1e-9; t += step)
        {
            var minutes = (t - from) / 60.0;
            list.Add(At(t, m0 + (int)Math.Round(mRate * minutes), a0 + (int)Math.Round(aRate * minutes), f0 + (int)Math.Round(fRate * minutes)));
        }
        return list;
    }

    private static class Sections
    {
        internal static void MapsSection()
        {
            Console.WriteLine("MapCatalog");
            Equal(MapCatalog.Maps.Count, 5, "five Frontline maps");
            Equal(MapCatalog.ByDutyId(127)?.Campaign, "Secure", "duty 127 is Secure");
            Equal(MapCatalog.ByDutyId(130)?.Target, 700, "Seize target is 700 data (eorzea-weather + kobutachan, 2026-12-03)");
            Equal(MapCatalog.ByDutyId(180)?.Campaign, "Shatter", "duty 180 is Shatter");
            Equal(MapCatalog.ByDutyId(701)?.Target, 1400, "Onsal target is 1,400");
            Equal(MapCatalog.ByDutyId(1080)?.Campaign, "Triumph", "duty 1080 is Triumph");
            Equal(MapCatalog.ByDutyId(9999), null, "unknown duty id resolves to nothing");

            // The guide's headline numbers.
            Equal(MapCatalog.ByName("Secure")?.Target, 2400, "Secure target is 2,400");
            Equal(MapCatalog.ByName("Shatter")?.Target, 1600, "Shatter target is 1,600");
            Equal(MapCatalog.ByName("Danshig Naadam")?.Target, 1400, "Naadam target is 1,400");
            Equal(MapCatalog.ByName("onsal")?.Campaign, "Danshig Naadam", "fuzzy match on zone fragment");
            Equal(MapCatalog.ByName("auto"), null, "auto is not a map");
            Equal(MapCatalog.ByName("a"), null, "single-character fragment is rejected");
            Equal(MapCatalog.ByName("se"), null, "two-character fragment is rejected");
            Equal(MapCatalog.ByName("Secure")?.Campaign, "Secure", "exact campaign still matches");

            Check(MapCatalog.Maps.All(m => m.Note.Length > 40), "every map carries a playbook note");

            // The duty-id gate runs before the override: the raw director read must stay closed outside Frontline.
            Equal(MapCatalog.Resolve(0, "Secure"), null, "override outside any duty resolves to nothing");
            Equal(MapCatalog.Resolve(9999, "Shatter"), null, "override in a non-Frontline duty resolves to nothing");
            Equal(MapCatalog.Resolve(127, "Shatter")?.Campaign, "Shatter", "override picks the map inside Frontline");
            Equal(MapCatalog.Resolve(127, "auto")?.Campaign, "Secure", "auto uses the live duty");
            Equal(MapCatalog.Resolve(130, "garuda")?.Campaign, "Seize", "unknown override falls back to the live duty");
            Equal(MapCatalog.ByName(" 701 ")?.Campaign, "Danshig Naadam", "numeric duty id override");
            Equal(MapCatalog.Resolve(127, "1080")?.Campaign, "Triumph", "numeric override picks the map inside Frontline");
            Equal(MapCatalog.Resolve(0, "1080"), null, "numeric override cannot open the gate outside Frontline");
            Equal(MapCatalog.ByName("4242"), null, "unknown numeric id is not a map");
        }

        internal static void TeamsSection()
        {
            Console.WriteLine("Teams");
            Equal(Teams.All.Count, 3, "three teams");
            Check(Teams.TryParse("mael", out var t1) && t1 == GrandCompanyTeam.Maelstrom, "parse mael");
            Check(Teams.TryParse("Twin Adder", out var t2) && t2 == GrandCompanyTeam.TwinAdder, "parse twin adder");
            Check(Teams.TryParse("flames", out var t3) && t3 == GrandCompanyTeam.ImmortalFlames, "parse flames");
            Check(!Teams.TryParse("garuda", out _), "reject nonsense");
            Check(Teams.TryParse(" Immortal-Flames ", out var t4) && t4 == GrandCompanyTeam.ImmortalFlames, "parse ignores case, spaces and hyphens");
            Check(Teams.TryParse("yellow", out var t5) && t5 == GrandCompanyTeam.TwinAdder, "parse a map colour");
            Check(!Teams.TryParse(null, out _) && !Teams.TryParse("  ", out _), "reject null and blank");
            Equal(GrandCompanyTeam.TwinAdder.Name(), "Twin Adder", "display name");
        }

        internal static void AnalyzerSection()
        {
            Console.WriteLine("Analyzer");

            // A clean leader with no movement.
            var flat = Ramp(0, 120, 3, 500, 400, 300, 0, 0, 0);
            var a = Analyzer.Analyze(flat[^1], flat, MapCatalog.ByName("Secure"), 90);
            Equal(a.Leader, GrandCompanyTeam.Maelstrom, "flat leader");
            Check(!a.TiedLead, "not tied");
            Equal(a.Gap(GrandCompanyTeam.TwinAdder), 100, "gap to 2nd");
            Equal(a.Rank(GrandCompanyTeam.ImmortalFlames), 3, "3rd rank");
            Equal(a.ToWin[GrandCompanyTeam.Maelstrom], 1900, "points to the win");
            Check(a.Threat is null, "no threat while nobody scores");

            // A tie at the top.
            var tie = new List<ScoreSample> { At(0, 300, 300, 100), At(60, 300, 300, 100) };
            var at = Analyzer.Analyze(tie[^1], tie, MapCatalog.ByName("Secure"), 90);
            Check(at.TiedLead, "tied lead detected");
            Equal(at.Leader, null, "no single leader on a tie");
            Equal(at.FocusTarget, null, "no focus target on a tie");

            // Rate: +60 points per minute.
            var ramp = Ramp(0, 120, 3, 100, 100, 100, 60, 0, 0);
            var r = Analyzer.Analyze(ramp[^1], ramp, MapCatalog.ByName("Secure"), 90);
            Check(Math.Abs(r.Row(GrandCompanyTeam.Maelstrom).PerMinute - 60) < 3, $"rate measured near 60/min (got {r.Row(GrandCompanyTeam.Maelstrom).PerMinute:0.0})");
            Check(Math.Abs(r.Row(GrandCompanyTeam.TwinAdder).PerMinute) < 1, "flat team measures ~0/min");

            // An emerging team that is not the leader: 2nd is scoring fast, 1st is static.
            var surge = Ramp(0, 90, 3, 900, 500, 300, 0, 120, 0);
            var s = Analyzer.Analyze(surge[^1], surge, MapCatalog.ByName("Secure"), 90);
            Equal(s.Leader, GrandCompanyTeam.Maelstrom, "leader is still Maelstrom");
            Equal(s.Threat, GrandCompanyTeam.TwinAdder, "threat is the fastest scorer");
            Check(!s.ThreatIsLeader, "the threat is not the leader");
            Equal(s.FocusTarget, GrandCompanyTeam.TwinAdder, "focus follows the imminent winner");
            Check(s.EtaCatchLeaderMinutes[GrandCompanyTeam.TwinAdder] is not null, "an overtake ETA is produced");

            // The fastest scorer being the leader means "pulling away".
            var runaway = Ramp(0, 120, 3, 900, 700, 400, 120, 30, 0);
            var rw = Analyzer.Analyze(runaway[^1], runaway, MapCatalog.ByName("Secure"), 90);
            Check(rw.ThreatIsLeader, "leader as fastest scorer reads as pulling away");

            // No map: no target, no ETAs, focus falls back to the leader.
            var noMap = Analyzer.Analyze(ramp[^1], ramp, null, 90);
            Equal(noMap.ToWin[GrandCompanyTeam.Maelstrom], -1, "no map means no target");
            Check(noMap.EtaWinMinutes[GrandCompanyTeam.Maelstrom] is null, "no map means no win ETA");
            Equal(noMap.FocusTarget, GrandCompanyTeam.Maelstrom, "focus falls back to the leader");

            // Thin trailing window must not invent a rate from older history outside the window.
            var oldRamp = Ramp(0, 60, 3, 100, 100, 100, 120, 0, 0);
            var sparse = new List<ScoreSample>(oldRamp) { At(200, 220, 100, 100) };
            var thin = Analyzer.SlopePerMinute(sparse, GrandCompanyTeam.Maelstrom, Base.AddSeconds(200), 30);
            Equal(thin, 0.0, "slope is 0 when the trailing window has fewer than two samples");

            var shortSpan = new List<ScoreSample> { At(0, 0, 0, 0), At(5, 100, 0, 0) };
            Equal(Analyzer.SlopePerMinute(shortSpan, GrandCompanyTeam.Maelstrom, Base.AddSeconds(5), 90), 0.0, "slope is 0 when the window spans under 8s");

            // Shared ranks: a tie for 2nd ranks both 2nd, and the slower team never gets an overtake ETA.
            var shared = new List<ScoreSample> { At(0, 300, 200, 200), At(60, 300, 200, 200) };
            var sh = Analyzer.Analyze(shared[^1], shared, MapCatalog.ByName("Secure"), 90);
            Equal(sh.Rank(GrandCompanyTeam.TwinAdder), 2, "tie for 2nd: Twin Adder ranks 2nd");
            Equal(sh.Rank(GrandCompanyTeam.ImmortalFlames), 2, "tie for 2nd: Immortal Flames ranks 2nd");
            Check(a.EtaCatchLeaderMinutes[GrandCompanyTeam.TwinAdder] is null, "no overtake ETA for a team not outscoring the leader");
        }

        internal static void AdvisorSection()
        {
            Console.WriteLine("Advisor");

            var ramp = Ramp(0, 90, 3, 900, 500, 300, 0, 120, 0);
            var a = Analyzer.Analyze(ramp[^1], ramp, MapCatalog.ByName("Secure"), 90);

            var brief = Advisor.Build(a, null);
            Contains(brief.Headline, "Maelstrom leads", "headline names the leader");
            Contains(brief.FocusTitle, "Twin Adder", "focus names the imminent winner");
            Contains(brief.FocusBody, "deny their objectives", "focus body carries the doctrine");
            Contains(brief.ThreatTitle, "Twin Adder", "threat names the fastest scorer");
            Contains(brief.ThreatBody, "overtake", "threat body estimates the overtake");
            Check(brief.PostureBody is null, "no posture without a known team");
            Contains(brief.MapNote, "4+ nodes", "Secure map note is the node-ring playbook");

            // Posture switches with our rank.
            var asLeader = Advisor.Build(a, GrandCompanyTeam.Maelstrom);
            Contains(asLeader.PostureBody!, "enemy is the clock", "1st place posture");
            var asThird = Advisor.Build(a, GrandCompanyTeam.ImmortalFlames);
            Contains(asThird.PostureBody!, "stalemate", "3rd place posture");
            var asSecond = Advisor.Build(a, GrandCompanyTeam.TwinAdder);
            Contains(asSecond.PostureBody!, "rate", "2nd place posture");

            Equal(Advisor.FormatMinutes(0.5), "30s", "format under a minute");
            Equal(Advisor.FormatMinutes(2.0), "2m", "format whole minutes");
            Equal(Advisor.FormatMinutes(2.5), "2m30s", "format minutes and seconds");
            Equal(Advisor.FormatMinutes(double.NaN), "a while", "NaN formats as a while");
            Equal(Advisor.FormatMinutes(double.PositiveInfinity), "a while", "infinity formats as a while");
            var tiedTop = new List<ScoreSample> { At(0, 300, 300, 100), At(60, 300, 300, 100) };
            var tb = Advisor.Build(Analyzer.Analyze(tiedTop[^1], tiedTop, MapCatalog.ByName("Secure"), 90), GrandCompanyTeam.Maelstrom);
            Contains(tb.Headline, "Tied at the top", "tied headline");
            Equal(tb.FocusTitle, "FOCUS", "no named focus on a tied lead");
            Equal(Advisor.FormatMinutes(-1), "a while", "negative formats as a while");
            // A near-equal rate pair gives an astronomically large overtake ETA; it must not overflow the seconds.
            Equal(Advisor.FormatMinutes(1e12), "a while", "overflowing ETA formats as a while");
        }

        internal static void TrackerSection()
        {
            Console.WriteLine("Tracker");

            var settings = NotificationSettings.Default with { GraceSeconds = 20, RateWindowSeconds = 90 };
            var map = MapCatalog.ByName("Secure");

            // Grace: nothing fires while the match settles.
            var tracker = new MatchTracker();
            var notices = new List<Notice>();
            for (var t = 0; t <= 12; t += 3)
                notices.AddRange(tracker.Observe(At(t, 0, 0, 0), map, settings));
            Equal(notices.Count, 0, "grace suppresses everything");

            // First lead announced once, right after grace.
            var tracker2 = new MatchTracker();
            notices = new List<Notice>();
            notices.AddRange(tracker2.Observe(At(0, 10, 20, 5), map, settings));
            notices.AddRange(tracker2.Observe(At(25, 40, 20, 5), map, settings));
            Check(notices.Any(n => n.Kind == NoticeKind.FirstLead), "first lead fires after grace");
            notices.Clear();
            notices.AddRange(tracker2.Observe(At(30, 60, 20, 5), map, settings));
            Check(!notices.Any(n => n.Kind == NoticeKind.FirstLead), "first lead fires only once");

            // Lead change: the explicit ask.
            var tracker3 = new MatchTracker();
            notices = new List<Notice>();
            notices.AddRange(tracker3.Observe(At(0, 100, 50, 10), map, settings));
            notices.AddRange(tracker3.Observe(At(25, 100, 50, 10), map, settings)); // baseline
            notices.AddRange(tracker3.Observe(At(30, 180, 200, 10), map, settings)); // Adders overtake
            var change = notices.FirstOrDefault(n => n.Kind == NoticeKind.LeadChange);
            Check(change is not null, "a lead change fires");
            Equal(change?.Team, GrandCompanyTeam.TwinAdder, "the notice names the new leader");
            Contains(change!.Message, "takes the lead", "the notice reads like a call");

            // Cooldown: a flip-flop within the cooldown window is suppressed.
            notices = new List<Notice>();
            notices.AddRange(tracker3.Observe(At(32, 300, 200, 10), map, settings)); // Maelstrom back
            Check(!notices.Any(n => n.Kind == NoticeKind.LeadChange), "lead change respects its cooldown");

            // A change suppressed by the cooldown is announced once the cooldown expires.
            notices = new List<Notice>();
            notices.AddRange(tracker3.Observe(At(60, 300, 200, 10), map, settings));
            Check(notices.Any(n => n.Kind == NoticeKind.LeadChange && n.Team == GrandCompanyTeam.Maelstrom), "suppressed lead change fires after the cooldown");

            // A -> tie -> A is not a lead change.
            var trackerTie = new MatchTracker();
            notices = new List<Notice>();
            notices.AddRange(trackerTie.Observe(At(0, 100, 50, 10), map, settings));
            notices.AddRange(trackerTie.Observe(At(25, 100, 50, 10), map, settings)); // baseline: Maelstrom
            notices.AddRange(trackerTie.Observe(At(50, 200, 200, 10), map, settings)); // tie
            notices.AddRange(trackerTie.Observe(At(80, 300, 200, 10), map, settings)); // Maelstrom again
            Check(!notices.Any(n => n.Kind == NoticeKind.LeadChange), "a tie and back to the same leader announces nothing");

            // Emerging threat fires for a fast non-leader.
            var tracker4 = new MatchTracker();
            notices = new List<Notice>();
            for (var t = 0.0; t <= 100; t += 3)
                notices.AddRange(tracker4.Observe(At(t, 0, 0, 0), map, settings)); // settle + baseline
            notices.Clear();
            for (var t = 103.0; t <= 200; t += 3)
            {
                var minutes = (t - 100) / 60.0;
                var adder = (int)Math.Round(120 * minutes);
                notices.AddRange(tracker4.Observe(At(t, 500, adder, 0), map, settings));
            }
            Check(notices.Any(n => n.Kind == NoticeKind.EmergingThreat && n.Team == GrandCompanyTeam.TwinAdder), "emerging threat fires for the fast non-leader");

            // Win imminent fires when a team is within the margin.
            var tracker5 = new MatchTracker();
            notices = new List<Notice>();
            notices.AddRange(tracker5.Observe(At(0, 2200, 100, 50), map, settings));
            notices.AddRange(tracker5.Observe(At(25, 2300, 100, 50), map, settings)); // baseline
            notices.AddRange(tracker5.Observe(At(28, 2300, 100, 50), map, settings)); // now the checks run
            Check(notices.Any(n => n.Kind == NoticeKind.WinImminent && n.Team == GrandCompanyTeam.Maelstrom), "win-close fires inside the margin");

            // Win imminent still fires when a poll jumps past the target (remaining == 0).
            var tracker6 = new MatchTracker();
            notices = new List<Notice>();
            notices.AddRange(tracker6.Observe(At(0, 2000, 100, 50), map, settings));
            notices.AddRange(tracker6.Observe(At(25, 2100, 100, 50), map, settings)); // baseline, still outside margin
            notices.AddRange(tracker6.Observe(At(28, 2400, 100, 50), map, settings)); // jump to/over target
            Check(notices.Any(n => n.Kind == NoticeKind.WinImminent && n.Team == GrandCompanyTeam.Maelstrom), "win-close fires when a jump hits the target");
            Contains(notices.First(n => n.Kind == NoticeKind.WinImminent).Message, "at the win", "jump-to-target wording");

            // ClearLatest drops the published board without wiping history.
            var tracker7 = new MatchTracker();
            tracker7.Observe(At(0, 10, 0, 0), map, settings);
            tracker7.Observe(At(25, 20, 0, 0), map, settings);
            Check(tracker7.Latest is not null, "tracker has a latest analysis before clear");
            tracker7.ClearLatest();
            Check(tracker7.Latest is null, "ClearLatest drops Latest");
            Check(tracker7.SampleCount >= 2, "ClearLatest keeps history");

            // Win-close is said once per team per match, not every poll.
            notices = new List<Notice>();
            for (var t = 30; t <= 90; t += 3)
                notices.AddRange(tracker5.Observe(At(t, 2300, 100, 50), map, settings));
            Check(!notices.Any(n => n.Kind == NoticeKind.WinImminent), "win-close does not repeat");

            // A baseline tie then a leader: FirstLead never fired, so the lead change carries it.
            var trackerBaseTie = new MatchTracker();
            notices = new List<Notice>();
            notices.AddRange(trackerBaseTie.Observe(At(0, 100, 100, 10), map, settings));
            notices.AddRange(trackerBaseTie.Observe(At(25, 100, 100, 10), map, settings)); // baseline: tie
            Check(!notices.Any(), "a tied baseline announces nothing");
            notices.AddRange(trackerBaseTie.Observe(At(30, 150, 100, 10), map, settings));
            var fromTie = notices.FirstOrDefault(n => n.Kind == NoticeKind.LeadChange);
            Contains(fromTie?.Message ?? string.Empty, "takes the lead", "first leader after a tied baseline");

            // A disabled announcement stays silent.
            var quiet = settings with { AnnounceLeadChange = false };
            var trackerQuiet = new MatchTracker();
            notices = new List<Notice>();
            notices.AddRange(trackerQuiet.Observe(At(0, 100, 50, 10), map, quiet));
            notices.AddRange(trackerQuiet.Observe(At(25, 100, 50, 10), map, quiet));
            notices.AddRange(trackerQuiet.Observe(At(30, 100, 200, 10), map, quiet));
            Check(!notices.Any(n => n.Kind == NoticeKind.LeadChange), "lead change off means no lead change notice");

            // The leader scoring fastest is not an emerging threat.
            var trackerRun = new MatchTracker();
            notices = new List<Notice>();
            for (var t = 0.0; t <= 200; t += 3)
                notices.AddRange(trackerRun.Observe(At(t, 100 + (int)(t * 2), 50, 10), map, settings));
            Check(!notices.Any(n => n.Kind == NoticeKind.EmergingThreat), "a runaway leader is not called a threat");

            // History is bounded to the retention window (600 s at the default rate window).
            var trackerLong = new MatchTracker();
            for (var t = 0; t <= 1800; t += 1)
                trackerLong.Observe(At(t, t, 0, 0), map, settings);
            Check(trackerLong.SampleCount <= 601, $"history stays bounded (got {trackerLong.SampleCount})");
        }

        internal static void FullMatch()
        {
            Console.WriteLine("Full match (20 minutes, 1s poll)");

            var settings = NotificationSettings.Default;
            var map = MapCatalog.ByName("Danshig Naadam");
            var tracker = new MatchTracker();
            var notices = new List<Notice>();

            // Maelstrom leads early; Twin Adder surges past at ~8:40; Maelstrom answers and closes on 1,400.
            for (var t = 0.0; t <= 1200; t += 1)
            {
                double mael, adder;
                if (t < 400)
                {
                    mael = t * 1.2;
                    adder = t * 0.6;
                }
                else if (t < 800)
                {
                    mael = 480 + (t - 400) * 0.2;
                    adder = 240 + (t - 400) * 2.2;
                }
                else
                {
                    mael = 560 + (t - 800) * 2.4;
                    adder = 1120 + (t - 800) * 0.4;
                }

                var flame = t * 0.2;

                notices.AddRange(tracker.Observe(At(t, (int)mael, (int)adder, (int)flame), map, settings));
            }

            var changes = notices.Where(n => n.Kind == NoticeKind.LeadChange).ToList();
            Check(changes.Count >= 2, $"at least two lead changes in a turnaround match (got {changes.Count})");
            Check(changes.Any(n => n.Team == GrandCompanyTeam.TwinAdder), "the Twin Adder takeover was called");
            Check(changes.Any(n => n.Team == GrandCompanyTeam.Maelstrom), "the Maelstrom answer was called");
            Check(notices.Any(n => n.Kind == NoticeKind.WinImminent), "somebody closing on 1,400 was flagged");
            Check(tracker.Latest is not null && tracker.Latest.Standings.Count == 3, "the final analysis carries all three teams");

            // Notices are one short line each (user decision 2026-12-03).
            Check(notices.Count > 0, "the match produced notices to measure");
            Check(notices.All(n => !n.Message.Contains('\n')), "every notice is a single line");
            var longest = notices.Max(n => n.Message.Length);
            Check(longest <= 100, $"every notice is 100 characters or fewer (longest {longest})");
        }

        internal static void ReworkSection()
        {
            Console.WriteLine("Rework: clock-aware focus, short calls, overlay layout");
            var secure = MapCatalog.ByName("Secure");

            // Twin Adder +120/min from 500, Maelstrom flat on 900: Adders end the ramp on 680 and need ~14.3 min to 2,400.
            var surge = Ramp(0, 90, 3, 900, 500, 300, 0, 120, 0);
            var plenty = Analyzer.Analyze(surge[^1], surge, secure, 90, 20);
            Equal(plenty.FocusTarget, GrandCompanyTeam.TwinAdder, "20 min left: the team that reaches the target in time is the focus");
            Equal(plenty.Basis, FocusBasis.ReachesTarget, "20 min left: basis is reaching the target");

            var five = Analyzer.Analyze(surge[^1], surge, secure, 90, 5);
            Equal(five.Basis, FocusBasis.AheadAtTimeout, "5 min left: nobody reaches 2,400, so the call is who is ahead at time-out");
            Equal(five.FocusTarget, GrandCompanyTeam.TwinAdder, "5 min left: Adders (~1,280) finish ahead of Maelstrom (900)");
            Equal(five.ProjectedAtEnd![GrandCompanyTeam.TwinAdder], 1280, "projection is score + rate x time left");

            var one = Analyzer.Analyze(surge[^1], surge, secure, 90, 1);
            Equal(one.FocusTarget, GrandCompanyTeam.Maelstrom, "1 min left: Adders (~800) cannot catch Maelstrom (900)");
            Equal(one.Basis, FocusBasis.AheadAtTimeout, "1 min left: still decided by the time-out projection");

            var noClock = Analyzer.Analyze(surge[^1], surge, secure, 90);
            Equal(noClock.FocusTarget, GrandCompanyTeam.TwinAdder, "no clock reading: earliest to the target, as before");
            Equal(noClock.TimeLeftMinutes, null, "no clock reading is carried as null");
            Equal(noClock.ProjectedAtEnd, null, "no clock reading means no projection");

            Equal(Analyzer.Analyze(surge[^1], surge, secure, 90, -1).TimeLeftMinutes, null, "a negative clock is no reading");
            Equal(Analyzer.Analyze(surge[^1], surge, secure, 90, double.NaN).TimeLeftMinutes, null, "a NaN clock is no reading");
            Equal(Analyzer.Analyze(surge[^1], surge, secure, 90, 0).TimeLeftMinutes, null, "a zero clock is no reading");

            // Projected dead heat (Adders 850 +100/min, 30 s left -> 900 = Maelstrom 900): name the leader, not a coin flip.
            var heat = Ramp(0, 90, 3, 900, 700, 300, 0, 100, 0);
            var dh = Analyzer.Analyze(heat[^1], heat, secure, 90, 0.5);
            Equal(dh.FocusTarget, GrandCompanyTeam.Maelstrom, "projected dead heat falls back to the score leader");
            Equal(dh.Basis, FocusBasis.Leader, "projected dead heat: basis is the leader");

            // Short calls.
            var c20 = Advisor.Short(plenty, null);
            Equal(c20.Focus, GrandCompanyTeam.TwinAdder, "short call names the focus team");
            Equal(c20.FocusLine, "TWIN ADDER", "focus line is the team name in capitals");
            Contains(c20.Reason, "first to 2,400", "reason says who reaches the target first");
            Contains(c20.ThreatLine ?? string.Empty, "surging", "threat line names the surge");
            Equal(c20.PostureLine, null, "no posture line without a known team");
            Contains(Advisor.Short(five, null).Reason, "ahead at time-out", "time-out reason");
            Contains(Advisor.Short(dh, null).Reason, "leads by 50", "leader reason carries the gap");
            Contains(Advisor.Short(plenty, GrandCompanyTeam.ImmortalFlames).PostureLine ?? string.Empty, "3rd", "posture line with a known team");

            var tie = new List<ScoreSample> { At(0, 300, 300, 100), At(60, 300, 300, 100) };
            var ct = Advisor.Short(Analyzer.Analyze(tie[^1], tie, secure, 90, 10), null);
            Equal(ct.Focus, null, "a dead tie names no focus team");
            Equal(ct.FocusLine, "NO CLEAR TARGET", "a dead tie says so");

            // Every overlay line stays short across the states above, with every team as "you".
            var states = new[] { plenty, five, one, noClock, dh };
            var lines = new List<string>();
            foreach (var st in states)
            foreach (var me in new GrandCompanyTeam?[] { null, GrandCompanyTeam.Maelstrom, GrandCompanyTeam.TwinAdder, GrandCompanyTeam.ImmortalFlames })
            {
                var c = Advisor.Short(st, me);
                Check(c.FocusLine.Length <= 16, $"focus line fits ({c.FocusLine})");
                Check(c.Reason.Length <= 40, $"reason fits in 40 ({c.Reason})");
                if (c.ThreatLine is not null) lines.Add(c.ThreatLine);
                if (c.PostureLine is not null) lines.Add(c.PostureLine);
            }
            var longestLine = lines.Max(l => l.Length);
            Check(longestLine <= 60, $"threat and posture lines fit in 60 (longest {longestLine})");
            Check(MapCatalog.Maps.All(m => m.Tip.Length is > 0 and <= 40), "every map has a tip of 40 characters or fewer");

            // Match clock.
            Equal(Advisor.FormatClock(12 + 5 / 60.0), "12:05", "clock formats minutes and seconds");
            Equal(Advisor.FormatClock(0.5), "0:30", "clock under a minute");
            Equal(Advisor.FormatClock(null), "--:--", "clock without a reading");
            Equal(Advisor.FormatClock(-1), "--:--", "negative clock reads as no reading");

            // Overlay layout: docked to the right edge, kept on screen, round-trips through the stored form.
            var (x, y) = OverlayLayout.TopLeft(0, 0, 1920, 1080, 240, 200, 16, 0.28f);
            Check(Math.Abs(x - 1664) < 0.01 && Math.Abs(y - 302.4) < 0.01, $"docked 16 px from the right edge, 28% down (got {x:0.0},{y:0.0})");
            var (gap, frac) = OverlayLayout.FromTopLeft(0, 0, 1920, 1080, 240, x, y);
            Check(Math.Abs(gap - 16) < 0.01 && Math.Abs(frac - 0.28f) < 0.001, "stored position round-trips");
            var (ox, oy) = OverlayLayout.TopLeft(100, 50, 1920, 1080, 240, 200, 16, 0.28f);
            Check(Math.Abs(ox - 1764) < 0.01 && Math.Abs(oy - 352.4) < 0.01, "a screen not at the origin is honoured");
            var (_, lowY) = OverlayLayout.TopLeft(0, 0, 1920, 1080, 240, 200, 16, 0.95f);
            Equal(lowY, 880f, "a window too low is pulled back on screen");
            var (bigX, _) = OverlayLayout.TopLeft(0, 0, 1920, 1080, 3000, 200, 16, 0.28f);
            Equal(bigX, 0f, "a window wider than the screen keeps its left edge visible");
            var (offGap, _) = OverlayLayout.FromTopLeft(0, 0, 1920, 1080, 240, 1800, 300);
            Equal(offGap, 0f, "dragged past the right edge stores a zero gap");
        }
    }
}
