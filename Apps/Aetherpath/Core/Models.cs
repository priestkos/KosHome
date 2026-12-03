using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.Aetherpath.Core;

/// <summary>Static sheet data for one aetheryte the player could conceivably use.</summary>
public sealed class AetheryteInfo
{
    public uint Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string TerritoryName { get; init; } = string.Empty;
    public string ZoneName { get; init; } = string.Empty;
    public string RegionName { get; init; } = string.Empty;
    public uint TerritoryId { get; init; }
    public bool IsCityAetheryte { get; init; }
    public int AetherstreamX { get; init; }
    public int AetherstreamY { get; init; }
    public bool IsAetheryte { get; init; }
    public bool Invisible { get; init; }

    /// <summary>Aethernet network id (0 = none); shards and the city aetheryte on one network share it.</summary>
    public byte AethernetGroup { get; init; }

    /// <summary>"Limsa Lominsa Lower Decks (La Noscea)" style label.</summary>
    public string Label => this.ZoneName.Length > 0 && this.ZoneName != this.TerritoryName
        ? $"{this.Name} ({this.ZoneName})"
        : this.Name;

    public override string ToString() => this.Label;
}

/// <summary>A zone (territory) that has at least one aetheryte, used for zone-level destinations.</summary>
public sealed class ZoneInfo
{
    public uint TerritoryId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string RegionName { get; init; } = string.Empty;
    public List<uint> AetheryteIds { get; } = new();

    /// <summary>False for a city district with only aethernet shards (e.g. Limsa Lominsa Upper Decks).</summary>
    public bool HasAetheryte { get; set; } = true;

    public string Label => this.RegionName.Length > 0 ? $"{this.Name} ({this.RegionName})" : this.Name;

    public override string ToString() => this.Label;
}

/// <summary>A single way to get to the destination, priced.</summary>
public sealed class TravelOption
{
    public TravelMode Mode { get; init; }

    /// <summary>Gil you pay for this route as configured.</summary>
    public uint GilCost { get; set; }

    /// <summary>False when the number is an estimate (favored inverse, or an unknown full price).</summary>
    public bool CostIsExact { get; set; }

    /// <summary>What this destination costs you with no perks at all - the number the savings are against.</summary>
    public long? BaselineCost { get; set; }

    /// <summary>What you click in the game's Teleport window. Aetherpath never clicks it for you.</summary>
    public string SelectionLabel { get; set; } = string.Empty;

    public uint? SelectionAetheryteId { get; set; }

    public List<string> Steps { get; } = new();

    public string Requirement { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public bool Feasible { get; set; } = true;

    /// <summary>True for legs that are only part of a journey (Return, then travel on).</summary>
    public bool IsPartialLeg { get; set; }

    /// <summary>
    /// True for "make this your free / favored destination" rows. You register those at the
    /// aetheryte itself, so they price later trips, not the one you are planning; they are listed
    /// after the real routes and never marked cheapest.
    /// </summary>
    public bool IsAdvice { get; set; }

    public bool ConsumesTicket { get; set; }

    public long Savings => Math.Max(0, (this.BaselineCost ?? this.GilCost) - this.GilCost);

    /// <summary>A route you can take right now for this trip.</summary>
    public bool IsRouteNow => this.Feasible && !this.IsPartialLeg && !this.IsAdvice;

    public string ModeLabel => this.Mode switch
    {
        TravelMode.Direct => "Direct teleport",
        TravelMode.FreeSlot => "Make it your free destination",
        TravelMode.FavoredSlot => "Make it a favored destination",
        TravelMode.Ticket => "Aetheryte ticket",
        TravelMode.Return => "Return (home point)",
        TravelMode.EstateTeleport => "Estate teleport",
        TravelMode.WalkIn => "Teleport next door + walk",
        TravelMode.AlreadyHere => "You're already here",
        _ => this.Mode.ToString(),
    };
}

public enum TravelMode
{
    Direct,
    FreeSlot,
    FavoredSlot,
    Ticket,
    Return,
    EstateTeleport,
    WalkIn,
    AlreadyHere,
}

/// <summary>What the user is trying to reach.</summary>
public sealed class PlanRequest
{
    /// <summary>Set when a specific aetheryte was picked.</summary>
    public uint? AetheryteId { get; init; }

    /// <summary>Set when a zone was picked.</summary>
    public uint? TerritoryId { get; init; }

    public string Label { get; init; } = string.Empty;

    /// <summary>Territory the player is standing in (0 = unknown).</summary>
    public uint CurrentTerritoryId { get; init; }
}