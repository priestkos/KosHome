using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace KosHome.Apps.Calc14;

public sealed class CalculatorWindow : Window, IDisposable
{
    /// <summary>What a key does; the grid below is a static table, so a frame allocates no closures.</summary>
    private enum KeyKind { AllClear, ClearEntry, Backspace, Digit, Op, Percent, Equals }

    private readonly record struct Key(string Label, KeyKind Kind, char Char = '\0', CalculatorState.Op Op = CalculatorState.Op.None);

    private static readonly Key[] Keys =
    [
        new("AC", KeyKind.AllClear), new("CE", KeyKind.ClearEntry), new("\u232b", KeyKind.Backspace), new("\u00f7", KeyKind.Op, '\u00f7', CalculatorState.Op.Div),
        new("7", KeyKind.Digit, '7'), new("8", KeyKind.Digit, '8'), new("9", KeyKind.Digit, '9'), new("\u00d7", KeyKind.Op, '\u00d7', CalculatorState.Op.Mul),
        new("4", KeyKind.Digit, '4'), new("5", KeyKind.Digit, '5'), new("6", KeyKind.Digit, '6'), new("\u2212", KeyKind.Op, '\u2212', CalculatorState.Op.Sub),
        new("1", KeyKind.Digit, '1'), new("2", KeyKind.Digit, '2'), new("3", KeyKind.Digit, '3'), new("+", KeyKind.Op, '+', CalculatorState.Op.Add),
        new("%", KeyKind.Percent), new("0", KeyKind.Digit, '0'), new(".", KeyKind.Digit, '.'), new("=", KeyKind.Equals),
    ];

    private readonly CalculatorState calc = new();
    private readonly CalculatorHistory history = new();
    private string display = "0";
    private string subDisplay = string.Empty;
    private bool showHistory = true;

    // The host draws Draw() inside its own child window, so this window's Flags/Size are never applied: none are set.
    public CalculatorWindow() : base("Calculator##Calc14")
    {
    }

    /// <summary>Adds a finished calculation; <paramref name="value"/> is kept at full precision for re-use.</summary>
    public void AddHistory(string expression, double value) => history.Add(expression, value);

    private void ApplyOp(CalculatorState.Op op, char symbol)
    {
        var before = calc.Entry;
        var shown = calc.SetOp(op);
        if (shown == "Error")
        {
            display = "Error";
            subDisplay = string.Empty;
            return;
        }

        if (calc.HasPending || shown != before)
            subDisplay = $"{shown} {symbol}";
        display = shown;
    }

    private void Equals()
    {
        var expr = calc.HasPending
            ? $"{CalculatorState.FormatResult(calc.Accumulator)} {OpName(calc.CurrentOp)} {calc.Entry}"
            : calc.Entry;
        var result = calc.Equals_();
        if (result is null)
        {
            display = "Error";
            subDisplay = string.Empty;
            return;
        }
        if (expr != result) history.Add(expr, calc.EntryValue);
        subDisplay = string.Empty;
        display = result;
    }

    private static string OpName(CalculatorState.Op op) => op switch
    {
        CalculatorState.Op.Add => "+",
        CalculatorState.Op.Sub => "\u2212",
        CalculatorState.Op.Mul => "\u00d7",
        CalculatorState.Op.Div => "\u00f7",
        _ => "",
    };

    private void Press(in Key key)
    {
        switch (key.Kind)
        {
            case KeyKind.AllClear:
                calc.ClearAll();
                display = "0";
                subDisplay = string.Empty;
                break;
            case KeyKind.ClearEntry: // keep subDisplay so the pending op remains visible
                calc.Clear();
                display = "0";
                break;
            case KeyKind.Backspace:
                calc.Backspace();
                display = calc.Entry;
                break;
            case KeyKind.Digit:
                calc.Digit(key.Char);
                display = calc.Entry;
                break;
            case KeyKind.Op:
                ApplyOp(key.Op, key.Char);
                break;
            case KeyKind.Percent:
                calc.Percent();
                display = calc.Entry;
                if (display == "Error") subDisplay = string.Empty;
                break;
            case KeyKind.Equals:
                Equals();
                break;
        }
    }

    public override void Draw()
    {
        // ---- display ----
        if (subDisplay.Length > 0)
            ImGui.TextUnformatted(subDisplay);
        else
            ImGui.Dummy(new Vector2(0, ImGui.GetTextLineHeight()));

        // right-aligned result, auto-shrink font if too long
        var scale = display.Length > 14 ? 0.8f : display.Length > 9 ? 1.2f : 1.6f;
        ImGui.SetWindowFontScale(scale);
        var w = ImGui.GetContentRegionAvail().X;
        var tw = ImGui.CalcTextSize(display).X;
        ImGui.SetCursorPosX(MathF.Max(0, w - tw));
        ImGui.TextUnformatted(display);
        ImGui.SetWindowFontScale(1f);

        ImGui.Spacing();

        // ---- button grid: up to 60 px keys, smaller when the tablet is narrower than the grid ----
        var bs = CalculatorLayout.KeySize(ImGui.GetContentRegionAvail().X, ImGui.GetStyle().ItemSpacing.X,
                                          60 * ImGuiHelpers.GlobalScale);
        var keySize = new Vector2(bs, bs);
        for (var i = 0; i < Keys.Length; i++)
        {
            if (i % CalculatorLayout.Columns != 0) ImGui.SameLine();
            if (ImGui.Button(Keys[i].Label, keySize)) Press(Keys[i]);
        }

        // ---- history ----
        ImGui.Spacing();
        ImGui.Checkbox("History", ref showHistory);

        if (showHistory)
        {
            using (var _ = ImRaii.Child("##history", new Vector2(0, 130 * ImGuiHelpers.GlobalScale), true))
            {
                var items = history.Items;
                if (items.Count == 0)
                {
                    ImGui.TextDisabled("No calculations yet.");
                }
                else
                {
                    for (var i = 0; i < items.Count; i++)
                    {
                        if (i > 0) ImGui.Separator();
                        // clicking a result loads its full-precision value as the current entry
                        if (ImGui.Selectable(items[i].Label) && calc.TrySetEntry(items[i].Value))
                            display = calc.Entry;
                    }
                }
            }

            if (ImGui.Button("Clear History"))
                history.Clear();
        }
    }

    public void Dispose() { }
}
