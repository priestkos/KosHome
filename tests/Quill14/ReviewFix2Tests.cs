using Xunit;

namespace KosHome.Apps.Quill14.Tests;

/// <summary>Regression tests for the second review (Q14-1..Q14-3), each named after the finding it pins.</summary>
public class ReviewFix2Tests
{
    private static PostTimeline Post(string prefix, int n = 3) =>
        new(prefix, Enumerable.Range(1, n).Select(i => $"chunk {i}").ToList(), new HistoryEntry { Text = "x" });

    // ---- Q14-1: Stop / Send next / Send rest never hide because of the visible draft ----

    [Theory]
    [InlineData(null)]          // visible draft switched to Tell with an empty target, or Reply with nobody to reply to
    [InlineData("/s")]
    public void Q14_1_PostControlsShowWhileBusyWhateverTheVisibleDraft(string? draftPrefix)
    {
        var parts = SendPanel.Parts(draftPrefix, busy: true);
        Assert.True(parts.PostControls);
        Assert.False(parts.SendButton); // never a second Send while a post is going out
    }

    [Fact]
    public void Q14_1_InvalidDraftStillHasNoPreviewOrSendButton()
    {
        var parts = SendPanel.Parts(null, busy: false);
        Assert.False(parts.Preview);
        Assert.False(parts.SendButton);
        Assert.False(parts.PostControls);
        Assert.False(parts.DraftExtras);
    }

    [Fact]
    public void Q14_1_ValidIdleDraftShowsSendButton()
    {
        var parts = SendPanel.Parts("/s", busy: false);
        Assert.True(parts.Preview && parts.SendButton && parts.DraftExtras);
        Assert.False(parts.PostControls);
    }

    // ---- Q14-2: the status line names the post's own locked prefix ----

    [Fact]
    public void Q14_2_StatusShowsTheLockedPrefixNotTheVisibleDrafts()
    {
        var post = Post("/t Ann Lee@Balmung");
        var box = new Outbox();
        box.Start(post.Load([0, 1, 2]), stepMode: true);
        // a new tell arrived mid-post: the visible Reply draft now points at someone else
        var visibleDraftPrefix = "/t Bo Kay@Zalera";
        var status = SendPanel.BusyStatus(box, post);
        Assert.DoesNotContain(visibleDraftPrefix, status);
        Assert.Equal("Sending 0/3 \u2192 /t Ann Lee@Balmung", status);
    }

    [Fact]
    public void Q14_2_StatusWithoutATimelineDoesNotThrow()
    {
        var box = new Outbox();
        box.Start(["/s a"], stepMode: false);
        Assert.Equal("Sending 0/1 \u2192 ?", SendPanel.BusyStatus(box, null));
    }

    // ---- Q14-3: turning Quill off mid-post ends the post (History gets what went out) and sends nothing more ----
    // Plugin.cs needs Dalamud, so this pins the Dispose source: the post is stopped first, with the tick already
    // unhooked, before the autosave flush.

    private static string DisposeBody()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apps", "Quill14", "Plugin.cs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "Apps", "Quill14", "Plugin.cs"));
        var start = src.IndexOf("public void Dispose()", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = src.IndexOf("\n    }", start, StringComparison.Ordinal);
        return src[start..end];
    }

    [Fact]
    public void Q14_3_DisposeStopsTheInFlightPostBeforeTheAutosaveFlush()
    {
        var body = DisposeBody();
        // statements only: a commented-out line does not count
        int At(string statement) =>
            System.Text.RegularExpressions.Regex.Match(body, @"(?m)^[ \t]*" + System.Text.RegularExpressions.Regex.Escape(statement)) is { Success: true } m ? m.Index : -1;
        var unhook = At("framework.Update -= OnUpdate;");
        var stop = At("Stop();");
        var flush = At("if (autosave.Pending) SaveConfig();");
        Assert.True(stop >= 0, "Dispose must call Stop() so a partly sent post is recorded in History");
        Assert.True(unhook >= 0 && unhook < stop, "the send tick is unhooked before Stop, so nothing more can go out");
        Assert.True(flush > stop, "Stop (which records History) runs before the autosave flush");
    }

    [Fact]
    public void Q14_3_DisposeNeverSends()
    {
        var body = DisposeBody();
        Assert.DoesNotContain("ReleaseNext", body);
        Assert.DoesNotContain("ReleaseAll", body);
        Assert.DoesNotMatch(@"\bSend\(", body);
        Assert.DoesNotMatch(@"\bPost\(", body);
    }

    [Fact]
    public void Q14_2_StatusWhileCheckingHasNoPrefix()
    {
        Assert.Equal("Checking\u2026", SendPanel.BusyStatus(new Outbox(), Post("/s")));
    }
}
