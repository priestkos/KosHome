using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using KosHome.Apps.DataCompressor.Logic;
using KosHome.Apps.DataCompressor.Windows;

namespace KosHome.Apps.DataCompressor;

// Inside the namespace so it beats KosHome.MainWindow.
using MainWindow = KosHome.Apps.DataCompressor.Windows.MainWindow;

/// <summary>DataCompressor: shrinks the textures of installed Penumbra mods, after a preview, with a backup of every
/// file it replaces. Based on AetherPress by ShaalaXIV (MIT); the logic is rewritten (see the README for what changed).
/// <para>Nothing is written without the user's confirmation unless he turns on Automatic for new installs. One job runs
/// at a time, off the framework thread; Penumbra calls are marshalled onto it.</para></summary>
public sealed class DataCompressorPlugin : IKosApp
{
    internal const string AppId = "DataCompressor";
    private const string CommandName = "/dcomp";

    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IChatGui chat;
    private readonly INotificationManager notifications;
    private readonly WindowSystem windowSystem = new(AppId);
    private readonly MainWindow mainWindow;
    private readonly SettingsWindow settingsWindow;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Queue<(string ModDir, DateTime At)> autoQueue = new(); // framework thread only
    private readonly object planLock = new(); // scans, plans and the exclusion lists: the job and the window both use them
    private Task? job;
    private CancellationTokenSource? jobCancel;
    private volatile bool disposed;

    public DataCompressorPlugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework, IChatGui chat,
                                INotificationManager notifications, IPluginLog log)
    {
        this.pi = pi;
        this.commands = commands;
        this.framework = framework;
        this.chat = chat;
        this.notifications = notifications;
        Log = log;

        Config = AppConfig.Load<Configuration>(pi, AppId);
        var changed = ImportAetherPressOnce();
        changed |= Config.Normalize();
        if (changed)
            SaveConfig();

        var home = Path.Combine(pi.GetPluginConfigDirectory(), AppId);
        Store = new BackupStore(Path.Combine(home, "backups"));
        StagingDir = Path.Combine(home, "staging");
        Penumbra = new PenumbraBridge(pi, framework, OnModAdded);
        AetherPressLoaded = CheckAetherPress();

        mainWindow = new MainWindow(this);
        settingsWindow = new SettingsWindow(this);
        windowSystem.AddWindow(mainWindow);
        windowSystem.AddWindow(settingsWindow);
        commands.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open DataCompressor. /dcomp settings · /dcomp probe (read-only report).",
        });
        pi.ActivePluginsChanged += OnActivePluginsChanged;
        framework.Update += OnUpdate;
        StartCleanup();
    }

    internal IPluginLog Log { get; }

    internal Configuration Config { get; }

    internal BackupStore Store { get; }

    internal string StagingDir { get; }

    internal PenumbraBridge Penumbra { get; }

    /// <summary>AetherPress is installed and loaded: two compressors on the same files is unsafe, so writing is blocked.</summary>
    internal volatile bool AetherPressLoaded;

    /// <summary>The last scan's results per mod, planned with the current rules. Replaced whole, never mutated.</summary>
    internal IReadOnlyList<ModPlan> Plans { get; private set; } = [];

    private IReadOnlyList<ModScan> scans = [];

    /// <summary>Mods Penumbra reported as new while "Ask" is on (framework thread only).</summary>
    internal List<string> NewInstalls { get; } = [];

    /// <summary>Backup rows, refreshed after every job and on demand.</summary>
    internal IReadOnlyList<BackupSummary> Backups { get; private set; } = [];

    internal volatile string JobText = string.Empty;
    internal volatile string LastResult = string.Empty;
    internal int JobDone;
    internal int JobTotal;

    internal bool Busy => job is { IsCompleted: false };

    public bool MainOpen => mainWindow.IsOpen;

    public IReadOnlyList<IWindow> Windows => windowSystem.Windows;

    public void ToggleMain() => mainWindow.Toggle();

    public void OpenSettings() => settingsWindow.IsOpen = true;

    internal void SaveConfig() => AppConfig.Save(pi, AppId, Config);

    /// <summary>Changes a setting the planner reads, saves, and re-plans the last scan (window thread).</summary>
    internal void EditRules(Action<Configuration> change)
    {
        lock (planLock)
        {
            change(Config);
            Config.Normalize();
        }

        SaveConfig();
        Replan();
    }

    /// <summary>Runs on the next framework tick; dropped (the task cancels) once the app is stopping.</summary>
    private Task OnFramework(Action action) => framework.RunOnTick(action, cancellationToken: lifetime.Token);

    internal string? CannotWriteReason()
    {
        if (AetherPressLoaded)
            return "AetherPress is still loaded. Two compressors on the same files is unsafe: disable AetherPress in /xlplugins first.";
        if (!Penumbra.Ok)
            return Penumbra.Problem;
        return Busy ? "Another job is running." : null;
    }

    // ---- Settings import -------------------------------------------------------------------------------------------

    /// <summary>On the very first start (no DataCompressor.json yet), maps AetherPress's settings, reading its file only.</summary>
    private bool ImportAetherPressOnce()
    {
        if (Config.ImportedFrom is not null || File.Exists(Path.Combine(pi.GetPluginConfigDirectory(), AppId + ".json")))
            return false;
        var old = Path.Combine(pi.ConfigFile.DirectoryName!, LegacyImport.OldInternalName + ".json");
        if (!File.Exists(old))
            return false;
        try
        {
            var note = LegacyImport.Apply(File.ReadAllText(old), Config);
            if (note is null)
                return false;
            Config.ImportedFrom = $"AetherPress.json ({DateTime.Now:yyyy-MM-dd})";
            Config.ImportNote = note;
            Log.Information("DataCompressor: imported AetherPress settings: {Note}", note);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "DataCompressor: could not read AetherPress settings; using defaults");
            return false;
        }
    }

    // ---- Old plugin check ------------------------------------------------------------------------------------------

    private bool CheckAetherPress()
    {
        try
        {
            return pi.InstalledPlugins.Any(p => p.InternalName == LegacyImport.OldInternalName && p.IsLoaded);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "DataCompressor: could not list installed plugins");
            return false;
        }
    }

    /// <summary>May arrive off the framework thread; a job in progress is cancelled if AetherPress loads.</summary>
    private void OnActivePluginsChanged(IActivePluginsChangedEventArgs args) =>
        framework.RunOnFrameworkThread(() =>
        {
            if (disposed)
                return;
            try
            {
                AetherPressLoaded = CheckAetherPress();
                if (AetherPressLoaded && Busy)
                {
                    jobCancel?.Cancel();
                    LastResult = "Stopped: AetherPress was loaded. The file being written finished; the rest were left alone.";
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "DataCompressor: plugin check failed");
            }
        });

    // ---- Commands --------------------------------------------------------------------------------------------------

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "settings" or "config":
                settingsWindow.Toggle();
                break;
            case "probe":
                Probe();
                break;
            default:
                mainWindow.Toggle();
                break;
        }
    }

    /// <summary>Read-only: what DataCompressor can see. Writes nothing.</summary>
    private void Probe()
    {
        Penumbra.Check();
        var dir = Penumbra.ModDirectory();
        var mods = Penumbra.Mods();
        var backups = SafeBackups();
        Print($"Penumbra: {Penumbra.Problem ?? "OK"} (API {Penumbra.Version.Breaking}.{Penumbra.Version.Feature}); mod folder: {dir ?? "unknown"}; " +
              $"{mods.Count} mods; AetherPress loaded: {(AetherPressLoaded ? "yes, writing blocked" : "no")}; " +
              $"backups: {backups.Count} mods, {Units.Bytes(backups.Sum(b => b.Bytes))} of {Config.BackupCapGb} GB; " +
              $"settings imported: {Config.ImportedFrom ?? "no"}.");
    }

    private void Print(string message)
    {
        chat.Print($"[DataCompressor] {message}");
        Log.Information(message);
    }

    internal void Notify(string title, string content, NotificationType type) =>
        framework.RunOnFrameworkThread(() =>
        {
            if (!disposed)
                notifications.AddNotification(new Notification { Title = title, Content = content, Type = type, InitialDuration = TimeSpan.FromSeconds(10) });
        });

    // ---- New installs ----------------------------------------------------------------------------------------------

    /// <summary>Penumbra's ModAdded: the new mod's folder name. Can arrive on any thread.</summary>
    private void OnModAdded(string modDir) =>
        framework.RunOnFrameworkThread(() =>
        {
            if (disposed || !ModScanner.IsPlainFolderName(modDir))
                return;
            try
            {
                switch (Config.OnInstall)
                {
                    case InstallMode.Ask:
                        if (!NewInstalls.Contains(modDir, StringComparer.OrdinalIgnoreCase))
                            NewInstalls.Add(modDir);
                        Notify("New Penumbra mod", $"{modDir}: open DataCompressor to preview its textures.", NotificationType.Info);
                        break;
                    case InstallMode.Automatic:
                        // A short wait so Penumbra (or the user, for a mod made by hand) finishes with the folder first.
                        autoQueue.Enqueue((modDir, DateTime.UtcNow.AddSeconds(15)));
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "DataCompressor: ModAdded handling failed");
            }
        });

    /// <summary>Starts queued automatic runs one at a time (framework thread).</summary>
    private void OnUpdate(IFramework _)
    {
        if (autoQueue.Count == 0 || Busy || disposed)
            return;
        var (modDir, at) = autoQueue.Peek();
        if (DateTime.UtcNow < at)
            return;
        autoQueue.Dequeue();
        if (Config.OnInstall != InstallMode.Automatic)
            return;
        if (CannotWriteReason() is { } why)
        {
            Notify("DataCompressor", $"{modDir} was not compressed: {why}", NotificationType.Warning);
            return;
        }

        var mods = Penumbra.Mods();
        var root = Penumbra.ModDirectory();
        if (root is null || !mods.TryGetValue(modDir, out var name))
            return;
        StartJob($"New install: {name}", ct => ScanAndApplyAsync(root, modDir, name, ct));
    }

    private async Task ScanAndApplyAsync(string root, string modDir, string name, CancellationToken ct)
    {
        var scan = ModScanner.Scan(root, modDir, name, ct);
        ModPlan plan;
        lock (planLock)
            plan = Planner.PlanMod(scan, Config);
        MergeScans([scan]);
        if (plan.ChangeCount == 0)
        {
            LastResult = $"{name}: nothing to compress.";
            return;
        }

        await ApplyPlansAsync(root, [plan], ct).ConfigureAwait(false);
    }

    // ---- Jobs ------------------------------------------------------------------------------------------------------

    private bool StartJob(string title, Func<CancellationToken, Task> work)
    {
        if (Busy || disposed)
            return false;
        jobCancel?.Dispose();
        jobCancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = jobCancel.Token;
        JobText = title;
        JobDone = JobTotal = 0;
        job = Task.Run(async () =>
        {
            try
            {
                await work(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (string.IsNullOrEmpty(LastResult) || !LastResult.StartsWith("Stopped", StringComparison.Ordinal))
                    LastResult = "Cancelled. Files already written are backed up; the rest were left alone.";
            }
            catch (Exception ex)
            {
                LastResult = $"Failed: {ex.Message}";
                Log.Error(ex, "DataCompressor job failed");
            }
            finally
            {
                Applier.CleanStaging(StagingDir);
                JobText = string.Empty;
                Backups = SafeBackups();
            }
        }, CancellationToken.None);
        return true;
    }

    internal void CancelJob() => jobCancel?.Cancel();

    /// <summary>Scans mods (read-only) and plans them with the current rules.</summary>
    internal bool StartScan(string title, string modsRoot, IReadOnlyList<(string Dir, string Name)> mods, bool replace) =>
        StartJob(title, ct =>
        {
            var list = new List<ModScan>();
            JobTotal = mods.Count;
            for (var i = 0; i < mods.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                JobDone = i;
                JobText = $"Scanning {i + 1}/{mods.Count}: {mods[i].Name}";
                list.Add(ModScanner.Scan(modsRoot, mods[i].Dir, mods[i].Name, ct));
            }

            if (replace)
            {
                lock (planLock)
                    scans = list;
                Replan();
            }
            else
            {
                MergeScans(list);
            }

            List<ModPlan> plans;
            lock (planLock)
                plans = list.Select(s => Planner.PlanMod(s, Config)).ToList();
            LastResult = $"Scanned {list.Count} mod(s): {plans.Sum(p => p.ChangeCount)} texture(s) can shrink, saving {Units.Bytes(plans.Sum(p => p.Saving))}.";
            return Task.CompletedTask;
        });

    private void MergeScans(IReadOnlyList<ModScan> fresh)
    {
        lock (planLock)
        {
            var byDir = scans.ToDictionary(s => s.ModDir, StringComparer.OrdinalIgnoreCase);
            foreach (var s in fresh)
                byDir[s.ModDir] = s;
            scans = byDir.Values.ToList();
        }

        Replan();
    }

    /// <summary>Re-plans the last scans with the current rules (cheap: no file access). Call after a rule changes.</summary>
    internal void Replan()
    {
        lock (planLock)
            Plans = scans.Select(s => Planner.PlanMod(s, Config)).OrderByDescending(p => p.Saving).ThenBy(p => p.Scan.ModName).ToList();
    }

    /// <summary>Forgets the scan results (the list empties).</summary>
    internal void ClearScans()
    {
        lock (planLock)
        {
            scans = [];
            Plans = [];
        }
    }

    /// <summary>Applies the given plans after the room check. Called only after the user confirmed the preview (or for
    /// Automatic installs).</summary>
    internal bool StartApply(string modsRoot, IReadOnlyList<ModPlan> plans) =>
        StartJob($"Compressing {plans.Count} mod(s)", ct => ApplyPlansAsync(modsRoot, plans, ct));

    private async Task ApplyPlansAsync(string modsRoot, IReadOnlyList<ModPlan> plans, CancellationToken ct)
    {
        if (CannotWriteReasonExceptBusy() is { } why)
        {
            LastResult = why;
            return;
        }

        // Room for the backups: only originals not backed up yet count.
        long needed = 0, largest = 0;
        foreach (var p in plans)
        {
            needed += Store.NewBackupBytes(p);
            largest = Math.Max(largest, p.Changes.Select(t => t.Entry.Size).DefaultIfEmpty(0).Max());
        }

        var free = FreeBytes(Store.Root);
        var room = BackupStore.CheckRoom(Store.TotalBytes(), needed, (long)Config.BackupCapGb << 30, free, largest);
        if (room is not null)
        {
            LastResult = "Nothing was written. " + room;
            return;
        }

        var results = new List<ApplyResult>();
        JobTotal = plans.Count;
        for (var i = 0; i < plans.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (AetherPressLoaded)
                throw new OperationCanceledException();
            JobDone = i;
            var plan = plans[i];
            var folder = Path.Combine(modsRoot, plan.Scan.ModDir);
            ApplyResult result;
            try
            {
                result = await Applier.ApplyAsync(plan, folder, Store, Penumbra, StagingDir, s => JobText = s, ct).ConfigureAwait(false);
            }
            finally
            {
                // Penumbra re-reads the mod even after a cancel, so it never serves a stale file list.
                try
                {
                    await OnFramework(() => Penumbra.Reload(plan.Scan.ModDir)).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            results.Add(result);
            foreach (var f in result.Files.Where(f => !f.Written))
                Log.Warning("DataCompressor: {Mod}/{File} kept: {Why}", plan.Scan.ModName, f.Rel, f.Message);
            MergeScans([ModScanner.Scan(modsRoot, plan.Scan.ModDir, plan.Scan.ModName, CancellationToken.None)]);
        }

        await OnFramework(() => Penumbra.Redraw(Config.Redraw)).ConfigureAwait(false);
        var written = results.Sum(r => r.Written);
        var failed = results.Sum(r => r.Failed);
        LastResult = $"Compressed {written} texture(s) in {results.Count(r => r.Written > 0)} mod(s), saved {Units.Bytes(results.Sum(r => r.Saved))}" +
                     (failed > 0 ? $"; {failed} kept as they were (details in /xllog)." : ".");
        Notify("DataCompressor", LastResult, failed > 0 ? NotificationType.Warning : NotificationType.Success);
    }

    private string? CannotWriteReasonExceptBusy() =>
        AetherPressLoaded ? "AetherPress is still loaded; disable it in /xlplugins first." : Penumbra.Ok ? null : Penumbra.Problem;

    /// <summary>Restores mods from their backups. Conflicting files (changed since) are skipped unless forced.</summary>
    internal bool StartRestore(string modsRoot, IReadOnlyList<string> modDirs, bool force) =>
        StartJob($"Restoring {modDirs.Count} mod(s)", async ct =>
        {
            if (CannotWriteReasonExceptBusy() is { } why)
            {
                LastResult = why;
                return;
            }

            int restored = 0, conflicts = 0, errors = 0;
            JobTotal = modDirs.Count;
            for (var i = 0; i < modDirs.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                JobDone = i;
                JobText = $"Restoring {i + 1}/{modDirs.Count}: {modDirs[i]}";
                var r = Store.Restore(modDirs[i], Path.Combine(modsRoot, modDirs[i]), force);
                restored += r.Restored;
                conflicts += r.Conflicts.Count;
                errors += r.Errors.Count;
                foreach (var line in r.Conflicts.Concat(r.Errors))
                    Log.Warning("DataCompressor restore {Mod}: {Line}", modDirs[i], line);
                var dir = modDirs[i];
                await OnFramework(() => Penumbra.Reload(dir)).ConfigureAwait(false);
            }

            await OnFramework(() => Penumbra.Redraw(Config.Redraw)).ConfigureAwait(false);
            LastResult = $"Restored {restored} texture(s)" +
                         (conflicts > 0 ? $"; {conflicts} changed since DataCompressor wrote them and were skipped (Restore anyway to force)" : string.Empty) +
                         (errors > 0 ? $"; {errors} error(s), see /xllog" : string.Empty) + ".";
            Notify("DataCompressor", LastResult, conflicts + errors > 0 ? NotificationType.Warning : NotificationType.Success);
        });

    /// <summary>Forgets backups (the compressed files become the only copy).</summary>
    internal bool StartForget(IReadOnlyList<string> modDirs) =>
        StartJob($"Forgetting {modDirs.Count} backup(s)", ct =>
        {
            foreach (var d in modDirs)
            {
                ct.ThrowIfCancellationRequested();
                Store.Forget(d);
            }

            LastResult = $"Forgot {modDirs.Count} backup(s).";
            return Task.CompletedTask;
        });

    internal void RefreshBackups() => Backups = SafeBackups();

    private List<BackupSummary> SafeBackups()
    {
        try
        {
            return Store.List();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "DataCompressor: could not list backups");
            return [];
        }
    }

    private static long FreeBytes(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Leftovers from an interrupted run: ".partial" backups, staging files, "*.dcomp-new" in backed-up mods.</summary>
    private void StartCleanup()
    {
        var modsRoot = Penumbra.ModDirectory();
        StartJob("Tidying up", ct =>
        {
            Store.CleanPartials();
            Applier.CleanStaging(StagingDir);
            if (modsRoot is not null)
            {
                foreach (var b in Store.List())
                {
                    ct.ThrowIfCancellationRequested();
                    if (ModScanner.IsPlainFolderName(b.ModDir))
                        Applier.CleanTemps(Path.Combine(modsRoot, b.ModDir));
                }
            }

            return Task.CompletedTask;
        });
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= OnUpdate;
        pi.ActivePluginsChanged -= OnActivePluginsChanged;
        commands.RemoveHandler(CommandName);
        lifetime.Cancel();
        try
        {
            // A file in flight finishes its atomic replace; cancellation stops the job between files.
            // Framework calls it queued are dropped by the cancelled token, so this does not wait on this thread.
            job?.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
        }

        windowSystem.RemoveAllWindows();
        Penumbra.Dispose();
        jobCancel?.Dispose();
        lifetime.Dispose();
    }
}
