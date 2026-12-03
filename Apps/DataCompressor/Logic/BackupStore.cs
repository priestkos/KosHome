using System.Security.Cryptography;
using System.Text.Json;

namespace KosHome.Apps.DataCompressor.Logic;

/// <summary>Writes that never leave a half-written file in a mod: the new bytes go to "&lt;file&gt;.dcomp-new" next to the
/// target, are flushed to disk, and then renamed over the target in one step (a same-folder rename on NTFS).</summary>
internal static class AtomicFile
{
    public const string TempSuffix = ".dcomp-new";

    public static void Write(string target, Action<Stream> write)
    {
        var temp = target + TempSuffix;
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            MoveWithRetry(temp, target);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public static void CopyOver(string source, string target) => Write(target, s =>
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        input.CopyTo(s, 1 << 20);
    });

    public static void WriteAllBytes(string target, byte[] bytes) => Write(target, s => s.Write(bytes));

    /// <summary>The game can hold a texture open for a moment while it loads it; try a few times before giving up.</summary>
    private static void MoveWithRetry(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(150 * attempt);
            }
            catch (UnauthorizedAccessException) when (attempt < 4)
            {
                Thread.Sleep(150 * attempt);
            }
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static string Sha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}

/// <summary>One backed-up texture: the original's size and hash, and what DataCompressor last wrote over it.</summary>
public sealed class BackupFile
{
    public string Rel { get; set; } = string.Empty;
    public long OriginalSize { get; set; }
    public string OriginalSha256 { get; set; } = string.Empty;
    public long WrittenSize { get; set; }
    public string? WrittenSha256 { get; set; }
    public DateTime BackedUpUtc { get; set; }
}

/// <summary>A mod's backup: backups/&lt;mod folder&gt;/manifest.json plus files/&lt;path in the mod&gt;.</summary>
public sealed class BackupManifest
{
    public int Version { get; set; } = 1;
    public string ModDir { get; set; } = string.Empty;
    public string ModName { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public List<BackupFile> Files { get; set; } = [];
}

/// <summary>A summary row for the Backups list and for pruning.</summary>
internal sealed record BackupSummary(string ModDir, string ModName, int Files, long Bytes, DateTime CreatedUtc, DateTime UpdatedUtc);

internal sealed record RestoreResult(int Restored, IReadOnlyList<string> Conflicts, IReadOnlyList<string> Errors)
{
    public bool Complete => Conflicts.Count == 0 && Errors.Count == 0;
}

/// <summary>The original bytes of every texture DataCompressor changed, kept in the folder the user chose (one
/// sub-folder per mod, each with its own manifest.json index) until the user restores or forgets them. Rules: the first backup of a file is the original and is never overwritten by a later run;
/// a backup is complete (copied to ".partial", hash-checked, renamed) before the mod file is touched; a restore only
/// writes over a file that still holds what DataCompressor wrote (or the original), unless forced.</summary>
internal sealed class BackupStore(string root)
{
    public const string PartialSuffix = ".partial";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Root { get; } = root;

    private string ModRoot(string modDir) =>
        ModScanner.IsPlainFolderName(modDir) ? Path.Combine(Root, modDir) : throw new ArgumentException($"bad mod folder name: {modDir}");

    private string ManifestPath(string modDir) => Path.Combine(ModRoot(modDir), "manifest.json");

    private string FilePath(string modDir, string rel)
    {
        var files = Path.Combine(ModRoot(modDir), "files") + Path.DirectorySeparatorChar;
        var contained = ModScanner.ContainedRel(files, rel) ?? throw new ArgumentException($"bad path: {rel}");
        return Path.Combine(files, contained.Replace('/', Path.DirectorySeparatorChar));
    }

    public BackupManifest? Load(string modDir)
    {
        var path = ManifestPath(modDir);
        if (!File.Exists(path))
            return null;
        return JsonSerializer.Deserialize<BackupManifest>(File.ReadAllBytes(path), Json);
    }

    private void Save(BackupManifest manifest)
    {
        manifest.UpdatedUtc = DateTime.UtcNow;
        Directory.CreateDirectory(ModRoot(manifest.ModDir));
        AtomicFile.WriteAllBytes(ManifestPath(manifest.ModDir), JsonSerializer.SerializeToUtf8Bytes(manifest, Json));
    }

    /// <summary>Bytes of originals a plan would add to the store (files already backed up cost nothing).</summary>
    public long NewBackupBytes(ModPlan plan)
    {
        var have = Load(plan.Scan.ModDir)?.Files.Select(f => f.Rel).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        return plan.Changes.Where(t => !have.Contains(t.Entry.Rel)).Sum(t => t.Entry.Size);
    }

    public BackupFile? Find(string modDir, string rel) =>
        Load(modDir)?.Files.FirstOrDefault(f => string.Equals(f.Rel, rel, StringComparison.OrdinalIgnoreCase));

    /// <summary>Makes sure the original of <paramref name="rel"/> is backed up before it is replaced. Returns the entry;
    /// an existing entry is kept as it is (it holds the true original).</summary>
    public BackupFile EnsureBackup(string modDir, string modName, string modFolder, string rel)
    {
        var manifest = Load(modDir) ?? new BackupManifest { ModDir = modDir, ModName = modName, CreatedUtc = DateTime.UtcNow };
        var existing = manifest.Files.FirstOrDefault(f => string.Equals(f.Rel, rel, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return existing;

        var source = Path.Combine(modFolder, rel.Replace('/', Path.DirectorySeparatorChar));
        var target = FilePath(modDir, rel);
        var partial = target + PartialSuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var originalHash = AtomicFile.Sha256(source);
        var size = new FileInfo(source).Length;
        try
        {
            File.Copy(source, partial, overwrite: true);
            using (var check = new FileStream(partial, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                check.Flush(flushToDisk: true);
            if (!string.Equals(AtomicFile.Sha256(partial), originalHash, StringComparison.Ordinal))
                throw new IOException($"backup of {rel} does not match the original");
            File.Move(partial, target, overwrite: true);
        }
        catch
        {
            AtomicFile.TryDelete(partial);
            throw;
        }

        var entry = new BackupFile { Rel = rel, OriginalSize = size, OriginalSha256 = originalHash, BackedUpUtc = DateTime.UtcNow };
        manifest.ModName = modName;
        manifest.Files.Add(entry);
        Save(manifest);
        return entry;
    }

    /// <summary>Records what was written over the original, so a restore can tell our file from a later mod update.</summary>
    public void RecordWritten(string modDir, string rel, long size, string sha256)
    {
        var manifest = Load(modDir) ?? throw new InvalidOperationException("no backup manifest");
        var entry = manifest.Files.First(f => string.Equals(f.Rel, rel, StringComparison.OrdinalIgnoreCase));
        entry.WrittenSize = size;
        entry.WrittenSha256 = sha256;
        Save(manifest);
    }

    /// <summary>Puts every backed-up original back. A file that changed since DataCompressor wrote it (a mod update)
    /// is a conflict and is skipped unless <paramref name="force"/>. Entries restored are removed; when none remain, the
    /// mod's backup folder goes too.</summary>
    public RestoreResult Restore(string modDir, string modFolder, bool force)
    {
        var manifest = Load(modDir);
        if (manifest is null)
            return new RestoreResult(0, [], ["no backup for this mod"]);

        var conflicts = new List<string>();
        var errors = new List<string>();
        var restored = 0;
        foreach (var entry in manifest.Files.ToList())
        {
            try
            {
                var backup = FilePath(modDir, entry.Rel);
                var target = Path.Combine(modFolder, entry.Rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(backup))
                {
                    errors.Add($"{entry.Rel}: backup file missing");
                    continue;
                }

                if (!string.Equals(AtomicFile.Sha256(backup), entry.OriginalSha256, StringComparison.Ordinal))
                {
                    errors.Add($"{entry.Rel}: backup file is damaged; left in place");
                    continue;
                }

                if (File.Exists(target))
                {
                    var now = AtomicFile.Sha256(target);
                    var ours = entry.WrittenSha256 is not null && string.Equals(now, entry.WrittenSha256, StringComparison.Ordinal);
                    var original = string.Equals(now, entry.OriginalSha256, StringComparison.Ordinal);
                    if (!ours && !original && !force)
                    {
                        conflicts.Add($"{entry.Rel}: changed since DataCompressor wrote it");
                        continue;
                    }

                    if (!original)
                        AtomicFile.CopyOver(backup, target);
                }
                else
                {
                    if (!Directory.Exists(modFolder))
                    {
                        errors.Add($"{entry.Rel}: mod folder is gone");
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    AtomicFile.CopyOver(backup, target);
                }

                if (!string.Equals(AtomicFile.Sha256(target), entry.OriginalSha256, StringComparison.Ordinal))
                {
                    errors.Add($"{entry.Rel}: restored file does not match the backup");
                    continue;
                }

                manifest.Files.Remove(entry);
                File.Delete(backup);
                restored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add($"{entry.Rel}: {ex.Message}");
            }
        }

        if (manifest.Files.Count == 0)
            Forget(modDir);
        else
            Save(manifest);
        return new RestoreResult(restored, conflicts, errors);
    }

    /// <summary>Deletes a mod's backup: its compressed files become the only copy. Only what the store made is deleted
    /// (the manifest and files/); the mod's folder goes only when nothing else is left in it, because the folder is
    /// one the user chose and may hold files of his own.</summary>
    public void Forget(string modDir)
    {
        var dir = ModRoot(modDir);
        if (!Directory.Exists(dir))
            return;
        var files = Path.Combine(dir, "files");
        if (Directory.Exists(files))
            Directory.Delete(files, recursive: true);
        var manifest = ManifestPath(modDir);
        if (File.Exists(manifest))
            File.Delete(manifest);
        AtomicFile.TryDelete(manifest + AtomicFile.TempSuffix);
        if (!Directory.EnumerateFileSystemEntries(dir).Any())
            Directory.Delete(dir);
    }

    public List<BackupSummary> List()
    {
        var list = new List<BackupSummary>();
        if (!Directory.Exists(Root))
            return list;
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var name = Path.GetFileName(dir);
            try
            {
                var m = Load(name);
                if (m is null)
                    continue;
                list.Add(new BackupSummary(name, m.ModName, m.Files.Count, m.Files.Sum(f => f.OriginalSize), m.CreatedUtc, m.UpdatedUtc));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
            {
                list.Add(new BackupSummary(name, $"{name} (manifest unreadable)", 0, 0, DateTime.MinValue, DateTime.MinValue));
            }
        }

        return list.OrderBy(b => b.UpdatedUtc).ToList();
    }

    public long TotalBytes() => List().Sum(b => b.Bytes);

    /// <summary>Removes ".partial" copies left by an interrupted backup, looking only in each mod's files/ folder (the
    /// only place the store writes them). Finished backups and the user's own files are never touched here.</summary>
    public int CleanPartials()
    {
        if (!Directory.Exists(Root))
            return 0;
        var removed = 0;
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var files = Path.Combine(dir, "files");
            if (!Directory.Exists(files))
                continue;
            foreach (var file in Directory.EnumerateFiles(files, "*" + PartialSuffix, SearchOption.AllDirectories))
            {
                AtomicFile.TryDelete(file);
                removed++;
            }
        }

        return removed;
    }

    /// <summary>The oldest backups to forget, oldest first, until the rest fit in <paramref name="capBytes"/>.</summary>
    public static List<BackupSummary> PickPrune(IEnumerable<BackupSummary> backups, long capBytes)
    {
        var ordered = backups.OrderBy(b => b.UpdatedUtc).ThenBy(b => b.ModDir, StringComparer.OrdinalIgnoreCase).ToList();
        var total = ordered.Sum(b => b.Bytes);
        var pick = new List<BackupSummary>();
        foreach (var b in ordered)
        {
            if (total <= capBytes)
                break;
            pick.Add(b);
            total -= b.Bytes;
        }

        return pick;
    }

    /// <summary>Whether a run that needs <paramref name="newBackupBytes"/> more backup fits under the cap and on the disk.</summary>
    public static string? CheckRoom(long currentBytes, long newBackupBytes, long capBytes, long freeBytes, long largestFile)
    {
        const long margin = 512L * 1024 * 1024;
        if (currentBytes + newBackupBytes > capBytes)
            return $"Backups would use {Units.Bytes(currentBytes + newBackupBytes)}, over your cap of {Units.Bytes(capBytes)}. " +
                   "Raise the cap in Settings, or restore or forget older backups.";
        if (newBackupBytes + largestFile + margin > freeBytes)
            return $"Not enough free disk space: the backups need {Units.Bytes(newBackupBytes)} plus room to work, " +
                   $"and {Units.Bytes(freeBytes)} is free.";
        return null;
    }
}

internal static class Units
{
    public static string Bytes(long bytes)
    {
        var b = Math.Abs((double)bytes);
        var sign = bytes < 0 ? "-" : string.Empty;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        return b switch
        {
            >= 1024d * 1024 * 1024 => sign + (b / (1024d * 1024 * 1024)).ToString("0.00", c) + " GB",
            >= 1024d * 1024 => sign + (b / (1024d * 1024)).ToString("0.0", c) + " MB",
            >= 1024 => sign + (b / 1024d).ToString("0", c) + " KB",
            _ => sign + b.ToString("0", c) + " B",
        };
    }
}
