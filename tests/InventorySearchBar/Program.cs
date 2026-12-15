using KosHome.Apps.InventorySearchBar;
using KosHome.Apps.InventorySearchBar.Core;
using Newtonsoft.Json.Linq;

/// <summary>
/// Runnable checks for the search syntax, the display-order hit map and the import of the old plugin's settings.
/// Run: dotnet run --project tests/InventorySearchBar
/// </summary>
internal static class Program
{
    private static int passed;
    private static int failed;

    private static readonly ItemFacts HiPotion = new("Hi-Potion", "Medicine", "All Classes", 1, true);
    private static readonly ItemFacts Rod = new("Rinascita Fishing Rod", "Fisher's Primary Tool", "FSH", 90, false);
    private static readonly ItemFacts Staff = new("Augmented Classical Staff", "Two-handed Thaumaturge's Arm", "BLM", 70, true);
    private static readonly ItemFacts Earring = new("Gordian Earring of Casting", "Earrings", "Disciple of Magic", 70, false);
    private static readonly ItemFacts Wheat = new("Wheat Flour", "Ingredient", "", 0, true);

    private static int Main()
    {
        Syntax();
        Tags();
        Levels();
        Tradable();
        Terms();
        Maps();
        Import();
        LocalOldFile();
        Normalising();

        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static Configuration Defaults() => new();

    private static SearchQuery? Q(string text, Configuration? c = null)
    {
        c ??= Defaults();
        return SearchQuery.Parse(text, c.TermSeparator, c.TagSeparator, c.Rules());
    }

    private static void Hits(string text, ItemFacts item, bool expected, Configuration? c = null)
    {
        var q = Q(text, c);
        Check($"'{text}' vs {item.Name} -> {expected}", q is not null && q.Matches(item) == expected);
    }

    private static void Syntax()
    {
        Check("one letter waits", Q("p") is null);
        Check("blank waits", Q("   ") is null);
        Check("null waits", SearchQuery.Parse(null, " ", ":", Defaults().Rules()) is null);
        Hits("potion", HiPotion, true);
        Hits("POTION", HiPotion, true);
        Hits("potion", Rod, false);
        Check("an empty slot never matches", Q("potion")!.Matches(null) == false);
        // Type, job, level and tradable need their tag by default, so a bare word is a name search only.
        Hits("medicine", HiPotion, false);
        Hits("blm", Staff, false);
    }

    private static void Tags()
    {
        Hits("type:medicine", HiPotion, true);
        Hits("t:ingredient", Wheat, true);
        Hits("T:INGREDIENT", Wheat, true);
        Hits("t:ingredient", HiPotion, false);
        Hits("j:blm", Staff, true);
        Hits("job:magic", Earring, true);
        Hits("j:war", Staff, false);
        Hits("n:potion", HiPotion, true);
        Hits("name:potion", Rod, false);
        Hits("t:", Rod, true);   // a tag with nothing after it matches everything that filter sees
        Hits("x:potion", HiPotion, false); // a tag naming no filter matches nothing
        Hits("t : medicine", HiPotion, true, new Configuration { TermSeparator = "" });

        var off = Defaults();
        off.TypeFilter.Enabled = false;
        Hits("t:medicine", HiPotion, false, off);

        var bare = Defaults();
        bare.TypeFilter.RequireTag = false;
        Hits("medicine", HiPotion, true, bare);

        var renamed = Defaults();
        renamed.JobFilter.Tag = "class";
        renamed.JobFilter.ShortTag = "c";
        Hits("c:blm", Staff, true, renamed);
        Hits("j:blm", Staff, false, renamed);

        var noTags = new Configuration { TagSeparator = "" };
        Hits("t:medicine", HiPotion, false, noTags); // no tag separator: "t:medicine" is a name search
    }

    private static void Levels()
    {
        Hits("l:70", Staff, true);
        Hits("l:69", Staff, false);
        Hits("l:>=70", Staff, true);
        Hits("l:>70", Staff, false);
        Hits("l:<71", Staff, true);
        Hits("l:<70", Staff, false);
        Hits("level:=90", Rod, true);
        Hits("l:<=90", Rod, true);
        Hits("l:abc", Rod, false);
        Hits("l:>=", Rod, false);
        Check("bare number reads as 'up to'", SearchQuery.LevelTest("60", 60) && !SearchQuery.LevelTest("60", 61));
    }

    private static void Tradable()
    {
        Hits("trade:yes", HiPotion, true);
        Hits("trade:y", HiPotion, true);
        Hits("tradable:1", Rod, false);
        Hits("trade:no", Rod, true);
        Hits("trade:true", Earring, false);
    }

    private static void Terms()
    {
        Hits("fishing rod", Rod, true);
        Hits("fishing potion", Rod, false); // every term must match
        Hits("staff j:blm l:>=70", Staff, true);
        Hits("staff j:blm l:>70", Staff, false);
        Check("separators collapse", Q("  fishing    rod  ")!.TermCount == 2);

        var single = new Configuration { TermSeparator = "" };
        Hits("fishing rod", Rod, true, single);
        Hits("rod fishing", Rod, false, single); // one term, so word order matters
        Check("empty separator makes one term", Q("rod fishing", single)!.TermCount == 1);

        var comma = new Configuration { TermSeparator = "," };
        Hits("rod,t:fisher", Rod, true, comma);
        Hits("fishing rod", Rod, true, comma);
    }

    private static void Maps()
    {
        // 70 display slots in two grids of 35; potions at display 3 and 40, the rest empty or other items.
        ItemFacts? At(int d) => d switch { 3 or 40 => HiPotion, 10 => Rod, _ => null };
        var map = HitMap.Build(70, 35, At, Q("potion")!);
        Check("two matches", map.Matches == 2);
        Check("grid 0 cell 3 lit", map.IsHit(0, 3));
        Check("grid 1 cell 5 lit (display 40)", map.IsHit(1, 5));
        Check("rod not lit", !map.IsHit(0, 10));
        Check("out of range cell is dark", !map.IsHit(0, 35) && !map.IsHit(2, 0) && !map.IsHit(-1, 3) && !map.IsHit(0, -1));
        Check("grid hits", map.GridHasHit(0) && map.GridHasHit(1) && !map.GridHasHit(2));
        Check("tab over grids 0-1", map.TabHasHit(0, 2));
        Check("tab over grids 2-3 empty", !map.TabHasHit(2, 2));

        // Every display slot is asked for exactly once, in order: the lookup is display order, not storage order.
        var asked = new List<int>();
        HitMap.Build(5, 35, d => { asked.Add(d); return null; }, Q("potion")!);
        Check("each display slot read once, in order", asked.SequenceEqual([0, 1, 2, 3, 4]));

        // A retainer: 175 display slots laid out as 5 grids of 35 although stored as 7 pages of 25.
        var retainer = HitMap.Build(175, 35, d => d == 174 ? Rod : null, Q("rod")!);
        Check("retainer last slot is grid 4 cell 34", retainer.IsHit(4, 34) && retainer.TabHasHit(4, 1) && !retainer.TabHasHit(0, 4));

        Check("empty bag", HitMap.Build(0, 35, _ => HiPotion, Q("potion")!).Matches == 0);
        var threw = false;
        try { HitMap.Build(1, 0, _ => null, Q("potion")!); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check("zero per grid is refused", threw);
    }

    // The shape of the old plugin's Settings.json: Json.NET with "$type" names, every key at the top level.
    private const string OldJson = """
        {
          "$type": "InventorySearchBar.Settings, InventorySearchBar",
          "AutoFocus": true,
          "AutoClear": false,
          "HightlightTabs": false,
          "Keybind": { "$type": "InventorySearchBar.KeyBind, InventorySearchBar", "Key": 71, "Ctrl": false, "Alt": true, "Shift": true },
          "KeybindOnly": false,
          "KeybindPassthrough": true,
          "SearchBarWidth": 140,
          "SearchBarBackgroundColor": { "$type": "System.Numerics.Vector4, System.Private.CoreLib", "X": 0.2, "Y": 0.3, "Z": 0.4, "W": 0.5 },
          "SearchBarTextColor": { "$type": "System.Numerics.Vector4, System.Private.CoreLib", "X": 1.0, "Y": 0.0, "Z": 0.0, "W": 1.0 },
          "NormalInventoryOffset": 10,
          "LargeInventoryOffset": -3,
          "LargestInventoryOffset": 4,
          "ChocoboInventoryOffset": 5,
          "RetainerInventoryOffset": 6,
          "LargeRetainerInventoryOffset": 7,
          "ArmouryInventoryOffset": 8,
          "TagSeparatorCharacter": "=",
          "SearchTermsSeparatorCharacter": "",
          "NameFilterEnabled": true,
          "NameFilterRequireTag": false,
          "NameFilterTag": "name",
          "NameFilterAbbreviatedTag": "n",
          "TypeFilterEnabled": false,
          "TypeFilterRequireTag": true,
          "TypeFilterTag": "kind",
          "TypeFilterAbbreviatedTag": "k",
          "JobFilterEnabled": true,
          "JobFilterRequireTag": false,
          "JobFilterTag": "job",
          "JobFilterAbbreviatedTag": "j",
          "LevelFilterEnabled": true,
          "LevelFilterRequireTag": true,
          "LevelFilterTag": "lvl",
          "LevelFilterAbbreviatedTag": "v",
          "TradableFilterEnabled": true,
          "TradableFilterRequireTag": true,
          "TradableFilterTag": "tradable",
          "TradableFilterAbbreviatedTag": "trade"
        }
        """;

    private static void Import()
    {
        var c = new Configuration();
        var n = OldSettings.Apply(OldJson, c);
        Check($"every old setting taken (got {n})", n == 38);
        Check("behaviour", c.FocusOnOpen && !c.ClearOnClose && !c.LightTabs && !c.HideUntilHotkey && c.HotkeyReachesGame);
        Check("hotkey", (c.Hotkey.Key, c.Hotkey.Ctrl, c.Hotkey.Alt, c.Hotkey.Shift) == (71, false, true, true));
        Check("hotkey prints", c.Hotkey.ToString() == "Alt+Shift+G");
        Check("width", c.BarWidth == 140);
        Check("background", (c.BarBackground.R, c.BarBackground.G, c.BarBackground.B, c.BarBackground.A) == (0.2f, 0.3f, 0.4f, 0.5f));
        Check("text colour", (c.BarText.R, c.BarText.G, c.BarText.B, c.BarText.A) == (1f, 0f, 0f, 1f));
        Check("offsets", (c.OffsetInventory, c.OffsetInventoryLarge, c.OffsetInventoryExpansion, c.OffsetSaddlebag,
                          c.OffsetRetainer, c.OffsetRetainerLarge, c.OffsetArmoury) == (10, -3, 4, 5, 6, 7, 8));
        Check("separators (empty term separator kept)", c.TagSeparator == "=" && c.TermSeparator == "");
        Check("type rule", !c.TypeFilter.Enabled && c.TypeFilter.Tag == "kind" && c.TypeFilter.ShortTag == "k");
        Check("job rule", !c.JobFilter.RequireTag);
        Check("level rule", c.LevelFilter.Tag == "lvl" && c.LevelFilter.ShortTag == "v");
        Hits("v=70", Staff, true, c);
        Hits("blm", Staff, true, c); // job no longer needs its tag

        var partial = new Configuration();
        Check("a file with one key changes one setting", OldSettings.Apply("""{ "SearchBarWidth": 222 }""", partial) == 1
              && partial.BarWidth == 222 && partial.OffsetInventory == 20 && partial.Hotkey.Key == 70 && partial.Hotkey.Ctrl);
        var wrongTypes = new Configuration();
        Check("values of the wrong type are skipped",
              OldSettings.Apply("""{ "SearchBarWidth": "wide", "AutoFocus": 1, "Keybind": 5 }""", wrongTypes) == 0
              && wrongTypes.BarWidth == 100 && !wrongTypes.FocusOnOpen);
        var clamped = new Configuration();
        OldSettings.Apply("""{ "SearchBarWidth": 9000 }""", clamped);
        Check("out-of-range width clamps", clamped.BarWidth == 500);
        var threw = false;
        try { OldSettings.Apply("not json", new Configuration()); } catch (Newtonsoft.Json.JsonException) { threw = true; }
        Check("broken file throws (the app logs it and keeps defaults)", threw);
        Check("old path", OldSettings.PathUnder(@"C:\x\pluginConfigs") == Path.Combine(@"C:\x\pluginConfigs", "InventorySearchBar", "Settings.json"));
    }

    /// <summary>This machine's real old Settings.json, read in place; values are compared, never printed. No-op elsewhere.</summary>
    private static void LocalOldFile()
    {
        var appData = Environment.GetEnvironmentVariable("APPDATA");
        var path = appData is null ? null : OldSettings.PathUnder(Path.Combine(appData, "XIVLauncher", "pluginConfigs"));
        if (path is null || !File.Exists(path))
        {
            Console.WriteLine("(no local old settings file; skipped)");
            return;
        }

        var text = File.ReadAllText(path);
        var raw = JObject.Parse(text);
        var c = new Configuration();
        var n = OldSettings.Apply(text, c);
        var keys = raw.Properties().Count(p => p.Name != "$type");
        Check($"local file: {n} settings taken from {keys} keys", n == keys);
        Check("local file: hotkey", c.Hotkey.Key == (int)raw["Keybind"]!["Key"]! && c.Hotkey.Ctrl == (bool)raw["Keybind"]!["Ctrl"]!);
        Check("local file: term separator", c.TermSeparator == (string)raw["SearchTermsSeparatorCharacter"]!);
        Check("local file: inventory offset", c.OffsetInventory == (int)raw["NormalInventoryOffset"]!);
        Check("local file: focus", c.FocusOnOpen == (bool)raw["AutoFocus"]!);
    }

    private static void Normalising()
    {
        var c = new Configuration();
        Check("defaults need no repair", !c.Normalize());
        c.Hotkey = null!;
        c.TypeFilter = null!;
        c.TermSeparator = null!;
        c.NameFilter.Tag = null!;
        c.BarWidth = 10;
        Check("repairs nulls and width", c.Normalize() && c.Hotkey.Key == 70 && c.TypeFilter.Tag == "type"
                                         && c.TermSeparator == " " && c.NameFilter.Tag == "" && c.BarWidth == 50);
        Check("then idempotent", !c.Normalize());
        Check("no hotkey prints", new KeyCombo { Key = 0 }.ToString() == "(none)");
        Check("function key prints", new KeyCombo { Key = 0x71, Ctrl = false }.ToString() == "F2");
    }

    private static void Check(string name, bool ok)
    {
        if (ok)
        {
            passed++;
            return;
        }
        failed++;
        Console.WriteLine("FAIL: " + name);
    }
}
