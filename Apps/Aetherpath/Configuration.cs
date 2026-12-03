using System;
using System.Collections.Generic;

using Dalamud.Configuration;

using Newtonsoft.Json;

namespace KosHome.Apps.Aetherpath;

/// <summary>
/// Everything here is a *preference*: which options Aetherpath considers, and the manual
/// override values for your travel slots. Nothing in this file is ever written back into
/// the game.
/// </summary>
[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // ---- slot source ------------------------------------------------------
    /// <summary>Read free destination + favored destinations from the game instead of the overrides below.</summary>
    public bool AutoReadSlots { get; set; } = true;

    /// <summary>What-if pick: your free destination (needs a one-time password in game; 0 = use the game's).</summary>
    public uint OverrideFreeDestination { get; set; }

    /// <summary>What-if picks: favored destinations (0 = use the game's). The fourth needs the Companion app unlock.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)] // else saved values append to the defaults on load
    public List<uint> OverrideFavored { get; set; } = new() { 0, 0, 0, 0 };

    /// <summary>What-if pick: home point for Return (0 = use the game's).</summary>
    public uint OverrideHomePoint { get; set; }

    // ---- travel options considered ---------------------------------------
    public bool ConsiderDirect { get; set; } = true;
    public bool ConsiderFreeSlot { get; set; } = true;
    public bool ConsiderFavoredSlots { get; set; } = true;
    public bool ConsiderReturn { get; set; } = true;
    public bool ConsiderTickets { get; set; } = true;
    public bool ConsiderEstates { get; set; } = true;
    public bool ConsiderMultiLeg { get; set; } = true;

    /// <summary>Count aetheryte tickets in your bags (read-only) instead of using the number below.</summary>
    public bool ReadTicketsFromBags { get; set; } = true;

    /// <summary>How many aetheryte tickets you're carrying, when reading the bags is off.</summary>
    public int AetheryteTickets { get; set; }

    /// <summary>Mark routes that cost more gil than you carry as not usable.</summary>
    public bool CheckGil { get; set; } = true;

    /// <summary>List zones with no attuned aetheryte (and shard-only city districts) that an attuned aetheryte is a zone exit or aethernet hop from.</summary>
    public bool IncludeWalkInDestinations { get; set; } = true;

    // ---- display ----------------------------------------------------------
    public bool ShowDiagnostics { get; set; }
    public bool CompactNumbers { get; set; } = true;
    public bool HideTravelAbove999 { get; set; }
    public int MaxRoutesShown { get; set; } = 8;

    /// <summary>Bumped by "Reset columns": a new table id makes ImGui forget the saved widths, order, hidden columns and sort.</summary>
    public int RouteTableLayout { get; set; }

    public void Save() => AppConfig.Save(Plugin.PluginInterface, "Aetherpath", this);
}