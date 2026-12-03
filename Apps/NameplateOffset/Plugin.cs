using System;
using System.Collections.Generic;
using System.Globalization;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using FFXIVClientStructs.FFXIV.Client.Game.Object;

using Newtonsoft.Json;

using CSCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace KosHome.Apps.NameplateOffset;

/// <summary>
///     Raises or lowers the in-world nameplate of a game object by adding Offset / Scale to
///     GameObject.NameplateOffsetScaleMultiplier, the plate-height term the client never interpolates.
///     The plate is anchored at its bottom-centre, so a positive offset raises the whole plate, a negative one lowers it.
/// </summary>
public sealed unsafe class Plugin : IKosApp
{
    private const string CommandName = "/npoffset";

    private readonly IPluginLog log;
    private readonly IObjectTable objectTable;
    private readonly IFramework framework;
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IChatGui chatGui;
    private readonly IPartyList partyList;
    private readonly ICondition condition;
    private readonly IPlayerState playerState;

    /// <summary>EntityIds of the party list; reused to avoid a per-frame allocation.</summary>
    private readonly HashSet<uint> partyIds = [];

    /// <summary>ContentId whose settings the tracked plates were lifted with; a change (login, logout) restores first.</summary>
    private ulong activeContentId;

    /// <summary>
    ///     Per-object baseline (the value the game itself wanted) plus what we last wrote, keyed by address; each entry
    ///     also carries the GameObjectId it was made for, so a reused address is not mistaken for the old object.
    /// </summary>
    private readonly Dictionary<nint, OffsetRules.PlateState> tracked = [];

    /// <summary>Address -> GameObjectId of what the object table listed; reused to avoid a per-frame allocation.</summary>
    private readonly Dictionary<nint, ulong> live = [];

    private Configuration config;
    private readonly ActionWindow window;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        IPluginLog log,
        IObjectTable objectTable,
        IFramework framework,
        ICommandManager commandManager,
        IChatGui chatGui,
        IPartyList partyList,
        ICondition condition,
        IPlayerState playerState)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
        this.objectTable = objectTable;
        this.framework = framework;
        this.commandManager = commandManager;
        this.chatGui = chatGui;
        this.partyList = partyList;
        this.condition = condition;
        this.playerState = playerState;

        this.config = AppConfig.Load<Configuration>(pluginInterface, "NameplateOffset");

        // Settings saved before the split into groups/heights behave exactly as they did (HeightRules.Migrate). Not
        // saved here: the file is upgraded by the user's next change, and re-migrating an old file gives the same result.
        this.config.Version = HeightRules.Migrate(this.config, this.config.Version, this.config.IncludePlayers);

        // A hand-edited config can hold NaN/Infinity or an out-of-range value, or a null preset.
        HeightRules.Sanitize(this.config);
        this.config.Characters ??= [];
        foreach (var (contentId, preset) in this.config.Characters)
        {
            if (preset is null)
            {
                this.config.Characters.Remove(contentId);
            }
            else
            {
                HeightRules.Sanitize(preset);
            }
        }

        this.window = new ActionWindow("Nameplate Offset###NameplateOffset", this.DrawConfigWindow);
        this.framework.Update += this.OnFrameworkUpdate;

        this.commandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open the nameplate height window; /npoffset <yalms> sets your height (e.g. 0.35); /npoffset toggle switches it on/off.",
        });
    }

    public string Name => "Nameplate Offset";

    public void Dispose()
    {
        this.framework.Update -= this.OnFrameworkUpdate;
        this.commandManager.RemoveHandler(CommandName);

        // Put every plate back where the game wanted it.
        this.RestoreAll();
    }

    public void ToggleMain() => this.window.Toggle();

    public bool MainOpen => this.window.IsOpen;

    public IReadOnlyList<IWindow> Windows => [this.window];

    public void OpenSettings() => this.window.IsOpen = true;

    private void OnCommand(string command, string args)
    {
        switch (HeightRules.ParseCommand(args, out var value))
        {
            case HeightRules.Command.Window:
                this.window.Toggle();
                return;

            case HeightRules.Command.Toggle:
                this.config.Enabled = !this.config.Enabled;
                this.Save(restore: true);

                // Local echo only (IChatGui.Print never leaves the client). Heights are kept while off.
                this.chatGui.Print(
                    this.config.Enabled
                        ? $"Nameplate Offset on (your height {Yalms(this.ActiveProfile.Offset)} yalms)."
                        : "Nameplate Offset off; every plate is back where the game put it. /npoffset toggle turns it back on.",
                    "Nameplate Offset");
                return;

            case HeightRules.Command.SetHeight:
                this.ActiveProfile.Offset = value;
                this.Save(restore: true);

                // The value shown is after clamping.
                var text = value == 0f
                               ? "Your nameplate height reset (0 yalms)."
                               : $"Your nameplate height set to {Yalms(value)} yalms.";
                if (!this.config.Enabled)
                {
                    text += " Nameplate Offset is off: /npoffset toggle turns it on.";
                }

                this.chatGui.Print(text, "Nameplate Offset");
                return;

            default:
                var trimmed = args.Trim();
                this.log.Warning("Could not parse '{0}' as a number of yalms.", trimmed);
                this.chatGui.Print($"Could not read '{trimmed}' as a height in yalms. Example: /npoffset 0.35 (or 0,35); /npoffset 0 resets; /npoffset toggle switches on/off.", "Nameplate Offset");
                return;
        }
    }

    private static string Yalms(float value) => value.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);

    /// <summary>The logged-in character's ContentId, or 0 while logged out / not loaded.</summary>
    private ulong CurrentContentId => this.playerState.IsLoaded ? this.playerState.ContentId : 0;

    /// <summary>This character's preset if it has one, otherwise the global settings.</summary>
    private Profile ActiveProfile => HeightRules.Active(this.config, this.config.Characters, this.CurrentContentId);

    /// <summary>Saves; with <paramref name="restore"/>, puts every plate back so the next frame lifts by the new rules.</summary>
    private void Save(bool restore)
    {
        AppConfig.Save(this.pluginInterface, "NameplateOffset", this.config);
        if (restore)
        {
            this.RestoreAll();
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            this.UpdatePlates();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Nameplate offset update failed.");
        }
    }

    private void UpdatePlates()
    {
        // Logging in, out or switching character can change which settings apply: put the plates back first.
        var contentId = this.CurrentContentId;
        if (contentId != this.activeContentId)
        {
            this.RestoreAll();
            this.activeContentId = contentId;
        }

        var profile = this.ActiveProfile;

        // A saved config change runs RestoreAll, so nothing is tracked while idle except mid-drag of a height slider,
        // where a height of 0 puts the tracked plates on their baselines until the drag ends.
        if (HeightRules.IsIdle(profile, this.config.Enabled) && this.tracked.Count == 0)
        {
            return;
        }

        this.live.Clear();
        var mounted = this.condition[ConditionFlag.Mounted];
        var local = this.objectTable.LocalPlayer;
        var localAddress = local?.Address ?? 0;

        if (HeightRules.OnlySelf(profile))
        {
            // Only the local player can apply; skip the table walk.
            if (local is not null && localAddress != 0)
            {
                this.live[localAddress] = local.GameObjectId;
                this.Decide(localAddress, local.GameObjectId, profile, new Target(true, true, false, false, false, false), mounted);
            }
        }
        else
        {
            this.partyIds.Clear();
            for (var i = 0; i < this.partyList.Length; i++)
            {
                var member = this.partyList[i];
                if (member is not null && member.EntityId != 0)
                {
                    this.partyIds.Add(member.EntityId);
                }
            }

            // Your minion: the local Character's CompanionData.CompanionObject (Dalamud's ICharacter.CurrentMinion reads
            // the same field). Only the pointer value is read, to compare addresses; it is never dereferenced.
            nint ownMinion = 0;
            if (localAddress != 0)
            {
                ownMinion = (nint)((CSCharacter*)localAddress)->CompanionData.CompanionObject;
            }

            foreach (var obj in this.objectTable)
            {
                if (obj is null || obj.Address == 0)
                {
                    continue;
                }

                this.live[obj.Address] = obj.GameObjectId;
                this.Decide(obj.Address, obj.GameObjectId, profile, this.Classify(obj, localAddress, ownMinion), mounted);
            }
        }

        // Drop bookkeeping for objects that left the scene (Remove during enumeration is allowed since .NET Core 3).
        // An object still listed that stopped applying was already put back by Decide.
        foreach (var address in this.tracked.Keys)
        {
            if (!this.live.ContainsKey(address))
            {
                this.tracked.Remove(address);
            }
        }
    }

    private Target Classify(IGameObject obj, nint localAddress, nint ownMinion)
    {
        if (obj.Address == localAddress)
        {
            return new Target(true, true, false, false, false, false);
        }

        if (obj is IPlayerCharacter pc)
        {
            var flags = pc.StatusFlags;
            return new Target(
                false,
                true,
                this.partyIds.Contains(pc.EntityId) || (flags & StatusFlags.PartyMember) != 0,
                (flags & StatusFlags.AllianceMember) != 0,
                (flags & StatusFlags.Friend) != 0,
                false);
        }

        var isOwnMinion = ownMinion != 0 && obj.Address == ownMinion && obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion;
        return new Target(false, false, false, false, false, isOwnMinion);
    }

    /// <summary>
    ///     Lifts a listed object by the height HeightRules gives it; one that stops applying (left the party, you
    ///     dismounted into a group that is off, ...) is put back through the same guarded restore as RestoreAll.
    /// </summary>
    private void Decide(nint address, ulong objectId, Profile profile, in Target target, bool mounted)
    {
        if (HeightRules.TryHeight(profile, this.config.Enabled, target, mounted, out var height))
        {
            this.Apply(address, objectId, height);
            return;
        }

        // Only tracked addresses are touched, and this one was listed by the object table this frame with this id.
        if (this.tracked.ContainsKey(address))
        {
            var native = (GameObject*)address;
            if (OffsetRules.TryRelease(this.tracked, address, objectId, native->NameplateOffsetScaleMultiplier, out var baseline))
            {
                native->NameplateOffsetScaleMultiplier = baseline;
            }
        }
    }

    private void Apply(nint address, ulong objectId, float delta)
    {
        var native = (GameObject*)address;

        // The lift is divided by Scale; a zero/garbage scale would turn it into NaN or a launch.
        if (!OffsetRules.TryLift(delta, native->Scale, out var lift))
        {
            return;
        }

        // A different object at a reused address gets a fresh entry (and adopts its own baseline).
        var entry = OffsetRules.Track(this.tracked, address, objectId);

        // Plate Y = Position.Y + NameplateOffset.Y + NameplateOffsetScaleMultiplier * Scale
        // (GetNamePlateWorldPosition). The client re-sets NameplateOffset/Target inside its own tick, after
        // IFramework.Update, so a lift written there loses on those frames (the jitter after stopping a run).
        // The multiplier is set at model setup (SetupRaw) and never interpolated, so the lift lives there, and any value
        // in it other than the one we last wrote is the game's and becomes the new baseline at once (PlateState.TryNext).
        var current = native->NameplateOffsetScaleMultiplier;
        if (!entry.TryNext(current, lift, out var target))
        {
            return;
        }

        // Write only when the field does not already hold the target.
        if (current != target)
        {
            native->NameplateOffsetScaleMultiplier = target;
        }
    }

    private void RestoreAll()
    {
        // Never dereference an address the object table no longer lists: it may have been freed.
        this.live.Clear();
        foreach (var obj in this.objectTable)
        {
            if (obj is not null && obj.Address != 0)
            {
                this.live[obj.Address] = obj.GameObjectId;
            }
        }

        foreach (var (address, entry) in this.tracked)
        {
            // Only the same object (same GameObjectId), still listed, still holding the value we wrote. A never-adopted
            // entry was never written; a value the game set since is the game's and stays.
            var isLive = this.live.TryGetValue(address, out var liveId);
            if (!isLive)
            {
                continue;
            }

            var native = (GameObject*)address;
            if (OffsetRules.TryRestore(entry, isLive, liveId, native->NameplateOffsetScaleMultiplier, out var baseline))
            {
                native->NameplateOffsetScaleMultiplier = baseline;
            }
        }

        this.tracked.Clear();
    }

    private void DrawConfigWindow()
    {
        ImGui.TextWrapped("Raises (positive) or lowers (negative) the nameplate of the characters ticked under Apply to. 1 yalm = 1 in-game metre.");
        ImGui.Spacing();

        var profile = this.ActiveProfile;
        var restore = false;

        var enabled = this.config.Enabled;
        if (ImGui.Checkbox("On", ref enabled))
        {
            this.config.Enabled = enabled;
            restore = true;
        }

        Tooltip("Off puts every nameplate back where the game put it; your heights are kept. Same as /npoffset toggle.");

        ImGui.Spacing();
        ImGui.TextDisabled("Height (yalms):");

        // Live preview while dragging: the next frame writes baseline + the new lift (PlateState.TryNext keeps the
        // baseline when it reads back its own value), so no save or restore per drag frame. Save once when the drag or
        // typed entry ends; if nothing is lifted any more, RestoreAll just drops the tracking.
        this.HeightSlider("You", profile.Offset, v => profile.Offset = v);
        Tooltip("Height of your own nameplate.");

        var mountedOn = profile.MountedEnabled;
        if (ImGui.Checkbox("Different height while mounted", ref mountedOn))
        {
            profile.MountedEnabled = mountedOn;
            AppConfig.Save(this.pluginInterface, "NameplateOffset", this.config);
        }

        Tooltip("Use a separate height for your own nameplate while you ride a mount.");

        if (profile.MountedEnabled)
        {
            ImGui.Indent();
            this.HeightSlider("You, mounted", profile.MountedOffset, v => profile.MountedOffset = v);
            Tooltip("Height of your own nameplate while mounted.");
            ImGui.Unindent();
        }

        this.HeightSlider("Other players##height", profile.PlayersOffset, v => profile.PlayersOffset = v);
        Tooltip("Height for every other player ticked under Apply to.");

        this.HeightSlider("NPCs##height", profile.NpcsOffset, v => profile.NpcsOffset = v);
        Tooltip("Height for NPCs, minions and objects when ticked under Apply to.");

        ImGui.Spacing();
        ImGui.TextDisabled("Apply to:");
        restore |= Toggle("My character", () => profile.IncludeSelf, v => profile.IncludeSelf = v, "Your own nameplate.");
        restore |= Toggle("Party", () => profile.IncludeParty, v => profile.IncludeParty = v, "Players in your party.");
        restore |= Toggle("Alliance", () => profile.IncludeAlliance, v => profile.IncludeAlliance = v, "Players in your alliance (other parties of an alliance raid).");
        restore |= Toggle("Friends", () => profile.IncludeFriends, v => profile.IncludeFriends = v, "Players on your friend list.");
        restore |= Toggle("Other players", () => profile.IncludeOtherPlayers, v => profile.IncludeOtherPlayers = v, "Every other player: not in your party or alliance and not a friend.");
        restore |= Toggle("NPCs / minions / objects", () => profile.IncludeOthers, v => profile.IncludeOthers = v, "Everything that is not a player.");

        if (profile.IncludeOthers)
        {
            ImGui.Indent();
            restore |= Toggle("Skip my minion", () => profile.ExcludeOwnMinion, v => profile.ExcludeOwnMinion = v, "Leave your own minion's nameplate where the game put it.");
            ImGui.Unindent();
        }

        ImGui.Spacing();
        var contentId = this.CurrentContentId;
        var hasPreset = contentId != 0 && this.config.Characters.ContainsKey(contentId);
        using (ImRaii.Disabled(contentId == 0))
        {
            if (ImGui.Checkbox("Separate settings for this character", ref hasPreset))
            {
                if (hasPreset)
                {
                    this.config.Characters[contentId] = this.config.Copy();
                }
                else
                {
                    this.config.Characters.Remove(contentId);
                }

                restore = true;
            }
        }

        Tooltip(contentId == 0
                    ? "Log in to give this character its own settings."
                    : "This character keeps its own heights and Apply to ticks; untick to go back to the shared settings.");

        if (restore)
        {
            this.Save(restore: true);
        }

        ImGui.Spacing();
        ImGui.TextDisabled("/npoffset <yalms> sets your height  |  /npoffset toggle  |  /npoffset 0 to reset");
    }

    /// <summary>A height slider with live preview; saves when the edit ends.</summary>
    private void HeightSlider(string label, float value, Action<float> set)
    {
        if (ImGui.SliderFloat(label, ref value, OffsetRules.Min, OffsetRules.Max, "%+.2f"))
        {
            set(OffsetRules.Sanitize(value));
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            this.Save(restore: HeightRules.IsIdle(this.ActiveProfile, this.config.Enabled));
        }
    }

    private static bool Toggle(string label, Func<bool> get, Action<bool> set, string tooltip)
    {
        var value = get();
        var changed = ImGui.Checkbox(label, ref value);
        if (changed)
        {
            set(value);
        }

        Tooltip(tooltip);
        return changed;
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(text);
        }
    }
}

/// <summary>Global settings (a <see cref="Profile"/>) plus the on/off switch and per-character presets.</summary>
public sealed class Configuration : Profile, IPluginConfiguration
{
    /// <summary>1 = single height and one "Other players" tick; 2 = groups and heights (HeightRules.Migrate).</summary>
    public int Version { get; set; } = 1;

    /// <summary>/npoffset toggle; off lifts nothing and keeps every height.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Version 1's "Other players" tick, read once by HeightRules.Migrate; no longer used after that.</summary>
    public bool IncludePlayers { get; set; }

    /// <summary>Per-character settings keyed by ContentId; a character without one uses the global settings.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public Dictionary<ulong, Profile> Characters { get; set; } = [];
}
