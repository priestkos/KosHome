using KosHome.Apps.InventorySearchBar.Core;

namespace KosHome.Apps.InventorySearchBar;

/// <summary>A key plus modifiers. Key is a Windows virtual-key code (70 = F).</summary>
public sealed class KeyCombo
{
    public int Key { get; set; } = 70;
    public bool Ctrl { get; set; } = true;
    public bool Alt { get; set; }
    public bool Shift { get; set; }

    public override string ToString()
    {
        if (Key == 0)
            return "(none)";
        var name = Key switch
        {
            >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)Key).ToString(),
            >= 0x70 and <= 0x87 => "F" + (Key - 0x6F),
            _ => "key " + Key,
        };
        return (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + name;
    }
}

/// <summary>An RGBA colour, 0..1 per channel (CoreLib's Vector4 is not a type the app config store accepts).</summary>
public sealed class Rgba
{
    public float R { get; set; }
    public float G { get; set; }
    public float B { get; set; }
    public float A { get; set; } = 1;

    public static Rgba Of(float r, float g, float b, float a = 1) => new() { R = r, G = g, B = b, A = a };
}

public sealed class Configuration
{
    public int Version { get; set; } = 1;

    /// <summary>Set once the old InventorySearchBar plugin's Settings.json has been read (or found missing).</summary>
    public bool ImportedOldSettings { get; set; }

    // ---- behaviour ----
    public bool FocusOnOpen { get; set; }
    public bool ClearOnClose { get; set; } = true;
    public bool LightTabs { get; set; } = true;
    public KeyCombo Hotkey { get; set; } = new();
    public bool HideUntilHotkey { get; set; } = true;
    public bool HotkeyReachesGame { get; set; }

    // ---- look ----
    public int BarWidth { get; set; } = 100;
    public Rgba BarBackground { get; set; } = Rgba.Of(0.1f, 0.1f, 0.1f);
    public Rgba BarText { get; set; } = Rgba.Of(1, 1, 1);

    // ---- bar position, pixels right of each window's centre ----
    public int OffsetInventory { get; set; } = 20;
    public int OffsetInventoryLarge { get; set; }
    public int OffsetInventoryExpansion { get; set; }
    public int OffsetSaddlebag { get; set; }
    public int OffsetRetainer { get; set; } = 18;
    public int OffsetRetainerLarge { get; set; }
    public int OffsetArmoury { get; set; } = 30;

    // ---- search syntax ----
    public string TermSeparator { get; set; } = " ";
    public string TagSeparator { get; set; } = ":";
    public FilterRule NameFilter { get; set; } = new() { RequireTag = false, Tag = "name", ShortTag = "n" };
    public FilterRule TypeFilter { get; set; } = new() { Tag = "type", ShortTag = "t" };
    public FilterRule JobFilter { get; set; } = new() { Tag = "job", ShortTag = "j" };
    public FilterRule LevelFilter { get; set; } = new() { Tag = "level", ShortTag = "l" };
    public FilterRule TradableFilter { get; set; } = new() { Tag = "tradable", ShortTag = "trade" };

    public IReadOnlyDictionary<FilterKind, FilterRule> Rules() => new Dictionary<FilterKind, FilterRule>
    {
        [FilterKind.Name] = NameFilter,
        [FilterKind.Type] = TypeFilter,
        [FilterKind.Job] = JobFilter,
        [FilterKind.Level] = LevelFilter,
        [FilterKind.Tradable] = TradableFilter,
    };

    /// <summary>Repairs what a hand-edited or older file can leave behind. True when something changed.</summary>
    public bool Normalize()
    {
        var changed = false;
        Hotkey ??= Set(new KeyCombo(), ref changed);
        BarBackground ??= Set(Rgba.Of(0.1f, 0.1f, 0.1f), ref changed);
        BarText ??= Set(Rgba.Of(1, 1, 1), ref changed);
        NameFilter ??= Set(new FilterRule { RequireTag = false, Tag = "name", ShortTag = "n" }, ref changed);
        TypeFilter ??= Set(new FilterRule { Tag = "type", ShortTag = "t" }, ref changed);
        JobFilter ??= Set(new FilterRule { Tag = "job", ShortTag = "j" }, ref changed);
        LevelFilter ??= Set(new FilterRule { Tag = "level", ShortTag = "l" }, ref changed);
        TradableFilter ??= Set(new FilterRule { Tag = "tradable", ShortTag = "trade" }, ref changed);
        if (TermSeparator is null) { TermSeparator = " "; changed = true; }
        if (TagSeparator is null) { TagSeparator = ":"; changed = true; }
        foreach (var rule in Rules().Values)
        {
            if (rule.Tag is null) { rule.Tag = ""; changed = true; }
            if (rule.ShortTag is null) { rule.ShortTag = ""; changed = true; }
        }
        var width = Math.Clamp(BarWidth, 50, 500);
        if (width != BarWidth) { BarWidth = width; changed = true; }
        return changed;
    }

    private static T Set<T>(T value, ref bool changed)
    {
        changed = true;
        return value;
    }
}
