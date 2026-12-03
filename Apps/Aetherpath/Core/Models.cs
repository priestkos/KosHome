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

    /// <summary>Each priced leg of a journey with more than one (Return, then teleport on), in order; empty otherwise.</summary>
    public List<TravelLeg> Legs { get; } = new();

    /// <summary>What this route would cost with no teleport discount (Reduced Rates) on; null when it's the same or not known.</summary>
    public uint? WithoutDiscountCost { get; set; }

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

    /// <summary>True when the gil cost is more than the gil you carry (the route is then not usable).</summary>
    public bool Unaffordable { get; set; }

    /// <summary>Cast time in seconds (5 for Teleport and Return, 0 when you're already there).</summary>
    public int CastSeconds { get; set; }

    /// <summary>Loading screens on the way (teleport, zone exit, aethernet ride).</summary>
    public int LoadScreens { get; set; }

    /// <summary>Straight-line yalms to walk after landing; null when game data can't tell.</summary>
    public double? WalkYalms { get; set; } = 0;

    /// <summary>False for advice rows: they price later trips, so a time for this one means nothing.</summary>
    public bool HasTime { get; set; } = true;

    /// <summary>Cast + walk in seconds, loading screens not counted; null when the walk is unknown.</summary>
    public int? Seconds => this.HasTime && this.WalkYalms is { } yalms
        ? this.CastSeconds + TravelTime.WalkSeconds(yalms)
        : null;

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

/// <summary>One leg of a journey: what you do, and the gil it costs (exact or an estimate).</summary>
public sealed record TravelLeg(string Text, uint Gil, bool Exact);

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

    /// <summary>Where the player stands in <see cref="CurrentTerritoryId"/>, when known.</summary>
    public Pos? PlayerPosition { get; init; }

    /// <summary>Set when the destination is the map flag: the flag's spot in <see cref="TerritoryId"/>.</summary>
    public Pos? FlagPosition { get; init; }

    /// <summary>Gil carried right now; null = unknown (no affordability check).</summary>
    public uint? Gil { get; init; }

    /// <summary>Aetheryte tickets carried (read from the bags, or typed in).</summary>
    public int Tickets { get; init; }

    /// <summary>True when <see cref="Tickets"/> was counted in the bags rather than typed in.</summary>
    public bool TicketsFromBags { get; init; }
}