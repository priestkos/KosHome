namespace KosHome.Apps.CharacterSync;

/// <summary>The save files Character Sync can share between characters, one switch each in the settings.</summary>
internal enum SyncedFile
{
    Hotbars,
    Macros,
    Keybinds,
    ChatLogFilters,
    CharacterSettings,
    KeyboardSettings,
    GamepadSettings,
    CardSets,
    HudLayout,
}

/// <summary>What the app does when it starts: whether it may hook the game's file opening this session, whether it
/// takes the once-per-game-start backup, and whether it tells the user a restart is needed.</summary>
internal readonly record struct StartPlan(bool InstallHook, bool RunBackup, bool WarnRestartNeeded);

/// <summary>Character Sync's decisions that need no game and no Dalamud, so tests/CharacterSync can run them.</summary>
internal static class SyncRules
{
    /// <summary>Every switch with the .DAT file it controls and its checkbox label, in the order the window lists them.</summary>
    public static readonly IReadOnlyList<(SyncedFile File, string DatName, string Label)> Files =
    [
        (SyncedFile.Hotbars, "HOTBAR.DAT", "Sync Hotbars"),
        (SyncedFile.Macros, "MACRO.DAT", "Sync Macros"),
        (SyncedFile.Keybinds, "KEYBIND.DAT", "Sync Keybinds"),
        (SyncedFile.ChatLogFilters, "LOGFLTR.DAT", "Sync Chatlog Settings"),
        (SyncedFile.CharacterSettings, "COMMON.DAT", "Sync Character Settings"),
        (SyncedFile.KeyboardSettings, "CONTROL0.DAT", "Sync Keyboard Settings"),
        (SyncedFile.GamepadSettings, "CONTROL1.DAT", "Sync Gamepad Settings"),
        (SyncedFile.CardSets, "GS.DAT", "Sync Card Sets and Verminion Settings"),
        (SyncedFile.HudLayout, "ADDON.DAT", "Sync HUD Layout (ADDON.DAT)"),
    ];

    /// <summary>The switch for a save file name as the game spells it (exact, case-sensitive), or null when no switch
    /// covers it and the file is never shared.</summary>
    public static SyncedFile? FileFor(string datName)
    {
        foreach (var entry in Files)
        {
            if (string.Equals(entry.DatName, datName, StringComparison.Ordinal))
                return entry.File;
        }

        return null;
    }

    /// <summary>Hooking is safe only while no character is logged in: once a character's save files are loaded, a
    /// redirect would make the game write that character's data over the main character's files. A start while logged
    /// in therefore waits for the next game start, and says so when syncing is otherwise set up.</summary>
    public static StartPlan PlanStart(bool characterLoggedIn, bool syncEnabled, ulong mainCid, bool alreadyBackedUp)
    {
        if (characterLoggedIn)
            return new StartPlan(InstallHook: false, RunBackup: false, WarnRestartNeeded: syncEnabled && mainCid != 0);

        return new StartPlan(InstallHook: true, RunBackup: !alreadyBackedUp, WarnRestartNeeded: false);
    }
}
