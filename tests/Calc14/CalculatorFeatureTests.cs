using System.Reflection;
using Newtonsoft.Json;
using Xunit;

namespace KosHome.Apps.Calc14.Tests;

/// <summary>Approved features: gil suffixes and thousands separators (F1), brackets and % in /calc (F2), history kept
/// across sessions, copy, the +/- key and repeated = (F4), full-width input from a Japanese IME (F5).</summary>
public class CalculatorFeatureTests
{
    private static void Type(CalculatorState calc, string digits)
    {
        foreach (var c in digits) calc.Digit(c);
    }

    private static double Eval(string expr)
    {
        var r = CalcExpression.Evaluate(expr);
        Assert.True(r.Ok, $"{expr}: {r.Error}");
        return r.Value;
    }

    /// <summary>ASCII to the full-width forms an IME types (U+FF01..U+FF5E), spaces to the ideographic space.</summary>
    private static string FullWidth(string ascii) =>
        new(ascii.Select(c => c == ' ' ? '\u3000' : c is >= '!' and <= '~' ? (char)(c + 0xFEE0) : c).ToArray());

    // ---------------- F1: gil suffixes and thousands separators ----------------

    [Theory]
    [InlineData("1.5m", 1500000.0)]
    [InlineData("1.5M", 1500000.0)]
    [InlineData("2k", 2000.0)]
    [InlineData("2K", 2000.0)]
    [InlineData("1b", 1e9)]
    [InlineData("1B", 1e9)]
    [InlineData(".5k", 500.0)]
    [InlineData("1.1m", 1100000.0)]
    [InlineData("0.3m", 300000.0)]
    [InlineData("1,000,000", 1000000.0)]
    [InlineData("12,345.5", 12345.5)]
    [InlineData("1,500k", 1500000.0)]
    [InlineData("999", 999.0)]
    [InlineData("2x3k", 6000.0)]
    [InlineData("1.5m/3", 500000.0)]
    [InlineData("1,000,000 - 250k", 750000.0)]
    public void F1_suffixes_and_separators_are_exact(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr)); // exact, not within a tolerance
    }

    [Theory]
    [InlineData("1,5")]
    [InlineData("1,50")]
    [InlineData("1,5000")]
    [InlineData("12,34,567")]
    [InlineData(",5")]
    [InlineData("1,")]
    [InlineData("1,,000")]
    [InlineData("1.000,5")]
    [InlineData("1,000.000,5")]
    public void F1_ambiguous_commas_are_rejected_with_a_reason(string expr)
    {
        var r = CalcExpression.Evaluate(expr);
        Assert.False(r.Ok);
        Assert.Contains("ambiguous", r.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Null(CalculatorState.Evaluate(expr));
    }

    [Theory]
    [InlineData("1.5km")]
    [InlineData("5q")]
    [InlineData("1e5")]
    [InlineData("1.2.3")]
    public void F1_other_bad_numbers_are_rejected(string expr)
    {
        Assert.False(CalcExpression.Evaluate(expr).Ok);
    }

    [Fact]
    public void F1_command_error_names_the_comma_problem()
    {
        Assert.False(CalcCommand.TryRun("1,5", out var line, out var value));
        Assert.StartsWith("Could not evaluate: 1,5", line);
        Assert.Contains("ambiguous", line, StringComparison.OrdinalIgnoreCase);
        Assert.True(double.IsNaN(value));
    }

    [Fact]
    public void F1_command_result_is_grouped_in_thousands()
    {
        Assert.True(CalcCommand.TryRun("1.5m*3", out var line, out var value));
        Assert.Equal("1.5m*3 = 4,500,000", line);
        Assert.Equal(4500000.0, value);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("999", "999")]
    [InlineData("1000", "1,000")]
    [InlineData("-1000", "-1,000")]
    [InlineData("-12", "-12")]
    [InlineData("1234567.891", "1,234,567.891")]
    [InlineData("-1234567.891", "-1,234,567.891")]
    [InlineData("1234.", "1,234.")]
    [InlineData("0.123456", "0.123456")]
    [InlineData("9007199254740992", "9,007,199,254,740,992")]
    [InlineData("1.23456789E+20", "1.23456789E+20")]
    [InlineData("Error", "Error")]
    [InlineData("", "")]
    public void F1_group_thousands(string raw, string expected)
    {
        Assert.Equal(expected, CalcFormat.GroupThousands(raw));
    }

    [Fact]
    public void F1_history_line_is_grouped()
    {
        var history = new CalculatorHistory();
        history.Add("1.5m", 1500000);
        Assert.Equal("1.5m = 1,500,000", history.Items[0].Text);
    }

    // ---------------- F2: brackets and % in expressions ----------------

    [Theory]
    [InlineData("(1200-50)*0.95", 1092.5)]
    [InlineData("500k*5%", 25000.0)]
    [InlineData("50%", 0.5)]
    [InlineData("200+10%", 220.0)]
    [InlineData("200-10%", 180.0)]
    [InlineData("100+50+10%", 165.0)]
    [InlineData("10%+5", 5.1)]
    [InlineData("200+(10%)", 200.1)]
    [InlineData("(200+10)%", 2.1)]
    [InlineData("200*10%", 20.0)]
    [InlineData("200+10%*2", 200.2)]
    [InlineData("200 + -10%", 180.0)]
    [InlineData("1000/50%", 2000.0)]
    [InlineData("((2))", 2.0)]
    [InlineData("-(3+4)", -7.0)]
    [InlineData("2*(3+4)", 14.0)]
    [InlineData("(1+2)", 3.0)]
    [InlineData("1,000,000 - 5%", 950000.0)]
    public void F2_brackets_and_percent(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr), precision: 10);
    }

    [Theory]
    [InlineData("(1+2")]
    [InlineData("1+2)")]
    [InlineData("()")]
    [InlineData("5%%")]
    [InlineData("%5")]
    [InlineData("10 % 3")]
    [InlineData("2(3)")]
    [InlineData("(2)3")]
    [InlineData("5/0%")]
    [InlineData("5/(2-2)")]
    public void F2_bad_brackets_and_percent_are_rejected(string expr)
    {
        var r = CalcExpression.Evaluate(expr);
        Assert.False(r.Ok);
        Assert.False(string.IsNullOrWhiteSpace(r.Error));
    }

    [Fact]
    public void F2_deep_nesting_is_an_error_not_a_crash()
    {
        var deep = new string('(', 5000) + "1" + new string(')', 5000);
        Assert.False(CalcExpression.Evaluate(deep).Ok);
        var signs = new string('-', 5000) + "1";
        Assert.False(CalcExpression.Evaluate(signs).Ok);
        Assert.Equal(1.0, Eval(new string('(', 20) + "1" + new string(')', 20)));
    }

    [Fact]
    public void F2_button_percent_rule_is_unchanged()
    {
        // 200 + 10 % = 220 (x% of the accumulator after + or -); 50 % on its own = 0.5
        var calc = new CalculatorState();
        Type(calc, "200");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "10");
        calc.Percent();
        Assert.Equal("20", calc.Entry);
        Assert.Equal("220", calc.Equals_());

        calc.ClearAll();
        Type(calc, "50");
        calc.Percent();
        Assert.Equal("0.5", calc.Entry);
    }

    // ---------------- F4: history kept, copy, +/-, repeated = ----------------

    [Fact]
    public void F4_history_round_trips_newest_first_at_full_precision()
    {
        var history = new CalculatorHistory();
        history.Add("1/3", 1 / 3.0);
        history.Add("2+2", 4);
        var saved = history.ToEntries();
        Assert.Equal(2, saved.Count);
        Assert.Equal("2+2", saved[0].Expression);

        var loaded = new CalculatorHistory();
        loaded.Load(saved);
        Assert.Equal(2, loaded.Items.Count);
        Assert.Equal("2+2 = 4", loaded.Items[0].Text);
        Assert.Equal(1 / 3.0, loaded.Items[1].Value); // exact
        Assert.NotEqual(loaded.Items[0].Label, loaded.Items[1].Label);
    }

    [Fact]
    public void F4_history_load_caps_and_skips_bad_entries()
    {
        var entries = new List<CalcHistoryEntry?>();
        entries.Add(null);
        entries.Add(new CalcHistoryEntry { Expression = "bad", Value = double.NaN });
        entries.Add(new CalcHistoryEntry { Expression = "inf", Value = double.PositiveInfinity });
        entries.Add(new CalcHistoryEntry { Expression = null!, Value = 1 });
        for (var i = 0; i < 150; i++) entries.Add(new CalcHistoryEntry { Expression = $"{i}", Value = i });

        var history = new CalculatorHistory();
        history.Load(entries!);
        Assert.Equal(CalculatorHistory.Capacity, history.Items.Count);
        Assert.Equal(0.0, history.Items[0].Value);  // first good entry (newest) kept
        Assert.Equal(99.0, history.Items[^1].Value); // oldest beyond the cap dropped
    }

    [Fact]
    public void F4_history_add_ignores_non_finite_values()
    {
        var history = new CalculatorHistory();
        history.Add("x", double.NaN);
        Assert.Empty(history.Items);
    }

    [Fact]
    public void F4_config_defaults_leave_behaviour_unchanged()
    {
        var c = new Calc14Config();
        Assert.True(c.ShowHistory); // the History box was ticked by default before
        Assert.Empty(c.History);
    }

    [Fact]
    public void F4_config_history_list_is_replaced_not_appended_on_load()
    {
        var prop = typeof(Calc14Config).GetProperty(nameof(Calc14Config.History))!;
        var attr = prop.GetCustomAttribute<JsonPropertyAttribute>();
        Assert.NotNull(attr);
        Assert.Equal(ObjectCreationHandling.Replace, attr!.ObjectCreationHandling);
    }

    [Fact]
    public void F4_config_round_trips_through_the_host_serializer()
    {
        var c = new Calc14Config { ShowHistory = false };
        c.History.Add(new CalcHistoryEntry { Expression = "1/3", Value = 1 / 3.0 });
        c.History.Add(new CalcHistoryEntry { Expression = "1.5m", Value = 1500000 });
        var json = AppConfigJson.Serialize(c);

        var back = AppConfigJson.Deserialize<Calc14Config>(json, "Calc14")!;
        back.Normalize();
        Assert.False(back.ShowHistory);
        Assert.Equal(2, back.History.Count);
        Assert.Equal(1 / 3.0, back.History[0].Value);
        Assert.Equal("1.5m", back.History[1].Expression);
    }

    [Fact]
    public void F4_config_from_an_older_file_gets_defaults()
    {
        var back = AppConfigJson.Deserialize<Calc14Config>("{\"Version\":1}", "Calc14")!;
        back.Normalize();
        Assert.True(back.ShowHistory);
        Assert.Empty(back.History);

        var nullList = AppConfigJson.Deserialize<Calc14Config>("{\"History\":null}", "Calc14")!;
        nullList.Normalize();
        Assert.NotNull(nullList.History);
    }

    [Fact]
    public void F4_config_normalize_drops_bad_entries_and_caps()
    {
        var c = new Calc14Config();
        c.History.Add(null!);
        c.History.Add(new CalcHistoryEntry { Expression = "nan", Value = double.NaN });
        for (var i = 0; i < 130; i++) c.History.Add(new CalcHistoryEntry { Expression = $"{i}", Value = i });
        c.Normalize();
        Assert.Equal(CalculatorHistory.Capacity, c.History.Count);
        Assert.Equal("0", c.History[0].Expression);
    }

    [Fact]
    public void F4_negate_typed_entry()
    {
        var calc = new CalculatorState();
        Type(calc, "5");
        calc.Negate();
        Assert.Equal("-5", calc.Entry);
        calc.Negate();
        Assert.Equal("5", calc.Entry);
    }

    [Fact]
    public void F4_negate_zero_does_nothing()
    {
        var calc = new CalculatorState();
        calc.Negate();
        Assert.Equal("0", calc.Entry);
        Type(calc, "0");
        calc.Negate();
        Assert.Equal("0", calc.Entry);
    }

    [Fact]
    public void F4_negate_then_keep_typing_and_backspace()
    {
        var calc = new CalculatorState();
        Type(calc, "12");
        calc.Negate();
        Type(calc, "3");
        Assert.Equal("-123", calc.Entry);
        calc.Backspace();
        calc.Backspace();
        Assert.Equal("-1", calc.Entry);
        calc.Backspace();
        Assert.Equal("0", calc.Entry);

        calc.ClearAll();
        Type(calc, "0.");
        calc.Negate();
        Assert.Equal("-0.", calc.Entry);
        calc.Backspace();
        Assert.Equal("0", calc.Entry);
        Type(calc, "5");
        Assert.Equal("5", calc.Entry);
    }

    [Fact]
    public void F4_negate_a_result_then_use_it()
    {
        var calc = new CalculatorState();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        Assert.Equal("5", calc.Equals_());
        calc.Negate();
        Assert.Equal("-5", calc.Entry);
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "1");
        Assert.Equal("-4", calc.Equals_());
    }

    [Fact]
    public void F4_negate_after_an_operator_negates_the_operand()
    {
        var calc = new CalculatorState();
        Type(calc, "5");
        calc.SetOp(CalculatorState.Op.Add);
        calc.Negate();
        Assert.Equal("-5", calc.Entry);
        Assert.Equal("0", calc.Equals_());
    }

    [Fact]
    public void F4_negate_after_an_operator_then_another_operator_folds_it_in()
    {
        var calc = new CalculatorState();
        Type(calc, "5");
        calc.SetOp(CalculatorState.Op.Mul);
        calc.Negate();                                   // 5 x (-5)
        Assert.Equal("-25", calc.SetOp(CalculatorState.Op.Add));
    }

    [Fact]
    public void F4_negate_keeps_full_precision_and_ignores_error()
    {
        var calc = new CalculatorState();
        Type(calc, "1");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "3");
        calc.Equals_();
        calc.Negate();
        Assert.Equal(-1 / 3.0, calc.EntryValue);

        calc.ClearAll();
        Type(calc, "1");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "0");
        calc.Equals_();
        calc.Negate();
        Assert.Equal("Error", calc.Entry);
    }

    [Fact]
    public void F4_equals_repeats_the_last_operation()
    {
        var calc = new CalculatorState();
        Type(calc, "5");
        calc.SetOp(CalculatorState.Op.Add);
        Assert.Equal("10", calc.Equals_());
        Assert.Equal("15", calc.Equals_());
        Assert.Equal("20", calc.Equals_());
    }

    [Fact]
    public void F4_equals_repeats_with_the_last_operand()
    {
        var calc = new CalculatorState();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Mul);
        Type(calc, "3");
        Assert.Equal("6", calc.Equals_());
        Assert.Equal("18", calc.Equals_());

        calc.ClearAll();
        Type(calc, "10");
        calc.SetOp(CalculatorState.Op.Sub);
        Type(calc, "2");
        Assert.Equal("8", calc.Equals_());
        Assert.Equal("6", calc.Equals_());
        Assert.Equal("4", calc.Equals_());
    }

    [Fact]
    public void F4_new_number_or_clear_stops_the_repeat()
    {
        var calc = new CalculatorState();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        calc.Equals_();
        Type(calc, "7");
        Assert.Equal("7", calc.Equals_()); // a typed number then = is just that number, as before
        Assert.Null(calc.DescribeEquals());  // and a second = neither repeats the old "+ 3" nor writes a history line
        Assert.Equal("7", calc.Equals_());

        calc.ClearAll();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        calc.Equals_();
        calc.ClearAll();
        Assert.Equal("0", calc.Equals_());

        calc.ClearAll();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        calc.Equals_();
        calc.Clear(); // CE
        Assert.Equal("0", calc.Equals_());
        Assert.Null(calc.DescribeEquals());
        Assert.Equal("0", calc.Equals_());

        calc.ClearAll();
        Type(calc, "2");
        calc.SetOp(CalculatorState.Op.Add);
        Type(calc, "3");
        calc.Equals_();
        Assert.True(calc.TrySetEntry(40.0)); // a history line loaded
        Assert.Equal("40", calc.Equals_());
        Assert.Equal("40", calc.Equals_());
    }

    [Fact]
    public void F4_describe_equals_for_the_history_line()
    {
        var calc = new CalculatorState();
        Type(calc, "1500");
        calc.SetOp(CalculatorState.Op.Add);
        Assert.Equal("1,500 + 1,500", calc.DescribeEquals());
        calc.Equals_();
        Assert.Equal("3,000 + 1,500", calc.DescribeEquals());
        calc.Equals_();
        Assert.Equal("4500", calc.Entry);

        calc.ClearAll();
        Type(calc, "7");
        Assert.Null(calc.DescribeEquals()); // nothing to apply: no history line

        calc.ClearAll();
        Type(calc, "8");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "2");
        Assert.Equal("8 \u00f7 2", calc.DescribeEquals());
    }

    [Fact]
    public void F4_copy_text_is_the_plain_number()
    {
        var calc = new CalculatorState();
        Type(calc, "1234567");
        Assert.Equal("1234567", calc.CopyText);
        calc.ClearAll();
        Type(calc, "5.");
        Assert.Equal("5", calc.CopyText);

        calc.ClearAll();
        Type(calc, "1");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "3");
        calc.Equals_();
        Assert.Equal("0.333333333333", calc.CopyText);

        calc.ClearAll();
        Type(calc, "1");
        calc.SetOp(CalculatorState.Op.Div);
        Type(calc, "0");
        calc.Equals_();
        Assert.Null(calc.CopyText);
    }

    // ---------------- F5: full-width input and typographic operators ----------------

    [Theory]
    [InlineData("12+3", 15.0)]
    [InlineData("(1+2)*3", 9.0)]
    [InlineData("1.5m", 1500000.0)]
    [InlineData("1,000", 1000.0)]
    [InlineData("500k*5%", 25000.0)]
    [InlineData("1 + 1", 2.0)]
    [InlineData("10-3", 7.0)]
    [InlineData("6/2", 3.0)]
    [InlineData("2x3", 6.0)]
    public void F5_full_width_input(string ascii, double expected)
    {
        Assert.Equal(expected, Eval(FullWidth(ascii)), precision: 10);
    }

    [Theory]
    [InlineData("2\u00d73", 6.0)]          // multiplication sign
    [InlineData("6\u00f72", 3.0)]          // division sign
    [InlineData("5\u22122", 3.0)]          // minus sign
    [InlineData("\uff15\u00d7\uff13", 15.0)] // full-width digits with the multiplication sign
    [InlineData("\uff11\uff10\uff0d\uff13", 7.0)] // full-width hyphen-minus
    [InlineData("\u2212\uff15", -5.0)]
    public void F5_typographic_operators(string expr, double expected)
    {
        Assert.Equal(expected, Eval(expr), precision: 10);
    }

    [Fact]
    public void F5_command_accepts_full_width_and_echoes_as_typed()
    {
        Assert.True(CalcCommand.TryRun("\uff11\uff12\uff0b\uff13", out var line, out var value));
        Assert.Equal(15.0, value);
        Assert.Equal("\uff11\uff12\uff0b\uff13 = 15", line);
    }

    [Fact]
    public void F5_other_unicode_digits_are_still_rejected()
    {
        Assert.False(CalcExpression.Evaluate("\u0663+1").Ok); // Arabic-Indic three
    }
}
