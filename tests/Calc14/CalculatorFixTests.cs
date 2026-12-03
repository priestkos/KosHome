using Xunit;

namespace KosHome.Apps.Calc14.Tests;

/// <summary>Regression tests for the reviewed bugs C1-C6 (each failed on 7e6a5a0).</summary>
public class CalculatorFixTests
{
    private static void Type(CalculatorState calc, string digits)
    {
        foreach (var c in digits) calc.Digit(c);
    }

    // ---- C2: full precision is kept after '=' ----

    [Fact]
    public void C2_result_after_equals_keeps_full_precision()
    {
        var calc = new CalculatorState();
        Type(calc, "1");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "3");
        Assert.Equal("0.333333333333", calc.Equals_()); // display stays short
        calc.SetOp(CalculatorState.Op.Mul);
        Type(calc, "3");
        Assert.Equal("1", calc.Equals_());
    }

    [Fact]
    public void C2_percent_of_a_result_keeps_full_precision()
    {
        var calc = new CalculatorState();
        Type(calc, "1");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "3");
        calc.Equals_();
        calc.Percent();
        calc.SetOp(CalculatorState.Op.Mul);
        Type(calc, "300");
        Assert.Equal("1", calc.Equals_());
    }

    [Fact]
    public void C2_large_integer_result_shows_every_digit()
    {
        var calc = new CalculatorState();
        Type(calc, "123456789012345");
        calc.SetOp(CalculatorState.Op.Mul);
        Type(calc, "10");
        Assert.Equal("1234567890123450", calc.Equals_());
    }

    [Theory]
    [InlineData(1234567890123456.0, "1234567890123456")]
    [InlineData(9007199254740992.0, "9007199254740992")]   // 2^53: the largest integer a double holds exactly
    [InlineData(-9007199254740992.0, "-9007199254740992")]
    [InlineData(1e15, "1000000000000000")]
    public void C2_FormatResult_large_integers_keep_digits(double value, string expected)
    {
        Assert.Equal(expected, CalculatorState.FormatResult(value));
    }

    [Fact]
    public void C2_history_click_round_trips_the_full_value()
    {
        var history = new CalculatorHistory();
        history.Add("1 \u00f7 3", 1.0 / 3);
        var item = history.Items[0];
        Assert.Equal("1 \u00f7 3 = 0.333333333333", item.Text);

        var calc = new CalculatorState();
        Assert.True(calc.TrySetEntry(item.Value));
        Assert.Equal("0.333333333333", calc.Entry);
        calc.SetOp(CalculatorState.Op.Mul);
        Type(calc, "3");
        Assert.Equal("1", calc.Equals_());
    }

    [Fact]
    public void C2_TrySetEntry_value_rejects_non_finite()
    {
        var calc = new CalculatorState();
        Assert.False(calc.TrySetEntry(double.NaN));
        Assert.False(calc.TrySetEntry(double.PositiveInfinity));
        Assert.Equal("0", calc.Entry);
    }

    [Fact]
    public void C2_typing_after_a_result_drops_the_stored_value()
    {
        var calc = new CalculatorState();
        Type(calc, "1");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "3");
        calc.Equals_();
        Type(calc, "2");                 // new entry replaces the result
        calc.SetOp(CalculatorState.Op.Mul);
        Type(calc, "3");
        Assert.Equal("6", calc.Equals_());
    }

    [Fact]
    public void C2_clear_entry_drops_the_stored_value()
    {
        var calc = new CalculatorState();
        Assert.True(calc.TrySetEntry(1.0 / 3));
        calc.Clear();
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "1");
        Assert.Equal("1", calc.Equals_());
    }

    // ---- C3: a % result after an operator counts as the operand ----

    [Fact]
    public void C3_percent_after_operator_is_used_by_the_next_operator()
    {
        var calc = new CalculatorState();
        Type(calc, "50");
        calc.SetOp(CalculatorState.Op.Mul);
        calc.Percent();
        Assert.Equal("0.5", calc.Entry);
        Assert.Equal("25", calc.SetOp(CalculatorState.Op.Add));
        Type(calc, "1");
        Assert.Equal("26", calc.Equals_());
    }

    [Fact]
    public void C3_percent_result_still_replaced_by_typing_and_not_editable()
    {
        var calc = new CalculatorState();
        Type(calc, "50");
        calc.SetOp(CalculatorState.Op.Mul);
        calc.Percent();
        calc.Backspace();
        Assert.Equal("0.5", calc.Entry);
        Type(calc, "4");
        Assert.Equal("4", calc.Entry);
        Assert.Equal("200", calc.Equals_());
    }

    // ---- C4: '%' right after + or - follows the documented accumulator rule ----

    [Fact]
    public void C4_percent_right_after_plus_is_percent_of_accumulator()
    {
        var calc = new CalculatorState();
        Type(calc, "200");
        calc.SetOp(CalculatorState.Op.Add);
        calc.Percent();                  // 200% of 200
        Assert.Equal("400", calc.Entry);
        Assert.Equal("600", calc.Equals_());
    }

    [Fact]
    public void C4_percent_right_after_minus_is_percent_of_accumulator()
    {
        var calc = new CalculatorState();
        Type(calc, "50");
        calc.SetOp(CalculatorState.Op.Sub);
        calc.Percent();                  // 50% of 50
        Assert.Equal("25", calc.Entry);
        Assert.Equal("25", calc.Equals_());
    }

    // ---- C5: typed entries are capped at digits a double round-trips ----

    [Fact]
    public void C5_entry_caps_at_fifteen_digits()
    {
        var calc = new CalculatorState();
        Type(calc, new string('9', 20));
        Assert.Equal("999999999999999", calc.Entry);

        calc = new CalculatorState();
        Type(calc, "0.12345678901234567");
        Assert.Equal("0.12345678901234", calc.Entry);
    }

    [Fact]
    public void C5_every_capped_entry_round_trips()
    {
        var calc = new CalculatorState();
        Type(calc, "987654321098765");
        Assert.True(calc.TrySetEntry(double.Parse(calc.Entry, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal("987654321098765", calc.Entry);
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "0");
        Assert.Equal("987654321098765", calc.Equals_());
    }

    // ---- C1: /calc echoes the result or the error ----

    [Fact]
    public void C1_command_reports_result_line()
    {
        Assert.True(CalcCommand.TryRun("1+2*3", out var line, out var value));
        Assert.Equal("1+2*3 = 7", line);
        Assert.Equal(7, value);
    }

    [Fact]
    public void C1_command_keeps_full_value_for_history()
    {
        Assert.True(CalcCommand.TryRun("1/3", out var line, out var value));
        Assert.Equal("1/3 = 0.333333333333", line);
        Assert.Equal(1.0 / 3, value);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("6/0")]
    [InlineData("1+")]
    public void C1_command_reports_parse_errors(string expr)
    {
        Assert.False(CalcCommand.TryRun(expr, out var line, out _));
        Assert.StartsWith($"Could not evaluate: {expr}", line);
    }

    // ---- history (C2 round-trip, C7 cached labels) ----

    [Fact]
    public void History_labels_are_built_once_and_unique()
    {
        var history = new CalculatorHistory();
        history.Add("1 + 1", 2);
        var first = history.Items[0].Label;
        history.Add("1 + 1", 2);
        Assert.Same(first, history.Items[1].Label);
        Assert.NotEqual(history.Items[0].Label, history.Items[1].Label);
        Assert.StartsWith("1 + 1 = 2##", history.Items[0].Label);
    }

    [Fact]
    public void History_keeps_the_newest_hundred()
    {
        var history = new CalculatorHistory();
        for (var i = 0; i < 105; i++) history.Add($"{i}", i);
        Assert.Equal(CalculatorHistory.Capacity, history.Items.Count);
        Assert.Equal(104, history.Items[0].Value);
        Assert.Equal(5, history.Items[^1].Value);
        history.Clear();
        Assert.Empty(history.Items);
    }

    // ---- R1: after a chained operator the shown running total is the entry ----

    [Fact]
    public void R1_chained_operator_makes_the_shown_total_the_entry()
    {
        var calc = new CalculatorState();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        Assert.Equal("5", calc.SetOp(CalculatorState.Op.Add));
        Assert.Equal("5", calc.Entry);
        Assert.Equal("5", calc.CopyText);      // Copy takes the number shown, not the hidden 3
        Assert.Equal("10", calc.Equals_());    // 5 + = uses the shown 5 as the right operand, like "5 + ="
    }

    [Fact]
    public void R1_negate_and_percent_after_a_chained_operator_act_on_the_shown_total()
    {
        var calc = new CalculatorState();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        calc.SetOp(CalculatorState.Op.Add);
        calc.Negate();
        Assert.Equal("-5", calc.Entry);
        Assert.Equal("0", calc.Equals_());     // 5 + (-5)

        calc.ClearAll();
        Type(calc, "100");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "100");
        calc.SetOp(CalculatorState.Op.Add);
        calc.Percent();                        // 200% of 200, the same rule as "200 + %"
        Assert.Equal("400", calc.Entry);
        Assert.Equal("600", calc.Equals_());
    }

    [Fact]
    public void R1_typing_after_a_chained_operator_still_starts_a_new_number()
    {
        var calc = new CalculatorState();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        calc.SetOp(CalculatorState.Op.Mul);
        calc.Backspace();                      // the total is not editable text
        Assert.Equal("5", calc.Entry);
        Type(calc, "4");
        Assert.Equal("4", calc.Entry);
        Assert.Equal("20", calc.Equals_());
    }

    // ---- C6: the key grid fits the width it is given ----

    [Theory]
    [InlineData(400f, 8f, 60f, 60f)]   // roomy: keep the 60 px key
    [InlineData(200f, 8f, 60f, 44f)]   // narrow: (200 - 3*8) / 4
    [InlineData(10f, 8f, 60f, 1f)]     // absurdly narrow: never zero or negative
    public void C6_key_size_fits_available_width(float avail, float spacing, float max, float expected)
    {
        Assert.Equal(expected, CalculatorLayout.KeySize(avail, spacing, max), 3);
    }
}
