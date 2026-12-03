using System.Runtime.InteropServices;
using Dalamud.Game.Command;
using Dalamud.Hooking;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using KosHome.Apps.CharacterSync.Config;
using KosHome.Apps.CharacterSync.Interface;
using FileInterface = FFXIVClientStructs.FFXIV.Client.System.File.FileInterface;
using OpenFileMode = FFXIVClientStructs.FFXIV.Client.System.File.OpenFileMode;

namespace KosHome.Apps.CharacterSync;

/// <summary>Character Data Sync (goat and Franz, then X'pahtalo; fixed in priestkos/Dalamud.CharacterSync@688a696):
/// every character loads the main character's hotbars, macros, keybinds and settings by redirecting the game's save-file
/// opens to the main character's FFXIV_CHR folder.
/// <para>The standalone plugin hooked only when loaded with the game. As an app it can start at any time, so the rule is
/// "no character is logged in": once a character's files are loaded, redirecting would make the game save that
/// character's data over the main character's files.</para></summary>
public sealed class CharacterSyncPlugin : IKosApp
{
    /// <summary>The old plugin's InternalName: config file name and the "old plugin still loaded" check.</summary>
    internal const string AppId = "Dalamud.CharacterSync";
    private const string CommandName = "/pcharsync";

    // Once per game start: the app may be switched off and on, and each start at the title screen would copy again.
    private static bool backedUpThisSession;

    private readonly ConfigWindow configWindow;
    private Hook<FileInterfaceOpenFileDelegate>? openFileHook;

    public CharacterSyncPlugin(IDalamudPluginInterface interf, IPluginLog logger)
    {
        interf.Create<Service>();
        Service.PluginLog = logger;
        Service.Configuration = AppConfig.Load<CharacterSyncConfig>(Service.Interface, AppId);

        this.configWindow = new ConfigWindow(this);
        Service.CommandManager.AddHandler(CommandName, new CommandInfo(this.OnChatCommand)
        {
            HelpMessage = "Open the Character Sync configuration.",
            ShowInHelp = true,
        });

        if (Service.ClientState.IsLoggedIn)
        {
            this.Status = "Not syncing this session: Character Sync started while a character was logged in. It starts with the next game start.";
            if (Service.Configuration.IsEnabled && Service.Configuration.Cid != 0)
            {
                Service.NotificationManager.AddNotification(new Notification
                {
                    Content = "Character Sync started while you were logged in, so it is not syncing this session. It starts with your next game start.",
                    MinimizedText = "Restart required!",
                    Type = NotificationType.Warning,
                    InitialDuration = TimeSpan.FromSeconds(60),
                });
            }

            return;
        }

        if (!backedUpThisSession)
        {
            backedUpThisSession = true;
            this.AttemptBackup();
        }

        this.EnableFunctionality();
    }

    // Must match FFXIVClientStructs' FileInterface.OpenFile exactly: byte OpenFile(FileInterface*, char* widePath, OpenFileMode).
    private unsafe delegate byte FileInterfaceOpenFileDelegate(FileInterface* fileInterface, char* widePath, OpenFileMode mode);

    /// <summary>Where this app keeps its backups: pluginConfigs/KosHome/Dalamud.CharacterSync/backups.</summary>
    internal static string BackupDirectory => Path.Combine(Service.Interface.GetPluginConfigDirectory(), AppId, "backups");

    /// <summary>Where the standalone plugin kept its backups; left in place, never pruned by the app.</summary>
    internal static string OldBackupDirectory => Path.Combine(Service.Interface.ConfigFile.DirectoryName!, AppId, "backups");

    /// <summary>Whether save files are being redirected this session, and why not; shown in the window.</summary>
    internal string Status { get; private set; } = "Not syncing this session.";

    public bool MainOpen => this.configWindow.IsOpen;

    public IReadOnlyList<IWindow> Windows => [this.configWindow];

    public void ToggleMain() => this.configWindow.Toggle();

    public void OpenSettings() => this.configWindow.IsOpen = true;

    public void Dispose()
    {
        this.openFileHook?.Dispose();
        this.openFileHook = null;
        Service.CommandManager.RemoveHandler(CommandName);
    }

    private void OnChatCommand(string command, string arguments) => this.configWindow.Toggle();

    private void AttemptBackup()
    {
        var xivFolderPath = string.Empty;
        unsafe
        {
            var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
            if (framework is not null)
                xivFolderPath = framework->UserPathString;
        }

        BackupRotation.Run(xivFolderPath, BackupDirectory, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                           Service.Configuration.BackupCount, new PluginBackupLog());
    }

    private unsafe void EnableFunctionality()
    {
        try
        {
            // Resolved by Dalamud's FFXIVClientStructs at game start, so it follows ClientStructs' signature
            // instead of a private one that breaks whenever the calling code is recompiled.
            var address = FileInterface.Addresses.OpenFile.Value;
            if (address == 0)
                throw new InvalidOperationException("FFXIVClientStructs could not resolve FileInterface.OpenFile.");

            Service.PluginLog.Verbose($"FileInterface.OpenFile @ {address:X}");
            this.openFileHook = Service.Interop.HookFromAddress<FileInterfaceOpenFileDelegate>(address, this.OpenFileDetour);
            this.openFileHook.Enable();
            this.Status = "Syncing is active this session.";
        }
        catch (Exception ex)
        {
            this.Status = "Not syncing this session: the game's file loading could not be hooked (see /xllog).";
            Service.PluginLog.Error(ex, "Could not hook FileInterface.OpenFile, character data will not be synced.");
            Service.NotificationManager.AddNotification(new Notification
            {
                Content = "Character Sync could not hook the game's file loading, so nothing will be synced this session. See /xllog for details.",
                MinimizedText = "Sync unavailable",
                Type = NotificationType.Error,
                InitialDuration = TimeSpan.FromSeconds(60),
            });
        }
    }

    private unsafe byte OpenFileDetour(FileInterface* fileInterface, char* widePath, OpenFileMode mode)
    {
        try
        {
            if (Service.Configuration.IsEnabled && Service.Configuration.Cid != 0 && widePath != null)
            {
                var path = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(widePath);
                if (SavePathRedirect.MightBeSaveFile(path) &&
                    SavePathRedirect.TryRewrite(path.ToString(), Service.Configuration.Cid, PerformRewrite, out var newPath))
                {
                    Service.PluginLog.Debug("REWRITE: " + newPath);

                    // The pinned string is null-terminated and stays valid for the whole original call.
                    fixed (char* pNewPath = newPath)
                    {
                        return this.openFileHook!.Original(fileInterface, pNewPath, mode);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error(ex, "ERROR in OpenFileDetour");
        }

        return this.openFileHook!.Original(fileInterface, widePath, mode);
    }

    private static bool PerformRewrite(string datName)
    {
        var c = Service.Configuration;
        return datName switch
        {
            "HOTBAR.DAT" => c.SyncHotbars,
            "MACRO.DAT" => c.SyncMacro,
            "KEYBIND.DAT" => c.SyncKeybind,
            "LOGFLTR.DAT" => c.SyncLogfilter,
            "COMMON.DAT" => c.SyncCharSettings,
            "CONTROL0.DAT" => c.SyncKeyboardSettings,
            "CONTROL1.DAT" => c.SyncGamepadSettings,
            "GS.DAT" => c.SyncCardSets,
            "ADDON.DAT" => c.SyncHudLayout,
            _ => false,
        };
    }

    private sealed class PluginBackupLog : IBackupLog
    {
        public void Info(string message) => Service.PluginLog.Information(message);

        public void Warn(string message) => Service.PluginLog.Warning(message);

        public void Error(Exception? ex, string message) => Service.PluginLog.Error(ex, message);
    }
}
