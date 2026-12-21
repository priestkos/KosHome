using System;
using System.Collections.Generic;
using System.Linq;
using KosHome.Apps.FrontlineAdvisor.Core;

/// <summary>
/// Your own company is never the focus or the threat; Battalion team detection; Danshig Naadam's capture/fight call.
/// </summary>
internal static class OwnTeamAndPlayTests
{
    private const GrandCompanyTeam M = GrandCompanyTeam.Maelstrom, A = GrandCompanyTeam.TwinAdder, F = GrandCompanyTeam.ImmortalFlames;

    private static void Check(bool c, string l) => Program.Check(c, l);
    private static void Equal<T>(T a, T e, string l) => Program.Equal(a, e, l);
    private static void Contains(string h, string n, string l) => Program.Contains(h, n, l);

    public static void Run()
    {
        TeamDetectSection();
        OwnTeamSection();
        RecentLossSection();
        PlayCallSection();
        MatchClockSection();
    }

    private static void TeamDetectSection()
    {
        Console.WriteLine("Team detection (Battalion)");
        Equal(TeamDetect.FromBattalion(0), M, "battalion 0 is Maelstrom (results-packet numbering)");
        Equal(TeamDetect.FromBattalion(1), A, "battalion 1 is Twin Adder");
        Equal(TeamDetect.FromBattalion(2), F, "battalion 2 is Immortal Flames");
        Check(TeamDetect.FromBattalion(3) is null && TeamDetect.FromBattalion(255) is null && TeamDetect.FromBattalion(-1) is null, "any other value is no team");

        Check(TeamDetect.Read(null, 5, 5) is null, "no local player: no team");
        Equal(TeamDetect.Read(1, 0, 0), A, "no allies in view: your own value is used");
        Equal(TeamDetect.Read(2, 10, 9), F, "9 of 10 allies agree: accepted");
        Equal(TeamDetect.Read(2, 4, 3), F, "3 of 4 agree: accepted (the boundary)");
        Check(TeamDetect.Read(2, 4, 2) is null, "2 of 4 agree: rejected, the byte is not the team");
        Check(TeamDetect.Read(7, 3, 3) is null, "an out-of-range value is rejected even when allies agree");

        var latch = new TeamLatch();
        Check(latch.Observe(M) is null && latch.Observe(M) is null, "two readings are not enough");
        Equal(latch.Observe(M), M, "the third reading in a row is adopted");
        Equal(latch.Observe(null), M, "a missed read keeps the team");
        latch.Observe(A);
        latch.Observe(A);
        Equal(latch.Team, M, "two different readings do not move it");
        latch.Observe(M);
        latch.Observe(A);
        latch.Observe(A);
        Equal(latch.Team, M, "an interrupted run starts again");
        latch.Observe(A);
        Equal(latch.Team, A, "three in a row of a new value move it");
        latch.Reset();
        Check(latch.Team is null, "reset clears it for the next match");
    }

    private static void OwnTeamSection()
    {
        Console.WriteLine("Your own company is never the focus or the threat");
        var secure = MapCatalog.ByName("Secure");

        // Maelstrom runs away (+150/min from 1,500), Adders second and climbing, Flames flat.
        var run = Program.Ramp(0, 90, 3, 1500, 900, 400, 150, 90, 0);
        var absolute = Analyzer.Analyze(run[^1], run, secure, 90, 10);
        Equal(absolute.FocusTarget, M, "without a team the runaway leader is the focus (unchanged)");
        Equal(absolute.Threat, M, "without a team the fastest scorer is the threat (unchanged)");

        var mine = Analyzer.Analyze(run[^1], run, secure, 90, 10, M);
        Check(mine.FocusTarget != M, $"as Maelstrom you are not told to focus yourself (got {mine.FocusTarget})");
        Equal(mine.FocusTarget, A, "the focus is your closest challenger");
        Check(mine.Threat != M, "your own scoring is never the threat");
        Equal(mine.Threat, A, "the threat is the fastest of the other two");
        Equal(mine.MyTeam, M, "the analysis carries your company");

        var calls = Advisor.Short(mine, M);
        Contains(calls.Reason, "behind you", "the reason is phrased against you");
        Check(!calls.FocusLine.Contains("MAELSTROM"), "the big line never names your company");
        var brief = Advisor.Build(mine, M);
        Contains(brief.FocusBody, "You lead", "the details window says you lead");

        // As the trailing Flames, the leader is still the call.
        var asFlames = Analyzer.Analyze(run[^1], run, secure, 90, 10, F);
        Equal(asFlames.FocusTarget, M, "as Flames the runaway Maelstrom is the focus");

        // Every company, many shapes: you are never the focus or the threat.
        var rng = new Random(20261216);
        var breaks = 0;
        for (var i = 0; i < 3000; i++)
        {
            var h = Program.Ramp(0, 60 + rng.Next(60), 3, rng.Next(0, 1200), rng.Next(0, 1200), rng.Next(0, 1200),
                rng.Next(-20, 200), rng.Next(-20, 200), rng.Next(-20, 200));
            var map = MapCatalog.Maps[rng.Next(MapCatalog.Maps.Count)];
            double? left = rng.Next(3) == 0 ? null : rng.Next(1, 20);
            foreach (var me in Teams.All)
            {
                var a = Analyzer.Analyze(h[^1], h, map, 90, left, me);
                if (a.FocusTarget == me || a.Threat == me) breaks++;
            }
        }

        Equal(breaks, 0, "9,000 random readings: your own company is never the focus or the threat");

        // Notices: your own lead is yours, not a target.
        var tracker = new MatchTracker();
        var settings = NotificationSettings.Default with { GraceSeconds = 0, LeadChangeCooldownSeconds = 0 };
        tracker.Reset(Program.At(0, 0, 0, 0).TimeUtc);
        var notices = new List<Notice>();
        notices.AddRange(tracker.Observe(Program.At(0, 100, 200, 50), secure, settings, null, M));
        notices.AddRange(tracker.Observe(Program.At(3, 300, 210, 50), secure, settings, null, M));
        var lead = notices.FirstOrDefault(n => n.Kind == NoticeKind.LeadChange);
        Check(lead is not null, "your company taking the lead is announced");
        if (lead is not null)
        {
            Contains(lead.Message, "You (Maelstrom)", "phrased as your lead");
            Check(!lead.Message.Contains("Focus Maelstrom"), "never 'Focus Maelstrom' to Maelstrom");
        }

        var win = new MatchTracker();
        win.Reset(Program.At(0, 0, 0, 0).TimeUtc);
        win.Observe(Program.At(0, 2200, 100, 100), secure, settings, null, M);
        var close = win.Observe(Program.At(3, 2300, 100, 100), secure, settings, null, M).FirstOrDefault(n => n.Kind == NoticeKind.WinImminent);
        Check(close is not null && close.Message.StartsWith("You are"), $"your own win-close is phrased as yours ({close?.Message})");
    }

    private static void RecentLossSection()
    {
        Console.WriteLine("Recent losses (KOs read from score drops)");
        var h = new List<ScoreSample>
        {
            Program.At(0, 500, 500, 500),
            Program.At(1, 492, 500, 500), // 21 s before the end: outside the window
            Program.At(10, 492, 520, 500),
            Program.At(12, 484, 520, 500),
            Program.At(13, 484, 512, 500),
            Program.At(20, 476, 530, 500),
            Program.At(22, 476, 530, 492),
        };
        var now = h[^1].TimeUtc;
        Equal(Analyzer.RecentLossOf(h, M, now, 20), 16, "two -8 drops inside 20 s, the older one excluded");
        Equal(Analyzer.RecentLossOf(h, A, now, 20), 8, "gains do not offset a drop");
        Equal(Analyzer.RecentLossOf(h, F, now, 20), 8, "a drop on the last reading counts");
        Equal(Analyzer.RecentLossOf(h.Take(1).ToList(), M, now, 20), 0, "one reading: nothing lost");
    }

    private static MatchAnalysis Naadam(int m, int a, int f, double? leftMinutes, GrandCompanyTeam? me, List<ScoreSample>? history = null)
    {
        var h = history ?? Program.Ramp(0, 60, 3, m, a, f, 0, 0, 0);
        return Analyzer.Analyze(h[^1], h, MapCatalog.ByName("Danshig Naadam"), 90, leftMinutes, me);
    }

    private static void PlayCallSection()
    {
        Console.WriteLine("Danshig Naadam: capture or fight");
        Check(Plays.Naadam(Analyzer.Analyze(Program.At(0, 1, 2, 3), [Program.At(0, 1, 2, 3)], MapCatalog.ByName("Secure"), 90, 10, M), 50, 5) is null,
            "no call on other maps");

        var winNow = Plays.Naadam(Naadam(1250, 900, 800, 8, M), 80, 12)!;
        Equal(winNow.Kind, PlayKind.Capture, "150 from 1,400 (inside one S ovoo): capture");
        Contains(winNow.Line, "No fights", "and avoid contact");

        var deny = Plays.Naadam(Naadam(900, 1300, 800, 8, M), 80, 12)!;
        Equal(deny.Kind, PlayKind.Deny, "Adders 100 from the win: deny");
        Contains(deny.Line, "Adders", "naming them");

        // Your side lost 32 in the last 20 s (four KOs), the others nothing.
        var bleed = Program.Ramp(0, 40, 2, 700, 650, 600, 0, 0, 0);
        bleed.Add(Program.At(44, 692, 650, 600));
        bleed.Add(Program.At(48, 684, 650, 600));
        bleed.Add(Program.At(52, 676, 650, 600));
        bleed.Add(Program.At(56, 668, 650, 600));
        var regroup = Plays.Naadam(Naadam(0, 0, 0, 10, M, bleed), 80, 10)!;
        Equal(regroup.Kind, PlayKind.Regroup, "losing the fight in front of you: regroup");
        Contains(regroup.Line, "-32", "with the measured loss");

        // The other two trade KOs (16 each), you lose nothing.
        var trade = Program.Ramp(0, 40, 2, 700, 650, 600, 0, 0, 0);
        trade.Add(Program.At(44, 700, 642, 600));
        trade.Add(Program.At(48, 700, 642, 592));
        trade.Add(Program.At(52, 700, 634, 584));
        var hoover = Plays.Naadam(Naadam(0, 0, 0, 10, M, trade), 80, 10)!;
        Equal(hoover.Kind, PlayKind.Capture, "the other two fighting: capture");
        Contains(hoover.Line, "fighting", "says why");

        Equal(Plays.Naadam(Naadam(1000, 700, 600, 10, M), 30, 10)!.Line, "Well ahead: uncontested ovoos only, no brawls.", "300 clear: no brawls, even on low Battle High");
        Equal(Plays.Naadam(Naadam(800, 700, 600, 5, A), 90, 15)!.Kind, PlayKind.Capture, "endgame as 2nd: capture");
        Contains(Plays.Naadam(Naadam(800, 700, 600, 5, A), 90, 15)!.Line, "Late game", "endgame says so");

        var third = Plays.Naadam(Naadam(800, 700, 600, 10, F), 90, 10)!;
        Equal(third.Kind, PlayKind.Capture, "3rd: capture the cheap ones");
        Contains(third.Line, "pincer Maelstrom", "pincer the leader");
        Contains(third.Line, "leave Adders", "leave the team just above you");

        var early = Plays.Naadam(Naadam(120, 100, 90, 17.5, A), 20, 2.5)!;
        Equal(early.Kind, PlayKind.Fight, "opening as 2nd on BH 20: fight");
        Contains(early.Line, "20/100", "shows your Battle High");
        Equal(Plays.Naadam(Naadam(520, 500, 450, 11, A), 40, 9)!.Kind, PlayKind.Fight, "mid-match below Battle High III: fight");
        Equal(Plays.Naadam(Naadam(520, 500, 450, 11, A), 80, 9)!.Kind, PlayKind.Capture, "mid-match on BH IV as 2nd: capture");
        Contains(Plays.Naadam(Naadam(520, 500, 450, 11, A), 80, 9)!.Line, "break Maelstrom", "and break the leader's claims");
        Equal(Plays.Naadam(Naadam(520, 500, 450, 11, M), 80, 9)!.Line, "Race: claim, and break Adders' claims.", "narrow lead mid-match: race (plural possessive)");
        Contains(Plays.Naadam(Naadam(520, 500, 450, 11, A), 80, 9)!.Line, "Maelstrom's", "singular possessive");
        Equal(Plays.Naadam(Naadam(520, 500, 450, 11, A), -1, 9)!.Kind, PlayKind.Capture, "no Battle High reading is not read as low");

        // Without your company only the phase is read.
        Equal(Plays.Naadam(Naadam(100, 100, 90, 18, null), 0, 2)!.Kind, PlayKind.Fight, "unknown team, opening: fight");
        Equal(Plays.Naadam(Naadam(900, 800, 700, 4, null), 0, 16)!.Kind, PlayKind.Capture, "unknown team, endgame: capture");
        Check(Plays.Naadam(Naadam(500, 400, 300, 10, null), 0, 10) is null, "unknown team, mid-match: no call");
        Equal(Plays.Naadam(Naadam(100, 100, 90, null, null), 0, 2)!.Kind, PlayKind.Fight, "no clock: elapsed time stands in");

        // Every call is short enough for the overlay and a one-line notice.
        var rng = new Random(7);
        var longest = 0;
        var kinds = new HashSet<PlayKind>();
        for (var i = 0; i < 2000; i++)
        {
            var me = Teams.All[rng.Next(3)];
            var a = Naadam(rng.Next(0, 1400), rng.Next(0, 1400), rng.Next(0, 1400), rng.Next(0, 21), me);
            if (Plays.Naadam(a, rng.Next(-1, 101), rng.Next(0, 20)) is not { } c) continue;
            kinds.Add(c.Kind);
            longest = Math.Max(longest, c.Line.Length);
            if (c.Line.Contains(me.Brief() + "'s") || c.Line.Contains("break " + me.Brief())) longest = 999; // never your own claims
        }

        Check(longest <= 70, $"every call fits in 70 characters and never targets your own claims (longest {longest})");
        Check(kinds.Contains(PlayKind.Capture) && kinds.Contains(PlayKind.Fight) && kinds.Contains(PlayKind.Deny), "random readings reach capture, fight and deny");

        // Announcer: once per change, not faster than the cooldown.
        var ann = new PlayCallAnnouncer();
        var t0 = Program.At(0, 0, 0, 0).TimeUtc;
        var fight = new PlayCall(PlayKind.Fight, "x");
        var capture = new PlayCall(PlayKind.Capture, "y");
        var first = ann.Observe(fight, t0, 30);
        Check(first is not null && first.Message == "FIGHT: x" && first.Kind == NoticeKind.PlayCall, "the first call is announced with its tag");
        Check(ann.Observe(fight, t0.AddSeconds(40), 30) is null, "the same call is not repeated");
        Check(ann.Observe(capture, t0.AddSeconds(10), 30) is null, "a change inside the cooldown waits");
        Check(ann.Observe(capture, t0.AddSeconds(31), 30) is not null, "and is announced once the cooldown passes");
        Check(ann.Observe(null, t0.AddSeconds(90), 30) is null, "no call says nothing");
        Check(ann.Observe(new PlayCall(PlayKind.Deny, "z"), t0.AddSeconds(90), 30)!.Urgent, "deny is urgent");
    }

    // The clock field counts down to the gates first. Reading from the user's log (2026-12-22, Onsal Hakair):
    // 30 s in, clockRaw=25.1, team Immortal Flames (scores not logged; 0 assumed at the start). Read as the match clock it opened with "Late game".
    private static void MatchClockSection()
    {
        Console.WriteLine("Match clock: the pre-start countdown is not the match clock");
        var t0 = Program.At(0, 0, 0, 0).TimeUtc;

        // The old path, kept as the reproduction: the countdown taken as 25 s left gives the reported line.
        Equal(Plays.Naadam(Naadam(0, 0, 0, 25.1 / 60, F), 0, 0.5)!.Line, "Late game: claim, and break Maelstrom's claims.",
            "reproduces the reported line when the countdown is read as time left");

        var clock = new MatchClock();
        var countdownGaveValue = false;
        for (var s = 0; s <= 55; s++)
            countdownGaveValue |= clock.Observe(t0.AddSeconds(s), 55.0 - s + 0.1, anyScore: false) is not null;
        Check(!countdownGaveValue && !clock.Started, "55 s of countdown with no score: no clock, not started");
        Equal(clock.ElapsedSeconds(t0.AddSeconds(55)), 0.0, "no elapsed time before the start");
        Check(clock.Observe(t0.AddSeconds(56), null, false) is null, "the field at 0 (no plausible reading) changes nothing");

        var left = clock.Observe(t0.AddSeconds(57), 1199.5, false);
        Check(clock.Started && left == 1199.5, "the clock restarting at the match length starts the match");
        Contains(clock.StartReason ?? "", "rose", "and says why");
        Equal(clock.ElapsedSeconds(t0.AddSeconds(87)), 30.0, "elapsed counts from the start, not from entering");
        var opening = Plays.Naadam(Naadam(0, 0, 0, left / 60, F), 0, clock.ElapsedSeconds(t0.AddSeconds(57)) / 60)!;
        Equal(opening.Kind, PlayKind.Fight, "the first real call is the opening, not the late game");
        Check(!opening.Line.Contains("Late game"), "and never says late game");
        Equal(clock.Observe(t0.AddSeconds(60), 1196.5, false), 1196.5, "after the start the clock passes through");
        Equal(clock.Observe(t0.AddSeconds(900), 200.0, false), 200.0, "a real late-game reading stays late game");

        clock.Reset();
        Check(!clock.Started && clock.StartReason is null && clock.Observe(t0, 25.1, false) is null, "reset: next match starts in countdown again");
        Check(clock.Observe(t0.AddSeconds(1), 24.1, true) == 24.1 && clock.Started, "a score starts the match even with no clock jump");
        Contains(clock.StartReason ?? "", "scored", "and says so");

        var reload = new MatchClock();
        Check(reload.Observe(t0, 300, true) == 300, "loaded mid-match (scores on the board): the clock counts at once");

        var noJump = new MatchClock();
        Check(noJump.Observe(t0, 30, false) is null && noJump.Observe(t0.AddSeconds(1), 29 + MatchClock.RiseSeconds, false) is null,
            "a rise of exactly the threshold is not a start");
    }
}
