using Xunit;

namespace KosHome.Apps.Quill14.Tests;

/// <summary>
/// Q14-4 (user decision 2026-12-04: "Warn me"): a template that put your last tell partner's name into a draft, and the
/// draft would now go to someone else (a newer tell moved Reply, or the Tell target differs). Warn, never block.
/// </summary>
public class ReviewFix3Tests
{
    private const string Ann = "Ann Lee@Balmung";
    private const string Bo = "Bo Kay@Zalera";

    private static (TemplateTellNames Names, Draft Draft) Inserted(Channel channel, string body, string tellAtInsert, string target = "")
    {
        var names = new TemplateTellNames();
        var d = new Draft { Channel = channel, TellTarget = target, Text = "Ann, one sec." };
        names.Inserted(d, body, tellAtInsert);
        return (names, d);
    }

    [Theory]
    [InlineData("{tell}", true)]
    [InlineData("{TellFirst}, hi", true)]
    [InlineData("hi {tellname}", true)]
    [InlineData("{me} waves", false)]
    [InlineData("{tells} {telling}", false)]
    [InlineData("{tell|wave}", false)] // a choice, not the variable
    public void Q14_4_UsesTellSpotsOnlyTheTellVariables(string body, bool expected) =>
        Assert.Equal(expected, Templates.UsesTell(body));

    [Fact]
    public void Q14_4_ReplyWarnsWhenANewerTellMovedIt()
    {
        var (names, d) = Inserted(Channel.Reply, "{tellfirst}, one sec.", Ann);
        var warning = names.Warning(d, Bo);
        Assert.NotNull(warning);
        Assert.Contains("Ann Lee", warning);
        Assert.Contains(Bo, warning);
    }

    [Fact]
    public void Q14_4_ReplyToTheSamePersonIsQuiet()
    {
        var (names, d) = Inserted(Channel.Reply, "{tellfirst}, one sec.", Ann);
        Assert.Null(names.Warning(d, Ann));
        Assert.Null(names.Warning(d, "ann lee@balmung")); // case does not matter
    }

    [Fact]
    public void Q14_4_TemplateWithoutTellNeverWarns()
    {
        var (names, d) = Inserted(Channel.Reply, "*waves*", Ann);
        Assert.Null(names.Warning(d, Bo));
    }

    [Theory]
    [InlineData(Channel.Say)]
    [InlineData(Channel.Party)]
    public void Q14_4_SayAndPartyNeverWarn(Channel channel)
    {
        var (names, d) = Inserted(channel, "{tellfirst}, one sec.", Ann);
        Assert.Null(names.Warning(d, Bo));
    }

    [Fact]
    public void Q14_4_TellToSomeoneElseWarnsTellToThemIsQuiet()
    {
        var (names, d) = Inserted(Channel.Tell, "{tellfirst}, one sec.", Ann, target: Bo);
        Assert.Contains(Bo, names.Warning(d, Ann));
        d.TellTarget = Ann;
        Assert.Null(names.Warning(d, Bo));
    }

    [Fact]
    public void Q14_4_NoRecipientYetIsQuiet()
    {
        var (names, d) = Inserted(Channel.Reply, "{tell}", Ann);
        Assert.Null(names.Warning(d, ""));
    }

    [Fact]
    public void Q14_4_SendingOrEmptyingTheDraftClearsIt()
    {
        var (names, d) = Inserted(Channel.Reply, "{tell}", Ann);
        names.Sent(d);
        Assert.Null(names.Warning(d, Bo));

        var (names2, d2) = Inserted(Channel.Reply, "{tell}", Ann);
        d2.Text = "  ";
        Assert.Null(names2.Warning(d2, Bo));
        d2.Text = "new text";
        Assert.Null(names2.Warning(d2, Bo)); // stays cleared once the template text was wiped
    }

    [Fact]
    public void Q14_4_NoTellAtInsertRecordsNothing()
    {
        var (names, d) = Inserted(Channel.Reply, "{tell}", "");
        Assert.Null(names.Warning(d, Bo));
    }

    [Fact]
    public void Q14_4_EachDraftKeepsItsOwnName()
    {
        var names = new TemplateTellNames();
        var a = new Draft { Channel = Channel.Reply, Text = "x" };
        var b = new Draft { Channel = Channel.Reply, Text = "y" };
        names.Inserted(a, "{tell}", Ann);
        Assert.Null(names.Warning(b, Bo));
        Assert.NotNull(names.Warning(a, Bo));
        names.Clear();
        Assert.Null(names.Warning(a, Bo));
    }
}
