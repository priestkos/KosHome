using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using KosHome.Apps.CharacterSync.Config;

namespace KosHome.Apps.CharacterSync.Interface;

/// <summary>Character Sync's settings page, drawn inside KosHome's window. Every change is saved the frame it happens.</summary>
internal sealed class ConfigWindow : Window
{
    private static readonly string[] Introduction =
    [
        "Character Sync lets all your characters share one character's save data.",
        "Log in on your main character and press the button below: from then on, every login uses that character's save data.",
        "Your save files themselves are never changed.",
        "A game restart is recommended after you change these settings.",
        "Changes are saved as you make them.",
    ];

    private readonly CharacterSyncPlugin app;

    public ConfigWindow(CharacterSyncPlugin app)
        : base("Character Sync###" + CharacterSyncPlugin.AppId)
    {
        this.app = app;
    }

    public override void Draw()
    {
        this.DrawHeader();

        var player = Service.Player;
        if (!player.IsLoaded)
        {
            ImGui.Text("Log in to a character to use these settings.");
            return;
        }

        var settings = Service.Settings;
        var dirty = ImGui.Checkbox("Enable syncing", ref settings.IsEnabled);
        dirty |= DrawMainCharacter(settings, player);

        ImGui.Dummy(new Vector2(5, 5));
        ImGui.TextWrapped($"The logged in character is {Describe(player)} (FFXIV_CHR{player.ContentId:X16})");
        ImGui.Dummy(new Vector2(20, 20));

        dirty |= DrawBackups(settings);

        // Non-short-circuit "|=": every checkbox is drawn every frame.
        foreach (var (file, _, label) in SyncRules.Files)
            dirty |= ImGui.Checkbox(label, ref settings.Switch(file));

        if (dirty)
        {
            settings.Save();
            Service.Log.Information("Character Sync settings saved.");
        }

        ImGui.Separator();
        if (ImGui.Button("Close"))
            this.IsOpen = false;
    }

    private static string Describe(IPlayerState player) => $"{player.CharacterName} on {player.HomeWorld.Value.Name}";

    private static bool DrawMainCharacter(CharacterSyncConfig settings, IPlayerState player)
    {
        var dirty = false;
        if (ImGui.Button("Set save data to current character"))
        {
            settings.Cid = player.ContentId;
            settings.SetName = Describe(player);
            dirty = true;
        }

        if (settings.Cid == 0)
        {
            ImGui.Text("No main character is chosen yet.");
            ImGui.Text("Press the button above while logged in on the character whose save data everyone should use.");
            return dirty;
        }

        ImGui.SameLine();
        if (ImGui.Button("Clear main character"))
        {
            settings.Cid = 0;
            settings.SetName = string.Empty;
            return true;
        }

        ImGui.TextWrapped($"Currently set to {settings.SetName} (FFXIV_CHR{settings.Cid:X16})");
        return dirty;
    }

    private static bool DrawBackups(CharacterSyncConfig settings)
    {
        var dirty = false;
        ImGui.Text("Backups to keep:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150);
        if (ImGui.InputInt("##backupCount", ref settings.BackupCount, 1, 10))
        {
            if (settings.BackupCount < 1)
                settings.BackupCount = 1;
            dirty = true;
        }

        if (ImGui.Button("Open Backups Folder"))
            ShowFolder(CharacterSyncPlugin.BackupsFolder);

        var legacy = CharacterSyncPlugin.LegacyBackupsFolder;
        if (Directory.Exists(legacy))
        {
            ImGui.SameLine();
            if (ImGui.Button("Open old plugin's backups"))
                ShowFolder(legacy);
        }

        return dirty;
    }

    /// <summary>Opens a folder in Explorer, creating it first when missing (a no-op for one that exists). Never throws.</summary>
    private static void ShowFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Dalamud.Utility.Util.OpenLink(folder);
        }
        catch (Exception ex)
        {
            Service.Log.Error(ex, "Character Sync: could not open {Folder}.", folder);
        }
    }

    private void DrawHeader()
    {
        ImGui.PushTextWrapPos();
        foreach (var line in Introduction)
            ImGui.Text(line);
        ImGui.Spacing();
        ImGui.Text(this.app.Status);
        ImGui.PopTextWrapPos();
        ImGui.Separator();
    }
}
