namespace KosHome.Apps.Calc14;

/// <summary>The text side of "/calc &lt;expression&gt;": evaluates and builds the line echoed to the player's own chat log.</summary>
public static class CalcCommand
{
    /// <summary>True with "expr = result" and the full-precision value, or false with an error line.</summary>
    public static bool TryRun(string expression, out string line, out double value)
    {
        expression = expression.Trim();
        var result = CalculatorState.Evaluate(expression);
        if (result is { } v)
        {
            value = v;
            line = $"{expression} = {CalculatorState.FormatResult(v)}";
            return true;
        }

        value = double.NaN;
        line = $"Could not evaluate: {expression} (numbers with + - * /, x also multiplies; no division by zero)";
        return false;
    }
}
