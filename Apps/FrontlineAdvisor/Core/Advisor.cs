using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.FrontlineAdvisor.Core;

/// <summary>The details window's reading of the match: short lines, one idea each.</summary>
public sealed record Briefing(
    string Headline,
    string FocusTitle,
    string FocusBody,
    string ThreatTitle,
    string ThreatBody,
    string? PostureBody,
    string MapHeading,
    string MapNote);

/// <summary>
/// The overlay's calls. Every line is short enough to read mid-fight.
/// <paramref name="Focus"/> is null when there is no single team to hit.
/// </summary>
public sealed record Calls(
    GrandCompanyTeam? Focus,
    string FocusLine,
    string Reason,
    string? ThreatLine,
    string? PostureLine,
    string MapTip);

/// <summary>
/// Turns an analysis into doctrine. Every line here traces to the Frontline guide:
/// play the leader, deny their rate, never fight the team just below you, your enemy is the clock/rate/stalemate.
/// Pure: no Dalamud types.
/// </summary>
public static class Advisor
{
    public static Briefing Build(MatchAnalysis a, GrandCompanyTeam? myTeam)
    {
        var calls = Short(a, myTeam);

        var focusTitle = calls.Focus is null ? "FOCUS" : $"FOCUS: {calls.Focus.Value.Name()}";
        var focusBody = calls.Focus is null
            ? calls.Reason
            : a.Basis == FocusBasis.Challenger
                ? $"{Capitalise(calls.Reason)}. You lead: deny their objectives, avoid open brawls, stay spread."
                : $"{Capitalise(calls.Reason)}. Deny their objectives; hit them only while they fight the third team.";

        var threatTitle = a.Threat is null ? "THREAT" : $"THREAT: {a.Threat.Value.Name()}";
        var threatBody = calls.ThreatLine ?? "Nobody is scoring yet.";

        return new Briefing(
            Headline(a),
            focusTitle,
            focusBody,
            threatTitle,
            threatBody,
            calls.PostureLine,
            a.Map?.NoteHeading ?? "Map",
            a.Map?.Note ?? string.Empty);
    }

    /// <summary>The overlay's lines. Kept short on purpose: each one is read at a glance in a fight.</summary>
    public static Calls Short(MatchAnalysis a, GrandCompanyTeam? myTeam)
    {
        var tip = a.Map?.Tip ?? string.Empty;
        var posture = myTeam is null || a.Standings.Count == 0 ? null : Posture(a, myTeam.Value);
        var threat = ThreatLine(a);

        if (a.Standings.Count == 0 || a.FocusTarget is null)
            return new Calls(null, "NO CLEAR TARGET", "take safe objectives, farm Battle High", threat, posture, tip);

        var focus = a.FocusTarget.Value;
        return new Calls(focus, focus.Name().ToUpperInvariant(), Reason(a, focus), threat, posture, tip);
    }

    private static string Reason(MatchAnalysis a, GrandCompanyTeam focus)
    {
        if (a.MyTeam is { } me && (a.Basis == FocusBasis.Challenger || a.Row(me).Score >= a.Row(focus).Score))
        {
            var behind = a.Row(me).Score - a.Row(focus).Score;
            return behind > 0 ? $"your closest challenger, {behind:N0} behind you" : "level with you at the top";
        }

        switch (a.Basis)
        {
            case FocusBasis.ReachesTarget when a.Map is not null && a.EtaWinMinutes.TryGetValue(focus, out var eta) && eta is not null:
                return $"first to {a.Map.Target:N0}, in ~{FormatMinutes(eta.Value)}";

            case FocusBasis.AheadAtTimeout when a.ProjectedAtEnd is not null:
                return $"ahead at time-out (~{a.ProjectedAtEnd[focus]:N0})";

            default:
                var gap = a.Standings.Count > 1 ? a.Row(focus).Score - a.Standings.Where(s => s.Team != focus).Max(s => s.Score) : 0;
                return gap > 0 ? $"leads by {gap:N0}" : "level at the top";
        }
    }

    private static string? ThreatLine(MatchAnalysis a)
    {
        if (a.Threat is null) return null;

        var t = a.Threat.Value;
        var rate = a.Row(t).PerMinute;
        if (a.ThreatIsLeader) return $"{t.Name()} pulling away, +{rate:0}/min";

        var line = $"{t.Name()} surging, +{rate:0}/min";
        if (a.EtaCatchLeaderMinutes.TryGetValue(t, out var eta) && eta is not null && a.Leader is not null)
            line += $"; overtakes {(a.Leader == a.MyTeam ? "you" : a.Leader.Value.Brief())} in ~{FormatMinutes(eta.Value)}";
        return line;
    }

    private static string Posture(MatchAnalysis a, GrandCompanyTeam myTeam) => a.Rank(myTeam) switch
    {
        1 => "You lead: your enemy is the clock. Stay spread.",
        2 => $"You're 2nd: hit {(a.Leader?.Brief() ?? "1st")}'s rate, keep 3rd alive.",
        _ => "You're 3rd: your enemy is the stalemate. Pincer the leader.",
    };

    public static string Headline(MatchAnalysis a)
    {
        if (a.Standings.Count == 0) return "Waiting for the first reading.";

        if (a.TiedLead)
        {
            var tied = a.Standings.Where(s => s.Score == a.Standings[0].Score)
                .Select(s => $"{s.Team.Name()} {s.Score:N0}");
            return $"Tied at the top: {string.Join(" / ", tied)}.";
        }

        var lead = a.Standings[0];
        var second = a.Standings[1];
        var gap = lead.Score - second.Score;
        var tail = gap == 0 ? "level with" : $"{gap:N0} ahead of";
        return $"{lead.Team.Name()} leads on {lead.Score:N0} \u2014 {tail} {second.Team.Name()} ({second.Score:N0}).";
    }

    /// <summary>"45s" or "1m30s" - a rate estimate never deserves false precision.</summary>
    public static string FormatMinutes(double minutes)
    {
        // The upper bound keeps minutes * 60 inside int; beyond it the cast saturates to a bogus figure.
        if (double.IsNaN(minutes) || minutes < 0 || minutes >= int.MaxValue / 60.0) return "a while";
        var totalSeconds = (int)Math.Round(minutes * 60);
        if (totalSeconds < 60) return $"{totalSeconds}s";
        var m = totalSeconds / 60;
        var s = totalSeconds % 60;
        return s == 0 ? $"{m}m" : $"{m}m{s}s";
    }

    /// <summary>A match clock: "12:05", or "--:--" with no reading.</summary>
    public static string FormatClock(double? minutes)
    {
        if (minutes is not { } m || double.IsNaN(m) || m < 0 || m > 600) return "--:--";
        var total = (int)Math.Floor(m * 60);
        return $"{total / 60}:{total % 60:00}";
    }

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
