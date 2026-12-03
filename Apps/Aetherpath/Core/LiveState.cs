using System;
using System.Collections.Generic;

using Dalamud.Game.Inventory;

using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace KosHome.Apps.Aetherpath.Core;

/// <summary>
/// The few live values the planner needs besides the teleport list: gil, aetheryte tickets, the map flag and where
/// you stand. Every read is read-only - Dalamud's inventory and object services, plus one field of the map agent -
/// and any failure reads as "unknown", never as a crash.
/// </summary>
public static class LiveState
{
    /// <summary>Gil (item 1) in the Currency container.</summary>
    public const uint GilItemId = 1;

    /// <summary>Aetheryte Ticket, item 7569 (checked against the installed client's Item sheet).</summary>
    public const uint AetheryteTicketItemId = 7569;

    private static readonly GameInventoryType[] Bags =
    {
        GameInventoryType.Inventory1,
        GameInventoryType.Inventory2,
        GameInventoryType.Inventory3,
        GameInventoryType.Inventory4,
    };

    public static uint? Gil()
    {
        try
        {
            if (!Plugin.PlayerState.IsLoaded)
                return null;

            foreach (var item in Plugin.GameInventory.GetInventoryItems(GameInventoryType.Currency))
            {
                if (item.ItemId == GilItemId)
                    return (uint)Math.Max(0, item.Quantity);
            }

            return 0;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Aetherpath] could not read gil.");
            return null;
        }
    }

    /// <summary>Aetheryte tickets in the four main bags; null when the bags can't be read.</summary>
    public static int? Tickets()
    {
        try
        {
            if (!Plugin.PlayerState.IsLoaded)
                return null;

            var count = 0;
            foreach (var bag in Bags)
            {
                foreach (var item in Plugin.GameInventory.GetInventoryItems(bag))
                {
                    if (item.ItemId == AetheryteTicketItemId)
                        count += item.Quantity;
                }
            }

            return count;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Aetherpath] could not count aetheryte tickets.");
            return null;
        }
    }

    /// <summary>
    /// The map flag, if one is set: its territory, map and world X/Z (AgentMap.FlagMapMarker stores the world
    /// position; see FFXIVClientStructs' SetFlagMapMarker(Vector3)). Read-only.
    /// </summary>
    public static unsafe (uint TerritoryId, uint MapId, Pos Position)? Flag()
    {
        try
        {
            var agent = AgentMap.Instance();
            if (agent == null || agent->FlagMarkerCount == 0)
                return null;

            var flag = agent->FlagMapMarkers[0];
            if (flag.TerritoryId == 0 || !float.IsFinite(flag.XFloat) || !float.IsFinite(flag.YFloat))
                return null;

            return (flag.TerritoryId, flag.MapId, new Pos(flag.XFloat, flag.YFloat));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Aetherpath] could not read the map flag.");
            return null;
        }
    }

    /// <summary>
    /// Your status effects that discount teleport fees (Status sheet ParamEffect 15: the FC's Reduced Rates, Priority
    /// Aetheryte Pass). Empty when there are none; null when no character is loaded. Read-only.
    /// </summary>
    public static List<FeeDiscount>? FeeDiscounts()
    {
        try
        {
            if (Plugin.ObjectTable.LocalPlayer is not { } me)
                return null;

            var found = new List<FeeDiscount>();
            foreach (var status in me.StatusList)
            {
                if (status == null || status.StatusId == 0)
                    continue;
                if (status.GameData.ValueNullable is not { } row || row.ParamEffect != TeleportFee.DiscountParamEffect)
                    continue;

                // The client reads Param as a signed 16-bit number.
                found.Add(new FeeDiscount(status.StatusId, row.Name.ToString(), (short)status.Param, row.IsFcBuff, status.RemainingTime));
            }

            return found;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Aetherpath] could not read teleport discounts from status effects.");
            return null;
        }
    }

    public static Pos? PlayerPosition()
    {
        try
        {
            return Plugin.ObjectTable.LocalPlayer is { } me ? new Pos(me.Position.X, me.Position.Z) : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Aetherpath] could not read the player position.");
            return null;
        }
    }
}
