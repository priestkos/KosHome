using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace KosHome.Apps.VenueLedger;

/// <summary>
/// VenueLedger's side of the Doorbell14 link (contract in <see cref="LedgerLink"/>): answers address lookups and adds
/// venues, and asks Doorbell14 for its opens at the selected venue. Every call runs on the game's main thread
/// (Doorbell14 calls from its framework update, the venue page asks while it draws). Without Doorbell14 loaded, the
/// venue page simply has no Doorbell14 row.
/// </summary>
internal sealed class LedgerIpc : IDisposable
{
    private static readonly TimeSpan StatsFor = TimeSpan.FromSeconds(5);

    private readonly ICallGateProvider<int> version;
    private readonly ICallGateProvider<string, string> find;
    private readonly ICallGateProvider<string, string, string> add;
    private readonly ICallGateSubscriber<int> doorbellVersion;
    private readonly ICallGateSubscriber<string, string> opensAt;
    private readonly Dictionary<string, (DateTime At, LedgerLink.StatsReply? Stats)> stats = new(StringComparer.Ordinal);

    public LedgerIpc(IDalamudPluginInterface pi, Configuration config, Action changed)
    {
        version = pi.GetIpcProvider<int>(LedgerLink.ApiVersion);
        find = pi.GetIpcProvider<string, string>(LedgerLink.FindByAddress);
        add = pi.GetIpcProvider<string, string, string>(LedgerLink.AddVenue);
        doorbellVersion = pi.GetIpcSubscriber<int>(LedgerLink.DoorbellVersion);
        opensAt = pi.GetIpcSubscriber<string, string>(LedgerLink.DoorbellOpensAt);

        version.RegisterFunc(() => LedgerLink.Version);
        find.RegisterFunc(json => Guard(() => LedgerLink.Answer(config.Venues, json, DateTimeOffset.UtcNow)));
        add.RegisterFunc((json, name) => Guard(() =>
        {
            var id = LedgerLink.Add(config, json, name, out var added);
            if (added is not null)
            {
                Plugin.Log.Info("[VenueLedger] Doorbell14 added a venue at " + added.Location + ".");
                changed();
            }

            return id ?? string.Empty;
        }));
    }

    /// <summary>A fault answering Doorbell14 must never reach its framework update; an empty answer means "none".</summary>
    private static string Guard(Func<string> body)
    {
        try
        {
            return body();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[VenueLedger] could not answer Doorbell14.");
            return string.Empty;
        }
    }

    /// <summary>
    /// Doorbell14's opens at this venue, asked at most every 5 s per venue. Null when Doorbell14 is not loaded (or speaks
    /// another link version), so the page leaves the row out; an empty reply is a "no opens yet" answer.
    /// </summary>
    public bool TryGetStats(Venue venue, out LedgerLink.StatsReply? reply)
    {
        reply = null;
        if (LedgerLink.AddressOf(venue) is not { } address) return false;
        var key = venue.Id + "|" + address;
        // A cached null means Doorbell14 did not answer last time; an answer is never null (none = empty reply).
        if (stats.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < StatsFor)
        {
            reply = hit.Stats;
            return reply is not null;
        }

        try
        {
            reply = doorbellVersion.InvokeFunc() == LedgerLink.Version
                ? LedgerLink.ParseStats(opensAt.InvokeFunc(address)) ?? new LedgerLink.StatsReply()
                : null;
        }
        catch (Exception)
        {
            reply = null; // not loaded (IpcNotReadyError) or a fault on its side: no row
        }

        stats[key] = (DateTime.UtcNow, reply);
        return reply is not null;
    }

    public void Dispose()
    {
        add.UnregisterFunc();
        find.UnregisterFunc();
        version.UnregisterFunc();
    }
}
