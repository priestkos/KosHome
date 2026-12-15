namespace KosHome;

internal static class AppCatalog
{
    public static readonly AppInfo[] All =
    [
        new("Aetherpath", "Aetherpath", "Prices every way to get where you're going - and tells you where your free and favored slots earn the most gil.", "/aetherpath, /ap", true,
            pi => pi.Create<Apps.Aetherpath.Plugin>()),
        new("Calc14", "Calc14", "A fast, pretty calculator.", "/calc", false,
            pi => pi.Create<Apps.Calc14.Calc14Plugin>()),
        new(Apps.CharacterSync.CharacterSyncPlugin.AppId, "Character Sync", "Every character uses your main character's hotbars, macros, keybinds and settings.", "/csync", true,
            pi => pi.Create<Apps.CharacterSync.CharacterSyncPlugin>()),
        new(Apps.DataCompressor.DataCompressorPlugin.AppId, "DataCompressor", "Shrinks your Penumbra mods' textures after a preview, and backs up every file it replaces.", "/dcomp", true,
            pi => pi.Create<Apps.DataCompressor.DataCompressorPlugin>()),
        new("FrontlineAdvisor", "FrontlineAdvisor", "Who is winning, who to hit, who is about to matter.", "/fla", true,
            pi => pi.Create<Apps.FrontlineAdvisor.Plugin>()),
        new("GateAlert", "Gate Alert", "Yells at you the moment your GATE opens in the Gold Saucer.", "/gatealert, /gatetest", true,
            pi => pi.Create<Apps.GateAlert.GateAlertPlugin>()),
        new(Apps.InventorySearchBar.Plugin.AppId, "Inventory Search Bar", "A search box on your inventory, saddlebag, retainer and armoury windows; what doesn't match goes dark.", "/isb", true,
            pi => pi.Create<Apps.InventorySearchBar.Plugin>()),
        new("KeyLock", "KeyLock", "Moves movement off WASD and jump off Space on demand, and puts them back.", "/keylock", false,
            pi => pi.Create<Apps.KeyLock.Plugin>()),
        new("NameplateOffset", "Nameplate Offset", "Raise or lower the nameplate above a character's head.", "/npoffset", false,
            pi => pi.Create<Apps.NameplateOffset.Plugin>()),
        new(Apps.OceanFishing.Plugin.AppId, "Ocean Fishing", "Both ships' next voyage and what it's worth; on the boat, what bites, on what, right now.", "/ofish", true,
            pi => pi.Create<Apps.OceanFishing.Plugin>()),
        new("Quill14", "Quill14", "Roleplay posts: smart splitting, markup, templates and paced sending to Say, Party, Tell or Reply.", "/quill", true,
            pi => pi.Create<Apps.Quill14.Plugin>()),
        new("VenueLedger", "VenueLedger", "Every venue you know, on one clock.", "/venue", false,
            pi => pi.Create<Apps.VenueLedger.Plugin>()),
        new("WorldClock14", "WorldClock14", "A home-screen widget: your timezones live, click one to copy it for chat. /tz converts any time.", "/tz, /tzconfig", true,
            pi => pi.Create<Apps.WorldClock14.Plugin>(), Widget: true),
    ];
}
