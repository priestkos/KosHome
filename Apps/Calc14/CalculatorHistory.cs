using System.Collections.Generic;

namespace KosHome.Apps.Calc14;

/// <summary>Newest-first calculation history. Each line's text and ImGui label are built once, when added, and the
/// full-precision result is kept so clicking a line loads the exact value rather than the rounded text.</summary>
public sealed class CalculatorHistory
{
    public const int Capacity = 100;

    /// <param name="Text">"expr = result" as shown, the result grouped in thousands.</param>
    /// <param name="Value">The result at full precision.</param>
    /// <param name="Label">Text plus a unique ImGui id suffix.</param>
    /// <param name="Expression">The calculation as typed or built, saved with the value.</param>
    public sealed record Item(string Text, double Value, string Label, string Expression);

    private readonly List<Item> items = new();
    private long nextId;

    public IReadOnlyList<Item> Items => items;

    public void Add(string expression, double value)
    {
        if (!double.IsFinite(value)) return;
        items.Insert(0, Make(expression, value));
        if (items.Count > Capacity) items.RemoveAt(items.Count - 1);
    }

    public void Clear() => items.Clear();

    /// <summary>Replaces the lines with saved ones (newest first), skipping null, blank-less or non-finite entries
    /// and keeping at most <see cref="Capacity"/>.</summary>
    public void Load(IEnumerable<CalcHistoryEntry>? entries)
    {
        items.Clear();
        if (entries is null) return;
        foreach (var e in entries)
        {
            if (items.Count >= Capacity) break;
            if (e?.Expression is null || !double.IsFinite(e.Value)) continue;
            items.Add(Make(e.Expression, e.Value));
        }
    }

    /// <summary>The lines to save, newest first.</summary>
    public List<CalcHistoryEntry> ToEntries()
    {
        var list = new List<CalcHistoryEntry>(items.Count);
        foreach (var item in items)
            list.Add(new CalcHistoryEntry { Expression = item.Expression, Value = item.Value });
        return list;
    }

    private Item Make(string expression, double value)
    {
        var text = $"{expression} = {CalcFormat.GroupThousands(CalculatorState.FormatResult(value))}";
        return new Item(text, value, $"{text}##hist{nextId++}", expression);
    }
}
