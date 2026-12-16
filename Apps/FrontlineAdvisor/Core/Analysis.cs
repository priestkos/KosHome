using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.FrontlineAdvisor.Core;

/// <summary>A single poll of all three team scores. Pure: linked by the offline harness.</summary>
public sealed record ScoreSample(DateTime TimeUtc, int Maelstrom, int TwinAdder, int ImmortalFlames)
{
    public int this[GrandCompanyTeam team] => team switch
    {
        GrandCompanyTeam.Maelstrom => Maelstrom,
        GrandCompanyTeam.TwinAdder => TwinAdder,
        GrandCompanyTeam.ImmortalFlames => ImmortalFlames,
        _ => 0,
    };

    public static ScoreSample Of(DateTime timeUtc, int maelstrom, int twinAdder, int immortalFlames)
        => new(timeUtc, maelstrom, twinAdder, immortalFlames);
}

/// <summary>A team's standing plus its recent scoring rate, in points per minute.</summary>
public sealed record TeamRate(GrandCompanyTeam Team, int Score, double PerMinute);

/// <summary>Why the focus target was chosen.</summary>
public enum FocusBasis
{
    /// <summary>No target: nobody leads and nobody is on course for anything.</summary>
    None,

    /// <summary>On course to reach the map's target first (inside the time left, when the time is known).</summary>
    ReachesTarget,

    /// <summary>Nobody reaches the target in time; this team is projected to be ahead when the clock runs out.</summary>
    AheadAtTimeout,

    /// <summary>The plain score leader (no map target or no measurable rate yet).</summary>
    Leader,

    /// <summary>Your own company leads (or is on course to win): the call is the best of the other two.</summary>
    Challenger,
}

/// <summary>The whole picture at one instant.</summary>
public sealed record MatchAnalysis(
    DateTime TimeUtc,
    IReadOnlyList<TeamRate> Standings,
    GrandCompanyTeam? Leader,
    bool TiedLead,
    GrandCompanyTeam? FocusTarget,
    GrandCompanyTeam? Threat,
    bool ThreatIsLeader,
    FrontlineMap? Map,
    IReadOnlyDictionary<GrandCompanyTeam, int> ToWin,
    IReadOnlyDictionary<GrandCompanyTeam, double?> EtaWinMinutes,
    IReadOnlyDictionary<GrandCompanyTeam, double?> EtaCatchLeaderMinutes,
    double? TimeLeftMinutes = null,
    FocusBasis Basis = FocusBasis.None,
    IReadOnlyDictionary<GrandCompanyTeam, int>? ProjectedAtEnd = null,
    GrandCompanyTeam? MyTeam = null,
    IReadOnlyDictionary<GrandCompanyTeam, int>? RecentLoss = null)
{
    public TeamRate Row(GrandCompanyTeam team) => Standings.First(s => s.Team == team);

    /// <summary>Points behind the current leader (0 for the leader itself).</summary>
    public int Gap(GrandCompanyTeam team) => Standings[0].Score - Row(team).Score;

    /// <summary>1 for the leader, 2 and 3 downward; ties all share the better rank.</summary>
    public int Rank(GrandCompanyTeam team)
    {
        var top = Standings[0].Score;
        var score = Row(team).Score;
        if (score == top) return 1;
        return Standings.Count(s => s.Score > score) + 1;
    }
}

public static class Analyzer
{
    /// <summary>Below this, a window cannot produce a meaningful slope.</summary>
    public const double MinWindowSpanSeconds = 8.0;

    /// <summary>How far back <see cref="MatchAnalysis.RecentLoss"/> looks: the last few clashes, not the whole match.</summary>
    public const double LossWindowSeconds = 20.0;

    /// <param name="myTeam">
    /// Your own company, when known. It is never named as the focus or the threat: when you lead, the focus is the
    /// strongest of the other two. Null keeps the absolute calls (every company is a candidate).
    /// </param>
    public static MatchAnalysis Analyze(
        ScoreSample current,
        IReadOnlyList<ScoreSample> history,
        FrontlineMap? map,
        double windowSeconds,
        double? timeLeftMinutes = null,
        GrandCompanyTeam? myTeam = null)
    {
        var others = Teams.All.Where(t => t != myTeam).ToList();
        // A non-positive or non-finite clock is no reading, not "the match is over".
        if (timeLeftMinutes is { } tl && (double.IsNaN(tl) || double.IsInfinity(tl) || tl <= 0)) timeLeftMinutes = null;

        var rate = new Dictionary<GrandCompanyTeam, double>();
        foreach (var team in Teams.All)
            rate[team] = SlopePerMinute(history, team, current.TimeUtc, windowSeconds);

        var standings = Teams.All
            .Select(t => new TeamRate(t, current[t], rate[t]))
            .OrderByDescending(r => r.Score)
            .ThenByDescending(r => r.PerMinute)
            .ThenBy(r => (int)r.Team)
            .ToList();

        var top = standings[0].Score;
        var topTeams = standings.Where(s => s.Score == top).Select(s => s.Team).ToList();
        var tied = topTeams.Count > 1;
        var leader = tied ? (GrandCompanyTeam?)null : topTeams[0];

        // The threat is whoever is scoring fastest (never your own company); a tie goes to the higher score.
        var fastest = others
            .OrderByDescending(t => rate[t])
            .ThenByDescending(t => current[t])
            .First();
        var threatIsMeaningful = rate[fastest] >= 1.0;
        var threat = threatIsMeaningful ? fastest : (GrandCompanyTeam?)null;
        var threatIsLeader = threat is not null && threat == leader;

        var toWin = new Dictionary<GrandCompanyTeam, int>();
        var etaWin = new Dictionary<GrandCompanyTeam, double?>();
        var etaCatch = new Dictionary<GrandCompanyTeam, double?>();

        var leaderScore = standings[0].Score;
        var leaderRate = leader is null ? rate[topTeams[0]] : rate[leader.Value];

        foreach (var team in Teams.All)
        {
            var score = current[team];
            var r = rate[team];
            var remaining = map is null ? -1 : Math.Max(0, map.Target - score);

            toWin[team] = remaining;
            etaWin[team] = map is null || r <= 0.01 ? null : remaining / r;
            etaCatch[team] = leader is not null && team != leader.Value && r > leaderRate
                ? (leaderScore - score) / (r - leaderRate)
                : null;
        }

        // Where each team lands when the clock runs out, at its current rate (never below zero).
        Dictionary<GrandCompanyTeam, int>? projected = null;
        if (timeLeftMinutes is { } left)
        {
            projected = new Dictionary<GrandCompanyTeam, int>();
            foreach (var team in Teams.All)
                projected[team] = (int)Math.Max(0, Math.Round(current[team] + rate[team] * left));
        }

        // The imminent winner is whoever reaches the target first. With a known clock only a team that gets there in
        // time counts; otherwise the team projected to be ahead at time-out wins; the leader stands in last.
        GrandCompanyTeam? imminent = null;
        var basis = FocusBasis.None;
        if (map is not null)
        {
            // Your own company is never a candidate.
            var candidates = others
                .Where(t => etaWin[t] is not null && (timeLeftMinutes is null || etaWin[t]!.Value <= timeLeftMinutes.Value))
                .OrderBy(t => etaWin[t]!.Value)
                .ThenByDescending(t => current[t])
                .ToList();
            if (candidates.Count > 0)
            {
                imminent = candidates[0];
                basis = FocusBasis.ReachesTarget;
            }
        }

        if (imminent is null && projected is not null && others.Any(t => rate[t] >= 1.0))
        {
            var ordered = others.OrderByDescending(t => projected[t]).ThenByDescending(t => current[t]).ToList();
            // A projected dead heat names nobody: the call would flip on every poll.
            if (ordered.Count == 1 || projected[ordered[0]] > projected[ordered[1]])
            {
                imminent = ordered[0];
                basis = myTeam is not null && projected[myTeam.Value] >= projected[ordered[0]] ? FocusBasis.Challenger : FocusBasis.AheadAtTimeout;
            }
        }

        if (imminent is null && leader is not null && leader != myTeam)
        {
            imminent = leader;
            basis = FocusBasis.Leader;
        }

        // You lead (or share the lead): the focus is whichever of the other two is closest behind you.
        if (imminent is null && myTeam is not null && current[myTeam.Value] == top)
        {
            var best = others.OrderByDescending(t => current[t]).ThenByDescending(t => rate[t]).ToList();
            if (best.Count == 1 || current[best[0]] > current[best[1]] || rate[best[0]] > rate[best[1]])
            {
                imminent = best[0];
                basis = FocusBasis.Challenger;
            }
        }

        var loss = new Dictionary<GrandCompanyTeam, int>();
        foreach (var team in Teams.All)
            loss[team] = RecentLossOf(history, team, current.TimeUtc, LossWindowSeconds);

        return new MatchAnalysis(
            current.TimeUtc,
            standings,
            leader,
            tied,
            FocusTarget: imminent,
            Threat: threat,
            ThreatIsLeader: threatIsLeader,
            Map: map,
            ToWin: toWin,
            EtaWinMinutes: etaWin,
            EtaCatchLeaderMinutes: etaCatch,
            TimeLeftMinutes: timeLeftMinutes,
            Basis: basis,
            ProjectedAtEnd: projected,
            MyTeam: myTeam,
            RecentLoss: loss);
    }

    /// <summary>
    /// Points a team lost over the trailing window: the sum of every drop between consecutive readings. Scores only
    /// fall when the team's players are KO'd (Secure -10, Danshig Naadam -8), so this counts its recent deaths. It
    /// undercounts when a death and a gain land inside the same one-second poll.
    /// </summary>
    public static int RecentLossOf(IReadOnlyList<ScoreSample> history, GrandCompanyTeam team, DateTime nowUtc, double windowSeconds)
    {
        var cutoff = nowUtc.AddSeconds(-windowSeconds);
        var lost = 0;
        ScoreSample? prev = null;
        foreach (var s in history)
        {
            if (s.TimeUtc > nowUtc) break;
            if (prev is not null && s.TimeUtc > cutoff && s[team] < prev[team])
                lost += prev[team] - s[team];
            prev = s;
        }

        return lost;
    }

    /// <summary>
    /// Least-squares slope of one team's score over the trailing window, in points per minute.
    /// Returns 0 when the window is too short or has no spread - a rate is never guessed.
    /// </summary>
    public static double SlopePerMinute(
        IReadOnlyList<ScoreSample> history,
        GrandCompanyTeam team,
        DateTime nowUtc,
        double windowSeconds)
    {
        if (history.Count < 2) return 0.0;

        var cutoff = nowUtc.AddSeconds(-windowSeconds);
        var pts = history.Where(s => s.TimeUtc >= cutoff).OrderBy(s => s.TimeUtc).ToList();
        // Too few points inside the configured window: do not invent a rate from older history.
        if (pts.Count < 2) return 0.0;

        var baseTicks = pts[0].TimeUtc.Ticks;
        var span = (pts[^1].TimeUtc.Ticks - baseTicks) / (double)TimeSpan.TicksPerSecond;
        if (span < MinWindowSpanSeconds) return 0.0;

        double sumX = 0, sumY = 0, sumXy = 0, sumXx = 0;
        foreach (var s in pts)
        {
            var x = (s.TimeUtc.Ticks - baseTicks) / (double)TimeSpan.TicksPerSecond;
            var y = (double)s[team];
            sumX += x;
            sumY += y;
            sumXy += x * y;
            sumXx += x * x;
        }

        var n = pts.Count;
        var denom = n * sumXx - sumX * sumX;
        if (Math.Abs(denom) < 1e-9) return 0.0;

        return (n * sumXy - sumX * sumY) / denom * 60.0;
    }
}
