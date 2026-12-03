using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace KosHome.Apps.Calc14;

/// <summary>One saved history line: what was calculated and the result at full precision.</summary>
[Serializable]
public sealed class CalcHistoryEntry
{
    public string Expression { get; set; } = string.Empty;
    public double Value { get; set; }
}

/// <summary>Calc14's settings file (pluginConfigs/KosHome/Calc14.json). Not named Configuration: the host tests count
/// the apps that have one. Only preferences and the history list;
/// nothing here touches the game.</summary>
[Serializable]
public sealed class Calc14Config
{
    public int Version { get; set; } = 1;

    /// <summary>Whether the History panel is shown. Defaults to shown, as before the setting was saved.</summary>
    public bool ShowHistory { get; set; } = true;

    /// <summary>Newest first, at most <see cref="CalculatorHistory.Capacity"/> lines.</summary>
    // Replace, not Populate: Newtonsoft would otherwise append the saved lines onto the defaults on every load.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<CalcHistoryEntry> History { get; set; } = new();

    /// <summary>Repairs a hand-edited or half-written file: no null list, no null or non-finite lines, the cap kept.</summary>
    public void Normalize()
    {
        History ??= new List<CalcHistoryEntry>();
        History.RemoveAll(static e => e is null || e.Expression is null || !double.IsFinite(e.Value));
        if (History.Count > CalculatorHistory.Capacity)
            History.RemoveRange(CalculatorHistory.Capacity, History.Count - CalculatorHistory.Capacity);
    }
}
