using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using KosHome.Apps.GateAlert.Core;

namespace KosHome.Apps.GateAlert;

/// <summary>
/// Hooks the chat log, recognises GATE announcements and hands the ones you care about
/// to <see cref="GateAnnouncer"/>, then nags you a few more times. The decisions (one alert per slot,
/// when reminders stop) live in <see cref="GateAlertTracker"/> so they are tested off-game.
/// With <see cref="Configuration.UseGameState"/> on it also polls the Gold Saucer's GATE director once a second
/// (read-only, see <see cref="GateDirectorReader"/>) as a second, language-independent source.
/// </summary>
public sealed class GateWatcher : IDisposable
{
    private const int HistoryLimit = 8;
    private static readonly TimeSpan DirectorPollInterval = TimeSpan.FromSeconds(1);

    private readonly IChatGui chatGui;
    private readonly IClientState clientState;
    private readonly IFramework framework;
    private readonly IDataManager dataManager;
    private readonly IGameGui gameGui;
    private readonly IPluginLog log;
    private readonly Configuration configuration;
    private readonly GateAnnouncer announcer;
    private readonly GateLexicon lexicon;
    private readonly GateAlertTracker tracker = new();
    private readonly GateDirectorWatch directorWatch = new();
    private DateTime nextDirectorPoll = DateTime.MinValue;

    private readonly List<GateHistoryEntry> history = [];

    public GateWatcher(
        IChatGui chatGui,
        IClientState clientState,
        IFramework framework,
        IDataManager dataManager,
        IGameGui gameGui,
        IPluginLog log,
        Configuration configuration,
        GateAnnouncer announcer,
        GateLexicon lexicon)
    {
        this.chatGui = chatGui;
        this.clientState = clientState;
        this.framework = framework;
        this.dataManager = dataManager;
        this.gameGui = gameGui;
        this.log = log;
        this.configuration = configuration;
        this.announcer = announcer;
        this.lexicon = lexicon;
    }

    public GateAnnouncement? LastAnnouncement => this.tracker.Last;

    public int RepeatsRemaining => this.tracker.RepeatsRemaining;

    public IReadOnlyList<GateHistoryEntry> History => this.history;

    /// <summary>Announcements seen and parsed since load, whether or not they were watched.</summary>
    public int SeenCount { get; private set; }

    public bool IsInGoldSaucer => this.clientState.TerritoryType == GateCatalog.GoldSaucerTerritoryId;

    /// <summary>The last director reading (values only), refreshed once a second while a game-state option is on.</summary>
    public GateDirectorSnapshot DirectorSnapshot { get; private set; }

    /// <summary>Where the running GATE's map marker is, when the last reading had one.</summary>
    public GateMapPoint? MapPoint { get; private set; }

    public void Start()
    {
        this.chatGui.ChatMessage += this.OnChatMessage;
        this.framework.Update += this.OnFrameworkUpdate;
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        try
        {
            // The GATE line is an NpcYell, which the client logs as NPC dialogue (announcements); skip schedule talk etc.
            if (message.LogKind != XivChatType.NPCDialogueAnnouncements)
                return;

            var sender = message.Sender?.ToString();
            var text = message.Message?.ToString();

            var extra = GateMatcher.CustomTokens(this.configuration.CustomGates)
                .Concat(this.configuration.SelectedGates.Where(g => !string.IsNullOrWhiteSpace(g)))
                .ToList();

            var now = DateTime.UtcNow;
            var kind = GateAnnouncementParser.Read(sender, text, now, out var announcement, extra, this.lexicon);
            if (kind == GateYellKind.End)
            {
                this.tracker.OnEnd();
                return;
            }

            if (announcement is null)
                return;

            this.HandleStart(announcement, now);
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "GateAlert: chat handler blew up");
        }
    }

    /// <summary>A GATE started (from chat or from the game state): filter, dedup per slot, alert.</summary>
    private void HandleStart(GateAnnouncement announcement, DateTime now)
    {
        this.SeenCount++;

        if (!GateMatcher.ShouldAnnounce(announcement, this.configuration.ToSettings(this.clientState.TerritoryType)))
            return;

        if (!this.tracker.TryStart(announcement, now, this.configuration.RepeatCount, this.configuration.RepeatIntervalSeconds))
            return;

        if (this.configuration.ShowMapLink)
            this.RefreshDirector(); // the chat line can beat the next poll; we are on the framework thread here

        this.announcer.Announce(announcement, this.configuration, 1, this.tracker.RepeatTotal, this.MapLinkForAlert(announcement));
        this.AddHistory(announcement, wasTest: false);
    }

    /// <summary>
    /// The alert's map link (ShowMapLink only): the director's marker when it was read, else the GATE's fixed flag
    /// from <see cref="GatePositions"/>, so a chat-only alert gets one too. Printed locally; nothing is sent.
    /// </summary>
    private SeString? MapLinkForAlert(GateAnnouncement announcement) =>
        GatePositions.ForAlert(this.configuration.ShowMapLink, this.MapPoint, announcement) is { } point ? GateDirectorReader.ChatLink(point) : null;

    /// <summary>Framework thread only: one fresh read of the director, values copied, map point resolved.</summary>
    private GateDirectorSnapshot RefreshDirector()
    {
        var snapshot = GateDirectorReader.Read(this.clientState, this.log);
        this.DirectorSnapshot = snapshot;
        this.MapPoint = GateDirectorReader.TryMapPoint(snapshot, this.dataManager, out var point) ? point : null;
        return snapshot;
    }

    private void PollDirector(DateTime now)
    {
        // Paused (or both game-state options off): no reads, no alerts; the probe still reads on demand.
        var mode = GateDirectorReading.PollMode(this.configuration.Enabled, this.configuration.UseGameState, this.configuration.ShowMapLink);
        if (mode == DirectorPoll.Off)
        {
            this.directorWatch.Observe(default, out _);
            this.DirectorSnapshot = default;
            this.MapPoint = null;
            return;
        }

        if (now < this.nextDirectorPoll)
            return;
        this.nextDirectorPoll = now + DirectorPollInterval;

        var snapshot = this.RefreshDirector();
        if (mode != DirectorPoll.Full)
        {
            this.directorWatch.Observe(default, out _);
            return;
        }

        switch (this.directorWatch.Observe(snapshot, out var opened))
        {
            case GateDirectorChange.Opened when opened is not null:
                this.HandleStart(opened, now);
                break;
            case GateDirectorChange.Closed:
                this.tracker.OnEnd(); // you joined, or it finished: no more reminders
                break;
        }
    }

    /// <summary>`/gatealert probe`: print the director's state locally. Framework thread (command handler).</summary>
    public void Probe()
    {
        const string tag = "GateAlert probe";
        if (!this.IsInGoldSaucer)
        {
            this.chatGui.Print("not in the Gold Saucer; nothing read.", tag);
            return;
        }

        var snapshot = this.RefreshDirector();
        foreach (var line in GateDirectorReading.Describe(snapshot, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
            this.chatGui.Print(line, tag);

        if (this.MapPoint is { } point)
            this.chatGui.Print(new SeStringBuilder().AddText("map flag: ").Append(GateDirectorReader.ChatLink(point)).Build(), tag);
        else if (snapshot.HasDirector && !GateDirectorReading.IsOpen(snapshot))
            this.chatGui.Print("map flag: none (no GATE you can still join)", tag);
        else if (snapshot.HasDirector)
            this.chatGui.Print("map flag: no Gold Saucer level for that marker", tag);
    }

    /// <summary>The window's "show on map" button: opens the map with a flag on the GATE (next framework tick).</summary>
    public void OpenMap()
    {
        if (this.MapPoint is not { } point)
            return;

        this.framework.RunOnFrameworkThread(() =>
        {
            try
            {
                if (!this.IsInGoldSaucer || !this.gameGui.OpenMapWithMapLink(GateDirectorReader.Payload(point)))
                    this.log.Debug("GateAlert: the map did not open");
            }
            catch (Exception ex)
            {
                this.log.Error(ex, "GateAlert: could not open the map");
            }
        });
    }

    /// <summary>The exact text the alert would print, for the window preview.</summary>
    public string PreviewText(GateAnnouncement announcement) =>
        this.announcer.BuildPlainText(announcement, this.configuration.PlayfulFlavor, flavor: this.announcer.PreviewFlavor);

    /// <summary>Used by the test button/command so the output can be checked without waiting for a GATE.</summary>
    public void FireTest(string gateName, string location)
    {
        var name = string.IsNullOrWhiteSpace(gateName) ? GateCatalog.KnownGates[2] : gateName.Trim();
        if (name.Length > 64)
            name = name[..64];

        var where = string.IsNullOrWhiteSpace(location) ? "the Gold Saucer" : location.Trim();
        if (where.Length > 64)
            where = where[..64];

        // A test prints once and leaves the real alert's dedup and reminder state alone.
        var announcement = new GateAnnouncement(name, where, GateCatalog.AttendantSender, "test");
        this.announcer.Announce(announcement, this.configuration, 1, 1, this.MapLinkForAlert(announcement));
        this.AddHistory(announcement, wasTest: true);
    }

    private void AddHistory(GateAnnouncement announcement, bool wasTest)
    {
        var name = announcement.IsGeneric ? string.Join(" / ", announcement.Candidates) : announcement.GateName;
        this.history.Insert(0, new GateHistoryEntry(name, announcement.DisplayLocation, DateTime.UtcNow, wasTest));
        while (this.history.Count > HistoryLimit)
            this.history.RemoveAt(this.history.Count - 1);
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            this.PollDirector(DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "GateAlert: GATE director poll failed");
        }

        try
        {
            if (this.tracker.RepeatsRemaining <= 0)
                return;

            var settings = this.configuration.ToSettings(this.clientState.TerritoryType);
            if (this.tracker.TryReminder(
                    DateTime.UtcNow,
                    a => GateMatcher.ShouldAnnounce(a, settings),
                    this.configuration.RepeatIntervalSeconds,
                    out var announcement,
                    out var index,
                    out var total))
                this.announcer.Announce(announcement, this.configuration, index, total, this.MapLinkForAlert(announcement));
        }
        catch (Exception ex)
        {
            this.tracker.Cancel();
            this.log.Error(ex, "GateAlert: reminder failed");
        }
    }

    public void CancelRepeats() => this.tracker.Cancel();

    public void Dispose()
    {
        this.framework.Update -= this.OnFrameworkUpdate;
        this.chatGui.ChatMessage -= this.OnChatMessage;
    }
}

public sealed record GateHistoryEntry(string GateName, string Location, DateTime At, bool WasTest);
