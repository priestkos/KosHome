namespace KosHome.Apps.Quill14;

/// <summary>What the send tick may do this frame.</summary>
public enum SendTick
{
    Run,
    Pause,
    DropPending,
}

public static class SendGate
{
    /// <summary>
    /// Logged out: a post waiting for its check is dropped, so nothing ever posts on the next login. Between areas
    /// (zone change): the post waits and carries on after the load. Otherwise the tick runs.
    /// </summary>
    public static SendTick Decide(bool loggedIn, bool betweenAreas) =>
        !loggedIn ? SendTick.DropPending : betweenAreas ? SendTick.Pause : SendTick.Run;
}

public static class HistoryLog
{
    /// <summary>
    /// Records a post once it has ended (finished, stopped, failed or logged out), with how many chunks went out.
    /// A post of which nothing was sent is not recorded. Newest first, capped at max.
    /// </summary>
    public static bool Record(List<HistoryEntry> history, HistoryEntry entry, int sent, int total, int max)
    {
        if (sent <= 0) return false;
        entry.Chunks = total;
        entry.ChunksSent = Math.Min(sent, total);
        history.Insert(0, entry);
        while (history.Count > max) history.RemoveAt(history.Count - 1);
        return true;
    }

    /// <summary>
    /// After a chunk of an ended post was resent: updates that post's History entry in place, or records it when
    /// nothing of it had gone out before (it was never recorded). Returns whether History changed.
    /// </summary>
    public static bool AfterResend(List<HistoryEntry> history, HistoryEntry entry, int sentCount, int total, int max)
    {
        if (sentCount <= 0) return false;
        if (!history.Contains(entry)) return Record(history, entry, sentCount, total, max);
        entry.Chunks = total;
        entry.ChunksSent = Math.Min(sentCount, total);
        return true;
    }
}

/// <summary>
/// Keeps the draft tab bar on the saved active draft. ImGui opens a tab bar on its first tab, so until the requested
/// tab is shown, another visible tab neither becomes the active draft nor is drawn.
/// </summary>
public sealed class DraftTabSync
{
    private const int MaxMisses = 3; // give up after a few frames rather than draw nothing forever
    private int? want;
    private int misses;

    public void Request(int index, int count)
    {
        want = count <= 0 ? null : Math.Clamp(index, 0, count - 1);
        misses = 0;
    }

    /// <summary>True while tab i should be submitted with ImGuiTabItemFlags.SetSelected.</summary>
    public bool ForceSelect(int i) => want == i;

    /// <summary>Called for the tab ImGui shows. Returns whether to draw it; changed = the active draft moved to it.</summary>
    public bool Shown(int i, ref int active, out bool changed)
    {
        changed = false;
        if (want is { } w)
        {
            if (w != i && ++misses < MaxMisses) return false;
            want = null;
        }

        if (active == i) return true;
        active = i;
        changed = true;
        return true;
    }
}

/// <summary>
/// The preview split, redone only when the text, prefix, continuation, OOC wrap or a marker changed. Markers are
/// edited in place in Settings, so they are compared field by field against a snapshot (no per-frame allocation).
/// </summary>
public sealed class SplitCache
{
    private string? text, prefix, continuation;
    private bool wrapOoc;
    private (string Name, string Open, string Close, bool Ooc)[] snapshot = [];
    private SplitResult? result;

    public SplitResult Get(string text, string prefix, IReadOnlyList<MarkerPair> markers, string continuation, bool wrapOoc)
    {
        if (result is null || this.text != text || this.prefix != prefix || this.continuation != continuation ||
            this.wrapOoc != wrapOoc || !Same(markers))
        {
            (this.text, this.prefix, this.continuation, this.wrapOoc) = (text, prefix, continuation, wrapOoc);
            snapshot = markers.Select(m => (m.Name, m.Open, m.Close, m.Ooc)).ToArray();
            result = Splitter.Split(text, prefix, markers, continuation, wrapOoc);
        }

        return result;
    }

    private bool Same(IReadOnlyList<MarkerPair> markers)
    {
        if (markers.Count != snapshot.Length) return false;
        for (var i = 0; i < markers.Count; i++)
        {
            var (name, open, close, ooc) = snapshot[i];
            var m = markers[i];
            if (m.Name != name || m.Open != open || m.Close != close || m.Ooc != ooc) return false;
        }

        return true;
    }
}

/// <summary>Which parts of the Write tab's send area are drawn this frame.</summary>
public readonly record struct SendArea(bool Preview, bool SendButton, bool PostControls, bool DraftExtras);

public static class SendPanel
{
    /// <summary>
    /// What to draw for the visible draft. draftPrefix is null when that draft has no valid prefix (Tell with a bad
    /// target, Reply with nobody to reply to). The post controls (status, Send next, Send rest, Stop) belong to the
    /// post being sent, not to the visible draft, so they show whenever a post is busy.
    /// </summary>
    public static SendArea Parts(string? draftPrefix, bool busy) =>
        new(draftPrefix is not null, !busy && draftPrefix is not null, busy, draftPrefix is not null);

    /// <summary>The status line while a post is being checked or sent, naming the prefix the post locked at Send.</summary>
    public static string BusyStatus(Outbox box, PostTimeline? post) =>
        box.Active ? $"Sending {box.Next}/{box.Count} \u2192 {post?.Prefix ?? "?"}" : "Checking\u2026";
}
