using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.FrontlineAdvisor.Core;

public enum NoticeKind
{
    LeadChange,
    FirstLead,
    EmergingThreat,
    WinImminent,
    PlayCall,
}

/// <summary>One thing worth saying out loud.</summary>
public sealed record Notice(NoticeKind Kind, GrandCompanyTeam? Team, string Message, bool Urgent);

/// <summary>Pure notification settings, so the tracker can be tested without the config object.</summary>
public sealed record NotificationSettings(
    bool AnnounceLeadChange,
    bool AnnounceFirstLead,
    bool AnnounceEmergingThreat,
    bool AnnounceWinImminent,
    int GraceSeconds,
    int RateWindowSeconds,
    double SurgeRatePerMinute,
    int WinImminentMargin,
    int LeadChangeCooldownSeconds,
    int ThreatCooldownSeconds)
{
    public static NotificationSettings Default => new(
        AnnounceLeadChange: true,
        AnnounceFirstLead: true,
        AnnounceEmergingThreat: true,
        AnnounceWinImminent: true,
        GraceSeconds: 20,
        RateWindowSeconds: 90,
        SurgeRatePerMinute: 60,
        WinImminentMargin: 150,
        LeadChangeCooldownSeconds: 20,
        ThreatCooldownSeconds: 30);
}

/// <summary>
/// Holds a match's score history and decides what is worth announcing.
/// Pure: no Dalamud types, so the offline harness can play whole matches through it.
/// </summary>
public sealed class MatchTracker
{
    private readonly List<ScoreSample> history = [];
    private readonly Dictionary<(NoticeKind Kind, GrandCompanyTeam Team), DateTime> lastFired = [];
    private readonly HashSet<GrandCompanyTeam> winImminentFired = [];

    // The last leader we called (or the baseline leader); ties never change it, so A -> tie -> A stays quiet.
    private GrandCompanyTeam? lastAnnouncedLeader;
    private DateTime startUtc;
    private bool baselineEstablished;
    private bool firstLeadAnnounced;

    public MatchAnalysis? Latest { get; private set; }

    public int SampleCount => history.Count;

    /// <summary>Called when a match is joined (or re-joined).</summary>
    public void Reset(DateTime nowUtc)
    {
        history.Clear();
        lastFired.Clear();
        winImminentFired.Clear();
        lastAnnouncedLeader = null;
        baselineEstablished = false;
        firstLeadAnnounced = false;
        Latest = null;
        startUtc = nowUtc;
    }

    /// <summary>
    /// Drops the published analysis without wiping history. Used when a live score read fails so the
    /// UI cannot keep showing a board that is no longer trustworthy.
    /// </summary>
    public void ClearLatest() => Latest = null;

    /// <summary>Seconds since the first reading of this match (0 before it). Underestimates after a mid-match reload.</summary>
    public double ElapsedSeconds(DateTime nowUtc) => history.Count == 0 ? 0 : Math.Max(0, (nowUtc - startUtc).TotalSeconds);

    /// <summary>Record one reading and return anything that should be announced.</summary>
    /// <param name="myTeam">Your company when known: never called the focus, and its own lead/win is phrased as yours.</param>
    public List<Notice> Observe(ScoreSample sample, FrontlineMap? map, NotificationSettings settings, double? timeLeftMinutes = null,
        GrandCompanyTeam? myTeam = null)
    {
        if (history.Count == 0) startUtc = sample.TimeUtc;

        history.Add(sample);

        // Keep at most a generous window: enough to compute a steady rate, bounded memory.
        var keepFrom = sample.TimeUtc.AddSeconds(-Math.Max(settings.RateWindowSeconds * 5, 600));
        history.RemoveAll(s => s.TimeUtc < keepFrom);

        var analysis = Analyzer.Analyze(sample, history, map, settings.RateWindowSeconds, timeLeftMinutes, myTeam);
        Latest = analysis;

        var notices = new List<Notice>();
        var elapsed = (sample.TimeUtc - startUtc).TotalSeconds;

        // Scores are still settling in the opening seconds; say nothing and build a baseline.
        if (elapsed < settings.GraceSeconds)
        {
            return notices;
        }

        if (!baselineEstablished)
        {
            baselineEstablished = true;
            lastAnnouncedLeader = analysis.Leader;

            if (settings.AnnounceFirstLead && !firstLeadAnnounced && analysis.Leader is not null)
            {
                firstLeadAnnounced = true;
                var lead = analysis.Standings[0];
                var mine = analysis.Leader == analysis.MyTeam;
                notices.Add(new Notice(
                    NoticeKind.FirstLead,
                    analysis.Leader,
                    mine
                        ? $"You ({analysis.Leader.Value.Name()}) take the first lead on {lead.Score:N0}. Stay spread."
                        : $"{analysis.Leader.Value.Name()} takes the first lead on {lead.Score:N0}. Focus {analysis.Leader.Value.Name()}.",
                    Urgent: false));
            }

            return notices;
        }

        BuildNotices(analysis, settings, sample.TimeUtc, notices);
        return notices;
    }

    private void BuildNotices(
        MatchAnalysis now,
        NotificationSettings settings,
        DateTime nowUtc,
        List<Notice> outp)
    {
        // --- Lead change: the explicit ask ---
        if (settings.AnnounceLeadChange && !now.TiedLead && now.Leader is not null)
        {
            // Compared against the last call, so a change held back by the cooldown is announced once it expires.
            var changed = lastAnnouncedLeader != now.Leader;
            if (changed && TryCooldown(NoticeKind.LeadChange, null, nowUtc, settings.LeadChangeCooldownSeconds))
            {
                var lead = now.Standings[0];
                var second = now.Standings[1];
                var gap = lead.Score - second.Score;
                lastAnnouncedLeader = now.Leader;
                var mine = now.Leader == now.MyTeam;
                outp.Add(new Notice(
                    NoticeKind.LeadChange,
                    now.Leader,
                    mine
                        ? $"You ({now.Leader.Value.Name()}) take the lead on {lead.Score:N0}, {gap:N0} clear of {second.Team.Brief()}. Stay spread."
                        : $"{now.Leader.Value.Name()} takes the lead on {lead.Score:N0}, {gap:N0} clear of {(second.Team == now.MyTeam ? "you" : second.Team.Brief())}. Focus {now.Leader.Value.Name()}.",
                    Urgent: true));
            }
        }

        // --- Emerging threat: the team that will matter soon ---
        if (settings.AnnounceEmergingThreat && now.Threat is not null && !now.ThreatIsLeader)
        {
            var t = now.Threat.Value;
            var rate = now.Standings.First(s => s.Team == t).PerMinute;
            if (rate >= settings.SurgeRatePerMinute && TryCooldown(NoticeKind.EmergingThreat, t, nowUtc, settings.ThreatCooldownSeconds))
            {
                var msg = $"{t.Name()} surging, +{rate:0}/min.";
                if (now.EtaCatchLeaderMinutes.TryGetValue(t, out var eta) && eta is not null && now.Leader is not null)
                    msg = $"{t.Name()} surging, +{rate:0}/min; overtakes {now.Leader.Value.Brief()} in ~{Advisor.FormatMinutes(eta.Value)}.";
                outp.Add(new Notice(NoticeKind.EmergingThreat, t, msg, Urgent: false));
            }
        }

        // --- Win imminent: someone is about to cross (or just crossed) the threshold ---
        if (settings.AnnounceWinImminent && now.Map is not null)
        {
            foreach (var team in Teams.All)
            {
                if (winImminentFired.Contains(team)) continue;
                if (!now.ToWin.TryGetValue(team, out var remaining)) continue;
                // remaining == 0 means they hit/passed the target this poll (or earlier); still announce
                // once so a single large score jump past the margin is not silent.
                if (remaining > settings.WinImminentMargin) continue;

                winImminentFired.Add(team);
                var message = team == now.MyTeam
                    ? remaining <= 0
                        ? $"You ({team.Name()}) are at the win ({now.Map.Target:N0})."
                        : $"You are {remaining:N0} from the win. Take objectives, avoid fights."
                    : remaining <= 0
                        ? $"{team.Name()} is at the win ({now.Map.Target:N0})."
                        : $"{team.Name()} is {remaining:N0} from the win. Break their objective.";
                outp.Add(new Notice(
                    NoticeKind.WinImminent,
                    team,
                    message,
                    Urgent: true));
            }
        }
    }

    private bool TryCooldown(NoticeKind kind, GrandCompanyTeam? team, DateTime nowUtc, int cooldownSeconds)
    {
        // A null team means "the whole kind": a lead change is throttled regardless of who grabbed it, so a
        // score seesaw cannot produce a burst of calls.
        var key = (kind, team ?? (GrandCompanyTeam)(-1));
        if (lastFired.TryGetValue(key, out var last) && (nowUtc - last).TotalSeconds < cooldownSeconds)
            return false;

        lastFired[key] = nowUtc;
        return true;
    }
}
