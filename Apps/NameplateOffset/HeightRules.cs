using System;
using System.Collections.Generic;

namespace KosHome.Apps.NameplateOffset;

/// <summary>
///     One set of "who gets lifted, and how high". The global settings are one (Configuration inherits it); each
///     character preset is another. Free of game types so tests/NameplateOffset.Tests can link this file.
/// </summary>
public class Profile
{
    /// <summary>Your character's height, in yalms. Kept under its old name so existing settings load unchanged.</summary>
    public float Offset { get; set; } = 0.35f;

    /// <summary>Height for other players (party, alliance, friends, everyone else).</summary>
    public float PlayersOffset { get; set; } = 0.35f;

    /// <summary>Height for NPCs, minions and other non-player objects.</summary>
    public float NpcsOffset { get; set; } = 0.35f;

    /// <summary>When on, your character uses <see cref="MountedOffset"/> while mounted.</summary>
    public bool MountedEnabled { get; set; }

    public float MountedOffset { get; set; } = 0.35f;

    public bool IncludeSelf { get; set; } = true;

    public bool IncludeParty { get; set; }

    public bool IncludeAlliance { get; set; }

    public bool IncludeFriends { get; set; }

    /// <summary>Players who are not in your party or alliance and not on your friend list.</summary>
    public bool IncludeOtherPlayers { get; set; }

    /// <summary>NPCs, minions and other non-player objects. Kept under its old name.</summary>
    public bool IncludeOthers { get; set; }

    /// <summary>When on, your own minion is left alone even with NPCs ticked.</summary>
    public bool ExcludeOwnMinion { get; set; }

    /// <summary>A separate copy of every setting (a new character preset starts from the global settings).</summary>
    public Profile Copy() => new()
    {
        Offset = this.Offset,
        PlayersOffset = this.PlayersOffset,
        NpcsOffset = this.NpcsOffset,
        MountedEnabled = this.MountedEnabled,
        MountedOffset = this.MountedOffset,
        IncludeSelf = this.IncludeSelf,
        IncludeParty = this.IncludeParty,
        IncludeAlliance = this.IncludeAlliance,
        IncludeFriends = this.IncludeFriends,
        IncludeOtherPlayers = this.IncludeOtherPlayers,
        IncludeOthers = this.IncludeOthers,
        ExcludeOwnMinion = this.ExcludeOwnMinion,
    };
}

/// <summary>What the plugin knows about one object this frame, read through Dalamud before asking HeightRules.</summary>
internal readonly record struct Target(
    bool IsLocal,
    bool IsPlayer,
    bool InParty,
    bool InAlliance,
    bool IsFriend,
    bool IsOwnMinion);

/// <summary>Every "which height applies to this object" decision, in one pure place.</summary>
internal static class HeightRules
{
    /// <summary>Version 2 split "Other players" into four groups and the one height into three (plus mounted).</summary>
    public const int CurrentVersion = 2;

    public enum Command
    {
        Window,
        Toggle,
        SetHeight,
        Invalid,
    }

    /// <summary>
    ///     Brings a saved profile up to <see cref="CurrentVersion"/> so it behaves exactly as before: the old
    ///     "Other players" tick becomes every player group, and every height starts at the old single height.
    /// </summary>
    public static int Migrate(Profile profile, int version, bool legacyIncludePlayers)
    {
        if (version >= CurrentVersion)
        {
            return version;
        }

        profile.IncludeParty = legacyIncludePlayers;
        profile.IncludeAlliance = legacyIncludePlayers;
        profile.IncludeFriends = legacyIncludePlayers;
        profile.IncludeOtherPlayers = legacyIncludePlayers;
        profile.PlayersOffset = profile.Offset;
        profile.NpcsOffset = profile.Offset;
        profile.MountedOffset = profile.Offset;
        return CurrentVersion;
    }

    /// <summary>A hand-edited file can hold NaN/Infinity or out-of-range heights.</summary>
    public static void Sanitize(Profile profile)
    {
        profile.Offset = OffsetRules.Sanitize(profile.Offset);
        profile.PlayersOffset = OffsetRules.Sanitize(profile.PlayersOffset);
        profile.NpcsOffset = OffsetRules.Sanitize(profile.NpcsOffset);
        profile.MountedOffset = OffsetRules.Sanitize(profile.MountedOffset);
    }

    /// <summary>The logged-in character's preset if it has one; otherwise (or logged out, id 0) the global settings.</summary>
    public static Profile Active(Profile global, IReadOnlyDictionary<ulong, Profile> characters, ulong contentId) =>
        contentId != 0 && characters.TryGetValue(contentId, out var mine) && mine is not null ? mine : global;

    /// <summary>
    ///     Whether <paramref name="target"/> is lifted this frame, and by how many yalms. A player is lifted when any
    ///     ticked group holds them ("Other players" means none of party, alliance or friends).
    /// </summary>
    public static bool TryHeight(Profile profile, bool enabled, in Target target, bool mounted, out float height)
    {
        height = 0f;
        if (!enabled)
        {
            return false;
        }

        if (target.IsLocal)
        {
            if (!profile.IncludeSelf)
            {
                return false;
            }

            height = mounted && profile.MountedEnabled ? profile.MountedOffset : profile.Offset;
            return true;
        }

        if (target.IsPlayer)
        {
            var stranger = !target.InParty && !target.InAlliance && !target.IsFriend;
            var applies = (target.InParty && profile.IncludeParty)
                          || (target.InAlliance && profile.IncludeAlliance)
                          || (target.IsFriend && profile.IncludeFriends)
                          || (stranger && profile.IncludeOtherPlayers);
            if (!applies)
            {
                return false;
            }

            height = profile.PlayersOffset;
            return true;
        }

        if (!profile.IncludeOthers || (target.IsOwnMinion && profile.ExcludeOwnMinion))
        {
            return false;
        }

        height = profile.NpcsOffset;
        return true;
    }

    /// <summary>True when only your own character can be lifted, so the object table need not be walked.</summary>
    public static bool OnlySelf(Profile profile) =>
        !profile.IncludeParty && !profile.IncludeAlliance && !profile.IncludeFriends && !profile.IncludeOtherPlayers
        && !profile.IncludeOthers;

    /// <summary>True when nothing would be lifted by a non-zero amount (switched off, nothing ticked, or every ticked height is 0).</summary>
    public static bool IsIdle(Profile profile, bool enabled)
    {
        if (!enabled)
        {
            return true;
        }

        var self = profile.IncludeSelf && (profile.Offset != 0f || (profile.MountedEnabled && profile.MountedOffset != 0f));
        var players = (profile.IncludeParty || profile.IncludeAlliance || profile.IncludeFriends || profile.IncludeOtherPlayers)
                      && profile.PlayersOffset != 0f;
        var npcs = profile.IncludeOthers && profile.NpcsOffset != 0f;
        return !self && !players && !npcs;
    }

    /// <summary>/npoffset arguments: none opens the window, "toggle" switches on/off, a number sets your height.</summary>
    public static Command ParseCommand(string args, out float value)
    {
        value = 0f;
        var trimmed = args.Trim();
        if (trimmed.Length == 0)
        {
            return Command.Window;
        }

        if (string.Equals(trimmed, "toggle", StringComparison.OrdinalIgnoreCase))
        {
            return Command.Toggle;
        }

        return OffsetRules.TryParse(trimmed, out value) ? Command.SetHeight : Command.Invalid;
    }
}
