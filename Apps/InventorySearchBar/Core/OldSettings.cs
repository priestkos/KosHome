using Newtonsoft.Json.Linq;

namespace KosHome.Apps.InventorySearchBar.Core;

/// <summary>Reads the standalone InventorySearchBar plugin's pluginConfigs/InventorySearchBar/Settings.json into this
/// app's settings. The file is parsed as plain JSON by key (its "$type" names are ignored) and never written to.</summary>
public static class OldSettings
{
    public static string PathUnder(string pluginConfigsDir) =>
        Path.Combine(pluginConfigsDir, "InventorySearchBar", "Settings.json");

    /// <summary>Copies every value the old file has onto <paramref name="into"/>. Keys it lacks keep their defaults.</summary>
    /// <returns>How many settings were taken from the file.</returns>
    public static int Apply(string json, Configuration into)
    {
        var o = JObject.Parse(json);
        var n = 0;

        Bool(o, "AutoFocus", v => into.FocusOnOpen = v, ref n);
        Bool(o, "AutoClear", v => into.ClearOnClose = v, ref n);
        Bool(o, "HightlightTabs", v => into.LightTabs = v, ref n); // sic: the old key's spelling
        Bool(o, "KeybindOnly", v => into.HideUntilHotkey = v, ref n);
        Bool(o, "KeybindPassthrough", v => into.HotkeyReachesGame = v, ref n);
        if (o["Keybind"] is JObject key)
        {
            var combo = new KeyCombo { Key = 0, Ctrl = false };
            var parts = 0;
            Int(key, "Key", v => combo.Key = v, ref parts);
            Bool(key, "Ctrl", v => combo.Ctrl = v, ref parts);
            Bool(key, "Alt", v => combo.Alt = v, ref parts);
            Bool(key, "Shift", v => combo.Shift = v, ref parts);
            if (parts > 0)
            {
                into.Hotkey = combo;
                n++;
            }
        }

        Int(o, "SearchBarWidth", v => into.BarWidth = v, ref n);
        Colour(o, "SearchBarBackgroundColor", v => into.BarBackground = v, ref n);
        Colour(o, "SearchBarTextColor", v => into.BarText = v, ref n);

        Int(o, "NormalInventoryOffset", v => into.OffsetInventory = v, ref n);
        Int(o, "LargeInventoryOffset", v => into.OffsetInventoryLarge = v, ref n);
        Int(o, "LargestInventoryOffset", v => into.OffsetInventoryExpansion = v, ref n);
        Int(o, "ChocoboInventoryOffset", v => into.OffsetSaddlebag = v, ref n);
        Int(o, "RetainerInventoryOffset", v => into.OffsetRetainer = v, ref n);
        Int(o, "LargeRetainerInventoryOffset", v => into.OffsetRetainerLarge = v, ref n);
        Int(o, "ArmouryInventoryOffset", v => into.OffsetArmoury = v, ref n);

        // An empty term separator was legal there and meant "never split"; keep that meaning.
        Str(o, "SearchTermsSeparatorCharacter", v => into.TermSeparator = v, ref n);
        Str(o, "TagSeparatorCharacter", v => into.TagSeparator = v, ref n);

        Rule(o, "Name", into.NameFilter, ref n);
        Rule(o, "Type", into.TypeFilter, ref n);
        Rule(o, "Job", into.JobFilter, ref n);
        Rule(o, "Level", into.LevelFilter, ref n);
        Rule(o, "Tradable", into.TradableFilter, ref n);

        into.Normalize();
        return n;
    }

    private static void Rule(JObject o, string prefix, FilterRule rule, ref int n)
    {
        Bool(o, prefix + "FilterEnabled", v => rule.Enabled = v, ref n);
        Bool(o, prefix + "FilterRequireTag", v => rule.RequireTag = v, ref n);
        Str(o, prefix + "FilterTag", v => rule.Tag = v, ref n);
        Str(o, prefix + "FilterAbbreviatedTag", v => rule.ShortTag = v, ref n);
    }

    private static void Bool(JObject o, string key, Action<bool> set, ref int n)
    {
        if (o[key] is JValue { Type: JTokenType.Boolean } v)
        {
            set((bool)v);
            n++;
        }
    }

    private static void Int(JObject o, string key, Action<int> set, ref int n)
    {
        if (o[key] is JValue { Type: JTokenType.Integer } v)
        {
            set((int)v);
            n++;
        }
    }

    private static void Str(JObject o, string key, Action<string> set, ref int n)
    {
        if (o[key] is JValue { Type: JTokenType.String } v)
        {
            set((string)v!);
            n++;
        }
    }

    private static void Colour(JObject o, string key, Action<Rgba> set, ref int n)
    {
        if (o[key] is not JObject c)
            return;
        float F(string k, float fallback) => c[k] is JValue { Type: JTokenType.Float or JTokenType.Integer } v ? (float)v : fallback;
        set(Rgba.Of(F("X", 0), F("Y", 0), F("Z", 0), F("W", 1)));
        n++;
    }
}
