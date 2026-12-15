using System.Collections;
using Newtonsoft.Json;
using Xunit;
using Quill = KosHome.Apps.Quill14;
using Clock = KosHome.Apps.WorldClock14;
using Lock = KosHome.Apps.KeyLock;
using Sync = KosHome.Apps.CharacterSync.Config;

namespace KosHome.Host.Tests;

public class AppConfigJsonTests
{
    // Same shape as a config written by the standalone Quill14 plugin (synthetic values, real "$type" layout).
    private const string OldQuill = """
        {
          "$type": "Quill14.Configuration, Quill14",
          "Version": 1,
          "Markers": [ { "$type": "Quill14.MarkerPair, Quill14", "Name": "Speech", "Open": "\"", "Close": "\"", "Ooc": false } ],
          "Templates": [ { "$type": "Quill14.Template, Quill14", "Name": "Greet", "Tags": "hello", "Body": "Hi {name}", "Pinned": true, "Uses": 4 } ],
          "Drafts": [ { "$type": "Quill14.Draft, Quill14", "Name": "Scene 9", "Text": "Once upon a time", "Channel": 1 } ],
          "UserWords": [ "Eorzea" ],
          "RpNames": {
            "$type": "System.Collections.Generic.Dictionary`2[[System.UInt64, System.Private.CoreLib],[System.String, System.Private.CoreLib]], System.Private.CoreLib",
            "123456789": "Aria"
          },
          "SpacingMs": 1700
        }
        """;

    private const string OldClock = """
        {
          "$type": "WorldClock14.Configuration, WorldClock14",
          "Version": 1,
          "Zones": [ { "$type": "WorldClock14.TimeZoneEntry, WorldClock14", "Label": "JST", "Id": "Asia/Tokyo", "Enabled": true } ],
          "BaseZone": { "$type": "WorldClock14.TimeZoneEntry, WorldClock14", "Label": "Local", "Id": "", "IsLocal": true },
          "Format": { "$type": "WorldClock14.FormatOptions, WorldClock14", "Use24Hour": true, "Separator": " | " }
        }
        """;

    [Fact]
    public void OldQuill14ConfigLoadsWithNestedTypesAndDictionary()
    {
        var c = AppConfigJson.Deserialize<Quill.Configuration>(OldQuill, "Quill14")!;
        Assert.Equal("Speech", Assert.Single(c.Markers).Name);
        var t = Assert.Single(c.Templates);
        Assert.Equal(("Greet", "Hi {name}", true, 4), (t.Name, t.Body, t.Pinned, t.Uses));
        Assert.Equal("Once upon a time", Assert.Single(c.Drafts).Text);
        Assert.Contains("Eorzea", c.UserWords);
        Assert.Equal("Aria", c.RpNames[123456789UL]);
        Assert.Equal(1700, c.SpacingMs);
    }

    [Fact]
    public void OldWorldClock14ConfigLoadsWithNestedTypes()
    {
        var c = AppConfigJson.Deserialize<Clock.Configuration>(OldClock, "WorldClock14")!;
        Assert.Equal("Asia/Tokyo", Assert.Single(c.Zones).Id);
        Assert.True(c.BaseZone.IsLocal);
        Assert.True(c.Format.Use24Hour);
        Assert.Equal(" | ", c.Format.Separator);
    }

    [Fact]
    public void SavedConfigUsesKosHomeNamesAndReloads()
    {
        var json = AppConfigJson.Serialize(AppConfigJson.Deserialize<Quill.Configuration>(OldQuill, "Quill14")!);
        Assert.Contains("\"KosHome.Apps.Quill14.Template, KosHome\"", json);
        Assert.DoesNotContain(", Quill14\"", json);
        var again = AppConfigJson.Deserialize<Quill.Configuration>(json, "Quill14")!;
        Assert.Equal("Hi {name}", Assert.Single(again.Templates).Body);
        Assert.Equal("Aria", again.RpNames[123456789UL]);
    }

    [Theory]
    [InlineData("System.IO.FileInfo, System.Private.CoreLib")]       // CoreLib, but not a plain value/collection type
    [InlineData("Evil.Payload, Evil")]                                // unknown assembly: never loaded
    [InlineData("GateAlert.Configuration, GateAlert")]                // another app's old name is not this app's
    [InlineData("KosHome.KosHomePlugin, Quill14")]                    // old assembly name must still carry its own namespace
    [InlineData("System.Collections.Generic.List`1[[System.IO.FileInfo, System.Private.CoreLib]], System.Private.CoreLib")]
    public void UnexpectedTypeNamesAreRefused(string type)
    {
        var json = OldQuill.Replace("\"Quill14.Draft, Quill14\"", JsonConvert.ToString(type));
        Assert.Throws<JsonSerializationException>(() => AppConfigJson.Deserialize<Quill.Configuration>(json, "Quill14"));
    }

    // A CharacterSync file as the standalone plugin saved it before upstream 233ff4d renamed the namespace (synthetic values).
    private const string OldSync = """
        {
          "$type": "Dalamud.RichPresence.Config.CharacterSyncConfig, Dalamud.CharacterSync",
          "IsEnabled": true,
          "SyncHotbars": false,
          "SyncMacro": true,
          "Cid": 18014398509481985,
          "SetName": "Main on World",
          "BackupCount": 3,
          "Version": 0
        }
        """;

    [Theory]
    [InlineData("Dalamud.RichPresence.Config.CharacterSyncConfig")]   // saved before upstream 233ff4d (the user's own file)
    [InlineData("Dalamud.CharacterSync.Config.CharacterSyncConfig")]  // saved since
    public void OldCharacterSyncConfigKeepsTheMainCharacter(string oldType)
    {
        var json = OldSync.Replace("Dalamud.RichPresence.Config.CharacterSyncConfig", oldType);
        Assert.Contains($"\"{oldType}, Dalamud.CharacterSync\"", json); // control: the JSON really carries the old name
        var c = AppConfigJson.Deserialize<Sync.CharacterSyncConfig>(json, "Dalamud.CharacterSync")!;
        Assert.Equal((0x0040_0000_0000_0001UL, "Main on World", false, true, 3), (c.Cid, c.SetName, c.SyncHotbars, c.SyncMacro, c.BackupCount));
        Assert.True(c.SyncHudLayout); // absent from old files: on, because the old plugin always synced ADDON.DAT
    }

    [Theory]
    [InlineData("Dalamud.Plugin.DalamudPluginInterface, Dalamud.CharacterSync")]           // old assembly, outside its namespaces
    [InlineData("Dalamud.RichPresence.Config.CharacterSyncConfig, Dalamud.RichPresence")]  // old namespace, other assembly
    public void UnexpectedCharacterSyncTypeNamesAreRefused(string type)
    {
        var json = OldSync.Replace("\"Dalamud.RichPresence.Config.CharacterSyncConfig, Dalamud.CharacterSync\"", JsonConvert.ToString(type));
        Assert.Throws<JsonSerializationException>(() => AppConfigJson.Deserialize<Sync.CharacterSyncConfig>(json, "Dalamud.CharacterSync"));
    }

    [Fact]
    public void CharacterSyncSavedConfigUsesKosHomeNamesAndReloads()
    {
        var json = AppConfigJson.Serialize(AppConfigJson.Deserialize<Sync.CharacterSyncConfig>(OldSync, "Dalamud.CharacterSync")!);
        Assert.Contains("\"KosHome.Apps.CharacterSync.Config.CharacterSyncConfig, KosHome\"", json);
        var again = AppConfigJson.Deserialize<Sync.CharacterSyncConfig>(json, "Dalamud.CharacterSync")!;
        Assert.Equal(json, AppConfigJson.Serialize(again));
    }

    /// <summary>The user's own CharacterSync file, read in place: the main character must survive the move. No-op elsewhere.</summary>
    [Fact]
    public void LocalOldCharacterSyncConfigKeepsTheMainCharacter()
    {
        var appData = Environment.GetEnvironmentVariable("APPDATA");
        var path = appData is null ? null : Path.Combine(appData, "XIVLauncher", "pluginConfigs", "Dalamud.CharacterSync.json");
        if (path is null || !File.Exists(path))
            return;
        var text = File.ReadAllText(path);
        var raw = Newtonsoft.Json.Linq.JObject.Parse(text);
        var c = AppConfigJson.Deserialize<Sync.CharacterSyncConfig>(text, "Dalamud.CharacterSync")!;
        Assert.Equal((ulong?)raw["Cid"] ?? 0, c.Cid);
        Assert.Equal((bool?)raw["SyncHotbars"] ?? true, c.SyncHotbars);
    }

    /// <summary>Apps with a settings class named Configuration. Calc14's is Calc14Config (round-tripped in
    /// tests/Calc14); CharacterSync keeps its old CharacterSyncConfig and is tested above.</summary>
    public static IEnumerable<object[]> Apps() =>
        AppCatalog.All.Where(a => typeof(AppCatalog).Assembly.GetType($"KosHome.Apps.{a.Id}.Configuration") is not null)
                  .Select(a => new object[] { a.Id });

    [Fact]
    public void ElevenOfThirteenAppsHaveConfigurationClasses() =>
        Assert.Equal((13, 11), (AppCatalog.All.Length, Apps().Count()));

    [Theory]
    [MemberData(nameof(Apps))]
    public void EveryAppConfigRoundTrips(string appId)
    {
        var type = typeof(AppCatalog).Assembly.GetType($"KosHome.Apps.{appId}.Configuration");
        Assert.NotNull(type);
        var config = Activator.CreateInstance(type)!;
        FillLists(config); // one default element per list of KosHome objects, so nested "$type"s are exercised too
        var json = AppConfigJson.Serialize(config);
        var back = typeof(AppConfigJson).GetMethod(nameof(AppConfigJson.Deserialize))!.MakeGenericMethod(type)
                                        .Invoke(null, [json, appId]);
        Assert.IsType(type, back);
        Assert.Equal(json, AppConfigJson.Serialize(back!));
    }

    private static void FillLists(object config)
    {
        foreach (var p in config.GetType().GetProperties().Where(p => p.CanRead && p.CanWrite))
        {
            if (p.GetValue(config) is not IList list || !p.PropertyType.IsGenericType)
                continue;
            var item = p.PropertyType.GetGenericArguments()[0];
            if (item.Assembly == typeof(AppCatalog).Assembly && item.GetConstructor(Type.EmptyTypes) is not null)
                list.Add(Activator.CreateInstance(item));
        }
    }

    /// <summary>The configs on this machine, read in place (never copied into the public repo). No-op elsewhere.</summary>
    [Theory]
    [MemberData(nameof(Apps))]
    public void LocalOldConfigLoads(string appId)
    {
        var appData = Environment.GetEnvironmentVariable("APPDATA");
        var path = appData is null ? null : Path.Combine(appData, "XIVLauncher", "pluginConfigs", appId + ".json");
        if (path is null || !File.Exists(path))
            return;
        var type = typeof(AppCatalog).Assembly.GetType($"KosHome.Apps.{appId}.Configuration")!;
        var loaded = typeof(AppConfigJson).GetMethod(nameof(AppConfigJson.Deserialize))!.MakeGenericMethod(type)
                                          .Invoke(null, [File.ReadAllText(path), appId]);
        Assert.IsType(type, loaded);
    }

    [Fact]
    public void KeyLockSavedOriginalsSurviveTheMove()
    {
        // The saved pre-swap binds are the only way back to the player's keys; a migration that drops them strands a swap.
        var bind = new byte[] { 0x57, 0, 0x26, 0, 1, 2, 3, 4, 0, 0, 0 };
        var mine = new Lock.Configuration { Characters = { [0x1234_5678_9ABCUL] = new() { [321] = bind } } };
        var old = AppConfigJson.Serialize(mine)
                               .Replace("\"KosHome.Apps.KeyLock.Configuration, KosHome\"", "\"KeyLock.Configuration, KeyLock\"");
        Assert.Contains("\"KeyLock.Configuration, KeyLock\"", old); // control: the JSON really carries the old name
        var back = AppConfigJson.Deserialize<Lock.Configuration>(old, "KeyLock")!;
        Assert.Equal(bind, back.Characters[0x1234_5678_9ABCUL][321]);
    }

    [Fact]
    public void WorldClockDropsExactRepeatZonesKeepingOrder()
    {
        // The standalone plugin saved its seeded zones twice over (IST JST UTC ET IST JST UTC ET).
        var c = new Clock.Configuration { Zones = [.. Clock.Defaults.CreateZones(), .. Clock.Defaults.CreateZones()] };
        var offTwin = Clock.TimeZoneEntry.Iana("JST", "Asia/Tokyo");
        offTwin.Enabled = false; // differs in one field, so it is the user's own entry and stays
        c.Zones.Add(offTwin);
        c.Normalize();
        Assert.Equal(["IST", "JST", "UTC", "ET", "JST"], c.Zones.Select(z => z.Label));
        Assert.False(c.Zones[^1].Enabled);
    }
    // ---- Quill14 per-character settings (added after v1.0.0.5): older files must load and behave as before ----

    // Saved by KosHome before PerCharacter/StepEcho existed (KosHome type names, no new fields).
    private const string KosQuillBeforePerCharacter = """
        {
          "$type": "KosHome.Apps.Quill14.Configuration, KosHome",
          "Version": 1,
          "Drafts": [ { "$type": "KosHome.Apps.Quill14.Draft, KosHome", "Name": "Scene 2", "Text": "Hello", "Channel": 0 } ],
          "Continuation": " (more)",
          "SpacingMs": 3000
        }
        """;

    [Theory]
    [InlineData("standalone")]
    [InlineData("koshome")]
    public void Quill14ConfigFromBeforePerCharacterKeepsOldBehaviour(string which)
    {
        var json = which == "standalone" ? OldQuill : KosQuillBeforePerCharacter;
        var c = AppConfigJson.Deserialize<Quill.Configuration>(json, "Quill14")!;
        c.Normalize();

        Assert.NotNull(c.PerCharacter);
        Assert.Empty(c.PerCharacter);
        Assert.False(c.StepEcho);
        var global = which == "standalone" ? " (c)" : " (more)";
        Assert.Equal(global, c.Continuation);
        // Every character falls back to the one global marker, and new drafts start without whole-post OOC.
        Assert.Equal(global, Quill.CharacterPrefs.Continuation(c.PerCharacter, 123456789UL, c.Continuation));
        Assert.False(Quill.CharacterPrefs.NewDraft(c.PerCharacter, 123456789UL, "New").WrapOoc);
        Assert.Equal(which == "standalone" ? "Scene 9" : "Scene 2", Assert.Single(c.Drafts).Name);
    }

    [Fact]
    public void Quill14PerCharacterNullOrNullEntriesAreCleanedUp()
    {
        const string json = """
            {
              "$type": "KosHome.Apps.Quill14.Configuration, KosHome",
              "PerCharacter": {
                "$type": "System.Collections.Generic.Dictionary`2[[System.UInt64, System.Private.CoreLib],[KosHome.Apps.Quill14.CharacterDefaults, KosHome]], System.Private.CoreLib",
                "1": null,
                "2": { "$type": "KosHome.Apps.Quill14.CharacterDefaults, KosHome", "Continuation": " (2)", "WrapOoc": true }
              }
            }
            """;
        var c = AppConfigJson.Deserialize<Quill.Configuration>(json, "Quill14")!;
        c.Normalize();
        Assert.Equal([2UL], c.PerCharacter.Keys);
        Assert.Equal(" (2)", Quill.CharacterPrefs.Continuation(c.PerCharacter, 2UL, c.Continuation));
        Assert.True(Quill.CharacterPrefs.NewDraft(c.PerCharacter, 2UL, "New").WrapOoc);
        Assert.Equal(c.Continuation, Quill.CharacterPrefs.Continuation(c.PerCharacter, 1UL, c.Continuation));

        var nulled = AppConfigJson.Deserialize<Quill.Configuration>(
            """{ "$type": "KosHome.Apps.Quill14.Configuration, KosHome", "PerCharacter": null }""", "Quill14")!;
        nulled.Normalize();
        Assert.NotNull(nulled.PerCharacter);
    }

    /// <summary>This machine's real standalone Quill14 file, read in place (values never printed or copied). No-op elsewhere.</summary>
    [Fact]
    public void LocalOldQuill14ConfigGetsEmptyPerCharacterDefaults()
    {
        var appData = Environment.GetEnvironmentVariable("APPDATA");
        var path = appData is null ? null : Path.Combine(appData, "XIVLauncher", "pluginConfigs", "Quill14.json");
        if (path is null || !File.Exists(path))
            return;
        var text = File.ReadAllText(path);
        var c = AppConfigJson.Deserialize<Quill.Configuration>(text, "Quill14")!;
        var drafts = c.Drafts.Count;
        var templates = c.Templates.Count;
        c.Normalize();
        Assert.NotNull(c.PerCharacter);
        if (!text.Contains("\"PerCharacter\"", StringComparison.Ordinal))
            Assert.Empty(c.PerCharacter);
        Assert.Equal(templates, c.Templates.Count);
        Assert.Equal(Math.Max(1, drafts), c.Drafts.Count);
    }
}
