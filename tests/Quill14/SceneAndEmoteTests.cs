using System.Text;
using Xunit;

namespace KosHome.Apps.Quill14.Tests;

public class EmoteChannelTests
{
    [Fact]
    public void EmoteIsAppendedNotRenumbered()
    {
        // Saved drafts, templates and history store the number; the old four keep theirs.
        Assert.Equal(0, (int)Channel.Say);
        Assert.Equal(1, (int)Channel.Party);
        Assert.Equal(2, (int)Channel.Tell);
        Assert.Equal(3, (int)Channel.Reply);
        Assert.Equal(4, (int)Channel.Emote);
    }

    [Fact]
    public void EmotePostsGoOutAsSlashEm()
    {
        Assert.Equal("/em", Channels.Prefix(Channel.Emote, "", ""));
        Assert.Equal("Emote", Channels.Label(Channel.Emote));
    }

    [Fact]
    public void PickerOffersEveryChannelOnce()
    {
        Assert.Equal(Enum.GetValues<Channel>().Order(), Channels.Ordered.Order());
        Assert.Equal(Channels.Ordered.Length, Channels.Ordered.Distinct().Count());
    }

    [Fact]
    public void EmoteChunksFitTheLineBudgetWithTheirPrefix()
    {
        var text = string.Join(" ", Enumerable.Repeat("leans against the bar and studies the room with a slow, knowing smile.", 20));
        var r = Splitter.Split(text, "/em", MarkerPair.Defaults(), " (c)", false);
        Assert.True(r.Chunks.Count > 1);
        foreach (var c in r.Chunks)
        {
            Assert.True(Encoding.UTF8.GetByteCount("/em") + 1 + Encoding.UTF8.GetByteCount(c) <= Channels.MaxLineBytes);
            Assert.True(Channels.IsSendable("/em", c));
        }
    }

    [Fact]
    public void AnEmotePostResendsAsAnEmote()
    {
        Assert.True(Enum.IsDefined(Channel.Emote)); // Normalize keeps a saved Emote draft (it resets only undefined values)
        Assert.Equal((Channel.Emote, ""), new HistoryEntry { Channel = Channel.Emote }.ResendRoute());
    }
}

public class SceneLogTests
{
    private static readonly DateTime T = new(2026, 12, 16, 20, 0, 0);

    [Theory]
    [InlineData(10, SceneKind.Say)]
    [InlineData(28, SceneKind.Emote)]
    [InlineData(14, SceneKind.Party)]
    [InlineData(32, SceneKind.Party)] // cross-world party is party
    [InlineData(29, SceneKind.StandardEmote)]
    public void SceneChannelsAreRecognised(int chatType, SceneKind kind) => Assert.Equal(kind, SceneLog.KindOf(chatType));

    [Theory]
    [InlineData(11)] // Shout
    [InlineData(12)] // TellOutgoing
    [InlineData(13)] // TellIncoming
    [InlineData(24)] // FreeCompany
    [InlineData(30)] // Yell
    [InlineData(56)] // Echo
    [InlineData(57)] // SystemMessage
    public void OtherChannelsAreIgnored(int chatType)
    {
        var log = new SceneLog();
        Assert.Null(SceneLog.KindOf(chatType));
        Assert.False(log.Add(chatType, "Ann Lee", "hello", T));
        Assert.Empty(log.Lines);
    }

    [Fact]
    public void SayEmoteAndPartyShareOneListInArrivalOrder()
    {
        var log = new SceneLog();
        log.Add(10, "Ann Lee", "Evening.", T);
        log.Add(28, "Bo Kay", "nods slowly.", T.AddSeconds(1));
        log.Add(14, "\uE091Cy Rho", "brb", T.AddSeconds(2));
        Assert.Equal(["Ann Lee: Evening.", "Bo Kay nods slowly.", "Cy Rho: brb"], log.Lines.Select(l => l.Display));
        Assert.Equal(["S", "Em", "P"], log.Lines.Select(l => l.Tag));
    }

    [Fact]
    public void FiltersHideByKindAndStandardEmotesAreSeparate()
    {
        var log = new SceneLog();
        log.Add(10, "Ann Lee", "a", T);
        log.Add(28, "Bo Kay", "b", T);
        log.Add(14, "Cy Rho", "c", T);
        log.Add(29, "", "Ann Lee waves.", T);
        Assert.Equal(3, log.Visible(true, true, true, false).Count());
        Assert.Equal(4, log.Visible(true, true, true, true).Count());
        Assert.Equal(["Bo Kay b"], log.Visible(false, true, false, false).Select(l => l.Display));
        Assert.Equal(["Ann Lee waves."], log.Visible(false, false, false, true).Select(l => l.Display));
    }

    [Fact]
    public void PrivateUseGlyphsAndLineBreaksAreCleaned()
    {
        Assert.Equal("Cy Rho", SceneLog.Clean("\uE090\uE091Cy Rho\uE05D"));
        Assert.Equal("line one  line two", SceneLog.Clean("line one\r\nline two"));
        Assert.Equal("", SceneLog.Clean(null));
    }

    [Fact]
    public void EmptyLinesAreNotKept()
    {
        var log = new SceneLog();
        Assert.False(log.Add(10, "Ann Lee", "   ", T));
        Assert.False(log.Add(10, "Ann Lee", "\uE040", T)); // icon-only
        Assert.Empty(log.Lines);
        Assert.Equal(0, log.Version);
    }

    [Fact]
    public void ListIsBoundedAndKeepsTheNewest()
    {
        var log = new SceneLog();
        for (var i = 0; i < SceneLog.Capacity + 50; i++) log.Add(10, "Ann Lee", $"line {i}", T.AddSeconds(i));
        Assert.Equal(SceneLog.Capacity, log.Lines.Count);
        Assert.Equal("Ann Lee: line 50", log.Lines[0].Display);
        Assert.Equal($"Ann Lee: line {SceneLog.Capacity + 49}", log.Lines[^1].Display);
    }

    [Fact]
    public void ClearEmptiesAndBumpsTheVersionOnlyWhenSomethingWasThere()
    {
        var log = new SceneLog();
        log.Clear();
        Assert.Equal(0, log.Version);
        log.Add(10, "Ann Lee", "x", T);
        var v = log.Version;
        log.Clear();
        Assert.Empty(log.Lines);
        Assert.Equal(v + 1, log.Version);
    }

    [Fact]
    public void AnEmoteWithNoSenderReadsAsItsText()
    {
        var log = new SceneLog();
        log.Add(28, "", "The lights dim.", T);
        Assert.Equal("The lights dim.", log.Lines[0].Display);
    }
}
