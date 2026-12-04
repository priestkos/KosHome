namespace KosHome.Apps.Quill14;

/// <summary>
/// The last few people who sent you a tell this session, newest first. Session only: never saved, cleared on logout.
/// Only names that pass the tell-target check are kept, so a picked name can go straight into a /tell prefix.
/// </summary>
public sealed class TellPartners(int max = TellPartners.DefaultMax)
{
    public const int DefaultMax = 8;
    private readonly int cap = Math.Max(1, max);
    private readonly List<string> list = [];

    public IReadOnlyList<string> All => list;

    public void Add(string? sender)
    {
        if (!Channels.IsValidTarget(sender)) return;
        var s = sender!.Trim();
        list.RemoveAll(p => p.Equals(s, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, s);
        if (list.Count > cap) list.RemoveRange(cap, list.Count - cap);
    }

    public void Clear() => list.Clear();

    /// <summary>Points the draft at that person as a Tell (the target check still runs in Channels.Prefix).</summary>
    public static bool Pick(Draft d, string partner)
    {
        if (!Channels.IsValidTarget(partner)) return false;
        d.Channel = Channel.Tell;
        d.TellTarget = partner.Trim();
        return true;
    }
}

/// <summary>
/// Which last-tell partner a template put into each draft, so the window can warn when that draft would go to someone
/// else: a newer tell moved Reply, or the Tell target is a different person. It only warns; sending is unchanged.
/// Session only (never saved): forgotten when the draft is sent or emptied, and on logout.
/// </summary>
public sealed class TemplateTellNames
{
    private readonly Dictionary<Draft, string> named = new(ReferenceEqualityComparer.Instance);

    /// <summary>A template was inserted into the draft; remembers the tell partner when the body named them.</summary>
    public void Inserted(Draft d, string templateBody, string tellAtInsert)
    {
        if (Templates.UsesTell(templateBody) && tellAtInsert.Trim().Length > 0) named[d] = tellAtInsert.Trim();
    }

    public void Sent(Draft d) => named.Remove(d);

    public void Clear() => named.Clear();

    /// <summary>The warning to show for this draft, or null. lastTellSender is who Reply would go to right now.</summary>
    public string? Warning(Draft d, string lastTellSender)
    {
        if (!named.TryGetValue(d, out var who)) return null;
        if (d.Text.Trim().Length == 0)
        {
            named.Remove(d); // the template text is gone, so is the name
            return null;
        }

        var recipient = (d.Channel switch
        {
            Channel.Reply => lastTellSender,
            Channel.Tell => d.TellTarget,
            _ => "", // Say and Party have no single recipient to mix up
        } ?? "").Trim();
        if (recipient.Length == 0 || recipient.Equals(who, StringComparison.OrdinalIgnoreCase)) return null;
        return $"Check the name: a template put {Templates.NameOnly(who)} (your last tell then) into this draft, but it will go to {recipient}.";
    }
}

/// <summary>Per-character overrides (keyed by content id). Null continuation = use the global one.</summary>
public sealed class CharacterDefaults
{
    public string? Continuation { get; set; }

    /// <summary>New drafts on this character start with "Whole post OOC" ticked.</summary>
    public bool WrapOoc { get; set; }
}

public static class CharacterPrefs
{
    public static string Continuation(IReadOnlyDictionary<ulong, CharacterDefaults> map, ulong id, string global) =>
        id != 0 && map.TryGetValue(id, out var c) && c?.Continuation is { } own ? own : global;

    public static Draft NewDraft(IReadOnlyDictionary<ulong, CharacterDefaults> map, ulong id, string name) =>
        new() { Name = name, WrapOoc = id != 0 && map.TryGetValue(id, out var c) && c is { WrapOoc: true } };

    /// <summary>The local Echo line after chunk `sent` of a step-mode post, or null when there is nothing to say.</summary>
    public static string? StepEcho(int sent, int total) =>
        total < 2 || sent < 1 || sent > total ? null
        : sent == total ? $"Posted {total} of {total} (done)."
        : $"Posted {sent} of {total}. /quill next sends the next.";
}

/// <summary>Typographic quotes, dashes and ellipses turned into their plain keyboard forms.</summary>
public static class SmartQuotes
{
    public const string Chars = "“”‘’—…";

    public static bool Has(string text) => text.AsSpan().IndexOfAny(Chars) >= 0;

    public static string Normalize(string text) =>
        !Has(text) ? text
        : text.Replace('“', '"').Replace('”', '"').Replace('‘', '\'').Replace('’', '\'')
            .Replace("—", "--").Replace("…", "...");
}

/// <summary>
/// Undo for edits the window makes to a draft (spell fix, marker wrap, plain quotes). An undo applies only while
/// the draft still reads exactly what the edit left, so it can never throw away typing done since. Session only.
/// </summary>
public sealed class EditUndo
{
    public const int Max = 20;
    private readonly List<(string Before, string After)> stack = [];

    public void Record(string before, string after)
    {
        if (before == after) return;
        stack.Add((before, after));
        if (stack.Count > Max) stack.RemoveAt(0);
    }

    public bool CanUndo(string current) => stack.Count > 0 && stack[^1].After == current;

    public string? Undo(string current)
    {
        if (!CanUndo(current)) return null;
        var before = stack[^1].Before;
        stack.RemoveAt(stack.Count - 1);
        return before;
    }
}

/// <summary>Not saved. Held = waiting for a step-mode press (or for the check before the first chunk).</summary>
public enum ChunkState
{
    Held,
    Queued,
    Sent,
    Failed,
    NotSent,
}

/// <summary>
/// The current post, chunk by chunk: what went out, what waits, what failed. A chunk that did not go out can be
/// resent once the post has ended — still one line through the outbox, so the spacing floor holds.
/// </summary>
public sealed class PostTimeline(string prefix, IReadOnlyList<string> bodies, HistoryEntry entry)
{
    private readonly ChunkState?[] settled = new ChunkState?[bodies.Count];
    private int[] slots = []; // outbox slot → chunk index

    public string Prefix => prefix;
    public IReadOnlyList<string> Bodies => bodies;
    public HistoryEntry Entry => entry;
    public int Count => bodies.Count;
    public int SentCount => settled.Count(s => s == ChunkState.Sent);

    /// <summary>Puts these chunks in the outbox's slots (in order) and returns the full lines to send.</summary>
    public List<string> Load(IReadOnlyList<int> indices)
    {
        slots = indices.Where(i => i >= 0 && i < Count).ToArray();
        foreach (var i in slots) settled[i] = null;
        return slots.Select(i => $"{prefix} {bodies[i]}").ToList();
    }

    public int ChunkAt(int slot) => slot >= 0 && slot < slots.Length ? slots[slot] : -1;

    public void MarkSent(int slot) => Settle(slot, ChunkState.Sent);
    public void MarkFailed(int slot) => Settle(slot, ChunkState.Failed);

    /// <summary>The post ended (stopped, failed or logged out): whatever was still waiting did not go out.</summary>
    public void Drop()
    {
        for (var i = 0; i < settled.Length; i++) settled[i] ??= ChunkState.NotSent;
        slots = [];
    }

    public ChunkState State(int i, Outbox box)
    {
        if (i < 0 || i >= Count) return ChunkState.NotSent;
        if (settled[i] is { } s) return s;
        var slot = Array.IndexOf(slots, i);
        if (slot < 0 || !box.Active) return ChunkState.Held;
        return slot < box.Released ? ChunkState.Queued : ChunkState.Held;
    }

    public bool CanResend(int i, bool busy) =>
        !busy && i >= 0 && i < Count && settled[i] is ChunkState.Failed or ChunkState.NotSent;

    private void Settle(int slot, ChunkState state)
    {
        if (ChunkAt(slot) is var i and >= 0) settled[i] = state;
    }
}

/// <summary>Fires once, delayMs after the last Touch. Compares elapsed time, so large tick values cannot overflow.</summary>
public sealed class Debouncer(int delayMs)
{
    private long? last;

    public int DelayMs => delayMs;
    public bool Pending => last is not null;

    public void Touch(long nowMs) => last = nowMs;

    public void Cancel() => last = null;

    public bool Due(long nowMs)
    {
        if (last is not { } t || nowMs - t < delayMs) return false;
        last = null;
        return true;
    }
}
