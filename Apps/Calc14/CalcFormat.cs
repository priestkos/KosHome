namespace KosHome.Apps.Calc14;

/// <summary>Display-only formatting. Copied text and saved values never carry the separators.</summary>
public static class CalcFormat
{
    /// <summary>Puts a comma between each group of three digits in the whole-number part of a formatted number
    /// ("-1234567.5" → "-1,234,567.5"). Anything else (e.g. "Error", exponent forms' 1-digit mantissa) is unchanged.</summary>
    public static string GroupThousands(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var start = s[0] == '-' ? 1 : 0;
        var end = start;
        while (end < s.Length && char.IsAsciiDigit(s[end])) end++;
        var digits = end - start;
        if (digits <= 3) return s;

        var sb = new System.Text.StringBuilder(s.Length + digits / 3);
        sb.Append(s, 0, start);
        for (var i = start; i < end; i++)
        {
            if (i > start && (end - i) % 3 == 0) sb.Append(',');
            sb.Append(s[i]);
        }
        sb.Append(s, end, s.Length - end);
        return sb.ToString();
    }
}
