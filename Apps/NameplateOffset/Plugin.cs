using System;
using System.Collections.Generic;
using System.Globalization;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using FFXIVClientStructs.FFXIV.Client.Game.Object;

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
        IChatGui chatGui)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
        this.objectTable = objectTable;
        this.framework = framework;
        this.commandManager = commandManager;
        this.chatGui = chatGui;

        this.config = AppConfig.Load<Configuration>(pluginInterface, "NameplateOffset");

        // A hand-edited config can hold NaN/Infinity or an out-of-range value.
        this.config.Offset = OffsetRules.Sanitize(this.config.Offset);

        this.window = new ActionWindow("Nameplate Offset###NameplateOffset", this.DrawConfigWindow);
        this.framework.Update += this.OnFrameworkUpdate;

        this.commandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open the nameplate height window, or: /npoffset <yalms>  e.g. /npoffset 0.35",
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
        var trimmed = args.Trim();
        if (trimmed.Length == 0)
        {
            this.window.Toggle();
            return;
        }

        if (!OffsetRules.TryParse(trimmed, out var value))
        {
            this.log.Warning("Could not parse '{0}' as a number of yalms.", trimmed);
            this.chatGui.Print($"Could not read '{trimmed}' as a height in yalms. Example: /npoffset 0.35 (or 0,35); /npoffset 0 resets.", "Nameplate Offset");
            return;
        }

        this.config.Offset = value;
        AppConfig.Save(this.pluginInterface, "NameplateOffset", this.config);
        this.RestoreAll();

        // Local echo only (IChatGui.Print never leaves the client). The value shown is after clamping.
        this.chatGui.Print(
            value == 0f
                ? "Nameplate height reset (0 yalms)."
                : $"Nameplate height set to {value.ToString("+0.00;-0.00", CultureInfo.InvariantCulture)} yalms.",
            "Nameplate Offset");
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
        var delta = this.config.Offset;

        // A saved config change runs RestoreAll, so nothing is tracked at zero except mid-drag of the Height slider,
        // where a lift of 0 puts the tracked plates on their baselines until the drag ends.
        if (delta == 0f && this.tracked.Count == 0)
        {
            return;
        }

        this.live.Clear();

        if (!this.config.IncludePlayers && !this.config.IncludeOthers)
        {
            // "My character only": the local player is the only object that can apply; skip the table walk.
            var local = this.objectTable.LocalPlayer;
            if (this.config.IncludeSelf && local is not null && local.Address != 0)
            {
                this.live[local.Address] = local.GameObjectId;
                this.Apply(local.Address, local.GameObjectId, delta);
            }
        }
        else
        {
            var localAddress = this.objectTable.LocalPlayer?.Address ?? 0;
            foreach (var obj in this.objectTable)
            {
                if (obj is null || obj.Address == 0)
                {
                    continue;
                }

                this.live[obj.Address] = obj.GameObjectId;

                if (this.Applies(obj, obj.Address == localAddress))
                {
                    this.Apply(obj.Address, obj.GameObjectId, delta);
                }
            }
        }

        // Drop bookkeeping for objects that left the scene or no longer apply (Remove during enumeration is allowed
        // since .NET Core 3). Every Apply-to change runs RestoreAll first, so nothing dropped here still carries our lift
        // on an object that is still listed.
        foreach (var address in this.tracked.Keys)
        {
            if (!this.live.ContainsKey(address))
            {
                this.tracked.Remove(address);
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

    private bool Applies(IGameObject obj, bool isLocal)
    {
        if (isLocal)
        {
            return this.config.IncludeSelf;
        }

        return obj switch
        {
            IPlayerCharacter => this.config.IncludePlayers,
            _ => this.config.IncludeOthers,
        };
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

        var changed = false;

        var offset = this.config.Offset;
        if (ImGui.SliderFloat("Height (yalms)", ref offset, OffsetRules.Min, OffsetRules.Max, "%+.2f"))
        {
            // Live preview while dragging: the next frame writes baseline + the new lift (PlateState.TryNext keeps the
            // baseline when it reads back its own value), so no save or restore per drag frame.
            this.config.Offset = OffsetRules.Sanitize(offset);
        }

        // Save once, when the drag or typed entry ends. At 0 the plates already sit on their baselines (lift 0), and
        // RestoreAll then just drops the tracking; any other height carries on from the same baselines.
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            AppConfig.Save(this.pluginInterface, "NameplateOffset", this.config);
            if (this.config.Offset == 0f)
            {
                this.RestoreAll();
            }
        }

        ImGui.Spacing();

        ImGui.TextDisabled("Apply to:");
        var includeSelf = this.config.IncludeSelf;
        if (ImGui.Checkbox("My character", ref includeSelf))
        {
            this.config.IncludeSelf = includeSelf;
            changed = true;
        }

        var includePlayers = this.config.IncludePlayers;
        if (ImGui.Checkbox("Other players", ref includePlayers))
        {
            this.config.IncludePlayers = includePlayers;
            changed = true;
        }

        var includeOthers = this.config.IncludeOthers;
        if (ImGui.Checkbox("NPCs / minions / objects", ref includeOthers))
        {
            this.config.IncludeOthers = includeOthers;
            changed = true;
        }

        if (changed)
        {
            AppConfig.Save(this.pluginInterface, "NameplateOffset", this.config);
            this.RestoreAll();
        }

        ImGui.Spacing();
        ImGui.TextDisabled("/npoffset <yalms>  |  /npoffset 0 to reset");
    }
}

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>How far up to lift the plate, in yalms.</summary>
    public float Offset { get; set; } = 0.35f;

    public bool IncludeSelf { get; set; } = true;

    public bool IncludePlayers { get; set; }

    public bool IncludeOthers { get; set; }
}
