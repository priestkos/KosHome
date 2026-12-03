using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using Newtonsoft.Json;

namespace KosHome.Apps.WorldClock14;

/// <summary>
/// Everything is a preference: which zones the window shows, the zone the typed time is read in,
/// and how the copied line is formatted. Nothing here is ever written back into the game.
/// </summary>
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Target zones, in the order they appear in the window and in the copied line.</summary>
    // Replace, not Populate: Newtonsoft would otherwise append saved zones onto the defaults on every load.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<TimeZoneEntry> Zones { get; set; } = Defaults.CreateZones();

    /// <summary>The zone a typed time is read as. Defaults to whatever Windows is set to.</summary>
    public TimeZoneEntry BaseZone { get; set; } = TimeZoneEntry.Local("Local");

    public FormatOptions Format { get; set; } = new();

    /// <summary>How a typed short date (07/10) is read. A settings file saved before this existed loads as Auto.</summary>
    public DateOrder DateOrder { get; set; } = DateOrder.Auto;

    /// <summary>Put the converted line on the clipboard when /tz is given a time as well as the window button.</summary>
    public bool CopyFromCommand { get; set; } = true;

    /// <summary>Print the converted line to /xllog when /tz is given a time.</summary>
    public bool LogFromCommand { get; set; } = true;

    /// <summary>A bare time that has already passed today means tomorrow. Off by default, so 20:00 stays today's.</summary>
    public bool NextOccurrence { get; set; }

    /// <summary>Show an Eorzea time (ET) row in the home widget. Off by default.</summary>
    public bool ShowEorzeaRow { get; set; }

    /// <summary>How typed text is read, from the settings above. A method, so it is not saved into the config file.</summary>
    public InputOptions Input() => new() { Order = DateOrder, NextOccurrence = NextOccurrence };

    public void Save() => AppConfig.Save(Plugin.PluginInterface, "WorldClock14", this);

    /// <summary>
    /// Repairs anything a hand-edited or half-written config could be missing, so the window can never
    /// be left with a null collection to draw from.
    /// </summary>
    public void Normalize()
    {
        if (Zones is null)
        {
            Zones = Defaults.CreateZones();
        }
        else
        {
            Zones.RemoveAll(static zone => zone is null);
            if (Zones.Count == 0) Zones = Defaults.CreateZones();
        }

        foreach (var zone in Zones)
        {
            zone.Label ??= string.Empty;
            zone.Id ??= string.Empty;
            if (zone.IsFixed)
                zone.FixedOffsetMinutes = ZoneResolver.ClampFixedOffset(zone.FixedOffsetMinutes);
        }

        // The standalone plugin's loader appended the saved zones to the seeded defaults, so old settings files carry
        // the list twice. An exact repeat shows the same row twice and adds nothing, so only the first is kept.
        var seen = new HashSet<(string, string, bool, int, bool, bool)>();
        Zones.RemoveAll(z => !seen.Add((z.Label, z.Id, z.IsFixed, z.FixedOffsetMinutes, z.IsLocal, z.Enabled)));

        BaseZone ??= TimeZoneEntry.Local("Local");
        BaseZone.Label ??= string.Empty;
        BaseZone.Id ??= string.Empty;
        // The old picker saved a system-local list entry as a base with no id (shown as "Label  ()").
        BaseChoice.Repair(BaseZone);
        if (BaseZone.IsFixed)
            BaseZone.FixedOffsetMinutes = ZoneResolver.ClampFixedOffset(BaseZone.FixedOffsetMinutes);

        Format ??= new FormatOptions();
        Format.Separator ??= " | ";
        Format.Prefix ??= string.Empty;
        Format.Suffix ??= string.Empty;
        Format.Copy = FormatOptions.NormalizeCopy(Format.Copy);
        Format.Discord = FormatOptions.NormalizeDiscord(Format.Discord);
        DateOrder = DateOrders.Normalize(DateOrder);
    }
}
