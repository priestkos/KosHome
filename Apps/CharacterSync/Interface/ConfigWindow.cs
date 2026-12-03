using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace KosHome.Apps.CharacterSync.Interface;

/// <summary>Main configuration window (drawn inside KosHome's window).</summary>
internal sealed class ConfigWindow : Window
{
    private readonly CharacterSyncPlugin plugin;

    public ConfigWindow(CharacterSyncPlugin plugin)
        : base("Character Sync###Dalamud.CharacterSync")
    {
        this.plugin = plugin;
    }

    public override void Draw()
    {
        var config = Service.Configuration;

        ImGui.PushTextWrapPos();
        ImGui.Text("This window allows you to configure Character Sync.");
        ImGui.Text("Click the button below while being logged in on your main character - all logins from now on will use this character's save data!");
        ImGui.Text("None of your save data will be modified.");
        ImGui.Text("Please note that it is recommended to restart your game after changing these settings.");
        ImGui.Text("Changes are saved automatically.");
        ImGui.Spacing();
        ImGui.Text(this.plugin.Status);
        ImGui.PopTextWrapPos();
        ImGui.Separator();

        if (!Service.PlayerState.IsLoaded)
        {
            ImGui.Text("Please log in before using this plugin.");
            return;
        }

        var changed = ImGui.Checkbox("Enable syncing", ref config.IsEnabled);

        if (ImGui.Button("Set save data to current character"))
        {
            config.Cid = Service.PlayerState.ContentId;
            config.SetName = $"{Service.PlayerState.CharacterName} on {Service.PlayerState.HomeWorld.Value.Name}";
            changed = true;
        }

        if (config.Cid == 0)
        {
            ImGui.Text("No character was set as main character yet.");
            ImGui.Text("Please click the button above while being logged in on your main character.");
        }
        else
        {
            ImGui.SameLine();
            if (ImGui.Button("Clear main character"))
            {
                config.Cid = 0;
                config.SetName = string.Empty;
                changed = true;
            }
            else
            {
                ImGui.TextWrapped($"Currently set to {config.SetName} (FFXIV_CHR{config.Cid:X16})");
            }
        }

        ImGui.Dummy(new Vector2(5, 5));
        ImGui.TextWrapped(
            $"The logged in character is {Service.PlayerState.CharacterName} on {Service.PlayerState.HomeWorld.Value.Name} (FFXIV_CHR{Service.PlayerState.ContentId:X16})");
        ImGui.Dummy(new Vector2(20, 20));

        ImGui.Text("Backups to keep:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150);
        if (ImGui.InputInt("##backupCount", ref config.BackupCount, 1, 10))
        {
            config.BackupCount = Math.Max(1, config.BackupCount);
            changed = true;
        }

        if (ImGui.Button("Open Backups Folder"))
            OpenFolder(CharacterSyncPlugin.BackupDirectory);

        if (Directory.Exists(CharacterSyncPlugin.OldBackupDirectory))
        {
            ImGui.SameLine();
            if (ImGui.Button("Open old plugin's backups"))
                OpenFolder(CharacterSyncPlugin.OldBackupDirectory);
        }

        changed |= ImGui.Checkbox("Sync Hotbars", ref config.SyncHotbars);
        changed |= ImGui.Checkbox("Sync Macros", ref config.SyncMacro);
        changed |= ImGui.Checkbox("Sync Keybinds", ref config.SyncKeybind);
        changed |= ImGui.Checkbox("Sync Chatlog Settings", ref config.SyncLogfilter);
        changed |= ImGui.Checkbox("Sync Character Settings", ref config.SyncCharSettings);
        changed |= ImGui.Checkbox("Sync Keyboard Settings", ref config.SyncKeyboardSettings);
        changed |= ImGui.Checkbox("Sync Gamepad Settings", ref config.SyncGamepadSettings);
        changed |= ImGui.Checkbox("Sync Card Sets and Verminion Settings", ref config.SyncCardSets);
        changed |= ImGui.Checkbox("Sync HUD Layout (ADDON.DAT)", ref config.SyncHudLayout);

        if (changed)
        {
            config.Save();
            Service.PluginLog.Information("CS saved.");
        }

        ImGui.Separator();

        if (ImGui.Button("Close"))
            this.IsOpen = false;
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Dalamud.Utility.Util.OpenLink(path);
        }
        catch (Exception e)
        {
            Service.PluginLog.Error(e, "Failed to open {Path}.", path);
        }
    }
}
