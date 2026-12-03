using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KosHome.Apps.GateAlert.Core;

/// <summary>A parsed "a GATE just opened" announcement.</summary>
public sealed record GateAnnouncement(string GateName, string Location, string Sender, string RawMessage)
{
    /// <summary>How the alert reads when no location was announced.</summary>
    public string DisplayLocation => string.IsNullOrWhiteSpace(Location) ? "the Gold Saucer" : Location;

    /// <summary>
    /// For the attendant's generic start line, which names no GATE: the GATEs the schedule can run in that slot.
    /// Empty for a named announcement.
    /// </summary>
    public IReadOnlyList<string> Candidates { get; init; } = [];

    public bool IsGeneric => this.Candidates.Count > 0;

    /// <summary>The alert's chat text after the "GATE ALERT" headline.</summary>
    public string ChatBody => this.IsGeneric
        ? $"A GATE started: one of {string.Join(" / ", this.Candidates)}"
        : $"\u201c{this.GateName}\u201d is up \u2014 {this.DisplayLocation}";

    /// <summary>The same, for the toast and the window preview.</summary>
    public string PlainBody => this.IsGeneric
        ? this.ChatBody
        : $"{this.GateName} \u2014 {this.DisplayLocation}";

    /// <summary>The generic start: no GATE named, the slot's candidates instead.</summary>
    public static GateAnnouncement Generic(IReadOnlyList<string> candidates, string sender, string rawMessage) =>
        new("a GATE", string.Empty, sender, rawMessage) { Candidates = candidates };
}

/// <summary>What an attendant line means.</summary>
public enum GateYellKind
{
    /// <summary>Not a GATE line (or not from the attendant).</summary>
    None,

    /// <summary>A start line naming the GATE (NpcYell 2450, or a quoted custom name on an announcement line).</summary>
    NamedStart,

    /// <summary>The start line that names no GATE (NpcYell 2485).</summary>
    GenericStart,

    /// <summary>Entries closed or the GATE ended (NpcYell 6891, 2451, 2452).</summary>
    End,
}

/// <summary>Text helpers shared by the parser, the matcher and the lexicon.</summary>
public static class GateText
{
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>
    /// One line, single spaces: newlines (the yell's line breaks), no-break and ideographic spaces fold to a space,
    /// soft hyphens disappear, the typographic apostrophe becomes '.
    /// </summary>
    public static string Normalize(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return string.Empty;

        var text = message.Replace("\u00ad", string.Empty).Replace('\u00a0', ' ').Replace('\u3000', ' ').Replace('\u2019', '\'');
        return Whitespace.Replace(text, " ").Trim();
    }

    /// <summary>Letters and digits only, lower-cased: the form stock lines are compared in.</summary>
    public static string Fold(string? text) =>
        string.Concat((text ?? string.Empty).Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>Case-insensitive match of <paramref name="token"/> as whole word(s), so "the" never hits "there".</summary>
    public static bool ContainsWord(string text, string token) =>
        token.Length > 0
        && Regex.IsMatch(text, $@"(?<!\w){Regex.Escape(token)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}

/// <summary>
/// Turns the Gold Saucer Attendant's chat line into a <see cref="GateAnnouncement"/>.
/// Pure and Dalamud-free so it can be unit tested without the game.
///
/// The English start line (NpcYell 2450) reads, for example:
///   The limited-time event “Cliffhanger” is now underway in Wonder Square East. All guests are encouraged to participate!
/// </summary>
public static class GateAnnouncementParser
{
    private static readonly char[] OpenQuotes = ['“', '"', '「', '『', '«', '„'];
    private static readonly char[] CloseQuotes = ['”', '"', '」', '』', '»', '“'];

    private static readonly string[] AnnouncementMarkers =
    [
        "limited-time event",
        "limited time event",
        "special event",
        "is now underway",
    ];

    private static readonly Regex EnglishPlace = new(@"\b(?:in|at)\s+(?<place>.+?)(?:[.!?](?:\s|$)|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Classifies an attendant line: a named start, the generic start (candidates from the schedule at
    /// <paramref name="nowUtc"/>), an end line, or nothing. Player chat is never accepted.
    /// </summary>
    public static GateYellKind Read(
        string? sender,
        string? message,
        DateTime nowUtc,
        out GateAnnouncement? announcement,
        IReadOnlyCollection<string>? extraNames = null,
        GateLexicon? lexicon = null)
    {
        announcement = null;
        lexicon ??= GateLexicon.English;

        var text = GateText.Normalize(message);
        if (text.Length == 0 || !lexicon.IsAttendant(sender))
            return GateYellKind.None;

        if (lexicon.IsEnd(text))
            return GateYellKind.End;

        if (lexicon.IsGenericStart(text))
        {
            announcement = GateAnnouncement.Generic(GateSchedule.CandidatesAt(nowUtc), sender!.Trim(), text);
            return GateYellKind.GenericStart;
        }

        if (!TryParse(sender, message, out var named, extraNames, lexicon))
            return GateYellKind.None;

        announcement = named;
        return GateYellKind.NamedStart;
    }

    /// <summary>
    /// True when the Gold Saucer Attendant announced a GATE by name and the name could be read out of it.
    /// <paramref name="extraNames"/> lets user-supplied names count as known GATEs. The attendant's stock
    /// lines (generic start, entries closed, concluded) never parse, whatever extra names are set.
    /// Player chat is never accepted, even when it copies the announcement wording.
    /// </summary>
    public static bool TryParse(
        string? sender,
        string? message,
        out GateAnnouncement announcement,
        IReadOnlyCollection<string>? extraNames = null,
        GateLexicon? lexicon = null)
    {
        announcement = null!;
        lexicon ??= GateLexicon.English;

        var text = GateText.Normalize(message);
        if (text.Length == 0)
            return false;

        // Exact attendant only — substring would let forged sender names through.
        if (!lexicon.IsAttendant(sender))
            return false;

        if (lexicon.IsStockLine(text))
            return false;

        var marked = AnnouncementMarkers.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase));

        var (name, nameEnd) = ExtractQuotedName(text, lexicon);
        // Unquoted custom names only count on an announcement line; otherwise "the" fires on any chatter.
        if (name.Length == 0)
            (name, nameEnd) = ExtractKnownGateName(text, marked ? extraNames : null, lexicon);

        if (name.Length == 0)
            return false;

        // Attendant + announcement phrasing, or attendant naming a GATE we know (built-in or custom).
        var known = IsKnownGate(name, extraNames);
        if (!marked && !known)
            return false;

        announcement = new GateAnnouncement(name, ExtractLocation(text, nameEnd, lexicon), sender!.Trim(), text);
        return true;
    }

    /// <summary>True when <paramref name="sender"/> is exactly the Gold Saucer Attendant (English name).</summary>
    public static bool IsAttendant(string? sender) => GateLexicon.English.IsAttendant(sender);

    private static bool IsKnownGate(string name, IReadOnlyCollection<string>? extraNames)
    {
        if (GateCatalog.KnownGates.Any(g => string.Equals(name, g, StringComparison.OrdinalIgnoreCase)))
            return true;

        return CustomSafe(extraNames).Any(token =>
            string.Equals(name, token, StringComparison.OrdinalIgnoreCase) || GateText.ContainsWord(name, token));
    }

    /// <summary>
    /// The quoted span naming the GATE, with the quotes stripped and whitespace collapsed, and the index just past it.
    /// A span that is a GATE the client names (mapped to its English name) wins over the first span, because the
    /// Japanese line quotes the place first: 「ワンダースクウェア東」にて、…「救出！ ミニオンレスキュー」が始まりました。
    /// </summary>
    private static (string Name, int End) ExtractQuotedName(string text, GateLexicon lexicon)
    {
        var first = (Name: string.Empty, End: -1);
        var open = text.IndexOfAny(OpenQuotes);
        while (open >= 0)
        {
            var close = text.IndexOfAny(CloseQuotes, open + 1);
            if (close < 0)
                break;

            if (close > open + 1)
            {
                var candidate = GateText.Normalize(text[(open + 1)..close]);
                if (candidate.Length > 0)
                {
                    var canonical = lexicon.CanonicalGateName(candidate);
                    if (canonical.Length > 0)
                        return (canonical, close + 1);

                    if (first.End < 0 && !lexicon.Locations.Any(l => string.Equals(l, candidate, StringComparison.OrdinalIgnoreCase)))
                        first = (candidate, close + 1);
                }
            }

            open = text.IndexOfAny(OpenQuotes, close + 1);
        }

        return first.End < 0 ? (string.Empty, 0) : first;
    }

    /// <summary>
    /// Fallback for lines that name the GATE without quoting it. Only the English names: every client's start
    /// template quotes the GATE, and an unquoted client-language name also turns up in the GATE's own stage lines
    /// (German NpcYell 9319/9320 name "Der große Yojinbo" while the stage waits).
    /// </summary>
    private static (string Name, int End) ExtractKnownGateName(string text, IReadOnlyCollection<string>? extraNames, GateLexicon lexicon)
    {
        foreach (var (canonical, local) in lexicon.GateNames.Where(p => string.Equals(p.Key, p.Value, StringComparison.Ordinal)))
        {
            var match = WordMatch(text, local);
            if (match is not null)
                return (canonical, match.Index + match.Length);
        }

        foreach (var custom in CustomSafe(extraNames))
        {
            var match = WordMatch(text, custom);
            if (match is not null)
                return (custom, match.Index + match.Length);
        }

        return (string.Empty, 0);
    }

    private static Match? WordMatch(string text, string token)
    {
        if (token.Length == 0)
            return null;
        var match = Regex.Match(text, $@"(?<!\w){Regex.Escape(token)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match : null;
    }

    private static IEnumerable<string> CustomSafe(IReadOnlyCollection<string>? extraNames) =>
        extraNames?
            .Where(g => !string.IsNullOrWhiteSpace(g) && g.Trim().Length >= GateMatcher.MinCustomTokenLength)
            .Select(g => g.Trim())
        ?? [];

    /// <summary>
    /// The announced place: one of the places the start line can name (from the client's sheet), or else the
    /// English "in/at &lt;place&gt;" after the GATE name, cut at the end of that sentence.
    /// </summary>
    private static string ExtractLocation(string text, int nameEnd, GateLexicon lexicon)
    {
        foreach (var place in lexicon.Locations)
        {
            if (place.Length > 0 && text.Contains(place, StringComparison.OrdinalIgnoreCase))
                return StripEnglishPreposition(place);
        }

        var tail = text[Math.Clamp(nameEnd, 0, text.Length)..];
        var match = EnglishPlace.Match(tail);
        if (!match.Success)
            return string.Empty;

        return GateText.Normalize(match.Groups["place"].Value.TrimEnd('.', '!', '?', ' '));
    }

    private static string StripEnglishPreposition(string place)
    {
        foreach (var prefix in new[] { "in ", "at " })
            if (place.StartsWith(prefix, StringComparison.Ordinal))
                return place[prefix.Length..];
        return place;
    }
}

/// <summary>The settings the matcher needs, kept as a plain value so it stays testable.</summary>
public readonly record struct GateWatchSettings(
    bool Enabled,
    bool OnlyInGoldSaucer,
    uint TerritoryType,
    bool AllGates,
    IReadOnlyCollection<string> SelectedGates,
    string CustomGates);

/// <summary>Decides whether an announcement should be shouted about.</summary>
public static class GateMatcher
{
    /// <summary>Custom tokens shorter than this are ignored (blocks "" / "a" false positives).</summary>
    public const int MinCustomTokenLength = 3;

    /// <summary>Comma/semicolon separated extras, matched as case-insensitive whole words.</summary>
    public static IEnumerable<string> CustomTokens(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => t.Length >= MinCustomTokenLength);

    /// <summary>Is this GATE one of the watched ones? Extra names match whole words, like the parser.</summary>
    public static bool IsWatched(string? gateName, bool allGates, IReadOnlyCollection<string>? selectedGates, string? customCsv)
    {
        if (string.IsNullOrWhiteSpace(gateName))
            return false;

        if (allGates)
            return true;

        if (selectedGates is not null
            && selectedGates.Any(g =>
                !string.IsNullOrWhiteSpace(g)
                && string.Equals(gateName, g.Trim(), StringComparison.OrdinalIgnoreCase)))
            return true;

        return CustomTokens(customCsv).Any(t => GateText.ContainsWord(gateName, t));
    }

    /// <summary>The whole decision: enabled, in the right place, watching that GATE (or, for the generic line, any candidate).</summary>
    public static bool ShouldAnnounce(GateAnnouncement? announcement, GateWatchSettings settings)
    {
        if (announcement is null || !settings.Enabled)
            return false;

        if (settings.OnlyInGoldSaucer && settings.TerritoryType != GateCatalog.GoldSaucerTerritoryId)
            return false;

        if (announcement.IsGeneric)
            return announcement.Candidates.Any(c => IsWatched(c, settings.AllGates, settings.SelectedGates, settings.CustomGates));

        return IsWatched(announcement.GateName, settings.AllGates, settings.SelectedGates, settings.CustomGates);
    }
}
