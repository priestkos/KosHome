using System.Globalization;

namespace KosHome.Apps.CharacterSync;

/// <summary>Log sink for the backup code, so tests/CharacterSync can run it without Dalamud.</summary>
internal interface IBackupLog
{
    void Info(string message);

    void Warn(string message);

    void Error(Exception? ex, string message);
}

/// <summary>Copies every character's .DAT files once per game start and prunes old copies. Pure file work.
/// Guarantees: a failed or empty copy never counts as a backup and never costs an old one; pruning happens only after a
/// new backup is complete and leaves exactly the newest <c>keep</c> (at least 1); a folder whose name is not a number
/// was not made here and is left alone.</summary>
internal static class BackupRotation
{
    public const string PartialSuffix = ".partial";

    /// <summary>Backs up <paramref name="xivFolder"/>'s FFXIV_CHR*/*.DAT into <paramref name="backupRoot"/>/&lt;stamp&gt;
    /// and prunes. Returns the new backup folder, or null when none was made. Never throws.</summary>
    public static string? Run(string xivFolder, string backupRoot, long stamp, int keep, IBackupLog log)
    {
        try
        {
            // The source is checked first: a start with no game folder must leave every existing backup alone.
            if (string.IsNullOrEmpty(xivFolder) || !Directory.Exists(xivFolder))
            {
                log.Error(null, $"Game user folder \"{xivFolder}\" not found: no backup made, no old backup removed.");
                return null;
            }

            var rootInfo = Directory.CreateDirectory(backupRoot);
            var stampName = stamp.ToString(CultureInfo.InvariantCulture);
            var target = Path.Combine(rootInfo.FullName, stampName);
            if (Directory.Exists(target))
            {
                log.Warn($"A backup named {stampName} is already there; this backup is skipped.");
                return null;
            }

            // Files land in "<stamp>.partial" first; only a complete copy is renamed to "<stamp>".
            var staging = target + PartialSuffix;
            int fileCount;
            try
            {
                fileCount = CopySaveFiles(xivFolder, staging);
            }
            catch
            {
                DeleteQuietly(staging, log);
                throw;
            }

            if (fileCount == 0)
            {
                DeleteQuietly(staging, log);
                log.Warn($"\"{xivFolder}\" holds no character .DAT files: no backup made, no old backup removed.");
                return null;
            }

            Directory.Move(staging, target);
            log.Info($"Character data backed up: {fileCount} files in {target}");
            Prune(rootInfo, keep, log);
            return target;
        }
        catch (Exception ex)
        {
            log.Error(ex, $"Could not backup character data files. No old backup was removed.\n{ex.Message}");
            return null;
        }
    }

    /// <summary>Deletes leftovers (".partial" folders, and empty folders older versions could leave) and all finished
    /// backups except the newest <paramref name="keep"/> (at least 1).</summary>
    public static void Prune(DirectoryInfo backupRoot, int keep, IBackupLog log)
    {
        var keepCount = keep < 1 ? 1 : keep;
        var finished = new List<(long Stamp, DirectoryInfo Dir)>();

        foreach (var dir in backupRoot.GetDirectories())
        {
            var staged = dir.Name.EndsWith(PartialSuffix, StringComparison.Ordinal);
            var digits = staged ? dir.Name[..^PartialSuffix.Length] : dir.Name;
            if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var stamp))
                continue; // not ours

            // Partial folders are never enumerated; a numbered folder with no file at any depth is a leftover too.
            if (staged || !dir.EnumerateFiles("*", SearchOption.AllDirectories).Any())
            {
                log.Info($"Deleting unfinished backup {dir.Name}");
                DeleteQuietly(dir.FullName, log);
            }
            else
            {
                finished.Add((stamp, dir));
            }
        }

        // Stable newest-first order (folders like "01" and "1" share a stamp and keep their listing order).
        var surplus = finished.OrderByDescending(entry => entry.Stamp).Skip(keepCount).Select(entry => entry.Dir);
        foreach (var dir in surplus)
        {
            log.Info($"Deleting backup {dir.Name}, over the limit of {keepCount}");
            DeleteQuietly(dir.FullName, log);
        }
    }

    private static int CopySaveFiles(string xivFolder, string destination)
    {
        var total = 0;
        foreach (var characterDir in Directory.EnumerateDirectories(xivFolder, "FFXIV_CHR*"))
        {
            var copyDir = Directory.CreateDirectory(Path.Combine(destination, Path.GetFileName(characterDir))).FullName;
            foreach (var source in Directory.EnumerateFiles(characterDir, "*.DAT"))
            {
                File.Copy(source, Path.Combine(copyDir, Path.GetFileName(source)), overwrite: true);
                total++;
            }
        }

        return total;
    }

    private static void DeleteQuietly(string folder, IBackupLog log)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex)
        {
            log.Error(ex, $"Could not delete {folder}");
        }
    }
}
