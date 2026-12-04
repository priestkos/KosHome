using Xunit;

namespace KosHome.Apps.Quill14.Tests;

/// <summary>Tests for the approved features F1–F7 (each named after the feature it pins).</summary>
public class FeatureTests
{
    // ---- F1: reply partner picker ----

    [Fact]
    public void F1_NewestFirstDedupedAndCapped()
    {
        var p = new TellPartners(3);
        p.Add("Ann Lee@Balmung");
        p.Add("Bo Kay@Zalera");
        p.Add("ann lee@balmung"); // same person, other case: moves to the front, no second entry
        p.Add("Cy Dee@Mateus");
        p.Add("Di Eff@Gilgamesh");
        Assert.Equal(["Di Eff@Gilgamesh", "Cy Dee@Mateus", "ann lee@balmung"], p.All);
    }

    [Fact]
    public void F1_DefaultKeepsEight()
    {
        var p = new TellPartners();
        for (var i = 0; i < 12; i++) p.Add($"Ann L{(char)('a' + i)}e@Balmung");
        Assert.Equal(8, p.All.Count);
        Assert.Equal("Ann Lle@Balmung", p.All[0]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ann Lee")]
    [InlineData("Ann Lee@Balmung /shout hi")]
    [InlineData("Ann Lee@Balmung\n/shout")]
    public void F1_InvalidSendersAreNotListed(string? sender)
    {
        var p = new TellPartners();
        p.Add(sender);
        Assert.Empty(p.All);
    }

    [Fact]
    public void F1_ClearEmptiesTheList()
    {
        var p = new TellPartners();
        p.Add("Ann Lee@Balmung");
        p.Clear();
        Assert.Empty(p.All);
    }

    [Fact]
    public void F1_PickSetsTheDraftToATellToThatPerson()
    {
        var d = new Draft { Channel = Channel.Reply, TellTarget = "" };
        Assert.True(TellPartners.Pick(d, "Ann Lee@Balmung"));
        Assert.Equal(Channel.Tell, d.Channel);
        Assert.Equal("Ann Lee@Balmung", d.TellTarget);
        Assert.Equal("/tell Ann Lee@Balmung", Channels.Prefix(d.Channel, d.TellTarget, "Bo Kay@Zalera"));
    }

    [Fact]
    public void F1_PickRefusesAnInvalidName()
    {
        var d = new Draft { Channel = Channel.Say, TellTarget = "x" };
        Assert.False(TellPartners.Pick(d, "Ann Lee@Balmung /random"));
        Assert.Equal(Channel.Say, d.Channel);
        Assert.Equal("x", d.TellTarget);
    }

    // ---- F2: per-character defaults and the step-mode echo ----

    [Fact]
    public void F2_ContinuationFallsBackToTheGlobalOne()
    {
        var map = new Dictionary<ulong, CharacterDefaults>
        {
            [7] = new() { Continuation = " >>" },
            [8] = new() { Continuation = null },
        };
        Assert.Equal(" >>", CharacterPrefs.Continuation(map, 7, " (c)"));
        Assert.Equal(" (c)", CharacterPrefs.Continuation(map, 8, " (c)"));
        Assert.Equal(" (c)", CharacterPrefs.Continuation(map, 9, " (c)"));
        Assert.Equal(" (c)", CharacterPrefs.Continuation(map, 0, " (c)"));
    }

    [Fact]
    public void F2_AnEmptyOverrideMeansNoMarkerForThatCharacter()
    {
        var map = new Dictionary<ulong, CharacterDefaults> { [7] = new() { Continuation = "" } };
        Assert.Equal("", CharacterPrefs.Continuation(map, 7, " (c)"));
    }

    [Fact]
    public void F2_NewDraftTakesTheCharactersOocDefault()
    {
        var map = new Dictionary<ulong, CharacterDefaults> { [7] = new() { WrapOoc = true } };
        Assert.True(CharacterPrefs.NewDraft(map, 7, "Scene 2").WrapOoc);
        Assert.False(CharacterPrefs.NewDraft(map, 8, "Scene 2").WrapOoc);
        Assert.Equal("Scene 2", CharacterPrefs.NewDraft(map, 7, "Scene 2").Name);
    }

    [Fact]
    public void F2_StepEchoNamesTheChunk()
    {
        Assert.Equal("Posted 2 of 4. /quill next sends the next.", CharacterPrefs.StepEcho(2, 4));
        Assert.Equal("Posted 4 of 4 (done).", CharacterPrefs.StepEcho(4, 4));
        Assert.Null(CharacterPrefs.StepEcho(1, 1)); // a one-chunk post needs no progress line
        Assert.Null(CharacterPrefs.StepEcho(0, 4));
    }

    // ---- F3: {tellname} and {targetfirst} ----

    private static Resolved Resolve(string body, string target = "Bo Kay", string tell = "Ann Lee@Balmung") =>
        Templates.Resolve(body, new TemplateContext("Me Here", target, tell), new Dictionary<string, string>(), [], new Random(1));

    [Fact]
    public void F3_TellNameDropsTheWorld()
    {
        var r = Resolve("*waves at {tellname}*");
        Assert.Equal("*waves at Ann Lee*", r.Text);
        Assert.Empty(r.Missing);
    }

    [Fact]
    public void F3_TellIsTheNameWithoutWorld()
    {
        // User, 2026-12-04: {tell} drops the @World part, like {tellname}.
        Assert.Equal("Ann Lee", Resolve("{tell}").Text);
        Assert.Equal(Resolve("{tellname}").Text, Resolve("{tell}").Text);
        Assert.Equal("Ann", Resolve("{tellfirst}").Text);
    }

    [Fact]
    public void F3_TellNameWithNoTellYetBlocksTheSend()
    {
        var r = Resolve("hi {tellname}", tell: "");
        Assert.Equal("hi {tellname}", r.Text);
        Assert.Equal(["{tellname}"], r.Missing);
    }

    [Fact]
    public void F3_TargetFirstIsTheTargetsFirstName()
    {
        Assert.Equal("hi Bo", Resolve("hi {targetfirst}").Text);
        Assert.Equal(["{targetfirst}"], Resolve("hi {targetfirst}", target: "").Missing);
    }

    [Fact]
    public void F3_NameOnly()
    {
        Assert.Equal("Ann Lee", Templates.NameOnly("Ann Lee@Balmung"));
        Assert.Equal("Ann Lee", Templates.NameOnly("Ann Lee"));
        Assert.Equal("", Templates.NameOnly(""));
    }

    [Fact]
    public void F3_ValuesAreNotExpandedAgain()
    {
        // single pass: a value that looks like a token stays as it is
        Assert.Equal("{me}", Resolve("{tellname}", tell: "{me}@x").Text);
    }

    // ---- F4: smart-quote normaliser ----

    [Fact]
    public void F4_NormalisesEachSmartCharacter()
    {
        Assert.Equal("\"Hi,\" she said -- 'it's late'...", SmartQuotes.Normalize("“Hi,” she said — ‘it’s late’…"));
    }

    [Fact]
    public void F4_LeavesPlainTextAndJapaneseAlone()
    {
        const string s = "*waves* \"Hi.\" 「こんにちは。」 (ooc) é";
        Assert.Equal(s, SmartQuotes.Normalize(s));
        Assert.False(SmartQuotes.Has(s));
        Assert.True(SmartQuotes.Has("it’s"));
    }

    [Fact]
    public void F4_EveryListedCharacterIsHandled()
    {
        foreach (var c in SmartQuotes.Chars)
        {
            Assert.True(SmartQuotes.Has(c.ToString()), c.ToString());
            Assert.False(SmartQuotes.Has(SmartQuotes.Normalize(c.ToString())), c.ToString());
            Assert.All(SmartQuotes.Normalize(c.ToString()), ch => Assert.True(ch < 128));
        }
    }

    // ---- F5: undo and replace-this-occurrence ----

    [Fact]
    public void F5_UndoRestoresTheTextBeforeTheEdit()
    {
        var u = new EditUndo();
        u.Record("teh cat", "the cat");
        Assert.True(u.CanUndo("the cat"));
        Assert.Equal("teh cat", u.Undo("the cat"));
        Assert.False(u.CanUndo("teh cat"));
        Assert.Null(u.Undo("teh cat"));
    }

    [Fact]
    public void F5_UndoChainsBackThroughSeveralEdits()
    {
        var u = new EditUndo();
        u.Record("a", "*a*");
        u.Record("*a*", "*a* \"b\"");
        Assert.Equal("*a*", u.Undo("*a* \"b\""));
        Assert.Equal("a", u.Undo("*a*"));
    }

    [Fact]
    public void F5_UndoNeverDiscardsTypingDoneAfterTheEdit()
    {
        var u = new EditUndo();
        u.Record("teh cat", "the cat");
        Assert.False(u.CanUndo("the cat sat"));
        Assert.Null(u.Undo("the cat sat"));
    }

    [Fact]
    public void F5_NoOpEditsAreNotRecordedAndTheStackIsCapped()
    {
        var u = new EditUndo();
        u.Record("same", "same");
        Assert.False(u.CanUndo("same"));
        for (var i = 0; i < EditUndo.Max + 5; i++) u.Record($"t{i}", $"t{i + 1}");
        var steps = 0;
        var cur = $"t{EditUndo.Max + 5}";
        while (u.Undo(cur) is { } prev) { cur = prev; steps++; }
        Assert.Equal(EditUndo.Max, steps);
    }

    [Fact]
    public void F5_OccurrencesAreWholeWords()
    {
        Assert.Equal([0, 12], SpellChecker.Occurrences("teh dog and teh cat tehx", "teh"));
        Assert.Empty(SpellChecker.Occurrences("nothing", "teh"));
    }

    [Fact]
    public void F5_ReplaceAtChangesOnlyThatOccurrence()
    {
        const string text = "teh dog and teh cat";
        Assert.Equal("teh dog and the cat", SpellChecker.ReplaceAt(text, 12, "teh", "the"));
        Assert.Equal("the dog and teh cat", SpellChecker.ReplaceAt(text, 0, "teh", "the"));
        Assert.Equal("the dog and the cat", SpellChecker.ReplaceWord(text, "teh", "the")); // replace-all unchanged
    }

    [Theory]
    [InlineData(1)]   // inside a word
    [InlineData(4)]   // a different word
    [InlineData(-1)]
    [InlineData(99)]
    public void F5_ReplaceAtRefusesAStaleIndex(int index)
    {
        Assert.Null(SpellChecker.ReplaceAt("teh dog and teh cat", index, "teh", "the"));
    }

    [Fact]
    public void F5_ReplaceAtRefusesAPartOfALongerWord()
    {
        Assert.Null(SpellChecker.ReplaceAt("tehx", 0, "teh", "the"));
    }

    [Fact]
    public void F5_ContextShowsTheWordWithEllipses()
    {
        var text = new string('a', 40) + " teh " + new string('b', 40);
        Assert.Equal("…aaaa teh bbbb…", SpellChecker.Context(text, 41, 3, 5));
        Assert.Equal("teh cat", SpellChecker.Context("teh cat", 0, 3, 24));
    }

    // ---- F6: chunk timeline and resend chunk k ----

    private static PostTimeline Timeline(int n) =>
        new("/s", Enumerable.Range(1, n).Select(i => $"chunk {i}").ToList(), new HistoryEntry { Text = "x" });

    [Fact]
    public void F6_LoadGivesThePrefixedLines()
    {
        var t = Timeline(3);
        Assert.Equal(["/s chunk 1", "/s chunk 2", "/s chunk 3"], t.Load([0, 1, 2]));
        Assert.Equal(["/s chunk 2"], t.Load([1]));
        Assert.Equal(1, t.ChunkAt(0));
        Assert.Equal(-1, t.ChunkAt(1));
    }

    [Fact]
    public void F6_StatesFollowTheOutboxInStepMode()
    {
        var t = Timeline(3);
        var box = new Outbox();
        box.Start(t.Load([0, 1, 2]), stepMode: true);
        Assert.Equal(ChunkState.Queued, t.State(0, box));
        Assert.Equal(ChunkState.Held, t.State(1, box));
        Assert.Equal("/s chunk 1", box.Due(10_000, 2000));
        t.MarkSent(0);
        Assert.Equal(ChunkState.Sent, t.State(0, box));
        Assert.Equal(ChunkState.Held, t.State(1, box));
        box.ReleaseNext();
        Assert.Equal(ChunkState.Queued, t.State(1, box));
        Assert.Equal(ChunkState.Held, t.State(2, box));
    }

    [Fact]
    public void F6_AFailureMarksTheChunkAndDropsTheRest()
    {
        var t = Timeline(4);
        var box = new Outbox();
        box.Start(t.Load([0, 1, 2, 3]), stepMode: false);
        box.Due(10_000, 2000);
        t.MarkSent(0);
        box.Due(20_000, 2000);
        t.MarkFailed(1);
        box.Stop();
        t.Drop();
        Assert.Equal([ChunkState.Sent, ChunkState.Failed, ChunkState.NotSent, ChunkState.NotSent],
            Enumerable.Range(0, 4).Select(i => t.State(i, box)));
        Assert.Equal(1, t.SentCount);
        Assert.False(t.CanResend(0, busy: false)); // already sent
        Assert.True(t.CanResend(1, busy: false));
        Assert.True(t.CanResend(2, busy: false));
        Assert.False(t.CanResend(2, busy: true)); // one post at a time
        Assert.False(t.CanResend(9, busy: false));
        Assert.False(t.CanResend(-1, busy: false));
    }

    [Fact]
    public void F6_NothingIsResendableWhileThePostIsStillGoing()
    {
        var t = Timeline(2);
        var box = new Outbox();
        box.Start(t.Load([0, 1]), stepMode: true);
        Assert.False(t.CanResend(1, busy: false));
    }

    [Fact]
    public void F6_ResendGoesThroughTheOutboxAndKeepsTheSpacing()
    {
        var t = Timeline(3);
        var box = new Outbox();
        box.Start(t.Load([0, 1, 2]), stepMode: false);
        Assert.NotNull(box.Due(10_000, 2000));
        t.MarkSent(0);
        Assert.NotNull(box.Due(12_000, 2000));
        t.MarkFailed(1);
        box.Stop();
        t.Drop();

        // a resend pressed right after the failure still waits for the 2 s floor
        Assert.True(box.Start(t.Load([1]), stepMode: false));
        Assert.Equal(ChunkState.Queued, t.State(1, box));
        Assert.Equal(ChunkState.NotSent, t.State(2, box));
        Assert.Null(box.Due(12_500, 0));
        Assert.Equal("/s chunk 2", box.Due(14_000, 0));
        Assert.Equal(1, t.ChunkAt(0)); // outbox slot 0 holds chunk 2
        t.MarkSent(0);
        Assert.Equal(ChunkState.Sent, t.State(1, box));
        Assert.Equal(2, t.SentCount);
        Assert.False(box.Active);
    }

    [Fact]
    public void F6_AResendUpdatesTheHistoryEntryInPlace()
    {
        var e = new HistoryEntry { Text = "x" };
        var history = new List<HistoryEntry> { e };
        HistoryLog.Record(history, e, 1, 3, 20); // inserts a second reference: simulate a real history
        history.RemoveAt(1);
        Assert.True(HistoryLog.AfterResend(history, e, 2, 3, 20));
        Assert.Single(history);
        Assert.Equal(2, e.ChunksSent);
        Assert.Equal(3, e.Chunks);
    }

    [Fact]
    public void F6_AResendOfAPostWithNothingSentRecordsItOnce()
    {
        var e = new HistoryEntry { Text = "x" };
        var history = new List<HistoryEntry>();
        Assert.True(HistoryLog.AfterResend(history, e, 1, 3, 20));
        Assert.Same(e, Assert.Single(history));
        Assert.Equal(1, e.ChunksSent);
        Assert.True(HistoryLog.AfterResend(history, e, 2, 3, 20));
        Assert.Single(history);
        Assert.Equal(2, e.ChunksSent);
    }

    // ---- F7: debounced autosave ----

    [Fact]
    public void F7_DueOnceTwoSecondsAfterTheLastEdit()
    {
        var d = new Debouncer(2000);
        Assert.False(d.Due(0));
        d.Touch(1000);
        d.Touch(2500); // a later keystroke pushes it back
        Assert.True(d.Pending);
        Assert.False(d.Due(4000));
        Assert.True(d.Due(4500));
        Assert.False(d.Pending);
        Assert.False(d.Due(9000)); // fires once
    }

    [Fact]
    public void F7_CancelDropsThePendingSave()
    {
        var d = new Debouncer(2000);
        d.Touch(0);
        d.Cancel();
        Assert.False(d.Pending);
        Assert.False(d.Due(5000));
    }

    [Fact]
    public void F7_WorksAcrossTickCountWrapIntoLargeValues()
    {
        var d = new Debouncer(2000);
        d.Touch(long.MaxValue - 1000);
        Assert.False(d.Due(long.MaxValue)); // a "due at = touch + delay" sum would overflow here and fire early
        d.Touch(long.MaxValue - 2000);
        Assert.True(d.Due(long.MaxValue));
    }
}
