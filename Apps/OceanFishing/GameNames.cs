using System.Collections.Generic;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Lumina.Excel.Sheets;

namespace KosHome.Apps.OceanFishing;

/// <summary>Names and icons from the game's own sheets, in the client's language, cached. Fish and bait are never
/// spelled in this app's code or data: the data file carries item ids only.</summary>
internal sealed class GameNames(IDataManager data)
{
    private readonly Dictionary<uint, (string Name, uint Icon)> items = [];
    private readonly Dictionary<uint, string> places = [];
    private readonly Dictionary<uint, string> routes = [];
    private readonly Dictionary<uint, string> missions = [];

    public string Item(uint id) => ItemRow(id).Name;

    public uint ItemIcon(uint id) => ItemRow(id).Icon;

    private (string Name, uint Icon) ItemRow(uint id)
    {
        if (items.TryGetValue(id, out var row))
            return row;
        row = data.GetExcelSheet<Item>().TryGetRow(id, out var item)
            ? (item.Name.ExtractText(), (uint)item.Icon)
            : ($"#{id}", 0u);
        items[id] = row;
        return row;
    }

    public string Place(uint id)
    {
        if (!places.TryGetValue(id, out var name))
            places[id] = name = data.GetExcelSheet<PlaceName>().TryGetRow(id, out var row) ? row.Name.ExtractText() : $"#{id}";
        return name;
    }

    /// <summary>IKDRoute.Name: the voyage's destination ("Rhotano Sea", "Thavnairian coast").</summary>
    public string Route(uint id, string fallback)
    {
        if (!routes.TryGetValue(id, out var name))
        {
            name = data.GetExcelSheet<IKDRoute>().TryGetRow(id, out var row) ? row.Name.ExtractText() : "";
            routes[id] = name = name.Length > 0 ? name : fallback;
        }

        return name;
    }

    /// <summary>IKDPlayerMissionCondition: the mission's objective text, e.g. "Catch sharks".</summary>
    public string Mission(uint id)
    {
        if (!missions.TryGetValue(id, out var text))
            missions[id] = text = data.GetExcelSheet<IKDPlayerMissionCondition>().TryGetRow(id, out var row) ? row.Unknown0.ExtractText() : $"Mission #{id}";
        return text;
    }
}
