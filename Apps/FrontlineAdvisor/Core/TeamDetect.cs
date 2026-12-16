namespace KosHome.Apps.FrontlineAdvisor.Core;

/// <summary>
/// Your Grand Company in the match, read from the game's per-character <c>Battalion</c> byte. Pure: the plugin passes
/// the numbers in, the offline harness tests the rules.
///
/// Evidence, and the gap: two independent plugins treat Battalion 0, 1 and 2 as the three Frontline teams
/// (SentinelHUD's PvP threat tracker, for friend/enemy), and PvpStats' end-of-match results packet numbers the teams
/// 0 Maelstrom, 1 Adders, 2 Flames. That Battalion uses the same numbering as the results packet is an inference, not
/// verified in game yet: <c>/fla probe</c> prints both, so one match settles it.
/// </summary>
public static class TeamDetect
{
    /// <summary>Readings in a row that must agree before a team is trusted.</summary>
    public const int StableReadings = 3;

    public static GrandCompanyTeam? FromBattalion(int battalion) => battalion switch
    {
        0 => GrandCompanyTeam.Maelstrom,
        1 => GrandCompanyTeam.TwinAdder,
        2 => GrandCompanyTeam.ImmortalFlames,
        _ => null,
    };

    /// <summary>
    /// One reading: your Battalion, and how many of your party/alliance members in view share it. Every ally carries
    /// your team's number, so allies on a different value mean the byte is not the team (a patch moved it): no answer.
    /// </summary>
    public static GrandCompanyTeam? Read(int? localBattalion, int alliesSeen, int alliesAgreeing)
    {
        if (localBattalion is not { } b || FromBattalion(b) is not { } team) return null;
        if (alliesSeen > 0 && alliesAgreeing * 4 < alliesSeen * 3) return null; // fewer than 3 in 4 agree
        return team;
    }
}

/// <summary>Holds the detected team steady: a new value is adopted only after <see cref="TeamDetect.StableReadings"/> in a row.</summary>
public sealed class TeamLatch
{
    private GrandCompanyTeam? candidate;
    private int run;

    public GrandCompanyTeam? Team { get; private set; }

    public void Reset()
    {
        candidate = null;
        run = 0;
        Team = null;
    }

    public GrandCompanyTeam? Observe(GrandCompanyTeam? reading)
    {
        if (reading is null)
        {
            // A missed read (loading screen, an empty object table) keeps the team: it does not change mid-match.
            candidate = null;
            run = 0;
            return Team;
        }

        if (reading == candidate) run++;
        else
        {
            candidate = reading;
            run = 1;
        }

        if (run >= TeamDetect.StableReadings) Team = candidate;
        return Team;
    }
}
