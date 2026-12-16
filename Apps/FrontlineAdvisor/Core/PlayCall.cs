using System;
using System.Linq;

namespace KosHome.Apps.FrontlineAdvisor.Core;

public enum PlayKind
{
    /// <summary>Go claim ovoos.</summary>
    Capture,

    /// <summary>Go fight: favourable fights raise Battle High (and score KOs).</summary>
    Fight,

    /// <summary>Break the other team's claims: one hit interrupts a channel.</summary>
    Deny,

    /// <summary>You are losing the fight in front of you: pull out, regroup, claim elsewhere.</summary>
    Regroup,
}

/// <summary>One call: what to do now and the short reason.</summary>
public sealed record PlayCall(PlayKind Kind, string Line)
{
    public string Tag => Kind switch
    {
        PlayKind.Capture => "CAPTURE",
        PlayKind.Fight => "FIGHT",
        PlayKind.Deny => "DENY",
        _ => "REGROUP",
    };
}

/// <summary>
/// Danshig Naadam (Onsal Hakair): capture ovoos or go fight, from the score flow. Pure.
///
/// Every rule comes from the Frontline guide (vault: ffxiv-frontline-complete-guide.md, the Danshig Naadam section
/// and its claim-or-fight matrix, plus the posture-by-phase doctrine): an S ovoo pays 200, a KO is +8 and a death
/// -8 flat, claimed ovoos cannot be stolen, any hit interrupts a claim, early play farms Battle High on stragglers,
/// the late game is decided by claims. Three numbers are this plugin's own defaults, not the guide's:
/// <see cref="LowBattleHigh"/> and the <see cref="BleedPoints"/>/<see cref="TradingPoints"/> readings of the score drops.
/// The game does not tell the plugin where the ovoos are or which are active: the call is a posture, not a waypoint.
/// </summary>
public static class Plays
{
    /// <summary>One S-rank ovoo's total payout (B 50 / A 100 / S 200).</summary>
    public const int OneOvoo = 200;

    /// <summary>Below Battle High III (60 points) early fights are worth more than they cost. Our default.</summary>
    public const int LowBattleHigh = 60;

    /// <summary>Points lost in the last 20 s that read as a fight going badly: three KOs at -8. Our default.</summary>
    public const int BleedPoints = 24;

    /// <summary>Points each of the other two lost in the last 20 s that read as them fighting: two KOs each. Our default.</summary>
    public const int TradingPoints = 16;

    /// <summary>The opening (0-4 min) and the endgame (last 6 min) of a 20-minute match, from the posture-by-phase doctrine.</summary>
    public const double OpeningMinutes = 4.0, EndgameMinutesLeft = 6.0, MatchMinutes = 20.0;

    /// <summary>"Maelstrom's", "Adders'", "Flames'".</summary>
    private static string Poss(GrandCompanyTeam t) => t.Brief().EndsWith('s') ? t.Brief() + "'" : t.Brief() + "'s";

    /// <summary>True for the one map these calls are written for.</summary>
    public static bool Applies(FrontlineMap? map) => map?.Campaign == "Danshig Naadam";

    /// <param name="battleHigh">Your Battle High points 0-100, or a negative number with no reading.</param>
    /// <param name="elapsedMinutes">Minutes since the match started, used when the match clock has no reading.</param>
    public static PlayCall? Naadam(MatchAnalysis a, int battleHigh, double elapsedMinutes)
    {
        if (!Applies(a.Map) || a.Standings.Count < 3) return null;

        var left = a.TimeLeftMinutes ?? Math.Max(0, MatchMinutes - elapsedMinutes);
        var opening = MatchMinutes - left < OpeningMinutes;
        var endgame = left <= EndgameMinutesLeft;
        var lowBh = battleHigh is >= 0 and < LowBattleHigh;
        int Loss(GrandCompanyTeam t) => a.RecentLoss is { } l && l.TryGetValue(t, out var v) ? v : 0;

        if (a.MyTeam is not { } me)
        {
            // Without your company only the phase can be read.
            if (endgame) return new(PlayKind.Capture, "Late game: claims decide it. Chase the S and A ovoos.");
            if (opening) return new(PlayKind.Fight, "Opening: pick off stragglers for Battle High, claim the safe ovoos.");
            return null;
        }

        var myToWin = a.ToWin.TryGetValue(me, out var r) ? r : int.MaxValue;
        var others = a.Standings.Where(s => s.Team != me).Select(s => s.Team).ToList();
        var leader = a.Standings[0].Team;
        var rank = a.Rank(me);

        // 1. One ovoo from the win: crossing 1,400 ends it and cannot be answered.
        if (myToWin <= OneOvoo)
            return new(PlayKind.Capture, $"{myToWin:N0} to win: claim anything now. No fights.");

        // 2. Someone else is one ovoo from the win: break their claims.
        var near = others.Where(t => a.ToWin.TryGetValue(t, out var w) && w <= OneOvoo).OrderBy(t => a.ToWin[t]).ToList();
        if (near.Count > 0)
            return new(PlayKind.Deny, $"{near[0].Brief()} {a.ToWin[near[0]]:N0} from the win: hit their claimers.");

        // 3. Your side is losing the fight in front of it (deaths are -8 each).
        var myLoss = Loss(me);
        if (myLoss >= BleedPoints && myLoss > others.Max(Loss))
            return new(PlayKind.Regroup, $"Losing the fight (-{myLoss} in 20s): pull out, claim elsewhere.");

        // 4. The other two are trading KOs: their fight is your ovoo time.
        if (others.All(t => Loss(t) >= TradingPoints) && myLoss < TradingPoints)
            return new(PlayKind.Capture, $"{others[0].Brief()} and {others[1].Brief()} are fighting: take ovoos while they bleed.");

        // 5. Ahead with room: the clock is on your side, deaths are your only enemy.
        var second = a.Standings.First(s => s.Team != me);
        if (rank == 1 && a.Row(me).Score - second.Score >= OneOvoo)
            return new(PlayKind.Capture, "Well ahead: uncontested ovoos only, no brawls.");

        // 6. The endgame is decided by claims.
        if (endgame)
            return rank == 1
                ? new(PlayKind.Capture, $"Late game: claim, and break {Poss(second.Team)} claims.")
                : new(PlayKind.Capture, "Late game: claims decide it. Chase the S and A ovoos.");

        // 7. 3rd: never fight the team just above you; take what the leaders ignore.
        if (rank >= 3)
            return new(PlayKind.Capture, $"3rd: take the cheap ovoos, pincer {leader.Brief()}, leave {others.First(t => t != leader).Brief()}.");

        // 8. Early, or still low on Battle High: favourable fights now pay off for the rest of the match.
        if (opening || lowBh)
            return new(PlayKind.Fight, battleHigh >= 0
                ? $"Build Battle High ({battleHigh}/100): pick off stragglers near the ovoos."
                : "Build Battle High: pick off stragglers near the ovoos.");

        // 9. Mid-match, in the race.
        return rank == 1
            ? new(PlayKind.Capture, $"Race: claim, and break {Poss(second.Team)} claims.")
            : new(PlayKind.Capture, $"2nd: claim, and break {Poss(leader)} claims.");
    }
}

/// <summary>Says a call out loud only when it changes, and not more often than the cooldown.</summary>
public sealed class PlayCallAnnouncer
{
    private PlayKind? lastKind;
    private DateTime lastAt = DateTime.MinValue;

    public void Reset()
    {
        lastKind = null;
        lastAt = DateTime.MinValue;
    }

    /// <summary>The notice to show, or null. The first call of a match is announced too.</summary>
    public Notice? Observe(PlayCall? call, DateTime nowUtc, int cooldownSeconds)
    {
        if (call is null || call.Kind == lastKind) return null;
        if ((nowUtc - lastAt).TotalSeconds < cooldownSeconds) return null;
        lastKind = call.Kind;
        lastAt = nowUtc;
        return new Notice(NoticeKind.PlayCall, null, $"{call.Tag}: {call.Line}", Urgent: call.Kind is PlayKind.Deny or PlayKind.Regroup);
    }
}
