using System.Text;
using System.Text.RegularExpressions;

namespace KosHome.Apps.Quill14;

/// <summary>A markup pair such as *action*, "dialogue" or (OOC). Open may equal Close.</summary>
public sealed class MarkerPair
{
    public string Name { get; set; } = "";
    public string Open { get; set; } = "";
    public string Close { get; set; } = "";

    /// <summary>The pair the whole-post OOC toggle and the quick OOC line use.</summary>
    public bool Ooc { get; set; }

    public MarkerPair() { }
    public MarkerPair(string name, string open, string close, bool ooc = false) => (Name, Open, Close, Ooc) = (name, open, close, ooc);

    public bool IsUsable => Open.Length > 0 && Close.Length > 0;

    public static List<MarkerPair> Defaults() =>
    [
        new("Action", "*", "*"),
        new("Dialogue", "\"", "\""),
        new("OOC", "(", ")", true),
    ];

    public static MarkerPair OocOf(IReadOnlyList<MarkerPair> markers) =>
        markers.FirstOrDefault(m => m.Ooc && m.IsUsable) ?? new MarkerPair("OOC", "(", ")", true);
}

/// <summary>Problems block sending; warnings (an unclosed marker) are shown but do not.</summary>
public sealed record SplitResult(List<string> Chunks, List<string> Problems, List<string> Warnings);

public static partial class Splitter
{
    public const int MaxChunks = 10;
    private const string SentenceEnd = ".!?…";
    private const string CjkSentenceEnd = "。！？";
    private const string CjkSoftBreak = "、，";
    private const string Trailers = "\"'*)]」』~_"; // may follow sentence punctuation: "Hi." / *waves.*

    public static string FormatContinuation(string marker, int n, int total) =>
        marker.Replace("{n}", n.ToString()).Replace("{total}", total.ToString());

    /// <summary>
    /// Splits a post into chat-sized chunks for a given command prefix. Breaks at a sentence end, else a space,
    /// else between characters; a marker pair cut by a split is closed at the chunk end and reopened on the next.
    /// A blank line forces a new chunk; single line breaks become spaces.
    /// </summary>
    public static SplitResult Split(string text, string prefix, IReadOnlyList<MarkerPair> markers, string continuation, bool wrapOoc)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        var bodies = new List<string>();
        var usable = markers.Where(m => m.IsUsable).OrderByDescending(m => Math.Max(m.Open.Length, m.Close.Length)).ToList();
        var ooc = MarkerPair.OocOf(markers);

        var lineBudget = Channels.MaxLineBytes - Bytes(prefix) - 1 - (wrapOoc ? Bytes(ooc.Open) + Bytes(ooc.Close) : 0);
        var bodyBudget = lineBudget - Bytes(FormatContinuation(continuation, MaxChunks, MaxChunks));
        if (bodyBudget < 60)
        {
            problems.Add("The prefix, OOC brackets and continuation marker leave too little room per line.");
            return new SplitResult([], problems, warnings);
        }

        var paragraphs = ParagraphBreak().Split(text.Replace("\r\n", "\n"))
            .Select(p => Whitespace().Replace(p, " ").Trim()).Where(p => p.Length > 0).ToList();

        for (var p = 0; p < paragraphs.Count; p++)
        {
            var para = paragraphs[p];
            var finalBudget = p == paragraphs.Count - 1 ? lineBudget : bodyBudget;
            var stack = new List<MarkerPair>();
            var pos = 0;
            while (pos < para.Length)
            {
                var reopen = string.Concat(stack.Select(m => m.Open));
                var scan = Scan(para, pos, stack, usable, finalBudget - Bytes(reopen));
                if (!scan.Full) scan = Scan(para, pos, stack, usable, bodyBudget - Bytes(reopen));
                if (scan.Cut <= pos) { problems.Add("Could not split the text (a marker is longer than a line)."); return new SplitResult([], problems, warnings); }

                var piece = para[pos..scan.Cut].TrimEnd();
                bodies.Add(reopen + piece + (scan.Full ? "" : string.Concat(Enumerable.Reverse(scan.State).Select(m => m.Close))));
                stack = scan.State;
                pos = scan.Cut;
                while (pos < para.Length && para[pos] == ' ') pos++;
            }

            foreach (var m in stack) warnings.Add($"Unclosed {m.Name} marker {m.Open}…{m.Close}.");
            foreach (var m in StrayMarkers(para, usable))
            {
                var w = $"A {m.Open} that neither opens nor closes a {m.Name} marker is left as typed.";
                if (!warnings.Contains(w)) warnings.Add(w);
            }
        }

        if (bodies.Count > MaxChunks) problems.Add($"{bodies.Count} chunks — the limit is {MaxChunks} per post. Split it into two posts.");

        var chunks = new List<string>(bodies.Count);
        for (var i = 0; i < bodies.Count; i++)
        {
            var body = wrapOoc ? ooc.Open + bodies[i] + ooc.Close : bodies[i];
            chunks.Add(i < bodies.Count - 1 ? body + FormatContinuation(continuation, i + 1, bodies.Count) : body);
        }

        // The same check Post makes before queueing, on every chunk, so the preview and Send always agree.
        for (var i = 0; i < chunks.Count; i++)
            if (Channels.WhyNotSendable(prefix, chunks[i]) is { } why)
                problems.Add($"Chunk {i + 1} cannot be sent: it {why}.");

        return new SplitResult(chunks, problems, warnings);
    }

    private readonly record struct ScanResult(int Cut, List<MarkerPair> State, bool Full);

    // Walks forward from pos while the text plus the closers it would need still fits the budget,
    // remembering the furthest sentence, word and character break.
    private static ScanResult Scan(string para, int pos, List<MarkerPair> start, List<MarkerPair> markers, int budget)
    {
        var state = new List<MarkerPair>(start);
        var bytes = 0;
        (int Cut, List<MarkerPair> State, int Bytes) sentence = (-1, start, 0), word = (-1, start, 0), hard = (-1, start, 0), anyHard = (-1, start, 0);
        var i = pos;
        while (i < para.Length)
        {
            var next = new List<MarkerPair>(state);
            var len = ApplyMarker(para, i, next, markers);
            if (len == 0) len = char.IsHighSurrogate(para[i]) && i + 1 < para.Length ? 2 : 1;
            var unit = Encoding.UTF8.GetByteCount(para.AsSpan(i, len));
            if (bytes + unit + next.Sum(m => Bytes(m.Close)) > budget) break;

            state = next;
            bytes += unit;
            i += len;
            if (i == para.Length) return new ScanResult(i, state, true);

            if (para[i] != ' ') anyHard = (i, state, bytes);
            if (SlashNext(para, i)) continue; // the next chunk would start with / and read as a command

            // sentence punctuation may be followed by closers: "Hi." / *waves.* / 「はい。」
            var k = i - 1;
            while (k > pos && Trailers.Contains(para[k])) k--;
            if (para[i] == ' ')
            {
                word = (i, state, bytes);
                if (SentenceEnd.Contains(para[k]) || CjkSentenceEnd.Contains(para[k])) sentence = (i, state, bytes);
            }
            else if (!Trailers.Contains(para[i]))
            {
                if (CjkSentenceEnd.Contains(para[k])) sentence = (i, state, bytes);
                else if (CjkSoftBreak.Contains(para[k])) word = (i, state, bytes);
            }

            if (para[i] != ' ') hard = (i, state, bytes);
        }

        var pick = sentence.Cut > 0 && sentence.Bytes * 2 >= budget ? sentence : word.Cut > 0 ? word : hard.Cut > 0 ? hard : anyHard;
        return new ScanResult(pick.Cut, pick.State, false);
    }

    /// <summary>Top-level marked spans [Start, End) such as *…* or "…"; an unclosed opener makes no span.</summary>
    public static List<(int Start, int End)> MarkedSpans(string text, IReadOnlyList<MarkerPair> markers)
    {
        var usable = markers.Where(m => m.IsUsable).OrderByDescending(m => Math.Max(m.Open.Length, m.Close.Length)).ToList();
        var spans = new List<(int, int)>();
        var stack = new List<MarkerPair>();
        var start = 0;
        for (var i = 0; i < text.Length;)
        {
            var before = stack.Count;
            var len = ApplyMarker(text, i, stack, usable);
            if (len == 0) { i++; continue; }
            if (before == 0) start = i;
            i += len;
            if (before > 0 && stack.Count == 0) spans.Add((start, i));
        }

        return spans;
    }

    private static bool SlashNext(string para, int i)
    {
        while (i < para.Length && para[i] == ' ') i++;
        return i < para.Length && para[i] == '/';
    }

    // Applies a marker token at i to the open-marker stack and returns its length, or 0 when none starts here.
    private static int ApplyMarker(string s, int i, List<MarkerPair> stack, List<MarkerPair> markers)
    {
        foreach (var m in markers)
        {
            var open = stack.LastIndexOf(m);
            if (open >= 0 && s.AsSpan(i).StartsWith(m.Close, StringComparison.Ordinal) && CanClose(s, i, m))
            {
                stack.RemoveAt(open);
                return m.Close.Length;
            }

            if (s.AsSpan(i).StartsWith(m.Open, StringComparison.Ordinal) && (m.Open != m.Close || open < 0) && CanOpen(s, i, m))
            {
                stack.Add(m);
                return m.Open.Length;
            }
        }

        return 0;
    }

    // An opener starts a word: not glued to a letter or digit before it (5*3, 6"), not an emoticon mouth (:( ;( :-( :*),
    // and for a symmetric pair such as * not followed by a space (2 * 3).
    private static bool CanOpen(string s, int i, MarkerPair m)
    {
        if (i > 0 && char.IsLetterOrDigit(s[i - 1])) return false;
        if (AfterEmoticonEyes(s, i)) return false;
        var after = i + m.Open.Length;
        return m.Open != m.Close || (after < s.Length && !char.IsWhiteSpace(s[after]));
    }

    // A closer ends a word: not an emoticon mouth ("(brb :) )"); a symmetric one also not after a space or glued to
    // a letter or digit after it.
    private static bool CanClose(string s, int i, MarkerPair m)
    {
        if (AfterEmoticonEyes(s, i)) return false;
        if (m.Open != m.Close) return true;
        if (i == 0 || char.IsWhiteSpace(s[i - 1])) return false;
        var after = i + m.Close.Length;
        return after >= s.Length || !char.IsLetterOrDigit(s[after]);
    }

    private static bool AfterEmoticonEyes(string s, int i)
    {
        var k = i - 1;
        if (k >= 0 && s[k] == '-') k--;
        return k >= 0 && ":;=".Contains(s[k]);
    }

    // Symmetric markers left as typed although they look like one: shaped like a closer (after a letter or
    // punctuation, ending the word) with none open, or like an opener while that pair is already open. Probably a missing marker, so it is
    // reported; 5*3, 2 * 3, :* and 6" are not.
    private static IEnumerable<MarkerPair> StrayMarkers(string para, List<MarkerPair> markers)
    {
        var stack = new List<MarkerPair>();
        for (var i = 0; i < para.Length;)
        {
            var len = ApplyMarker(para, i, stack, markers);
            if (len > 0) { i += len; continue; }
            foreach (var m in markers)
            {
                if (m.Open != m.Close || !para.AsSpan(i).StartsWith(m.Open, StringComparison.Ordinal)) continue;
                var closerShaped = i > 0 && !char.IsWhiteSpace(para[i - 1]) && !char.IsDigit(para[i - 1]) && CanClose(para, i, m);
                if (closerShaped || CanOpen(para, i, m)) yield return m;
            }

            i++;
        }
    }

    public static int Bytes(string s) => Encoding.UTF8.GetByteCount(s);

    [GeneratedRegex(@"\n[ \t]*\n\s*")]
    private static partial Regex ParagraphBreak();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
