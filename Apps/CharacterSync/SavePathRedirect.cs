using System.Text.RegularExpressions;

namespace KosHome.Apps.CharacterSync;

/// <summary>The path rewrite at the heart of CharacterSync: a character's save file is opened from the main character's
/// FFXIV_CHR folder instead. Pure string work, tested in tests/CharacterSync.</summary>
internal static class SavePathRedirect
{
    // Never redirected: per-character inventory order, gear sets and UI state belong to the character itself.
    private static readonly Regex SaveFolder = new(
        @"(?<path>.*)FFXIV_CHR(?<cid>.*)\/(?!ITEMODR\.DAT|ITEMFDR\.DAT|GEARSET\.DAT|UISAVE\.DAT|.*\.log)(?<dat>.*)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Cheap pre-check, so ordinary game files never allocate a string or run the regex.</summary>
    public static bool MightBeSaveFile(ReadOnlySpan<char> path) => path.Contains("FFXIV_CHR", StringComparison.Ordinal);

    /// <summary>The same file in the main character's folder, when <paramref name="sync"/> says this .DAT is synced.</summary>
    public static bool TryRewrite(string path, ulong mainCid, Func<string, bool> sync, out string newPath)
    {
        newPath = path;
        if (mainCid == 0)
            return false;

        var match = SaveFolder.Match(path);
        if (!match.Success)
            return false;

        var datName = match.Groups["dat"].Value;
        if (!sync(datName))
            return false;

        newPath = $"{match.Groups["path"].Value}FFXIV_CHR{mainCid:X16}/{datName}";
        return true;
    }
}
