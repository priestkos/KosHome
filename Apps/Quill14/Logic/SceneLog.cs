using System.Text;

namespace KosHome.Apps.Quill14;

/// <summary>Which chat a scene-feed line came from.</summary>
public enum SceneKind
{
    Say = 0,
    Emote = 1, // /em, the game's custom emote channel
    Party = 2, // party and cross-world party
    StandardEmote = 3, // /wave and the like: off by default, venues are full of them
}

public sealed record SceneLine(DateTime LocalTime, SceneKind Kind, string Sender, string Text)
{
    /// <summary>How the line reads in the feed: an emote reads as the game prints it, "Name text".</summary>
    public string Display => Kind switch
    {
        SceneKind.Emote => Sender.Length == 0 ? Text : $"{Sender} {Text}",
        SceneKind.StandardEmote => Text,
        _ => Sender.Length == 0 ? Text : $"{Sender}: {Text}",
    };

    public string Tag => SceneLog.Tag(Kind);
}

/// <summary>
/// The Write tab's scene feed: Say, /em and Party lines in one list, newest last. Session only (never saved), bounded,
/// cleared on logout. Pure: the chat handler passes plain values in, so the test project links this file.
/// </summary>
public sealed class SceneLog
{
    public const int Capacity = 300;

    // XivChatType raw values (Dalamud's enum): Say 10, Party 14, CustomEmote 28, StandardEmote 29, CrossParty 32.
    public const int ChatSay = 10, ChatParty = 14, ChatCustomEmote = 28, ChatStandardEmote = 29, ChatCrossParty = 32;

    private readonly List<SceneLine> lines = [];

    /// <summary>Bumped on every change, so the window can tell when to scroll to the newest line.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<SceneLine> Lines => lines;

    public static SceneKind? KindOf(int chatType) => chatType switch
    {
        ChatSay => SceneKind.Say,
        ChatCustomEmote => SceneKind.Emote,
        ChatParty or ChatCrossParty => SceneKind.Party,
        ChatStandardEmote => SceneKind.StandardEmote,
        _ => null,
    };

    public static string Tag(SceneKind kind) => kind switch
    {
        SceneKind.Say => "S",
        SceneKind.Emote => "Em",
        SceneKind.Party => "P",
        _ => "e",
    };

    /// <summary>Records one chat line; anything that is not a scene channel, or is empty, is ignored.</summary>
    public bool Add(int chatType, string? sender, string? text, DateTime localTime)
    {
        if (KindOf(chatType) is not { } kind) return false;
        var body = Clean(text);
        if (body.Length == 0) return false;
        lines.Add(new SceneLine(localTime, kind, Clean(sender), body));
        if (lines.Count > Capacity) lines.RemoveRange(0, lines.Count - Capacity);
        Version++;
        return true;
    }

    public void Clear()
    {
        if (lines.Count == 0) return;
        lines.Clear();
        Version++;
    }

    /// <summary>Lines whose kind is switched on, oldest first.</summary>
    public IEnumerable<SceneLine> Visible(bool say, bool emote, bool party, bool standardEmotes) =>
        lines.Where(l => l.Kind switch
        {
            SceneKind.Say => say,
            SceneKind.Emote => emote,
            SceneKind.Party => party,
            _ => standardEmotes,
        });

    /// <summary>
    /// Drops the game's private-use glyphs (party slot numbers, the cross-world icon) and control characters, and
    /// folds line breaks to spaces, so a name reads as a name and every entry stays on one line.
    /// </summary>
    public static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is >= '\uE000' and <= '\uF8FF') continue;
            if (char.IsControl(c)) { sb.Append(' '); continue; }
            sb.Append(c);
        }

        return sb.ToString().Trim();
    }
}
