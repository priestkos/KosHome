using System.Collections.Generic;

namespace KosHome.Apps.Calc14;

/// <summary>Newest-first calculation history. Each line's text and ImGui label are built once, when added, and the
/// full-precision result is kept so clicking a line loads the exact value rather than the rounded text.</summary>
public sealed class CalculatorHistory
{
    public const int Capacity = 100;

    /// <param name="Text">"expr = result" as shown.</param>
    /// <param name="Value">The result at full precision.</param>
    /// <param name="Label">Text plus a unique ImGui id suffix.</param>
    public sealed record Item(string Text, double Value, string Label);

    private readonly List<Item> items = new();
    private long nextId;

    public IReadOnlyList<Item> Items => items;

    public void Add(string expression, double value)
    {
        var text = $"{expression} = {CalculatorState.FormatResult(value)}";
        items.Insert(0, new Item(text, value, $"{text}##hist{nextId++}"));
        if (items.Count > Capacity) items.RemoveAt(items.Count - 1);
    }

    public void Clear() => items.Clear();
}
