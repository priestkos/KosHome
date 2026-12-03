using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace KosHome.Apps.GateAlert.Core;

/// <summary>
/// The Gold Saucer attendant's words in the client language: sender name, GATE names, the stock
/// start/end lines and the announced places. Pure data, so the parser stays testable; the plugin fills
/// it from the client's own sheets at load (<c>GateLexiconLoader</c>) and falls back to <see cref="English"/>.
///
/// Every English line below is verbatim from the NpcYell sheet, read from the installed client with
/// Lumina and cross-checked on xivapi v2 (<c>/api/sheet/NpcYell?rows=2450,2451,2452,2485,6891</c>).
/// </summary>
public sealed class GateLexicon
{
    /// <summary>NpcYell 2485: the generic start line that names no GATE.</summary>
    public const string GenericStartEn = "Come one, come all!\nA special limited-time event has commenced in the halls of the Gold Saucer!";

    /// <summary>NpcYell 6891: entries for the GATE have closed.</summary>
    public const string EntriesClosedEn = "Entries for the special limited-time event are now closed.\nWe look forward to your participation in events to come!";

    /// <summary>NpcYell 2451: the GATE has ended.</summary>
    public const string ConcludedEn = "The special limited-time event has concluded.\nWe look forward to your participation in events to come!";

    /// <summary>
    /// NpcYell 2452: entries for the main-stage event have closed. That this is the stage GATEs' line (Any Way the
    /// Wind Blows, The Slice Is Right) is inferred from its wording, not verified; it is only used to stop reminders.
    /// </summary>
    public const string StageEntriesClosedEn = "Entries for the main stage event are now closed.\nThose wishing to observe the show are welcome in Event Square!";

    public GateLexicon(
        IEnumerable<string> attendants,
        IEnumerable<KeyValuePair<string, string>> gateNames,
        IEnumerable<string> genericStartLines,
        IEnumerable<string> endLines,
        IEnumerable<string> locations)
    {
        this.Attendants = Clean(attendants);
        this.GateNames = gateNames
            .Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => new KeyValuePair<string, string>(p.Key.Trim(), GateText.Normalize(p.Value)))
            .Distinct()
            .ToList();
        this.GenericStartFolds = Clean(genericStartLines).Select(GateText.Fold).Where(f => f.Length > 0).Distinct().ToList();
        this.EndFolds = Clean(endLines).Select(GateText.Fold).Where(f => f.Length > 0).Distinct().ToList();
        this.Locations = Clean(locations).Select(GateText.Normalize).OrderByDescending(l => l.Length).ToList();
    }

    /// <summary>Accepted sender names (compared trimmed, case-insensitive, exact).</summary>
    public IReadOnlyList<string> Attendants { get; }

    /// <summary>(canonical English name, name as the client writes it). English names map to themselves.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> GateNames { get; }

    /// <summary>Folded generic start lines (see <see cref="GateText.Fold"/>).</summary>
    public IReadOnlyList<string> GenericStartFolds { get; }

    /// <summary>Folded end / entries-closed lines.</summary>
    public IReadOnlyList<string> EndFolds { get; }

    /// <summary>Places the named start line can announce, longest first, as the line writes them.</summary>
    public IReadOnlyList<string> Locations { get; }

    /// <summary>The English client's words; also the fallback merged into every localized lexicon.</summary>
    public static GateLexicon English { get; } = new(
        [GateCatalog.AttendantSender],
        GateCatalog.KnownGates.Select(g => new KeyValuePair<string, string>(g, g)),
        [GenericStartEn],
        [EntriesClosedEn, ConcludedEn, StageEntriesClosedEn],
        // NpcYell 2450's switch(lnum1, ...) cases, read from the installed client with Lumina (xivapi only renders case 0).
        ["in Wonder Square East", "in Event Square", "in Round Square", "at the Cactpot Board"]);

    /// <summary>English plus whatever the client language supplies. Null or empty parts are skipped.</summary>
    public static GateLexicon WithClientText(
        string? attendant,
        IEnumerable<KeyValuePair<string, string>>? gateNames,
        IEnumerable<string>? genericStartLines,
        IEnumerable<string>? endLines,
        IEnumerable<string>? locations)
    {
        var en = English;
        return new GateLexicon(
            en.Attendants.Concat(attendant is null ? [] : [attendant]),
            en.GateNames.Concat(gateNames ?? []),
            [GenericStartEn, .. genericStartLines ?? []],
            [EntriesClosedEn, ConcludedEn, StageEntriesClosedEn, .. endLines ?? []],
            en.Locations.Concat(locations ?? []));
    }

    public bool IsAttendant(string? sender) =>
        !string.IsNullOrWhiteSpace(sender)
        && this.Attendants.Any(a => string.Equals(sender.Trim(), a, StringComparison.OrdinalIgnoreCase));

    public bool IsGenericStart(string text)
    {
        var fold = GateText.Fold(text);
        return fold.Length > 0 && this.GenericStartFolds.Contains(fold);
    }

    public bool IsEnd(string text)
    {
        var fold = GateText.Fold(text);
        return fold.Length > 0 && this.EndFolds.Contains(fold);
    }

    /// <summary>A stock line never names a GATE, whatever extra names the user typed.</summary>
    public bool IsStockLine(string text) => this.IsGenericStart(text) || this.IsEnd(text);

    /// <summary>Canonical English name for a span the client wrote (exact, or containing the name as whole words).</summary>
    public string CanonicalGateName(string span)
    {
        foreach (var (canonical, local) in this.GateNames)
            if (string.Equals(span, local, StringComparison.OrdinalIgnoreCase))
                return canonical;

        foreach (var (canonical, local) in this.GateNames.OrderByDescending(p => p.Value.Length))
            if (GateText.ContainsWord(span, local))
                return canonical;

        return string.Empty;
    }

    /// <summary>
    /// The cases of a <c>&lt;switch(name,a,b,...)&gt;</c> macro in a sheet text's macro string (Lumina
    /// <c>ToMacroString()</c>), unescaped, with inline macros such as <c>&lt;-&gt;</c> and <c>&lt;nbsp&gt;</c> resolved.
    /// Empty when the switch is absent or malformed.
    /// </summary>
    public static IReadOnlyList<string> SwitchCases(string? macro, string switchName)
    {
        if (string.IsNullOrEmpty(macro))
            return [];

        var head = $"<switch({switchName},";
        var start = macro.IndexOf(head, StringComparison.Ordinal);
        if (start < 0)
            return [];

        var cases = new List<string>();
        var current = new StringBuilder();
        var depth = 0;
        for (var i = start + head.Length; i < macro.Length; i++)
        {
            var c = macro[i];
            if (c == '\\' && i + 1 < macro.Length)
            {
                current.Append(macro[++i]);
                continue;
            }

            if (c == '<')
            {
                var close = macro.IndexOf('>', i);
                if (close < 0)
                    return [];
                var tag = macro[(i + 1)..close];
                if (tag == "nbsp")
                    current.Append(' ');
                else if (tag.Contains('('))
                    return []; // nested parameter macro: not a plain list of names
                i = close; // <-> (soft hyphen) and other bare tags render as nothing
                continue;
            }

            if (c == '(')
                depth++;

            if (c == ')')
            {
                if (depth == 0)
                {
                    cases.Add(GateText.Normalize(current.ToString()));
                    return i + 1 < macro.Length && macro[i + 1] == '>' ? cases : [];
                }

                depth--;
            }

            if (c == ',' && depth == 0)
            {
                cases.Add(GateText.Normalize(current.ToString()));
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        return [];
    }

    private static List<string> Clean(IEnumerable<string> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
