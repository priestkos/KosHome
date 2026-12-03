using Xunit;

namespace KosHome.Apps.Quill14.Tests;

/// <summary>Regression tests for the reviewed bugs Q1–Q9 (each named after the bug it pins).</summary>
public class ReviewFixTests
{
    private static readonly List<MarkerPair> Markers = MarkerPair.Defaults();

    private static SplitResult Split(string text, string prefix = "/s", string cont = " (c)", bool ooc = false) =>
        Splitter.Split(text, prefix, Markers, cont, ooc);

    private static string Sentences(int n) =>
        string.Join(' ', Enumerable.Range(0, n).Select(i => $"Sentence number {i} walks slowly across the quiet plaza."));

    private static string Rebuild(SplitResult r, string sep = " ") =>
        string.Join(sep, r.Chunks.Select(c => c.EndsWith(" (c)") ? c[..^4] : c));

    // ---- Q1: a later chunk starting with '/' ----

    [Fact]
    public void Q1_SlashStartingALaterParagraphIsAProblemNamingTheChunk()
    {
        var r = Split("Hello there.\n\n/shrug and more");
        Assert.Contains(r.Problems, p => p.Contains("Chunk 2") && p.Contains('/'));
    }

    [Fact]
    public void Q1_ASplitNeverMakesAChunkStartWithSlash()
    {
        var text = string.Join(' ', Enumerable.Repeat("word /slash", 120));
        var r = Split(text);
        Assert.True(r.Chunks.Count > 2);
        Assert.Empty(r.Problems);
        Assert.All(r.Chunks, c => Assert.False(c.StartsWith('/'), c));
        Assert.Equal(text, Rebuild(r));
    }

    [Fact]
    public void Q1_WholePostOocWithLeadingSlashIsSendableSoNotAProblem()
    {
        var r = Split("/shrug hi", ooc: true);
        Assert.Empty(r.Problems);
        Assert.True(Channels.IsSendable("/s", r.Chunks[0]));
    }

    [Fact]
    public void Q1_PreviewAndSendAgreeOnRandomPosts()
    {
        var words = new[] { "the", "/slash", "lantern", "softly.", "\"Hello", "there.\"", "*She", "smiles*", "(brb)", "/me", "x" };
        var rng = new Random(77);
        for (var seed = 0; seed < 2000; seed++)
        {
            var paras = Enumerable.Range(0, rng.Next(1, 4))
                .Select(_ => string.Join(' ', Enumerable.Range(0, rng.Next(1, 120)).Select(_ => words[rng.Next(words.Length)])));
            var text = string.Join("\n\n", paras);
            var ooc = rng.Next(4) == 0;
            var r = Split(text, ooc: ooc);
            // the preview blocks exactly when Post would refuse a chunk
            var unsendable = r.Chunks.Any(c => !Channels.IsSendable("/s", c));
            Assert.True(!unsendable || r.Problems.Count > 0, $"seed {seed}: preview shows no problem but a chunk cannot be sent");
            if (r.Chunks.Count <= Splitter.MaxChunks)
                Assert.True(unsendable || r.Problems.Count == 0, $"seed {seed}: preview blocks a sendable post: {string.Join(" | ", r.Problems)}");
        }
    }

    [Fact]
    public void Q1_SendFailureNamesTheRealCause()
    {
        Assert.Contains("/", Channels.WhyNotSendable("/s", "/shrug and more"));
        Assert.Contains("line break", Channels.WhyNotSendable("/s", "a\nb"));
        Assert.Contains("long", Channels.WhyNotSendable("/s", new string('a', 600)));
        Assert.Null(Channels.WhyNotSendable("/s", "fine"));
    }

    // ---- Q2: stray marker characters are not markers ----

    [Theory]
    [InlineData("I am sad :( ")]
    [InlineData("Oh ;( ")]
    [InlineData("Hmm :-( ")]
    [InlineData("It costs 5*3 gil. ")]
    [InlineData("Kiss :* ")]
    [InlineData("Then 2 * 3 is six. ")]
    [InlineData("He is 6\" tall. ")]
    public void Q2_StrayMarkerCharsAreNotChangedBySplitting(string head)
    {
        var text = head + Sentences(15);
        var r = Split(text);
        Assert.True(r.Chunks.Count > 1);
        Assert.Empty(r.Warnings);
        Assert.Equal(text, Rebuild(r));
    }

    [Fact]
    public void Q2_RealMarkersStillBalanceAcrossASplit()
    {
        var r = Split("*" + Sentences(12) + "* (" + Sentences(4) + " :) )");
        Assert.True(r.Chunks.Count > 1);
        Assert.Empty(r.Warnings);
        Assert.EndsWith("* (c)", r.Chunks[0]);
        Assert.StartsWith("*", r.Chunks[1]);
    }

    [Fact]
    public void Q2_MarkedSpansSkipEmoticonsAndMaths()
    {
        const string text = "*waves* at 5*3 and :( then (ooc)";
        var spans = Splitter.MarkedSpans(text, Markers);
        var ooc = text.IndexOf("(ooc)", StringComparison.Ordinal);
        Assert.Equal([(0, 7), (ooc, ooc + 5)], spans);
    }

    // ---- Q3: CJK sentence end followed by a closing bracket ----

    [Fact]
    public void Q3_CjkBreakKeepsTheClosingBracketWithItsSentence()
    {
        var text = string.Concat(Enumerable.Repeat("「今日はいい天気ですね。」", 40));
        var r = Split(text);
        Assert.True(r.Chunks.Count > 1);
        Assert.All(r.Chunks, c => Assert.False(c.StartsWith('」'), c));
        Assert.All(r.Chunks.SkipLast(1), c => Assert.EndsWith("。」 (c)", c));
        Assert.Equal(text, Rebuild(r, ""));
    }

    // ---- Q4: nothing posts on login; pause between areas ----

    [Fact]
    public void Q4_LoggedOutDropsAPendingPost() => Assert.Equal(SendTick.DropPending, SendGate.Decide(loggedIn: false, betweenAreas: false));

    [Fact]
    public void Q4_ZoneChangePausesAndResumes()
    {
        Assert.Equal(SendTick.Pause, SendGate.Decide(loggedIn: true, betweenAreas: true));
        Assert.Equal(SendTick.Run, SendGate.Decide(loggedIn: true, betweenAreas: false));
    }

    // ---- Q5: draft tab selection and Open in draft for a reply ----

    [Fact]
    public void Q5_SavedActiveDraftIsSelectedNotResetByTheFirstFrame()
    {
        var sync = new DraftTabSync();
        var active = 2;
        sync.Request(active, 3);
        // first frame: ImGui shows tab 0 before SetSelected lands
        Assert.False(sync.Shown(0, ref active, out _));
        Assert.Equal(2, active);
        Assert.True(sync.ForceSelect(2));
        Assert.True(sync.Shown(2, ref active, out var changed));
        Assert.False(changed);
        Assert.False(sync.ForceSelect(2));
        // later the user clicks tab 1
        Assert.True(sync.Shown(1, ref active, out changed));
        Assert.True(changed);
        Assert.Equal(1, active);
    }

    [Fact]
    public void Q5_RequestIsClampedToTheDraftCount()
    {
        var sync = new DraftTabSync();
        sync.Request(9, 2);
        Assert.True(sync.ForceSelect(1));
    }

    [Fact]
    public void Q5_ReplyHistoryEntryReopensAsATellToThePersonItWentTo()
    {
        var h = new HistoryEntry { Channel = Channel.Reply, Target = "Ann Lee@Phoenix" };
        Assert.Equal((Channel.Tell, "Ann Lee@Phoenix"), h.ResendRoute());
        var say = new HistoryEntry { Channel = Channel.Say };
        Assert.Equal((Channel.Say, ""), say.ResendRoute());
    }

    // ---- Q6: history records what was actually sent ----

    [Fact]
    public void Q6_NothingSentMeansNoHistory()
    {
        var history = new List<HistoryEntry>();
        Assert.False(HistoryLog.Record(history, new HistoryEntry { Text = "x" }, sent: 0, total: 3, max: 20));
        Assert.Empty(history);
    }

    [Fact]
    public void Q6_StoppedPostIsRecordedAsPartial()
    {
        var box = new Outbox();
        box.Start(["/s a", "/s b", "/s c"], stepMode: false);
        Assert.NotNull(box.Due(0, 2000));
        var sent = box.Next;
        box.Stop();
        var history = new List<HistoryEntry>();
        Assert.True(HistoryLog.Record(history, new HistoryEntry { Text = "abc" }, sent, total: 3, max: 20));
        Assert.Equal(1, history[0].ChunksSent);
        Assert.Equal(3, history[0].Chunks);
        Assert.True(history[0].IsPartial());
    }

    [Fact]
    public void Q6_CompletePostIsNotPartialAndHistoryIsCapped()
    {
        var history = Enumerable.Range(0, 20).Select(i => new HistoryEntry { Text = $"{i}" }).ToList();
        HistoryLog.Record(history, new HistoryEntry { Text = "new" }, sent: 2, total: 2, max: 20);
        Assert.Equal(20, history.Count);
        Assert.Equal("new", history[0].Text);
        Assert.False(history[0].IsPartial());
        Assert.False(new HistoryEntry().IsPartial()); // an old saved entry (0/0) reads as sent
    }

    // ---- Q7: a template use is counted only after it was queued ----

    [Fact]
    public void Q7_FailedPostDoesNotCountATemplateUse()
    {
        var t = new Template { Name = "x" };
        Assert.False(Templates.UseIf(t, () => false, 1000));
        Assert.Equal(0, t.Uses);
        Assert.Equal(0, t.LastUsedUnix);
        Assert.True(Templates.UseIf(t, () => true, 1000));
        Assert.Equal(1, t.Uses);
        Assert.Equal(1000, t.LastUsedUnix);
    }

    // ---- Q8: contractions ----

    [Fact]
    public void Q8_ContractionsOfKnownWordsAreNotFlagged()
    {
        var spell = new SpellChecker(["you", "they", "should", "would", "all", "we", "it", "she", "is", "clock"]);
        Assert.Empty(spell.Check("you'll y'all they're should've wouldn't we'd it's she’ll", new HashSet<string>()));
        Assert.Contains("blorp'll", spell.Check("blorp'll", new HashSet<string>()).Select(m => m.Word));
        Assert.Contains("you'zz", spell.Check("you'zz", new HashSet<string>()).Select(m => m.Word));
    }

    // ---- Q9: the preview split is cached without per-frame allocation, and still sees in-place edits ----

    [Fact]
    public void Q9_SplitCacheReusesAnUnchangedResultAndSeesMarkerEdits()
    {
        var markers = MarkerPair.Defaults();
        var cache = new SplitCache();
        var a = cache.Get("*waves*", "/s", markers, " (c)", false);
        Assert.Same(a, cache.Get("*waves*", "/s", markers, " (c)", false));
        markers[0].Open = "~"; // edited in place in Settings
        var b = cache.Get("*waves*", "/s", markers, " (c)", false);
        Assert.NotSame(a, b);
        Assert.NotSame(b, cache.Get("*waves* hi", "/s", markers, " (c)", false));
        markers.Add(new MarkerPair("Thought", "~", "~"));
        Assert.NotSame(cache.Get("*waves* hi", "/s", markers, " (c)", false), b);
    }
}
