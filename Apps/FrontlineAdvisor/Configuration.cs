using System;
using Dalamud.Configuration;
using KosHome.Apps.FrontlineAdvisor.Core;

namespace KosHome.Apps.FrontlineAdvisor;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Master switch. Off means the plugin reads and shows, but says nothing.</summary>
    public bool Enabled { get; set; } = true;

    // ---- what to announce ----
    public bool AnnounceLeadChange { get; set; } = true;
    public bool AnnounceFirstLead { get; set; } = true;
    public bool AnnounceEmergingThreat { get; set; } = true;
    public bool AnnounceWinImminent { get; set; } = true;

    /// <summary>Danshig Naadam: say it when the capture/fight call changes (it is always on the overlay).</summary>
    public bool AnnouncePlayCall { get; set; } = true;

    public int PlayCallCooldownSeconds { get; set; } = 30;

    // ---- how to announce ----
    public bool ShowInChat { get; set; } = true;
    public bool ShowToast { get; set; } = true;

    /// <summary>Chat lines go to Echo (true; Discord Bridge can forward it) or Debug (false). Both are client-only.</summary>
    public bool ChatToEcho { get; set; } = true;

    public ushort AccentColourKey { get; set; } = 60;

    // ---- analysis tuning ----
    /// <summary>Trailing window the scoring rate is measured over, in seconds.</summary>
    public int RateWindowSeconds { get; set; } = 90;

    /// <summary>Seconds at the start of a match where nothing is announced (the scores are still settling).</summary>
    public int GraceSeconds { get; set; } = 20;

    /// <summary>Points per minute a non-leader must gain before it is called an emerging threat.</summary>
    public int SurgeRatePerMinute { get; set; } = 60;

    /// <summary>How close to the target counts as "about to win".</summary>
    public int WinImminentMargin { get; set; } = 150;

    public int LeadChangeCooldownSeconds { get; set; } = 20;
    public int ThreatCooldownSeconds { get; set; } = 30;

    // ---- identity ----
    /// <summary>
    /// Your Grand Company in the match, or "auto": read from the game each match (see <see cref="TeamDetect"/>).
    /// A named company here overrides the reading.
    /// </summary>
    public string LocalTeam { get; set; } = "auto";

    /// <summary>Force a map (a duty id, zone or campaign name) when auto-detection is wrong. "auto" is the default.</summary>
    public string MapOverride { get; set; } = "auto";

    // ---- display ----
    public bool ShowDtrBar { get; set; } = true;

    // ---- on-screen overlay (shown only during a Frontline match) ----
    public bool OverlayEnabled { get; set; } = true;

    public OverlayDetail OverlayDetail { get; set; } = OverlayDetail.Compact;

    /// <summary>Locked: docked and click-through. Unlocked: drag it where you want it.</summary>
    public bool OverlayLocked { get; set; } = true;

    /// <summary>Pixels between the overlay and the screen's right edge.</summary>
    public float OverlayRightGap { get; set; } = OverlayLayout.DefaultRightGap;

    /// <summary>Overlay top edge as a fraction of the screen height.</summary>
    public float OverlayTopFraction { get; set; } = OverlayLayout.DefaultTopFraction;

    /// <summary>Background opacity, 0 (text only) to 1.</summary>
    public float OverlayOpacity { get; set; } = 0.75f;

    public NotificationSettings ToNotificationSettings() => new(
        AnnounceLeadChange,
        AnnounceFirstLead,
        AnnounceEmergingThreat,
        AnnounceWinImminent,
        GraceSeconds,
        RateWindowSeconds,
        SurgeRatePerMinute,
        WinImminentMargin,
        LeadChangeCooldownSeconds,
        ThreatCooldownSeconds);

    public GrandCompanyTeam? ResolveLocalTeam() => Teams.TryParse(LocalTeam, out var t) ? t : null;

    /// <summary>Repairs anything a hand-edited or half-written config could be missing.</summary>
    public void Normalize()
    {
        RateWindowSeconds = Math.Clamp(RateWindowSeconds, 10, 600);
        GraceSeconds = Math.Clamp(GraceSeconds, 0, 120);
        SurgeRatePerMinute = Math.Clamp(SurgeRatePerMinute, 1, 10000);
        WinImminentMargin = Math.Clamp(WinImminentMargin, 10, 2000);
        LeadChangeCooldownSeconds = Math.Clamp(LeadChangeCooldownSeconds, 0, 600);
        ThreatCooldownSeconds = Math.Clamp(ThreatCooldownSeconds, 0, 600);
        PlayCallCooldownSeconds = Math.Clamp(PlayCallCooldownSeconds, 0, 600);

        LocalTeam ??= "auto";
        if (!string.Equals(LocalTeam, "auto", StringComparison.OrdinalIgnoreCase) && !Teams.TryParse(LocalTeam, out _))
            LocalTeam = "auto";

        MapOverride ??= "auto";

        if (!Enum.IsDefined(OverlayDetail)) OverlayDetail = OverlayDetail.Compact;
        OverlayRightGap = float.IsFinite(OverlayRightGap) ? Math.Clamp(OverlayRightGap, 0f, 4000f) : OverlayLayout.DefaultRightGap;
        OverlayTopFraction = float.IsFinite(OverlayTopFraction) ? Math.Clamp(OverlayTopFraction, 0f, 1f) : OverlayLayout.DefaultTopFraction;
        OverlayOpacity = float.IsFinite(OverlayOpacity) ? Math.Clamp(OverlayOpacity, 0f, 1f) : 0.75f;
    }
}
