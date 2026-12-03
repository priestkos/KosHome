using System;
using System.Globalization;
using System.Text;

namespace KosHome.Apps.Calc14;

/// <summary>
/// Evaluates a typed "/calc" expression.
/// <list type="bullet">
/// <item>Operators <c>+ - * /</c> (<c>x</c> also multiplies), unary <c>+</c>/<c>-</c>, and brackets <c>( )</c>.
/// No implicit multiplication: <c>2(3)</c> is an error.</item>
/// <item>Numbers may carry a gil suffix, case-insensitive: <c>k</c> = thousand, <c>m</c> = million, <c>b</c> = billion
/// (<c>1.5m</c> = 1,500,000). The suffix is applied as a decimal exponent, so <c>1.1m</c> is exactly 1100000.</item>
/// <item>A comma is only ever a thousands separator: <c>1,000,000</c> and <c>12,345.5</c> are fine; a comma that is not
/// followed by exactly three digits, or that sits after the decimal point (<c>1,5</c>, <c>12,34,567</c>,
/// <c>1.000,5</c>) is rejected as ambiguous, never read as a decimal point.</item>
/// <item>Full-width characters from a Japanese IME (<c>１２＋３</c>, <c>（</c>, <c>％</c>, <c>ｍ</c>, the ideographic
/// space) and the signs <c>×</c> <c>÷</c> <c>−</c> are read as their ASCII equivalents. Other scripts' digits are not.</item>
/// </list>
/// <para><b>Percent.</b> <c>%</c> follows a number or a bracket. <c>p%</c> on its own is p/100 (<c>50%</c> = 0.5,
/// <c>500k*5%</c> = 25,000, <c>1000/50%</c> = 2,000). The one exception: when a term that is only <c>p%</c> (optionally
/// signed) is added or subtracted, it is p% of everything to its left, as on a desk calculator and on the button
/// calculator: <c>200+10%</c> = 220, <c>1,000,000-5%</c> = 950,000, <c>100+50+10%</c> = 165. A bracketed percent is a
/// plain number (<c>200+(10%)</c> = 200.1), and so is one that is multiplied or divided first (<c>200+10%*2</c> = 200.2).
/// <c>%</c> is never a remainder: <c>10 % 3</c> is an error.</para>
/// </summary>
public static class CalcExpression
{
    /// <summary>Deepest nesting of brackets and unary signs accepted, so a hostile line cannot exhaust the stack.</summary>
    public const int MaxDepth = 64;

    /// <summary>The value, or a one-line reason it could not be evaluated (Value is NaN then).</summary>
    public readonly record struct Result(double Value, string? Error)
    {
        public bool Ok => Error is null;
    }

    public static Result Evaluate(string text)
    {
        try
        {
            var v = new Parser(Normalize(text ?? string.Empty)).Run();
            return double.IsFinite(v) ? new Result(v, null) : new Result(double.NaN, "the result is too large");
        }
        catch (FormatException ex)
        {
            return new Result(double.NaN, ex.Message);
        }
    }

    /// <summary>Full-width ASCII forms (U+FF01..U+FF5E) and the ideographic space to ASCII; × ÷ − to * / -.</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            sb.Append(c switch
            {
                >= '\uFF01' and <= '\uFF5E' => (char)(c - 0xFEE0),
                '\u3000' => ' ',
                '\u00D7' => '*',
                '\u00F7' => '/',
                '\u2212' => '-',
                _ => c,
            });
        }
        return sb.ToString();
    }

    private sealed class Parser(string s)
    {
        private int pos;
        private int depth;

        public double Run()
        {
            SkipSpace();
            if (pos >= s.Length) throw new FormatException("nothing to calculate");
            var v = Expr();
            SkipSpace();
            if (pos < s.Length) throw Unexpected();
            return v;
        }

        // expr := term (('+' | '-') term)*
        private double Expr()
        {
            var left = Term(out var bare);
            if (bare) left /= 100.0;
            while (true)
            {
                SkipSpace();
                if (pos >= s.Length || (s[pos] != '+' && s[pos] != '-')) return left;
                var op = s[pos++];
                var right = Term(out bare);
                if (bare) right = left * right / 100.0; // p% of everything to the left
                left = op == '+' ? left + right : left - right;
            }
        }

        // term := unary (('*' | 'x' | '/') unary)*
        // bare = the term is a lone (signed) p%; its value is then p, not p/100, so Expr can scale it.
        private double Term(out bool bare)
        {
            var v = Unary(out var pct);
            bare = pct;
            while (true)
            {
                SkipSpace();
                if (pos >= s.Length || (s[pos] != '*' && s[pos] != 'x' && s[pos] != '/')) return v;
                if (bare)
                {
                    v /= 100.0;
                    bare = false;
                }
                var op = s[pos++];
                var r = Unary(out var rPct);
                if (op == '/')
                {
                    if (r == 0) throw new FormatException("division by zero");
                    v = rPct ? v * 100.0 / r : v / r;
                }
                else
                {
                    v = rPct ? v * r / 100.0 : v * r;
                }
            }
        }

        // unary := ('+' | '-') unary | postfix     (pct: the operand ended in %, value still unscaled)
        private double Unary(out bool pct)
        {
            SkipSpace();
            if (pos < s.Length && (s[pos] == '+' || s[pos] == '-'))
            {
                var neg = s[pos++] == '-';
                Enter();
                var v = Unary(out pct);
                depth--;
                return neg ? -v : v;
            }
            return Postfix(out pct);
        }

        // postfix := primary '%'?
        private double Postfix(out bool pct)
        {
            var v = Primary();
            SkipSpace();
            pct = pos < s.Length && s[pos] == '%';
            if (!pct) return v;
            pos++;
            SkipSpace();
            if (pos < s.Length && s[pos] == '%') throw new FormatException("use % once");
            if (pos < s.Length && (char.IsAsciiDigit(s[pos]) || s[pos] == '.'))
                throw new FormatException("% is a percentage (50% = 0.5), not a remainder");
            return v;
        }

        // primary := number | '(' expr ')'
        private double Primary()
        {
            SkipSpace();
            if (pos >= s.Length) throw new FormatException("the expression ends too early");
            var c = s[pos];
            if (c == '(')
            {
                pos++;
                Enter();
                var v = Expr();
                depth--;
                SkipSpace();
                if (pos >= s.Length || s[pos] != ')') throw new FormatException("missing )");
                pos++;
                return v;
            }
            if (char.IsAsciiDigit(c) || c == '.' || c == ',') return Number();
            throw Unexpected();
        }

        private double Number()
        {
            var start = pos;
            while (pos < s.Length && (char.IsAsciiDigit(s[pos]) || s[pos] == '.' || s[pos] == ',')) pos++;
            var text = s[start..pos];

            var dot = text.IndexOf('.');
            if (dot >= 0 && text.IndexOf('.', dot + 1) >= 0) throw new FormatException($"'{text}' is not a number");
            var whole = dot < 0 ? text : text[..dot];
            var frac = dot < 0 ? string.Empty : text[(dot + 1)..];
            if (frac.Contains(',') || (whole.Contains(',') && !IsGrouped(whole)))
                throw new FormatException(
                    $"'{text}' is ambiguous: use . for decimals (1.5) and commas only between groups of three digits (1,500)");
            whole = whole.Replace(",", string.Empty);
            if (whole.Length == 0 && frac.Length == 0) throw new FormatException($"'{text}' is not a number");

            var exponent = 0;
            if (pos < s.Length)
            {
                exponent = s[pos] switch { 'k' or 'K' => 3, 'm' or 'M' => 6, 'b' or 'B' => 9, _ => 0 };
                if (exponent != 0) pos++;
            }
            if (pos < s.Length && char.IsAsciiLetter(s[pos]) && s[pos] != 'x')
                throw new FormatException($"unknown suffix '{s[pos]}' (use k, m or b)");

            var number = (whole.Length == 0 ? "0" : whole) + (frac.Length > 0 ? "." + frac : string.Empty)
                         + (exponent != 0 ? "e" + exponent.ToString(CultureInfo.InvariantCulture) : string.Empty);
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                throw new FormatException($"'{text}' is not a number");
            if (!double.IsFinite(v)) throw new FormatException("a number is too large");
            return v;
        }

        /// <summary>1-3 digits, then one or more ",ddd" groups.</summary>
        private static bool IsGrouped(string whole)
        {
            var groups = whole.Split(',');
            if (groups[0].Length is < 1 or > 3) return false;
            for (var i = 1; i < groups.Length; i++)
                if (groups[i].Length != 3) return false;
            return true;
        }

        private void Enter()
        {
            if (++depth > MaxDepth) throw new FormatException("too many brackets or signs");
        }

        private void SkipSpace()
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        }

        private FormatException Unexpected() =>
            new(s[pos] == ')' ? "unmatched )" : $"unexpected '{s[pos]}'");
    }
}
