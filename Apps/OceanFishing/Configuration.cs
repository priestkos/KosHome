using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using KosHome.Apps.OceanFishing.Core;
using Newtonsoft.Json;

namespace KosHome.Apps.OceanFishing;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // ---- when it shows ----

    /// <summary>On the boat only (default), always, every N minutes, or off.</summary>
    public DisplayMode Mode { get; set; } = DisplayMode.BoatOnly;

    /// <summary>"Every N minutes": the clock interval (5, 10, 15, 20, 30 or 60).</summary>
    public int IntervalMinutes { get; set; } = DisplayRules.DefaultInterval;

    /// <summary>"Every N minutes": how long the card stays up each time.</summary>
    public int ShowSeconds { get; set; } = DisplayRules.DefaultShowSeconds;

    /// <summary>Hide the off-boat card in combat and in duties (the boat itself still shows its overlay).</summary>
    public bool HideInCombatAndDuties { get; set; } = true;

    // ---- the overlay ----

    public OverlayDetail Detail { get; set; } = OverlayDetail.Full;

    /// <summary>Locked: docked to the right edge and click-through. Unlocked: drag it, switch fish tabs.</summary>
    public bool Locked { get; set; } = true;

    /// <summary>Pixels between the overlay and the screen's right edge.</summary>
    public float RightGap { get; set; } = OverlayLayout.DefaultRightGap;

    /// <summary>Overlay top edge as a fraction of the screen height.</summary>
    public float TopFraction { get; set; } = OverlayLayout.DefaultTopFraction;

    /// <summary>Background opacity, 0 (text only) to 1.</summary>
    public float Opacity { get; set; } = 0.8f;

    /// <summary>While the boat sails between stops, show the next stop's fish.</summary>
    public bool PreviewNextStop { get; set; } = true;

    /// <summary>Mark fish your fish guide does not have yet.</summary>
    public bool MarkNeededFish { get; set; } = true;

    /// <summary>Experimental: "2/3" next to an intuition need, from the voyage's catch counts. Not verified in game.</summary>
    public bool ShowChainProgress { get; set; }

    // ---- departure alarm (off by default) ----

    public bool AlarmEnabled { get; set; }

    public int AlarmLeadMinutes { get; set; } = 5;

    public AlarmFilter AlarmIndigo { get; set; } = AlarmFilter.All;

    public AlarmFilter AlarmRuby { get; set; } = AlarmFilter.All;

    /// <summary>IKDRoute ids for the "picked routes" filter.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> AlarmRoutes { get; set; } = [];

    public bool AlarmChat { get; set; } = true;

    public bool AlarmToast { get; set; } = true;

    public bool AlarmSound { get; set; }

    /// <summary>The chat sound effect, 1-16 (the &lt;se.N&gt; sounds).</summary>
    public int AlarmSoundEffect { get; set; } = 6;

    public AlarmSettings ToAlarmSettings() =>
        new(AlarmEnabled, AlarmLeadMinutes, AlarmIndigo, AlarmRuby, new HashSet<uint>(AlarmRoutes));

    /// <summary>Repairs anything a hand-edited or half-written file could carry.</summary>
    public void Normalize()
    {
        if (!Enum.IsDefined(Mode)) Mode = DisplayMode.BoatOnly;
        IntervalMinutes = DisplayRules.NormalizeInterval(IntervalMinutes);
        ShowSeconds = Math.Clamp(ShowSeconds, 5, 300);
        if (!Enum.IsDefined(Detail)) Detail = OverlayDetail.Full;
        RightGap = float.IsFinite(RightGap) ? Math.Clamp(RightGap, 0f, 8000f) : OverlayLayout.DefaultRightGap;
        TopFraction = float.IsFinite(TopFraction) ? Math.Clamp(TopFraction, 0f, 1f) : OverlayLayout.DefaultTopFraction;
        Opacity = float.IsFinite(Opacity) ? Math.Clamp(Opacity, 0f, 1f) : 0.8f;
        AlarmLeadMinutes = Math.Clamp(AlarmLeadMinutes, 1, 60);
        if (!Enum.IsDefined(AlarmIndigo)) AlarmIndigo = AlarmFilter.All;
        if (!Enum.IsDefined(AlarmRuby)) AlarmRuby = AlarmFilter.All;
        AlarmRoutes ??= [];
        AlarmSoundEffect = Math.Clamp(AlarmSoundEffect, 1, 16);
    }
}
