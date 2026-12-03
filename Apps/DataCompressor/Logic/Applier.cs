namespace KosHome.Apps.DataCompressor.Logic;

/// <summary>Turns a plain BGRA .tex into a BC7 .tex with a full mip chain. In the game this is Penumbra's
/// ConvertTextureFile IPC; the tests use a fake.</summary>
internal interface ITexConverter
{
    Task ToBc7Async(string input, string output, CancellationToken cancel);
}

internal sealed record FileOutcome(string Rel, bool Written, string Message, long Before, long After);

internal sealed record ApplyResult(string ModDir, IReadOnlyList<FileOutcome> Files)
{
    public int Written => Files.Count(f => f.Written);

    public int Failed => Files.Count(f => !f.Written);

    public long Saved => Files.Where(f => f.Written).Sum(f => f.Before - f.After);
}

/// <summary>Carries out one mod's plan, one file at a time. For each file: check it is unchanged since the preview,
/// build the new texture in the staging folder and check it, back up the original (copied and hash-checked), then
/// replace the mod file atomically and hash-check the result. A file that fails at any step keeps its original; a
/// cancel takes effect between files, never inside one.</summary>
internal static class Applier
{
    public static async Task<ApplyResult> ApplyAsync(ModPlan plan, string modFolder, BackupStore store, ITexConverter converter,
                                                     string stagingDir, Action<string>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(stagingDir);
        CleanTemps(modFolder);
        var outcomes = new List<FileOutcome>();
        var changes = plan.Changes.ToList();
        for (var i = 0; i < changes.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var t = changes[i];
            progress?.Invoke($"{plan.Scan.ModName}: {i + 1}/{changes.Count} {t.Entry.Rel}");
            outcomes.Add(await ApplyFileAsync(plan.Scan, t, modFolder, store, converter, stagingDir, cancel).ConfigureAwait(false));
        }

        return new ApplyResult(plan.Scan.ModDir, outcomes);
    }

    private static async Task<FileOutcome> ApplyFileAsync(ModScan mod, TexPlan t, string modFolder, BackupStore store, ITexConverter converter,
                                                          string stagingDir, CancellationToken cancel)
    {
        var rel = t.Entry.Rel;
        var path = Path.Combine(modFolder, rel.Replace('/', Path.DirectorySeparatorChar));
        FileOutcome Fail(string why) => new(rel, false, why, t.Entry.Size, t.Entry.Size);

        var temps = new List<string>();
        string Temp()
        {
            var p = Path.Combine(stagingDir, Guid.NewGuid().ToString("N") + ".tex");
            temps.Add(p);
            return p;
        }

        try
        {
            if (!Unchanged(path, t.Entry))
                return Fail("changed since the preview; scan again");

            // A file with a backup may be processed again only while it still holds our output or the original;
            // anything else is a newer version of the mod, and its backup would restore the old one.
            if (store.Find(mod.ModDir, rel) is { } existing)
            {
                var now = AtomicFile.Sha256(path);
                if (!string.Equals(now, existing.WrittenSha256, StringComparison.Ordinal) &&
                    !string.Equals(now, existing.OriginalSha256, StringComparison.Ordinal))
                    return Fail("its backup is from an older version of the mod; restore or forget this mod's backup first");
            }

            // 1. Build the new file outside the mod.
            var info = t.Entry.Info!;
            string output;
            switch (t.Steps)
            {
                case PlanSteps.DropOnly:
                    output = Temp();
                    Drop(path, info, t.Drop, output);
                    break;
                case PlanSteps.ConvertOnly:
                    output = Temp();
                    await converter.ToBc7Async(path, output, cancel).ConfigureAwait(false);
                    break;
                case PlanSteps.DropThenConvert:
                {
                    var smaller = Temp();
                    Drop(path, info, t.Drop, smaller);
                    output = Temp();
                    await converter.ToBc7Async(smaller, output, cancel).ConfigureAwait(false);
                    break;
                }
                case PlanSteps.ConvertThenDrop:
                {
                    var converted = Temp();
                    await converter.ToBc7Async(path, converted, cancel).ConfigureAwait(false);
                    var full = TexFile.ReadInfo(converted, out var convError) ?? throw new InvalidDataException($"converter output: {convError}");
                    if (!full.IsRegular || full.UsableMips <= t.Drop || full.Width != info.Width || full.Height != info.Height)
                        throw new InvalidDataException("converter output has no smaller levels");
                    output = Temp();
                    Drop(converted, full, t.Drop, output);
                    break;
                }
                default:
                    return Fail("nothing to do");
            }

            // 2. Check what was built before anything in the mod changes.
            var made = TexFile.ReadInfo(output, out var error);
            if (made is null)
                return Fail($"the new texture is unreadable: {error}");
            if (made.Format != t.NewFormat || made.Width != t.NewWidth || made.Height != t.NewHeight || !made.IsRegular)
                return Fail($"the new texture is not what was planned ({TexFile.FormatName(made.Format)} {made.Width}x{made.Height})");
            var newSize = new FileInfo(output).Length;
            if (newSize >= t.Entry.Size)
                return Fail("the new texture is not smaller; original kept");

            // 3. Back up the original (no-op when this file's original is already backed up).
            cancel.ThrowIfCancellationRequested();
            store.EnsureBackup(mod.ModDir, mod.ModName, modFolder, rel);

            // 4. Replace atomically, then prove the mod now holds exactly the new bytes.
            if (!Unchanged(path, t.Entry))
                return Fail("changed while it was being converted; original kept");
            var newHash = AtomicFile.Sha256(output);
            AtomicFile.CopyOver(output, path);
            var written = AtomicFile.Sha256(path);
            if (!string.Equals(written, newHash, StringComparison.Ordinal))
                return Fail("the written file does not match; restore this mod");
            store.RecordWritten(mod.ModDir, rel, newSize, written);
            return new FileOutcome(rel, true, t.Reason, t.Entry.Size, newSize);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
        finally
        {
            foreach (var temp in temps)
                AtomicFile.TryDelete(temp);
        }
    }

    private static void Drop(string source, TexInfo info, int drop, string output)
    {
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        TexFile.WriteWithoutTopMips(source, info, drop, stream);
    }

    /// <summary>Same size and write time as when it was scanned.</summary>
    private static bool Unchanged(string path, TexEntry entry)
    {
        var fi = new FileInfo(path);
        return fi.Exists && fi.Length == entry.Size && fi.LastWriteTimeUtc == entry.WriteUtc;
    }

    /// <summary>Deletes "*.dcomp-new" files an interrupted write left in a mod folder.</summary>
    public static int CleanTemps(string modFolder)
    {
        if (!Directory.Exists(modFolder))
            return 0;
        var n = 0;
        foreach (var file in Directory.EnumerateFiles(modFolder, "*" + AtomicFile.TempSuffix, SearchOption.AllDirectories))
        {
            AtomicFile.TryDelete(file);
            n++;
        }

        return n;
    }

    /// <summary>Empties the staging folder (files a cancelled conversion may still have been writing).</summary>
    public static void CleanStaging(string stagingDir)
    {
        if (!Directory.Exists(stagingDir))
            return;
        foreach (var file in Directory.EnumerateFiles(stagingDir))
            AtomicFile.TryDelete(file);
    }
}
