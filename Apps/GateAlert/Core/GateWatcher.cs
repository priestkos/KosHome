using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
using KosHome.Apps.GateAlert.Core;

namespace KosHome.Apps.GateAlert;

/// <summary>
/// Hooks the chat log, recognises GATE announcements and hands the ones you care about
/// to <see cref="GateAnnouncer"/>, then nags you a few more times. The decisions (one alert per slot,
/// when reminders stop) live in <see cref="GateAlertTracker"/> so they are tested off-game.
/// </summary>
public sealed class GateWatcher : IDisposable
{
    private const int HistoryLimit = 8;

    private readonly IChatGui chatGui;
    private readonly IClientState clientState;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly Configuration configuration;
    private readonly GateAnnouncer announcer;
    private readonly GateLexicon lexicon;
    private readonly GateAlertTracker tracker = new();

    private readonly List<GateHistoryEntry> history = [];

    public GateWatcher(
        IChatGui chatGui,
        IClientState clientState,
        IFramework framework,
        IPluginLog log,
        Configuration configuration,
        GateAnnouncer announcer,
        GateLexicon lexicon)
    {
        this.chatGui = chatGui;
        this.clientState = clientState;
        this.framework = framework;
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

            this.SeenCount++;

            if (!GateMatcher.ShouldAnnounce(announcement, this.configuration.ToSettings(this.clientState.TerritoryType)))
                return;

            if (!this.tracker.TryStart(announcement, now, this.configuration.RepeatCount, this.configuration.RepeatIntervalSeconds))
                return;

            this.announcer.Announce(announcement, this.configuration, 1, this.tracker.RepeatTotal);
            this.AddHistory(announcement, wasTest: false);
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "GateAlert: chat handler blew up");
        }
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
        this.announcer.Announce(announcement, this.configuration, 1, 1);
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
                this.announcer.Announce(announcement, this.configuration, index, total);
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
