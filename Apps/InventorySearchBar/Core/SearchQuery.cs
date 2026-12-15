namespace KosHome.Apps.InventorySearchBar.Core;

/// <summary>What a search can look at for one item, read once from the Item sheet.</summary>
public sealed record ItemFacts(string Name, string Category, string Jobs, int Level, bool Tradable);

public enum FilterKind { Name, Type, Job, Level, Tradable }

/// <summary>One filter's switches. A term "tag:value" (or "short:value") goes to this filter only; a bare term is tried
/// against every enabled filter that does not require its tag.</summary>
public sealed class FilterRule
{
    public bool Enabled { get; set; } = true;
    public bool RequireTag { get; set; } = true;
    public string Tag { get; set; } = "";
    public string ShortTag { get; set; } = "";
}

/// <summary>A parsed search box. Every term has to match for an item to light up.</summary>
public sealed class SearchQuery
{
    /// <summary>Fewer letters than this light up half the bag, so the search waits.</summary>
    public const int MinimumLength = 2;

    private readonly Term[] terms;

    private SearchQuery(Term[] terms) => this.terms = terms;

    public int TermCount => terms.Length;

    /// <param name="termSeparator">Splits the box into terms; empty means the whole box is one term.</param>
    /// <param name="tagSeparator">Ends a filter tag ("type:ingredient"); empty turns tags off.</param>
    /// <returns>Null when there is nothing worth searching for yet.</returns>
    public static SearchQuery? Parse(string? text, string termSeparator, string tagSeparator,
                                     IReadOnlyDictionary<FilterKind, FilterRule> rules)
    {
        text = text?.Trim() ?? "";
        if (text.Length < MinimumLength)
            return null;

        var pieces = termSeparator.Length == 0
            ? [text]
            : text.Split(termSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parsed = pieces.Select(p => ParseTerm(p, tagSeparator, rules)).ToArray();
        return parsed.Length == 0 ? null : new SearchQuery(parsed);
    }

    public bool Matches(ItemFacts? item) => item is not null && terms.All(t => t.Matches(item));

    private static Term ParseTerm(string piece, string tagSeparator, IReadOnlyDictionary<FilterKind, FilterRule> rules)
    {
        var cut = tagSeparator.Length == 0 ? -1 : piece.IndexOf(tagSeparator, StringComparison.Ordinal);
        if (cut <= 0)
            return new Term(piece, Only: null, rules, UnknownTag: false);

        var tag = piece[..cut].Trim();
        var value = piece[(cut + tagSeparator.Length)..].Trim();
        foreach (var (kind, rule) in rules)
        {
            if (!rule.Enabled)
                continue;
            if (Same(tag, rule.Tag) || Same(tag, rule.ShortTag))
                return new Term(value, kind, rules, UnknownTag: false);
        }

        // "foo:bar" naming no filter: say nothing matched rather than guess at what was meant.
        return new Term(value, Only: null, rules, UnknownTag: true);
    }

    private static bool Same(string a, string b) => b.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed record Term(string Value, FilterKind? Only, IReadOnlyDictionary<FilterKind, FilterRule> Rules, bool UnknownTag)
    {
        public bool Matches(ItemFacts item)
        {
            if (UnknownTag)
                return false;
            if (Only is { } kind)
                return Value.Length == 0 || Test(kind, Value, item);

            foreach (var (k, rule) in Rules)
                if (rule.Enabled && !rule.RequireTag && Test(k, Value, item))
                    return true;
            return false;
        }
    }

    internal static bool Test(FilterKind kind, string value, ItemFacts item) => kind switch
    {
        FilterKind.Name => Contains(item.Name, value),
        FilterKind.Type => Contains(item.Category, value),
        FilterKind.Job => Contains(item.Jobs, value),
        FilterKind.Level => LevelTest(value, item.Level),
        FilterKind.Tradable => YesNo(value) == item.Tradable,
        _ => false,
    };

    private static bool Contains(string haystack, string needle) =>
        haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    /// <summary>"60" means up to 60 (what you can wear at 60); "&gt;=70", "&lt;50", "=90" compare as written.</summary>
    internal static bool LevelTest(string value, int level)
    {
        string[] ops = ["<=", ">=", "<", ">", "="];
        var op = ops.FirstOrDefault(o => value.StartsWith(o, StringComparison.Ordinal)) ?? "<=";
        var digits = value.StartsWith(op, StringComparison.Ordinal) ? value[op.Length..].Trim() : value;
        if (!int.TryParse(digits, out var wanted))
            return false;
        return op switch
        {
            "<" => level < wanted,
            ">" => level > wanted,
            "=" => level == wanted,
            ">=" => level >= wanted,
            _ => level <= wanted,
        };
    }

    /// <summary>yes / y / true / 1 ask for tradable items; anything else asks for untradable ones.</summary>
    internal static bool YesNo(string value) =>
        value.ToLowerInvariant() is "y" or "yes" or "true" or "1";
}
