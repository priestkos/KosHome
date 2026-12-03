using System;
using System.Collections.Generic;
using System.Linq;

namespace KosHome.Apps.Aetherpath.Core;

/// <summary>
/// Turns "I want to get to X" into a ranked list of priced ways to do it, using the live prices
/// the game hands us plus your slot configuration. It never teleports anything.
/// </summary>
public sealed class RoutePlanner
{
    public List<TravelOption> Plan(Configuration config, CostModel model, SlotState slots, PlanRequest request)
    {
        var options = new List<TravelOption>();
        if (!model.HasLiveData)
            return options;

        var targets = this.ResolveTargets(model, request);
        var destinationTerritory = request.TerritoryId ?? targets.FirstOrDefault()?.TerritoryId ?? 0;

        // Where the trip ends: the map flag, the picked aetheryte, or (for a zone) anywhere inside it.
        var goal = request.FlagPosition
                   ?? (request.AetheryteId is { } picked ? Plugin.GameData.PositionOf(picked) : null);
        var trip = new Trip(destinationTerritory, goal);

        // Standing in the destination zone already: no teleport needed at all.
        if (request.CurrentTerritoryId != 0 && request.CurrentTerritoryId == destinationTerritory)
        {
            var here = new TravelOption
            {
                Mode = TravelMode.AlreadyHere,
                GilCost = 0,
                CostIsExact = true,
                SelectionLabel = request.Label,
                Requirement = "no teleport needed",
            };
            here.Steps.Add($"You're already in {Plugin.GameData.TerritoryName(destinationTerritory)}: walk, mount up or take the aethernet.");
            SetTime(here, 0, 0, trip.Walk(destinationTerritory, request.PlayerPosition));
            options.Add(here);
        }

        if (targets.Count == 0)
            return options;

        // A zone with several aetherytes would otherwise flood the list with four payment rows each:
        // keep the payment-mode rows for the cheapest couple (the closest couple, for a map flag) and
        // price the rest as plain teleports.
        var paymentTargets = (request.FlagPosition is { } flag
                ? targets.OrderBy(t => Plugin.GameData.PositionOf(t.AetheryteId)?.DistanceTo(flag) ?? double.MaxValue)
                : targets.OrderBy(t => t.BaseCost ?? t.LiveCost))
            .Take(2)
            .Select(t => t.AetheryteId)
            .ToHashSet();

        var unknownEstimate = model.UnknownEstimate;

        foreach (var target in targets)
        {
            var (cost, exact, baseline) = PriceFor(target, slots, unknownEstimate);
            // No base = the live free destination; off that slot use PriceFor's estimate, not its live 0.
            var fullPrice = baseline ?? cost;
            var isPaymentTarget = paymentTargets.Contains(target.AetheryteId);
            var fromTarget = trip.Walk(target.TerritoryId, Plugin.GameData.PositionOf(target.AetheryteId));

            if (config.ConsiderDirect)
            {
                var direct = new TravelOption
                {
                    Mode = TravelMode.Direct,
                    GilCost = cost,
                    CostIsExact = exact,
                    BaselineCost = fullPrice,
                    SelectionLabel = target.Label,
                    SelectionAetheryteId = target.AetheryteId,
                    Requirement = slots.IsFree(target.AetheryteId)
                        ? "your free destination"
                        : slots.IsFavored(target.AetheryteId)
                            ? "one of your favored destinations"
                            : "nothing extra",
                };
                direct.WithoutDiscountCost = model.WithoutDiscount(target, slots);
                direct.Steps.Add($"Open Teleport and pick {target.Label}.");
                if (target.IsFreeAetheryte)
                    direct.Steps.Add("This is your free destination, so the fee is already 0.");
                AddWalkStep(direct, fromTarget, trip, request);
                SetTime(direct, TravelTime.CastSeconds, 1, fromTarget);
                options.Add(direct);
            }

            // Already free / favored: the direct row above already carries that price, so a second
            // row would only repeat it.
            if (config.ConsiderFreeSlot && isPaymentTarget && !slots.IsFree(target.AetheryteId))
                options.Add(BuildFreeSlotOption(target, slots, model, fullPrice, cost));

            if (config.ConsiderFavoredSlots && isPaymentTarget && !slots.IsFavored(target.AetheryteId) && !slots.IsFree(target.AetheryteId))
                options.Add(BuildFavoredOption(target, slots, model, fullPrice, cost));

            if (config.ConsiderTickets && isPaymentTarget)
            {
                var ticket = BuildTicketOption(target, request, fullPrice);
                AddWalkStep(ticket, fromTarget, trip, request);
                SetTime(ticket, TravelTime.CastSeconds, 1, fromTarget);
                options.Add(ticket);
            }

            if (config.ConsiderReturn && isPaymentTarget && slots.HomePointId is { } home)
            {
                // Two targets in one zone can land on the same onward aetheryte; list each journey once.
                foreach (var ret in BuildReturnOptions(target, home, fullPrice, trip, model, slots, request))
                {
                    if (!options.Any(o => o.Mode == TravelMode.Return && o.SelectionAetheryteId == ret.SelectionAetheryteId && o.GilCost == ret.GilCost))
                        options.Add(ret);
                }
            }

            if (config.ConsiderEstates)
                options.AddRange(this.BuildEstateOptions(target, slots, model, unknownEstimate, trip));

            if (config.ConsiderMultiLeg)
                options.AddRange(this.BuildWalkInOptions(target, slots, model, fullPrice, cost, unknownEstimate, trip, request));
        }

        SlotLogic.MarkUnaffordable(options, request.Gil);
        return SlotLogic.Rank(options, config.HideTravelAbove999, config.MaxRoutesShown);
    }

    /// <summary>Where the trip ends, and how to measure the walk there from wherever a route lands you.</summary>
    private readonly record struct Trip(uint Territory, Pos? Goal)
    {
        public (double? Yalms, int ExtraLoads) Walk(uint fromTerritory, Pos? start)
            => Plugin.GameData.Walk(fromTerritory, start, this.Territory, this.Goal);
    }

    /// <summary>Casts and loading screens of the route itself, plus the walk (and its own loading screens).</summary>
    private static void SetTime(TravelOption option, int castSeconds, int loads, (double? Yalms, int ExtraLoads) walk)
    {
        option.CastSeconds = castSeconds;
        option.LoadScreens = loads + walk.ExtraLoads;
        option.WalkYalms = walk.Yalms;
    }

    private static void AddWalkStep(TravelOption option, (double? Yalms, int ExtraLoads) walk, Trip trip, PlanRequest request)
    {
        if (walk.Yalms is not { } yalms || yalms < 1)
            return;
        var to = request.FlagPosition != null ? "the flag" : request.Label;
        option.Steps.Add($"Then about {yalms:N0} yalms (straight line) to {to}: ~{TravelTime.Format(TravelTime.WalkSeconds(yalms))} on foot.");
    }

    /// <summary>Everything the destination could mean: one aetheryte, or every aetheryte in a zone.</summary>
    private List<CostModel.Entry> ResolveTargets(CostModel model, PlanRequest request)
    {
        if (request.AetheryteId is { } id)
        {
            var entry = model.Get(id);
            return entry == null ? new List<CostModel.Entry>() : new List<CostModel.Entry> { entry };
        }

        if (request.TerritoryId is not { } territoryId)
            return new List<CostModel.Entry>();

        var inZone = model.Entries
            .Where(e => e.TerritoryId == territoryId && !e.IsEstate)
            .ToList();

        if (inZone.Count > 0)
            return inZone;

        // No attuned aetheryte of its own: teleport to one a zone exit away (or on the same
        // aethernet network, for city districts) and walk in.
        var ids = Plugin.GameData.WalkInCandidates(territoryId);

        return model.Entries
            .Where(e => ids.Contains(e.AetheryteId) && !e.IsEstate)
            .OrderBy(e => e.BaseCost ?? long.MaxValue)
            .ToList();
    }

    private static TravelOption BuildFreeSlotOption(CostModel.Entry target, SlotState slots, CostModel model, long fullPrice, uint thisTrip)
    {
        var currentFree = slots.FreeDestinationId is { } current && current != 0 ? model.Get(current) : null;

        var option = new TravelOption
        {
            Mode = TravelMode.FreeSlot,
            GilCost = 0,
            CostIsExact = true,
            HasTime = false,
            BaselineCost = fullPrice,
            SelectionLabel = target.Label,
            SelectionAetheryteId = target.AetheryteId,
            IsAdvice = true,
            Requirement = "set it at that aetheryte; later trips 0 gil",
        };

        option.Steps.Add($"At the {target.Name} aetheryte, register it as your free destination. Trips there after that cost 0 gil.");
        option.Steps.Add($"This trip still costs what getting there costs ({thisTrip:N0} gil by direct teleport).");
        if (currentFree != null)
        {
            // The free holder's live fee is 0 and its base unknown; never print that 0 as its full price.
            option.Note = currentFree.BaseCost is { } holderBase
                ? $"Your free destination is {currentFree.Label} now; trips there would go back to {holderBase:N0} gil."
                : $"Your free destination is {currentFree.Label} now; trips there would go back to full price.";
        }
        else
        {
            option.Note = "No free destination detected. You need a one-time password on your account for one; if you have it, pick it in Aetherpath's settings.";
        }

        return option;
    }

    private static TravelOption BuildFavoredOption(CostModel.Entry target, SlotState slots, CostModel model, long fullPrice, uint thisTrip)
    {
        var projected = target.FavoredCost is { } exactFavored ? (uint)exactFavored : SlotLogic.ApplyFavoured(fullPrice);

        var option = new TravelOption
        {
            Mode = TravelMode.FavoredSlot,
            GilCost = projected,
            CostIsExact = target.FavoredCost != null,
            HasTime = false,
            BaselineCost = fullPrice,
            SelectionLabel = target.Label,
            SelectionAetheryteId = target.AetheryteId,
            IsAdvice = true,
            Requirement = slots.FreeFavoredSlots > 0
                ? $"set it at that aetheryte ({slots.FreeFavoredSlots} favored left)"
                : "set it at that aetheryte, replacing a favored destination",
        };

        option.Steps.Add($"At the {target.Name} aetheryte, register it as a favored destination. Trips there after that cost {(option.CostIsExact ? string.Empty : "about ")}{projected:N0} gil (half price).");
        option.Steps.Add($"This trip still costs what getting there costs ({thisTrip:N0} gil by direct teleport).");

        if (slots.FreeFavoredSlots == 0)
        {
            var holders = slots.Favored
                .Where(id => id != 0)
                .Select(id => model.Get(id))
                .Where(e => e != null)
                .Select(e => $"{e!.Label} ({(e.BaseCost ?? e.LiveCost):N0} gil full price)")
                .ToList();
            if (holders.Count > 0)
                option.Note = $"Your favored destinations are {string.Join(", ", holders)}.";
        }

        return option;
    }

    private static TravelOption BuildTicketOption(CostModel.Entry target, PlanRequest request, long fullPrice)
    {
        var hasTickets = request.Tickets > 0;

        var option = new TravelOption
        {
            Mode = TravelMode.Ticket,
            GilCost = 0,
            CostIsExact = true,
            BaselineCost = fullPrice,
            SelectionLabel = target.Label,
            SelectionAetheryteId = target.AetheryteId,
            Feasible = hasTickets,
            ConsumesTicket = true,
            Requirement = hasTickets
                ? $"uses 1 of your {request.Tickets} ticket(s)"
                : request.TicketsFromBags ? "no aetheryte tickets in your bags" : "no tickets entered",
        };

        option.Steps.Add($"Teleport to {target.Label} and pay with an aetheryte ticket instead of gil (the Teleport window's settings cog decides when the game uses one).");
        option.Note = request.TicketsFromBags
            ? "Ticket count read from your bags."
            : hasTickets
                ? "The ticket count is the number you typed into Aetherpath's settings."
                : "Type how many aetheryte tickets you carry into Aetherpath's settings, or let it count them in your bags.";

        return option;
    }

    private static IEnumerable<TravelOption> BuildReturnOptions(CostModel.Entry target, uint homeId, long fullPrice, Trip trip, CostModel model, SlotState slots, PlanRequest request)
    {
        var home = Plugin.GameData.Get(homeId);
        var homeLabel = home?.Name ?? $"aetheryte {homeId}";
        var fromHome = home != null ? trip.Walk(home.TerritoryId, Plugin.GameData.PositionOf(homeId)) : (null, 0);
        var returnLeg = new TravelLeg($"Return to {homeLabel}", 0, true);

        if (homeId == target.AetheryteId)
        {
            var same = new TravelOption
            {
                Mode = TravelMode.Return,
                GilCost = 0,
                CostIsExact = true,
                BaselineCost = fullPrice,
                SelectionLabel = target.Label,
                SelectionAetheryteId = target.AetheryteId,
                Requirement = "Return off cooldown",
            };
            same.Steps.Add($"Return to {homeLabel}: no gil.");
            AddWalkStep(same, fromHome, trip, request);
            same.Note = "Return has a 15 minute recast and ignores distance.";
            SetTime(same, TravelTime.CastSeconds, 1, fromHome);
            yield return same;
            yield break;
        }

        // Home is in the same zone, the next zone over, or on the same aethernet: Return, then walk.
        if (home != null && Plugin.GameData.WalkLinked(home.TerritoryId, target.TerritoryId))
        {
            var sameZone = home.TerritoryId == target.TerritoryId;
            var walk = new TravelOption
            {
                Mode = TravelMode.Return,
                GilCost = 0,
                CostIsExact = true,
                BaselineCost = fullPrice,
                SelectionLabel = target.Label,
                SelectionAetheryteId = target.AetheryteId,
                Requirement = "Return off cooldown, then a walk",
            };
            walk.Steps.Add($"Return to {homeLabel} (no gil), then walk or take the aethernet to {target.Label}.");
            AddWalkStep(walk, fromHome, trip, request);
            walk.Note = sameZone
                ? "Your home point is in the same zone: no gil, just the recast and the walk."
                : "Your home point is one zone exit (or one aethernet hop) away: no gil, just the recast and the walk.";
            SetTime(walk, TravelTime.CastSeconds, 1, fromHome);
            yield return walk;
            yield break;
        }

        // Otherwise: Return, then teleport on from the home point. Teleport fees depend on where you stand, so the
        // live list (priced from here) can't say what that second teleport costs; the fee formula can. Land on the
        // target itself or on an aetheryte next to it, whichever is cheaper from home (then quicker).
        var onward = home == null
            ? default
            : new[] { target.AetheryteId }
                .Concat(Plugin.GameData.WalkNeighbours(target.AetheryteId))
                .Distinct()
                .Select(id => model.Get(id))
                .Where(e => e != null && !e.IsEstate && e.TerritoryId != home.TerritoryId)
                .Select(e => (Landing: e!, Price: model.PriceFrom(home.TerritoryId, e!, slots), Walk: trip.Walk(e!.TerritoryId, Plugin.GameData.PositionOf(e.AetheryteId))))
                .Where(x => x.Price != null)
                .OrderBy(x => x.Price!.Value.Cost)
                .ThenBy(x => x.Walk.Yalms ?? double.MaxValue)
                .FirstOrDefault();

        if (home != null && onward.Landing is { } landing && onward.Price is { } price)
        {
            var homeZone = Plugin.GameData.TerritoryName(home.TerritoryId);
            var option = new TravelOption
            {
                Mode = TravelMode.Return,
                GilCost = price.Cost,
                CostIsExact = price.Exact,
                BaselineCost = fullPrice,
                SelectionLabel = landing.Label,
                SelectionAetheryteId = landing.AetheryteId,
                WithoutDiscountCost = price.WithoutDiscount,
                Requirement = $"Return off cooldown, then a {(price.Exact ? string.Empty : "~")}{price.Cost:N0} gil teleport from {homeZone}",
            };

            var about = price.Exact ? string.Empty : "about ";
            option.Legs.Add(returnLeg);
            option.Legs.Add(new TravelLeg($"Teleport to {landing.Label}", price.Cost, price.Exact));
            option.Steps.Add($"1. Return to {homeLabel}: no gil, 5 s cast.");
            option.Steps.Add($"2. From there, teleport to {landing.Label}: {about}{price.Cost:N0} gil{(slots.IsFree(landing.AetheryteId) ? " (your free destination)" : slots.IsFavored(landing.AetheryteId) ? " (favored, half price)" : string.Empty)}. From here it would be {(landing.LiveCost == 0 ? "free" : $"{landing.LiveCost:N0} gil")}.");
            if (onward.Walk.Yalms is { } yalms && yalms >= 1)
            {
                option.Legs.Add(new TravelLeg($"Walk ~{yalms:N0} yalms", 0, true));
                option.Steps.Add($"3. Then about {yalms:N0} yalms (straight line) to {(request.FlagPosition != null ? "the flag" : request.Label)}: ~{TravelTime.Format(TravelTime.WalkSeconds(yalms))} on foot.");
            }

            option.Note = price.Exact
                ? $"The second teleport is priced from {homeZone} with the game's fee formula, which matched every price in your Teleport window here. Return has a 15 minute recast."
                : $"Estimate: the second teleport is priced from {homeZone} with the game's fee formula, which could not be checked against your Teleport window here. Return has a 15 minute recast.";
            SetTime(option, 2 * TravelTime.CastSeconds, 2, onward.Walk);
            yield return option;
            yield break;
        }

        // No fee formula to price the onward leg with: Return is only the first leg.
        var partial = new TravelOption
        {
            Mode = TravelMode.Return,
            GilCost = 0,
            CostIsExact = true,
            BaselineCost = fullPrice,
            SelectionLabel = target.Label,
            SelectionAetheryteId = target.AetheryteId,
            IsPartialLeg = true,
            Requirement = "Return off cooldown",
        };
        partial.Legs.Add(returnLeg);
        partial.Steps.Add($"Return to {homeLabel} for free, then teleport onward to {target.Label}.");
        partial.Note = "Only the first leg is priced: the game's fee sheets could not be read, and teleport fees depend on where you are standing.";
        SetTime(partial, TravelTime.CastSeconds, 1, (null, 0));
        yield return partial;
    }

    private IEnumerable<TravelOption> BuildEstateOptions(CostModel.Entry target, SlotState slots, CostModel model, uint unknownEstimate, Trip trip)
    {
        var candidates = model.Entries
            .Where(e => e.IsEstate && !e.IsFreeAetheryte && e.AetheryteId != target.AetheryteId)
            .Where(e => Plugin.GameData.WalkLinked(e.TerritoryId, target.TerritoryId))
            .ToList();

        foreach (var estate in candidates)
        {
            var (cost, exact, baseline) = PriceFor(estate, slots, unknownEstimate);
            var option = new TravelOption
            {
                Mode = TravelMode.EstateTeleport,
                GilCost = cost,
                CostIsExact = exact,
                BaselineCost = baseline ?? estate.LiveCost,
                SelectionLabel = estate.Label,
                SelectionAetheryteId = estate.AetheryteId,
                Requirement = estate.IsApartment ? "apartment teleport, then a walk" : "estate teleport, then a walk",
            };
            option.Steps.Add($"Teleport to {estate.Label}, then walk to {target.Label}.");
            option.Note = "Estate teleports are discounted (half for your own house, a quarter for a free company house, per the wikis); the price shown is the game's own. Where the house stands is not in the data Aetherpath reads, so the walk is not timed.";
            SetTime(option, TravelTime.CastSeconds, 1, trip.Walk(estate.TerritoryId, null));
            yield return option;
        }
    }

    private IEnumerable<TravelOption> BuildWalkInOptions(CostModel.Entry target, SlotState slots, CostModel model, long fullPrice, uint directCost, uint unknownEstimate, Trip trip, PlanRequest request)
    {
        foreach (var neighbourId in Plugin.GameData.WalkNeighbours(target.AetheryteId))
        {
            var neighbour = model.Get(neighbourId);
            if (neighbour == null || neighbour.IsEstate)
                continue;

            // Only worth listing when it beats teleporting straight there (free / favored included).
            var (cost, exact, _) = PriceFor(neighbour, slots, unknownEstimate);
            if (cost >= directCost)
                continue;

            var sameZone = neighbour.TerritoryId == target.TerritoryId;
            var option = new TravelOption
            {
                Mode = TravelMode.WalkIn,
                GilCost = cost,
                CostIsExact = exact,
                BaselineCost = fullPrice,
                SelectionLabel = neighbour.Label,
                SelectionAetheryteId = neighbour.AetheryteId,
                Requirement = sameZone ? "then walk across the zone" : "then walk into the next zone",
            };
            option.WithoutDiscountCost = model.WithoutDiscount(neighbour, slots);
            option.Steps.Add($"Teleport to {neighbour.Label} ({cost:N0} gil), then walk or take the aethernet to {(request.FlagPosition != null ? "the flag" : target.Label)}.");
            var walk = trip.Walk(neighbour.TerritoryId, Plugin.GameData.PositionOf(neighbour.AetheryteId));
            AddWalkStep(option, walk, trip, request);
            option.Note = sameZone
                ? "Same zone: the walk costs no gil, only time."
                : "Next zone over (a zone exit or the aethernet links them): the walk costs no gil, only time.";
            SetTime(option, TravelTime.CastSeconds, 1, walk);
            yield return option;
        }
    }

    /// <summary>Price a destination under a given slot configuration.</summary>
    public static (uint Cost, bool Exact, long? Baseline) PriceFor(CostModel.Entry entry, SlotState slots, uint unknownEstimate)
        => SlotLogic.PriceFor(
            entry.LiveCost,
            entry.BaseCost,
            slots.IsLive,
            slots.IsFree(entry.AetheryteId),
            slots.IsFavored(entry.AetheryteId),
            entry.BaseIsExact,
            unknownEstimate,
            entry.FavoredCost);
}

/// <summary>What one destination is worth as your free or a favored destination.</summary>
public sealed class SlotCandidate
{
    public uint AetheryteId { get; init; }
    public string Label { get; init; } = string.Empty;
    public long BaseCost { get; init; }
    public bool IsFree { get; init; }
    public bool IsFavored { get; init; }

    /// <summary>Exact favored price when the fee formula checked out; otherwise half the full price.</summary>
    public long FavoredCost { get; init; }

    public long FreeSaving => this.BaseCost;
    public long FavoredSaving => this.BaseCost - this.FavoredCost;
}

/// <summary>Where your free and favored destinations save the most, for one destination.</summary>
public sealed class SlotAdvice
{
    public List<string> Lines { get; } = new();
    public List<SlotCandidate> BestFreeHolders { get; } = new();
    public List<SlotCandidate> BestFavoredHolders { get; } = new();
    public string Headline { get; set; } = string.Empty;
}

public static class SlotOptimizer
{
    public static SlotAdvice Analyse(CostModel model, SlotState slots, Configuration config, PlanRequest? request)
    {
        var advice = new SlotAdvice();

        var priced = model.Entries
            .Where(e => !e.IsEstate && e.BaseCost is > 0)
            .Select(e => new SlotCandidate
            {
                AetheryteId = e.AetheryteId,
                Label = e.Label,
                BaseCost = e.BaseCost!.Value,
                FavoredCost = e.FavoredCost ?? SlotLogic.ApplyFavoured(e.BaseCost!.Value),
                IsFree = slots.IsFree(e.AetheryteId),
                IsFavored = slots.IsFavored(e.AetheryteId),
            })
            .ToList();

        advice.BestFreeHolders.AddRange(priced.OrderByDescending(c => c.FreeSaving).Take(5));

        // Favoring the destination that is already free would be wasted.
        advice.BestFavoredHolders.AddRange(priced
            .Where(c => !c.IsFree)
            .OrderByDescending(c => c.FavoredSaving)
            .Take(5));

        if (priced.Count == 0)
        {
            advice.Headline = "No priced destinations yet - log in and attune to a few aetherytes.";
            return advice;
        }

        var currentFree = slots.FreeDestinationId is { } f ? model.Get(f) : null;
        advice.Lines.Add(currentFree != null
            ? $"Free destination: {currentFree.Label} (0 gil trips there)."
            : "Free destination: none detected (it needs a one-time password; pick it in settings if you have one).");
        advice.Lines.Add(slots.Favored.Any(id => id != 0)
            ? $"Favored destinations: {string.Join(", ", slots.Favored.Where(id => id != 0).Select(id => model.Get(id)?.Label ?? $"#{id}"))}."
            : "Favored destinations: none registered.");

        var target = request?.AetheryteId is { } tid ? model.Get(tid) : null;
        if (target != null)
        {
            if (target.BaseCost == null)
            {
                advice.Headline = $"{target.Label} is your free destination, so its full price is not shown - the trip is already 0 gil.";
                return advice;
            }

            var baseCost = target.BaseCost.Value;
            var favoredCost = target.FavoredCost ?? SlotLogic.ApplyFavoured(baseCost);
            var about = target.FavoredCost != null ? string.Empty : "about ";

            if (slots.IsFree(target.AetheryteId))
            {
                advice.Headline = $"{target.Label} is already your free destination: 0 gil. Best possible.";
            }
            else
            {
                var displaced = currentFree != null && currentFree.AetheryteId != target.AetheryteId
                    ? currentFree.BaseCost is { } freeBase
                        ? $" {currentFree.Label} would go back to {freeBase:N0} gil a trip."
                        : $" {currentFree.Label} would go back to its full price."
                    : string.Empty;
                advice.Headline = $"Make {target.Label} your free destination (at its aetheryte): later trips 0 gil instead of {baseCost:N0}.{displaced}";
            }

            if (slots.IsFavored(target.AetheryteId))
            {
                advice.Lines.Add($"{target.Label} is already favored at {target.LiveCost:N0} gil.");
            }
            else
            {
                advice.Lines.Add(slots.FreeFavoredSlots > 0
                    ? $"As a favored destination, {target.Label} would cost {about}{favoredCost:N0} gil a trip (saves {baseCost - favoredCost:N0}); you have {slots.FreeFavoredSlots} favored left."
                    : $"As a favored destination, {target.Label} would cost {about}{favoredCost:N0} gil a trip (saves {baseCost - favoredCost:N0}), but all your favored destinations are in use.");
            }

            var betterFree = advice.BestFreeHolders.FirstOrDefault();
            if (betterFree != null && betterFree.AetheryteId != target.AetheryteId && betterFree.FreeSaving > baseCost)
                advice.Lines.Add($"Note: {betterFree.Label} saves more as your free destination ({betterFree.FreeSaving:N0} gil a trip vs {baseCost:N0}).");
        }
        else
        {
            var top = advice.BestFreeHolders.FirstOrDefault();
            advice.Headline = top != null
                ? $"Your free destination saves the most on {top.Label} ({top.FreeSaving:N0} gil a trip)."
                : "Pick a destination to see how your slots should move.";
        }

        if (advice.BestFavoredHolders.Count > 0)
        {
            var names = string.Join(", ", advice.BestFavoredHolders.Take(3).Select(c => $"{c.Label} ({c.FavoredSaving:N0})"));
            advice.Lines.Add($"Best favored destinations right now (gil saved a trip): {names}.");
        }

        return advice;
    }
}