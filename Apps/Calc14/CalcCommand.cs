namespace KosHome.Apps.Calc14;

/// <summary>The text side of "/calc &lt;expression&gt;": evaluates and builds the line echoed to the player's own chat log.</summary>
public static class CalcCommand
{
    /// <summary>True with "expr = result" (result grouped in thousands) and the full-precision value, or false with an
    /// error line that says why.</summary>
    public static bool TryRun(string expression, out string line, out double value)
    {
        expression = expression.Trim();
        var result = CalcExpression.Evaluate(expression);
        if (result.Ok)
        {
            value = result.Value;
            line = $"{expression} = {CalcFormat.GroupThousands(CalculatorState.FormatResult(value))}";
            return true;
        }

        value = double.NaN;
        line = $"Could not evaluate: {expression}: {result.Error}";
        return false;
    }
}
