namespace KosHome.Apps.DataCompressor.Logic;

/// <summary>The backup folder the user chooses. Nothing is compressed until one is chosen, and it must be a full path,
/// creatable and writable, and outside the Penumbra mod folder, the game install and DataCompressor's own folder (backups
/// inside a mod folder would be read by Penumbra; inside the game or plugin config folders they would be lost or wiped
/// with them).</summary>
internal static class BackupFolder
{
    public const string NoneChosenMessage = "Choose a backup folder in Settings first. Nothing is compressed until one is chosen; scanning and previews still work.";

    /// <summary>Why compressing is blocked by the folder setting, or null.</summary>
    public static string? CompressBlock(string? folder) => string.IsNullOrWhiteSpace(folder) ? NoneChosenMessage : null;

    /// <summary>Whether <paramref name="path"/> is <paramref name="root"/> itself or below it (full paths, case-insensitive,
    /// ".." resolved, so "C:\XIVMods2" is not inside "C:\XIVMods").</summary>
    public static bool IsInside(string path, string root)
    {
        var p = Trimmed(Path.GetFullPath(path));
        var r = Trimmed(Path.GetFullPath(root));
        return string.Equals(p, r, StringComparison.OrdinalIgnoreCase) ||
               p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string Trimmed(string full)
    {
        var root = Path.GetPathRoot(full) ?? string.Empty;
        return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
    }

    /// <summary>The checks that need no disk access. A forbidden root that is unknown (null) refuses: it cannot be
    /// checked.</summary>
    public static string? CheckPlace(string? path, IEnumerable<(string Label, string? Root)> forbidden)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "No folder chosen.";
        if (!Path.IsPathFullyQualified(path))
            return "Use a full path (for example D:\\DataCompressor backups).";
        try
        {
            foreach (var (label, root) in forbidden)
            {
                if (string.IsNullOrWhiteSpace(root))
                    return $"Cannot check the folder: {label} is unknown right now (is Penumbra loaded?).";
                if (IsInside(path, root))
                    return $"That folder is inside {label} ({root}). Choose a folder outside it.";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"Not a usable path: {ex.Message}";
        }

        return null;
    }

    /// <summary>Creates the folder if needed and proves it is writable with a probe file that is deleted again.</summary>
    public static string? CheckWritable(string path)
    {
        var probe = Path.Combine(path, ".dcomp-probe-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(path);
            using (var s = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                s.WriteByte(1);
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AtomicFile.TryDelete(probe);
            return $"Cannot write there: {ex.Message}";
        }
    }

    public static string? Validate(string? path, IEnumerable<(string Label, string? Root)> forbidden) =>
        CheckPlace(path, forbidden) ?? CheckWritable(path!);

    /// <summary>The folder can change only while it holds no backups; files are never moved.</summary>
    public static string? CanChange(int backupCount) =>
        backupCount <= 0 ? null :
        $"Restore or forget the {backupCount} {(backupCount == 1 ? "backup" : "backups")} first. Backups are never moved; " +
        "they stay in the folder they were made in.";
}

internal enum InstallAction
{
    None,
    Ask,
    Compress,
}

/// <summary>What happens when Penumbra reports a new mod. Automatic compresses that one mod, and only with a backup
/// folder; without one it behaves as Ask and says why.</summary>
internal static class InstallPolicy
{
    public static (InstallAction Action, string? Why) Decide(InstallMode mode, bool hasBackupFolder) => mode switch
    {
        InstallMode.Ask => (InstallAction.Ask, null),
        InstallMode.Automatic when hasBackupFolder => (InstallAction.Compress, null),
        InstallMode.Automatic => (InstallAction.Ask, "Automatic is on but no backup folder is chosen, so DataCompressor only asks. Choose one in Settings."),
        _ => (InstallAction.None, null),
    };
}
