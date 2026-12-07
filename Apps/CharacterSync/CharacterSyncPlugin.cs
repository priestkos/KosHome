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
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using OpenFileMode = FFXIVClientStructs.FFXIV.Client.System.File.OpenFileMode;

namespace KosHome.Apps.CharacterSync;

/// <summary>Character Sync: every character loads the main character's hotbars, macros, keybinds and settings, because
/// the game's opening of a save file is redirected to the main character's FFXIV_CHR folder.
/// <para>Safety rule (<see cref="SyncRules.PlanStart"/>): the redirect is installed only when the app starts while no
/// character is logged in. Started mid-game, it waits for the next game start, since the logged-in character's data
/// would otherwise be saved over the main character's files.</para></summary>
public sealed class CharacterSyncPlugin : IKosApp
{
    /// <summary>The standalone plugin's internal name, kept as the app id: settings file, backup folder, window id.</summary>
    internal const string AppId = "Dalamud.CharacterSync";

    private const string ChatCommand = "/csync";
    private const string StatusIdle = "Not syncing this session.";
    private const string StatusActive = "Syncing is active this session.";
    private const string StatusStartedLoggedIn =
        "Not syncing this session: Character Sync started while a character was logged in. It starts with the next game start.";
    private const string StatusHookFailed =
        "Not syncing this session: the game's file loading could not be hooked (see /xllog).";
    private const string StatusBackupFailed =
        "Not syncing this session: the character data backup failed (see /xllog). It is tried again at the next start.";

    // Per game process, not per app start: switching the app off and on at the title screen must not back up twice.
    private static bool backupTakenThisProcess;

    private readonly ConfigWindow window;
    private Hook<OpenFileFn>? openFileHook;

    public CharacterSyncPlugin(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        pluginInterface.Create<Service>();
        Service.Log = log;
        Service.Settings = AppConfig.Load<CharacterSyncConfig>(Service.PluginInterface, AppId);

        this.window = new ConfigWindow(this);
        Service.Commands.AddHandler(ChatCommand, new CommandInfo((_, _) => this.window.Toggle())
        {
            HelpMessage = "Opens the Character Sync settings.",
            ShowInHelp = true,
        });

        var settings = Service.Settings;
        var plan = SyncRules.PlanStart(Service.Client.IsLoggedIn, settings.IsEnabled, settings.Cid, backupTakenThisProcess);
        if (plan.WarnRestartNeeded)
            Notify(NotificationType.Warning, "Restart required!",
                   "Character Sync was started with a character logged in and stays off until the game is restarted.");

        if (!plan.InstallHook)
        {
            this.Status = StatusStartedLoggedIn;
            return;
        }

        // Fail closed: the redirect is installed only after this game start's backup exists (or one was already made
        // this process). A failed backup is not counted, so the next start of the app tries again.
        var outcome = SyncRules.BeginSession(plan, backupTakenThisProcess, TakeBackup);
        backupTakenThisProcess = outcome.BackedUpThisProcess;
        if (outcome.BackupFailed)
        {
            this.Status = StatusBackupFailed;
            if (settings.IsEnabled) // the status line always says it; the toast is only for users who turned syncing on
                Notify(NotificationType.Error, "Sync off: backup failed",
                       "Character Sync could not back up the character data files and syncs nothing this session. Details are in /xllog.");
            return;
        }

        if (outcome.InstallHook)
            this.InstallHook();
    }

    // The exact shape of FFXIVClientStructs' FileInterface.OpenFile.
    private unsafe delegate byte OpenFileFn(FileInterface* fileInterface, char* widePath, OpenFileMode mode);

    /// <summary>This app's backups: pluginConfigs/KosHome/Dalamud.CharacterSync/backups.</summary>
    internal static string BackupsFolder => Path.Combine(Service.PluginInterface.GetPluginConfigDirectory(), AppId, "backups");

    /// <summary>The standalone plugin's backups (pluginConfigs/Dalamud.CharacterSync/backups). Only ever opened for
    /// viewing; the app never writes, prunes or deletes there.</summary>
    internal static string LegacyBackupsFolder => Path.Combine(Service.PluginInterface.ConfigFile.DirectoryName!, AppId, "backups");

    /// <summary>One line for the window: is the redirect active this session, and if not, why.</summary>
    internal string Status { get; private set; } = StatusIdle;

    public bool MainOpen => this.window.IsOpen;

    public IReadOnlyList<IWindow> Windows => [this.window];

    public void ToggleMain() => this.window.Toggle();

    public void OpenSettings() => this.window.IsOpen = true;

    public void Dispose()
    {
        this.openFileHook?.Dispose();
        this.openFileHook = null;
        Service.Commands.RemoveHandler(ChatCommand);
    }

    private static void Notify(NotificationType type, string shortText, string text) =>
        Service.Notifications.AddNotification(new Notification
        {
            Type = type,
            Content = text,
            MinimizedText = shortText,
            InitialDuration = TimeSpan.FromMinutes(1),
        });

    /// <summary>True only when a new backup folder was made (BackupRotation.Run returns null on any failure).</summary>
    private static unsafe bool TakeBackup()
    {
        var framework = GameFramework.Instance();
        var userFolder = framework is null ? string.Empty : framework->UserPathString;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return BackupRotation.Run(userFolder, BackupsFolder, now, Service.Settings.BackupCount, new DalamudBackupLog()) is not null;
    }

    private static bool IsShared(string datName) =>
        SyncRules.FileFor(datName) is { } file && Service.Settings.Switch(file);

    private unsafe void InstallHook()
    {
        try
        {
            // Resolved by Dalamud's copy of ClientStructs at game start, so it tracks their signature for this game build.
            var target = FileInterface.Addresses.OpenFile.Value;
            if (target == 0)
                throw new InvalidOperationException("FileInterface.OpenFile has no address in FFXIVClientStructs.");

            Service.Log.Verbose($"Character Sync: hooking FileInterface.OpenFile at {target:X}");
            this.openFileHook = Service.GameInterop.HookFromAddress<OpenFileFn>(target, this.OnOpenFile);
            this.openFileHook.Enable();
            this.Status = StatusActive;
        }
        catch (Exception ex)
        {
            this.Status = StatusHookFailed;
            Service.Log.Error(ex, "Character Sync: hooking FileInterface.OpenFile failed; no character data is synced this session.");
            Notify(NotificationType.Error, "Sync unavailable",
                   "Character Sync could not hook the game's file loading and syncs nothing this session. Details are in /xllog.");
        }
    }

    // Runs for every file the game opens: cheap checks first, no string until the path names an FFXIV_CHR folder, and
    // nothing may escape (an exception here would reach the game).
    private unsafe byte OnOpenFile(FileInterface* self, char* rawPath, OpenFileMode openMode)
    {
        try
        {
            var settings = Service.Settings;
            if (rawPath != null && settings.IsEnabled && settings.Cid != 0)
            {
                var pathView = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(rawPath);
                if (SavePathRedirect.MightBeSaveFile(pathView)
                    && SavePathRedirect.TryRewrite(new string(pathView), settings.Cid, IsShared, out var redirected))
                {
                    Service.Log.Debug($"Character Sync: opening {redirected}");

                    // A pinned .NET string ends in '\0' and cannot move until the original call returns.
                    fixed (char* redirectedPtr = redirected)
                        return this.openFileHook!.Original(self, redirectedPtr, openMode);
                }
            }
        }
        catch (Exception ex)
        {
            Service.Log.Error(ex, "Character Sync: save-file redirect failed; the file opens unchanged.");
        }

        return this.openFileHook!.Original(self, rawPath, openMode);
    }

    private sealed class DalamudBackupLog : IBackupLog
    {
        public void Info(string message) => Service.Log.Information(message);

        public void Warn(string message) => Service.Log.Warning(message);

        public void Error(Exception? ex, string message) => Service.Log.Error(ex, message);
    }
}
