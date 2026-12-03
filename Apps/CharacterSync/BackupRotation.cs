using System.Globalization;

namespace KosHome.Apps.CharacterSync;

/// <summary>Where CharacterSync's log lines go. An interface so tests/CharacterSync runs the real backup code with no Dalamud.</summary>
internal interface IBackupLog
{
    void Info(string message);

    void Warn(string message);

    void Error(Exception? ex, string message);
}

/// <summary>The once-per-game-start copy of every character's .DAT files, and the pruning of old copies. Pure file work:
/// no Dalamud, no game. Rules: a failed or empty copy never counts as a backup and never costs an old one; old backups
/// are pruned only after a new one is complete, down to exactly the newest <c>keep</c> (at least 1); a folder whose name
/// is not a number was not made here and is never touched.</summary>
internal static class BackupRotation
{
    public const string PartialSuffix = ".partial";

    /// <summary>Copies <paramref name="xivFolder"/>'s FFXIV_CHR*/*.DAT into <paramref name="backupRoot"/>/&lt;stamp&gt;,
    /// then prunes. Returns the finished backup folder, or null when no backup was made.</summary>
    public static string? Run(string xivFolder, string backupRoot, long stamp, int keep, IBackupLog log)
    {
        try
        {
            // Check the source before touching any existing backup, so a failed start never costs a backup.
            if (string.IsNullOrEmpty(xivFolder) || !Directory.Exists(xivFolder))
            {
                log.Error(null, $"Could not find XIV folder \"{xivFolder}\". No backup was made and no old backup was removed.");
                return null;
            }

            var root = Directory.CreateDirectory(backupRoot);
            var name = stamp.ToString(CultureInfo.InvariantCulture);
            var finalFolder = Path.Combine(root.FullName, name);
            if (Directory.Exists(finalFolder))
            {
                log.Warn($"Backup {name} already exists, skipping this backup.");
                return null;
            }

            // Copy into "<stamp>.partial" and give it its final name only once every file is in,
            // so an interrupted or failed copy is never counted as a backup.
            var partialFolder = finalFolder + PartialSuffix;
            var copied = 0;
            try
            {
                foreach (var directory in new DirectoryInfo(xivFolder).GetDirectories("FFXIV_CHR*"))
                {
                    var characterFolder = Path.Combine(partialFolder, directory.Name);
                    Directory.CreateDirectory(characterFolder);
                    foreach (var file in directory.GetFiles("*.DAT"))
                    {
                        file.CopyTo(Path.Combine(characterFolder, file.Name), true);
                        copied++;
                    }
                }
            }
            catch
            {
                TryDeleteDirectory(partialFolder, log);
                throw;
            }

            if (copied == 0)
            {
                TryDeleteDirectory(partialFolder, log);
                log.Warn($"No character data files found in \"{xivFolder}\". No backup was made and no old backup was removed.");
                return null;
            }

            Directory.Move(partialFolder, finalFolder);
            log.Info($"Backup OK! {copied} files copied to {finalFolder}");
            Prune(root, keep, log);
            return finalFolder;
        }
        catch (Exception ex)
        {
            log.Error(ex, $"Could not backup character data files. No old backup was removed.\n{ex.Message}");
            return null;
        }
    }

    /// <summary>Removes leftovers (".partial" folders, empty folders from older versions) and every finished backup but
    /// the newest <paramref name="keep"/> (at least 1).</summary>
    public static void Prune(DirectoryInfo backupRoot, int keep, IBackupLog log)
    {
        keep = Math.Max(1, keep);
        var backups = new List<(long Stamp, DirectoryInfo Folder)>();

        foreach (var folder in backupRoot.GetDirectories())
        {
            var name = folder.Name;
            var isPartial = name.EndsWith(PartialSuffix, StringComparison.Ordinal);
            if (isPartial)
                name = name[..^PartialSuffix.Length];

            if (!long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var stamp))
                continue;

            if (isPartial || !folder.EnumerateFiles("*", SearchOption.AllDirectories).Any())
            {
                log.Info($"Removing incomplete backup {folder.Name}");
                TryDeleteDirectory(folder.FullName, log);
                continue;
            }

            backups.Add((stamp, folder));
        }

        foreach (var (_, folder) in backups.OrderByDescending(b => b.Stamp).Skip(keep))
        {
            log.Info($"Removing old backup {folder.Name} (keeping {keep})");
            TryDeleteDirectory(folder.FullName, log);
        }
    }

    private static void TryDeleteDirectory(string path, IBackupLog log)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch (Exception ex)
        {
            log.Error(ex, $"Could not delete {path}");
        }
    }
}
