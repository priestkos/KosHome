using System.Collections;
using Newtonsoft.Json;
using Xunit;
using Clock = KosHome.Apps.WorldClock14;
using Lock = KosHome.Apps.KeyLock;

namespace KosHome.Host.Tests;

/// <summary>The settings binder. Quill14's, VenueLedger's, DataCompressor's and Character Sync's import tests moved
/// with them to their own repos (2026-12-21); the generic cases run on WorldClock14 and KeyLock here.</summary>
public class AppConfigJsonTests
{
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
        var json = AppConfigJson.Serialize(AppConfigJson.Deserialize<Clock.Configuration>(OldClock, "WorldClock14")!);
        Assert.Contains("\"KosHome.Apps.WorldClock14.TimeZoneEntry, KosHome\"", json);
        Assert.DoesNotContain(", WorldClock14\"", json);
        var again = AppConfigJson.Deserialize<Clock.Configuration>(json, "WorldClock14")!;
        Assert.Equal("Asia/Tokyo", Assert.Single(again.Zones).Id);
        Assert.Equal(" | ", again.Format.Separator);
    }

    [Theory]
    [InlineData("System.IO.FileInfo, System.Private.CoreLib")]       // CoreLib, but not a plain value/collection type
    [InlineData("Evil.Payload, Evil")]                                // unknown assembly: never loaded
    [InlineData("GateAlert.Configuration, GateAlert")]                // another app's old name is not this app's
    [InlineData("KosHome.KosHomePlugin, WorldClock14")]               // old assembly name must still carry its own namespace
    [InlineData("KosHome.Apps.Quill14.Configuration, KosHome")]       // an app that left KosHome: no such type any more
    [InlineData("System.Collections.Generic.List`1[[System.IO.FileInfo, System.Private.CoreLib]], System.Private.CoreLib")]
    public void UnexpectedTypeNamesAreRefused(string type)
    {
        Assert.Contains("\"WorldClock14.FormatOptions, WorldClock14\"", OldClock); // control: the name being swapped is there
        var json = OldClock.Replace("\"WorldClock14.FormatOptions, WorldClock14\"", JsonConvert.ToString(type));
        Assert.Throws<JsonSerializationException>(() => AppConfigJson.Deserialize<Clock.Configuration>(json, "WorldClock14"));
    }

    /// <summary>Apps with a settings class named Configuration. Calc14's is Calc14Config (round-tripped in
    /// tests/Calc14).</summary>
    public static IEnumerable<object[]> Apps() =>
        AppCatalog.All.Where(a => typeof(AppCatalog).Assembly.GetType($"KosHome.Apps.{a.Id}.Configuration") is not null)
                  .Select(a => new object[] { a.Id });

    [Fact]
    public void EightOfNineAppsHaveConfigurationClasses() =>
        Assert.Equal((9, 8), (AppCatalog.All.Length, Apps().Count()));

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
}
