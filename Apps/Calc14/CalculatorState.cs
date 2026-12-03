using System;
using System.Collections.Generic;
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
    }

    public void ClearAll() // AC — full reset
    {
        entry = "0";
        entryValue = null;
        accumulator = 0;
        pendingOp = Op.None;
        freshEntry = true;
        percentResult = false;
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
        if (entry is "" or "-") entry = "0";
    }

    /// <summary>Percent: "x%" as an operand = x/100; but right after +/-, it is x% of the accumulator.</summary>
    public void Percent()
    {
        if (!TryGetEntryValue(out var v)) return;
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
        freshEntry = true;
        percentResult = false;
        return FormatResult(accumulator);
    }

    /// <summary>Equals: applies pending operation and returns the display string, or null on error.</summary>
    public string? Equals_()
    {
        if (!TryGetEntryValue(out var v))
            return null;

        double result;
        if (pendingOp != Op.None)
            result = Apply(pendingOp, accumulator, v);
        else
            result = v;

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
        return entry;
    }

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
    private sealed record Tok(double Num, char Sym, int Prec, bool Left)
    {
        public Tok(char sym, int prec, bool left) : this(0, sym, prec, left) { }
    }

    private static bool TryTokenize(string s, out List<Tok> tokens)
    {
        tokens = new List<Tok>();
        int i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (char.IsDigit(c) || c == '.')
            {
                int j = i;
                while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '.')) j++;
                if (!double.TryParse(s[i..j], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return false;
                tokens.Add(new Tok(n, ' ', 0, true));
                i = j;
                continue;
            }
            var prec = c switch { '*' or 'x' or '/' => 2, '+' or '-' => 1, _ => 0 };
            if (prec == 0) return false;
            tokens.Add(new Tok(c, prec, true));
            i++;
        }
        return tokens.Count > 0;
    }

    /// <summary>Shunting-yard evaluation of a plain + - * / expression. Null on parse error, divide by zero or a non-finite result.</summary>
    public static double? Evaluate(string expression)
    {
        if (!TryTokenize(expression, out var tokens)) return null;

        var output = new Queue<Tok>();
        var ops = new Stack<Tok>();
        var expectOperand = true;

        foreach (var t in tokens)
        {
            if (t.Num != 0 || t.Sym == ' ')
            {
                output.Enqueue(t);
                expectOperand = false;
                continue;
            }
            if (expectOperand) // unary minus
            {
                if (t.Sym == '-') { output.Enqueue(new Tok(-1, ' ', 0, true)); ops.Push(new Tok('*', 2, true)); continue; }
                if (t.Sym != '+') return null;
                continue;
            }
            while (ops.Count > 0 && (ops.Peek().Prec > t.Prec || (ops.Peek().Prec == t.Prec && t.Left)))
                output.Enqueue(ops.Pop());
            ops.Push(t);
            expectOperand = true;
        }
        if (expectOperand) return null;

        while (ops.Count > 0) output.Enqueue(ops.Pop());

        var st = new Stack<double>();
        foreach (var t in output)
        {
            if (t.Num != 0 || t.Sym == ' ') { st.Push(t.Num); continue; }
            if (st.Count < 2) return null;
            var b = st.Pop();
            var a = st.Pop();
            if (t.Sym == '/' && b == 0) return null;
            st.Push(Apply(t.Sym switch
            {
                '+' => Op.Add,
                '-' => Op.Sub,
                '*' or 'x' => Op.Mul,
                _ => Op.Div,
            }, a, b));
        }

        if (st.Count != 1) return null;
        var result = st.Pop();
        return double.IsFinite(result) ? result : null;
    }
}
