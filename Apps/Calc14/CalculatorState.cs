using System;
using System.Globalization;

namespace KosHome.Apps.Calc14;

/// <summary>Calculator state machine: entry, pending operation, history, percentage handling.</summary>
public sealed class CalculatorState
{
    /// <summary>Pending binary operation kinds.</summary>
    public enum Op { None, Add, Sub, Mul, Div }

    /// <summary>Most digits a typed entry may hold: any 15 significant decimal digits survive a round trip through a
    /// double unchanged (DBL_DIG), 16 or more do not always.</summary>
    public const int MaxDigits = 15;

    /// <summary>2^53: every integer up to this size is held exactly by a double, so it is shown with all its digits.</summary>
    private const double MaxExactInteger = 9007199254740992.0;

    private string entry = "0";
    private double? entryValue;       // full-precision value of a result/percent/history entry; null = parse the typed text
    private Op pendingOp = Op.None;
    private double accumulator;
    private bool freshEntry = true;   // next digit starts a new entry; false once the entry holds an operand for SetOp
    private bool percentResult;       // entry is a % result: typing replaces it, but it still counts as an operand for SetOp
    private Op lastOp = Op.None;      // the operation and right operand the last '=' applied, for a repeated '='
    private double lastOperand;
    private bool repeatReady;         // the entry is still that '=' result (or its negation): another '=' repeats

    /// <summary>The entry as displayed. A result is shown rounded; its full value is kept separately.</summary>
    public string Entry => entry;
    public bool HasPending => pendingOp != Op.None;
    public double Accumulator => accumulator;
    public Op CurrentOp => pendingOp;

    /// <summary>Formats a numeric result for display and history (always invariant culture).</summary>
    public static string FormatResult(double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) return "Error";
        var abs = Math.Abs(d);
        if (abs <= MaxExactInteger && d == Math.Floor(d))
            return ((long)d).ToString(CultureInfo.InvariantCulture); // every digit, no exponent
        return abs >= 1e15 || (abs < 1e-10 && d != 0)
            ? d.ToString("G9", CultureInfo.InvariantCulture)
            : d.ToString("0.############", CultureInfo.InvariantCulture);
    }

    private static bool IsErrorValue(double d) => double.IsNaN(d) || double.IsInfinity(d);

    /// <summary>The entry's numeric value: the kept full-precision value of a result, else the typed text.</summary>
    private bool TryGetEntryValue(out double v)
    {
        if (entryValue is { } kept)
        {
            v = kept;
            return true;
        }
        return double.TryParse(entry, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    private void SetResultEntry(double v)
    {
        entryValue = v;
        entry = FormatResult(v);
    }

    /// <summary>
    /// Loads a display/history value as the current entry without keystroke replay.
    /// Rejects non-numeric strings (including "Error").
    /// </summary>
    public bool TrySetEntry(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "Error")
            return false;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            return false;
        return TrySetEntry(v);
    }

    /// <summary>Loads a value (e.g. a history result) as the current entry, keeping its full precision.</summary>
    public bool TrySetEntry(double value)
    {
        if (IsErrorValue(value))
            return false;

        ClearAll();
        SetResultEntry(value);
        freshEntry = true;
        return true;
    }

    public void Digit(char c)
    {
        if (c != '.' && (c < '0' || c > '9'))
            return;
        repeatReady = false;

        if (freshEntry || percentResult || entry == "0" && !entry.Contains('.'))
        {
            entry = c == '.' ? "0." : c.ToString();
            entryValue = null;
            freshEntry = false;
            percentResult = false;
            return;
        }

        if (c == '.')
        {
            if (!entry.Contains('.')) entry += '.';
            return;
        }

        if (CountDigits(entry) < MaxDigits) entry += c;
    }

    private static int CountDigits(string s)
    {
        var n = 0;
        foreach (var ch in s)
            if (ch is >= '0' and <= '9') n++;
        return n;
    }

    public void Clear() // CE — clear current entry only
    {
        entry = "0";
        entryValue = null;
        freshEntry = true;
        percentResult = false;
        repeatReady = false;
    }

    public void ClearAll() // AC — full reset
    {
        entry = "0";
        entryValue = null;
        accumulator = 0;
        pendingOp = Op.None;
        freshEntry = true;
        percentResult = false;
        lastOp = Op.None;
        lastOperand = 0;
        repeatReady = false;
    }

    private void SetError()
    {
        ClearAll();
        entry = "Error";
    }

    public void Backspace()
    {
        if (freshEntry || percentResult) return;
        entry = entry.Length <= 1 ? "0" : entry[..^1];
        if (entry is "" or "-" or "-0") entry = "0";
    }

    /// <summary>Percent: "x%" as an operand = x/100; but right after +/-, it is x% of the accumulator.</summary>
    public void Percent()
    {
        if (!TryGetEntryValue(out var v)) return;
        repeatReady = false;
        // After + or −, x% is x% of the accumulator, also when no new digits were typed ("200 + %" is 200% of 200).
        var result = pendingOp is Op.Add or Op.Sub ? accumulator * v / 100.0 : v / 100.0;
        if (IsErrorValue(result))
        {
            SetError();
            return;
        }
        SetResultEntry(result);
        percentResult = true;
        freshEntry = false; // the % result is the operand the next operator or '=' uses
    }

    /// <summary>Sets the pending operation and folds the previous one in (immediate execution).</summary>
    public string SetOp(Op op)
    {
        if (!TryGetEntryValue(out var v))
            return entry;

        if (pendingOp != Op.None && !freshEntry)
            accumulator = Apply(pendingOp, accumulator, v);
        else if (!freshEntry || pendingOp == Op.None)
            accumulator = v;

        if (IsErrorValue(accumulator))
        {
            SetError();
            return entry;
        }

        pendingOp = op;
        // The running total is what the window now shows, so it becomes the entry: Copy, ±, % and '=' act on the
        // number on screen (2 + 3 + = gives 10, like 5 + =). Typing still starts a new number.
        SetResultEntry(accumulator);
        freshEntry = true;
        percentResult = false;
        repeatReady = false;
        return entry;
    }

    /// <summary>Equals: applies the pending operation and returns the display string, or null on error. Pressed again
    /// straight after, it repeats the last operation with the same right operand: 5 + = = gives 10, then 15.</summary>
    public string? Equals_()
    {
        if (!TryGetEntryValue(out var v))
            return null;

        double result;
        var applied = true; // an operation was done, so a further '=' may repeat it
        if (pendingOp != Op.None)
        {
            result = Apply(pendingOp, accumulator, v);
            lastOp = pendingOp;
            lastOperand = v;
        }
        else if (repeatReady && lastOp != Op.None)
        {
            result = Apply(lastOp, v, lastOperand);
        }
        else
        {
            result = v; // only the number shown (typed, loaded or after CE): nothing to repeat later
            applied = false;
        }

        if (IsErrorValue(result))
        {
            SetError();
            return null;
        }

        SetResultEntry(result);
        accumulator = 0;
        pendingOp = Op.None;
        freshEntry = true;
        percentResult = false;
        repeatReady = applied && lastOp != Op.None;
        return entry;
    }

    /// <summary>The calculation the next '=' will do, for its history line ("1,500 + 1,500", grouped for display),
    /// or null when '=' would only repeat the number shown.</summary>
    public string? DescribeEquals()
    {
        if (pendingOp != Op.None)
            return $"{CalcFormat.GroupThousands(FormatResult(accumulator))} {OpSymbol(pendingOp)} {CalcFormat.GroupThousands(entry)}";
        if (repeatReady && lastOp != Op.None)
            return $"{CalcFormat.GroupThousands(entry)} {OpSymbol(lastOp)} {CalcFormat.GroupThousands(FormatResult(lastOperand))}";
        return null;
    }

    /// <summary>The ± key: changes the sign of the number shown. While typing it flips the typed text (typing goes on
    /// after it); on a result, a % result or a loaded value it negates the kept value; straight after an operator it
    /// makes the negated number the right operand (5 + ± = gives 0). Zero and Error are left alone.</summary>
    public void Negate()
    {
        if (entry == "Error") return;

        if (!freshEntry && entryValue is null)
        {
            if (entry == "0") return;
            entry = entry.StartsWith('-') ? entry[1..] : "-" + entry;
            return;
        }

        if (!TryGetEntryValue(out var v) || v == 0) return;
        SetResultEntry(-v);
        if (freshEntry && pendingOp != Op.None)
        {
            percentResult = true; // an operand now, but typing still replaces it
            freshEntry = false;
        }
    }

    /// <summary>The number shown as plain text for the clipboard (no thousands separators), or null on Error.</summary>
    public string? CopyText => TryGetEntryValue(out var v) && !IsErrorValue(v) ? FormatResult(v) : null;

    /// <summary>The sign shown for an operation in the window and its history lines.</summary>
    public static string OpSymbol(Op op) => op switch
    {
        Op.Add => "+",
        Op.Sub => "\u2212",
        Op.Mul => "\u00d7",
        Op.Div => "\u00f7",
        _ => "",
    };

    /// <summary>The entry's value at full precision (NaN after an error); history stores this, not the display text.</summary>
    public double EntryValue => TryGetEntryValue(out var v) ? v : double.NaN;

    public static double Apply(Op op, double a, double b) => op switch
    {
        Op.Add => a + b,
        Op.Sub => a - b,
        Op.Mul => a * b,
        Op.Div => b == 0 ? double.NaN : a / b,
        _ => b,
    };

    // ---------- expression evaluation (for /calc <expr>) ----------

    /// <summary>Evaluates a typed expression (see <see cref="CalcExpression"/> for what is accepted). Null on any error;
    /// <see cref="CalcExpression.Evaluate"/> gives the reason.</summary>
    public static double? Evaluate(string expression)
    {
        var r = CalcExpression.Evaluate(expression);
        return r.Ok ? r.Value : null;
    }
}
