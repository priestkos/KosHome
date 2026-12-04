using System.Globalization;
using System.Text.RegularExpressions;

namespace KosHome.Apps.CharacterSync;

/// <summary>Turns a character's save-file path into the same file inside the main character's FFXIV_CHR folder.
/// Pure string work, tested in tests/CharacterSync.</summary>
internal static class SavePathRedirect
{
    private const string FolderMarker = "FFXIV_CHR";

    /// <summary>Files that belong to the character itself (inventory order, gear sets, UI state), plus any log file:
    /// these are never redirected, whatever the switches say.</summary>
    private static readonly string[] CharacterOwnFiles = ["ITEMODR.DAT", "ITEMFDR.DAT", "GEARSET.DAT", "UISAVE.DAT"];

    // Greedy on both sides, so the last FFXIV_CHR folder and the last allowed "/" win; the look-ahead refuses a file part
    // that is one of the character's own files or ends in ".log" (backtracking then tries an earlier "/", which still
    // starts with that file part's folder and so is refused the same way for log sub-folders).
    private static readonly Regex Matcher = new(
        "(?<head>.*)" + FolderMarker + ".*/(?!"
        + string.Join("|", CharacterOwnFiles.Select(Regex.Escape))
        + @"|.*\.log)(?<file>.*)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Allocation-free test run on every file the game opens, before any string is made.</summary>
    public static bool MightBeSaveFile(ReadOnlySpan<char> path) => path.IndexOf(FolderMarker, StringComparison.Ordinal) >= 0;

    /// <summary>True, with the redirected path, when <paramref name="isSynced"/> accepts the file's name; otherwise
    /// false and <paramref name="newPath"/> is <paramref name="path"/> unchanged.</summary>
    public static bool TryRewrite(string path, ulong mainCid, Func<string, bool> isSynced, out string newPath)
    {
        newPath = path;
        if (mainCid == 0)
            return false;

        var found = Matcher.Match(path);
        if (!found.Success)
            return false;

        var file = found.Groups["file"].Value;
        if (!isSynced(file))
            return false;

        var folder = FolderMarker + mainCid.ToString("X16", CultureInfo.InvariantCulture);
        newPath = string.Concat(found.Groups["head"].Value, folder, "/", file);
        return true;
    }
}
