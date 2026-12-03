// Run: dotnet run --project tests/NameplateOffset.Tests  (exit code = number of failures)
using System;
using System.Collections.Generic;
using KosHome.Apps.NameplateOffset;

var fail = 0;
void Check(bool ok, string name)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    fail += ok ? 0 : 1;
}

bool Near(float a, float b) => MathF.Abs(a - b) < 1e-4f;

foreach (var s in new[] { "NaN", "Infinity", "-Infinity", "1e40", "abc", "" })
    Check(!OffsetRules.TryParse(s, out _), $"TryParse rejects '{s}'");
Check(OffsetRules.TryParse("0.35", out var a) && a == 0.35f, "TryParse accepts 0.35");
Check(OffsetRules.TryParse("9", out var b) && b == OffsetRules.Max, "TryParse clamps 9 to Max");

// N3: a decimal comma is a decimal separator; more than one separator is rejected, not guessed.
Check(OffsetRules.TryParse("0,35", out var comma) && comma == 0.35f, "TryParse accepts decimal comma 0,35");
Check(OffsetRules.TryParse("-0,5", out var negComma) && negComma == -0.5f, "TryParse accepts -0,5");
foreach (var s in new[] { "1,000.5", "0,3,5", "1.2.3" })
    Check(!OffsetRules.TryParse(s, out _), $"TryParse rejects '{s}' (more than one separator)");

Check(OffsetRules.Sanitize(float.NaN) == 0f && OffsetRules.Sanitize(float.NegativeInfinity) == 0f, "Sanitize NaN/Inf -> 0");
Check(OffsetRules.Sanitize(10f) == OffsetRules.Max && OffsetRules.Sanitize(-9f) == OffsetRules.Min, "Sanitize clamps");
Check(OffsetRules.Sanitize(0.5f) == 0.5f, "Sanitize keeps in-range value");

// Lift = offset / scale, refused for a zero/garbage scale.
Check(OffsetRules.TryLift(0.35f, 0.5f, out var lift) && Near(lift, 0.7f), "TryLift divides by scale");
foreach (var sc in new[] { 0f, 0.005f, -1f, float.NaN, float.PositiveInfinity })
    Check(!OffsetRules.TryLift(0.35f, sc, out _), $"TryLift refuses scale {sc}");

// A value seen for the first time is adopted at once; NaN before adoption means "leave alone".
var fresh = new OffsetRules.PlateState();
Check(fresh.TryNext(0.5f, 0.35f, out var w0) && fresh.BaselineY == 0.5f && Near(w0, 0.85f), "fresh state adopts first finite value and writes baseline + lift");
Check(!new OffsetRules.PlateState().TryNext(float.NaN, 0.35f, out _), "fresh state skips NaN");
Check(!new OffsetRules.PlateState().TryNext(float.PositiveInfinity, 0.35f, out _), "fresh state skips Infinity");

// Our own written value (float rounding aside) is never mistaken for a game change.
var own = new OffsetRules.PlateState { BaselineY = 1f, WrittenY = 1.35f, Adopted = true };
own.TryNext(1.35f, 0.35f, out _);
Check(own.BaselineY == 1f, "reading back our own value keeps the baseline");

// Garbage after adoption keeps the baseline instead of poisoning the plate.
var garbage = new OffsetRules.PlateState { BaselineY = 1f, WrittenY = 1.35f, Adopted = true };
Check(garbage.TryNext(float.NaN, 0.35f, out var wg) && garbage.BaselineY == 1f && Near(wg, 1.35f), "tracked state keeps baseline on NaN");

// An object first seen with NaN is adopted as soon as a finite value shows up.
var late = new OffsetRules.PlateState();
late.TryNext(float.NaN, 0.35f, out _);
Check(late.TryNext(0.8f, 0.35f, out _) && late.BaselineY == 0.8f, "first finite value after NaN is adopted at once");

// A changed lift (slider drag) on a plate we own keeps the baseline and writes the new lift.
var drag = new OffsetRules.PlateState { BaselineY = 1f, WrittenY = 1.35f, Adopted = true };
Check(drag.TryNext(1.35f, 0.5f, out var wd) && drag.BaselineY == 1f && Near(wd, 1.5f), "new lift on an owned plate keeps the baseline");

// N1: the frame loop. "field" is the game's memory; Frame() is what Plugin.UpdatePlates does each frame.
{
    var field = 1f;
    var st = new OffsetRules.PlateState();
    var writes = 0;
    void Frame()
    {
        if (st.TryNext(field, 0.35f, out var w))
        {
            if (field != w) writes++;
            field = w;
        }
    }

    Frame();
    Check(Near(field, 1.35f) && st.BaselineY == 1f, "loop: first frame adopts 1.0 and writes 1.35");
    for (var i = 0; i < 60; i++) Frame();
    Check(Near(field, 1.35f) && st.BaselineY == 1f && writes == 1, $"loop: reading back our own value is stable (writes that changed the field: {writes})");

    field = 2.5f; // the game writes once (a model setup), then never again
    Frame();
    Check(st.BaselineY == 2.5f && Near(field, 2.85f), $"loop: a one-shot game write is adopted the same frame (field {field})");
    for (var i = 0; i < 120; i++) Frame();
    Check(st.BaselineY == 2.5f && Near(field, 2.85f), $"loop: 120 frames later the plate is still game value + lift (field {field})");

    field = 0.9f; // a second game write (e.g. the model set up again)
    Frame();
    Check(st.BaselineY == 0.9f && Near(field, 1.25f), "loop: a later game write is re-adopted");

    // Even if the client did rewrite its own value every frame, the plate stays at that value + lift.
    for (var i = 0; i < 30; i++)
    {
        field = 0.9f;
        Frame();
    }

    Check(st.BaselineY == 0.9f && Near(field, 1.25f), "loop: a per-frame game rewrite of the same value keeps game value + lift");
}

// N2: an address reused by another object gets a fresh entry, which adopts the new object's own value.
{
    var tracked = new Dictionary<nint, OffsetRules.PlateState>();
    var first = OffsetRules.Track(tracked, 0x1000, 11);
    first.TryNext(1f, 0.35f, out _);
    Check(ReferenceEquals(OffsetRules.Track(tracked, 0x1000, 11), first), "Track keeps the entry for the same object");
    var reused = OffsetRules.Track(tracked, 0x1000, 22);
    Check(!ReferenceEquals(reused, first) && !reused.Adopted && reused.ObjectId == 22, "Track starts a fresh entry when the id at an address changes");
    // The new object's value equals our old written value by chance: still adopted as its own baseline.
    reused.TryNext(1.35f, 0.35f, out var wr);
    Check(reused.BaselineY == 1.35f && Near(wr, 1.7f), "reused address: new object adopts its own value, not the old baseline");
}

// N2: restore only the same object, still live, still holding our value.
{
    var e = new OffsetRules.PlateState { ObjectId = 7, BaselineY = 1f, WrittenY = 1.35f, Adopted = true };
    Check(OffsetRules.TryRestore(e, true, 7, 1.35f, out var rv) && rv == 1f, "restore puts the baseline back on the same object");
    Check(!OffsetRules.TryRestore(e, true, 8, 1.35f, out _), "restore skips an address now holding another object");
    Check(!OffsetRules.TryRestore(e, false, 7, 1.35f, out _), "restore skips an address the table no longer lists");
    Check(!OffsetRules.TryRestore(e, true, 7, 2.5f, out _), "restore leaves a value the game has written since");
    Check(!OffsetRules.TryRestore(new OffsetRules.PlateState { ObjectId = 7 }, true, 7, 0f, out _), "restore skips a never-adopted entry");
}

// ---- Features: who gets lifted and how high (HeightRules) ----
Target Me(bool mounted = false) => new(true, true, false, false, false, false);
Target Pc(bool party = false, bool alliance = false, bool friend = false) => new(false, true, party, alliance, friend, false);
Target Npc(bool ownMinion = false) => new(false, false, false, false, false, ownMinion);

// F1/F2/F3 migration: an old (version 1) config behaves exactly as before.
{
    var old = new Profile { Offset = 1.2f, IncludeSelf = true, IncludeOthers = true };
    var v = HeightRules.Migrate(old, 1, legacyIncludePlayers: true);
    Check(v == HeightRules.CurrentVersion, "migrate: version 1 becomes the current version");
    Check(old.IncludeParty && old.IncludeAlliance && old.IncludeFriends && old.IncludeOtherPlayers, "migrate: old 'Other players' ticks every player group");
    Check(old.PlayersOffset == 1.2f && old.NpcsOffset == 1.2f && old.MountedOffset == 1.2f, "migrate: every height starts at the old single height");
    Check(!old.MountedEnabled && !old.ExcludeOwnMinion && old.IncludeOthers && old.IncludeSelf, "migrate: mounted height and minion skip stay off; self/NPC ticks kept");

    var off = new Profile { Offset = 0.5f };
    HeightRules.Migrate(off, 1, legacyIncludePlayers: false);
    Check(!off.IncludeParty && !off.IncludeAlliance && !off.IncludeFriends && !off.IncludeOtherPlayers, "migrate: old 'Other players' off leaves every player group off");

    var done = new Profile { Offset = 0.5f, PlayersOffset = 2f };
    Check(HeightRules.Migrate(done, 2, legacyIncludePlayers: true) == 2 && done.PlayersOffset == 2f && !done.IncludeParty, "migrate: a current-version config is left alone");

    // Old config: same object gets the same height before and after.
    var legacy = new Profile { Offset = 0.8f, IncludeSelf = true, IncludeOthers = true };
    HeightRules.Migrate(legacy, 1, legacyIncludePlayers: true);
    var same = true;
    foreach (var t in new[] { Me(), Pc(), Pc(party: true), Pc(alliance: true), Pc(friend: true), Npc(), Npc(ownMinion: true) })
        same &= HeightRules.TryHeight(legacy, true, t, false, out var h) && h == 0.8f;
    Check(same, "migrate: every kind of object gets the old height (self, players, NPCs, own minion)");
}

// Sanitize: hand-edited NaN / out-of-range heights.
{
    var bad = new Profile { Offset = float.NaN, PlayersOffset = 99f, NpcsOffset = float.NegativeInfinity, MountedOffset = -9f };
    HeightRules.Sanitize(bad);
    Check(bad.Offset == 0f && bad.PlayersOffset == OffsetRules.Max && bad.NpcsOffset == 0f && bad.MountedOffset == OffsetRules.Min, "sanitize: every height is finite and clamped");
}

// F1: Apply to.
{
    var p = new Profile { IncludeSelf = false, IncludeParty = true };
    Check(HeightRules.TryHeight(p, true, Pc(party: true), false, out _), "apply: party member lifted when Party is ticked");
    Check(!HeightRules.TryHeight(p, true, Pc(), false, out _), "apply: stranger not lifted when only Party is ticked");
    Check(!HeightRules.TryHeight(p, true, Pc(alliance: true), false, out _), "apply: alliance member not lifted when only Party is ticked");
    Check(!HeightRules.TryHeight(p, true, Me(), false, out _), "apply: you are not lifted with 'You' off");
    Check(!HeightRules.TryHeight(p, true, Npc(), false, out _), "apply: NPC not lifted with NPCs off");

    var al = new Profile { IncludeAlliance = true };
    Check(HeightRules.TryHeight(al, true, Pc(alliance: true), false, out _) && !HeightRules.TryHeight(al, true, Pc(party: true), false, out _), "apply: Alliance alone lifts alliance members only");

    var f = new Profile { IncludeFriends = true };
    Check(HeightRules.TryHeight(f, true, Pc(friend: true), false, out _), "apply: friend lifted when Friends ticked");
    Check(HeightRules.TryHeight(f, true, Pc(party: true, friend: true), false, out _), "apply: a friend in your party is lifted by Friends alone");

    var o = new Profile { IncludeOtherPlayers = true };
    Check(HeightRules.TryHeight(o, true, Pc(), false, out _), "apply: Other players lifts a stranger");
    Check(!HeightRules.TryHeight(o, true, Pc(party: true), false, out _) && !HeightRules.TryHeight(o, true, Pc(friend: true), false, out _), "apply: Other players alone skips party members and friends");

    var n = new Profile { IncludeSelf = false, IncludeOthers = true };
    Check(HeightRules.TryHeight(n, true, Npc(), false, out _) && !HeightRules.TryHeight(n, true, Pc(), false, out _), "apply: NPCs alone lifts NPCs, not players");
}

// F2: separate heights.
{
    var p = new Profile { Offset = 0.5f, PlayersOffset = 1f, NpcsOffset = -0.5f, IncludeSelf = true, IncludeParty = true, IncludeOtherPlayers = true, IncludeOthers = true };
    Check(HeightRules.TryHeight(p, true, Me(), false, out var hs) && hs == 0.5f, "heights: you get your height");
    Check(HeightRules.TryHeight(p, true, Pc(party: true), false, out var hp) && hp == 1f, "heights: party member gets the players' height");
    Check(HeightRules.TryHeight(p, true, Pc(), false, out var ho) && ho == 1f, "heights: stranger gets the players' height");
    Check(HeightRules.TryHeight(p, true, Npc(), false, out var hn) && hn == -0.5f, "heights: NPC gets the NPC height");
    var d = new Profile();
    Check(d.Offset == d.PlayersOffset && d.PlayersOffset == d.NpcsOffset && d.NpcsOffset == d.MountedOffset, "heights: a new install starts with every height equal");
}

// F3: mounted height.
{
    var p = new Profile { Offset = 0.5f, MountedOffset = 1.5f, PlayersOffset = 0.2f, IncludeOtherPlayers = true };
    Check(HeightRules.TryHeight(p, true, Me(), true, out var h1) && h1 == 0.5f, "mounted: off by default, mounted you keep your normal height");
    p.MountedEnabled = true;
    Check(HeightRules.TryHeight(p, true, Me(), true, out var h2) && h2 == 1.5f, "mounted: when on, mounted you get the mounted height");
    Check(HeightRules.TryHeight(p, true, Me(), false, out var h3) && h3 == 0.5f, "mounted: when on, unmounted you get the normal height");
    Check(HeightRules.TryHeight(p, true, Pc(), true, out var h4) && h4 == 0.2f, "mounted: other players never get your mounted height");
}

// F4: per-character presets.
{
    var global = new Profile { Offset = 0.35f };
    var mine = new Profile { Offset = 2f };
    var chars = new Dictionary<ulong, Profile> { [0xABCUL] = mine };
    Check(ReferenceEquals(HeightRules.Active(global, chars, 0xABCUL), mine), "presets: a character with a preset uses it");
    Check(ReferenceEquals(HeightRules.Active(global, chars, 0xDEFUL), global), "presets: a character without one falls back to the global settings");
    Check(ReferenceEquals(HeightRules.Active(global, chars, 0UL), global), "presets: logged out (ContentId 0) uses the global settings");
    chars[0UL] = new Profile { Offset = 3f };
    Check(ReferenceEquals(HeightRules.Active(global, chars, 0UL), global), "presets: a stray preset under ContentId 0 is never used while logged out");
    var copy = global.Copy();
    copy.Offset = 1f;
    copy.IncludeParty = true;
    Check(!ReferenceEquals(copy, global) && global.Offset == 0.35f && !global.IncludeParty, "presets: a new preset is a copy, editing it leaves the global settings alone");
    var full = new Profile { Offset = 1f, PlayersOffset = 2f, NpcsOffset = 3f, MountedEnabled = true, MountedOffset = -1f, IncludeSelf = false, IncludeParty = true, IncludeAlliance = true, IncludeFriends = true, IncludeOtherPlayers = true, IncludeOthers = true, ExcludeOwnMinion = true }.Copy();
    Check(full.Offset == 1f && full.PlayersOffset == 2f && full.NpcsOffset == 3f && full.MountedEnabled && full.MountedOffset == -1f && !full.IncludeSelf
          && full.IncludeParty && full.IncludeAlliance && full.IncludeFriends && full.IncludeOtherPlayers && full.IncludeOthers && full.ExcludeOwnMinion,
          "presets: Copy carries every setting");
}

// F5: on/off.
{
    var p = new Profile { IncludeSelf = true, IncludeOtherPlayers = true, IncludeOthers = true, Offset = 1f };
    Check(!HeightRules.TryHeight(p, false, Me(), false, out _) && !HeightRules.TryHeight(p, false, Pc(), false, out _) && !HeightRules.TryHeight(p, false, Npc(), false, out _), "toggle: off lifts nothing");
    Check(p.Offset == 1f && HeightRules.TryHeight(p, true, Me(), false, out var h) && h == 1f, "toggle: back on uses the remembered height");
    Check(HeightRules.IsIdle(p, false), "toggle: off is idle");
    Check(HeightRules.ParseCommand("toggle", out _) == HeightRules.Command.Toggle && HeightRules.ParseCommand(" TOGGLE ", out _) == HeightRules.Command.Toggle, "command: 'toggle' (any case) toggles");
    Check(HeightRules.ParseCommand("", out _) == HeightRules.Command.Window, "command: no argument opens the window");
    Check(HeightRules.ParseCommand("0,35", out var cv) == HeightRules.Command.SetHeight && cv == 0.35f, "command: a number sets the height");
    Check(HeightRules.ParseCommand("toggl", out _) == HeightRules.Command.Invalid && HeightRules.ParseCommand("NaN", out _) == HeightRules.Command.Invalid, "command: anything else is rejected");
}

// F6: your own minion.
{
    var p = new Profile { IncludeSelf = false, IncludeOthers = true };
    Check(HeightRules.TryHeight(p, true, Npc(ownMinion: true), false, out _), "minion: off by default, your minion is lifted like other NPCs");
    p.ExcludeOwnMinion = true;
    Check(!HeightRules.TryHeight(p, true, Npc(ownMinion: true), false, out _), "minion: when on, your own minion is skipped");
    Check(HeightRules.TryHeight(p, true, Npc(), false, out _), "minion: when on, other NPCs and minions are still lifted");
}

// Plugin fast paths.
{
    Check(HeightRules.OnlySelf(new Profile()), "fast path: default (you only) walks no table");
    Check(!HeightRules.OnlySelf(new Profile { IncludeFriends = true }) && !HeightRules.OnlySelf(new Profile { IncludeOthers = true }), "fast path: any other group needs the table walk");
    Check(!HeightRules.IsIdle(new Profile(), true), "idle: default is not idle");
    Check(HeightRules.IsIdle(new Profile { Offset = 0f }, true), "idle: you only at height 0 is idle");
    Check(!HeightRules.IsIdle(new Profile { Offset = 0f, MountedEnabled = true, MountedOffset = 1f }, true), "idle: a mounted height is not idle");
    Check(!HeightRules.IsIdle(new Profile { Offset = 0f, IncludeOthers = true, NpcsOffset = 0.5f }, true), "idle: an NPC height is not idle");
    Check(HeightRules.IsIdle(new Profile { IncludeSelf = false, PlayersOffset = 1f }, true), "idle: nothing ticked is idle");
}

// An object that stops applying (left the party, group unticked) is released: tracking dropped, plate put back.
{
    var tracked = new Dictionary<nint, OffsetRules.PlateState>();
    var e = OffsetRules.Track(tracked, 0x2000, 5);
    e.TryNext(1f, 0.35f, out var written);
    Check(OffsetRules.TryRelease(tracked, 0x2000, 5, written, out var back) && back == 1f && !tracked.ContainsKey(0x2000), "release: a lifted plate that stops applying goes back to its baseline and is no longer tracked");
    OffsetRules.Track(tracked, 0x2000, 5).TryNext(1f, 0.35f, out _);
    Check(!OffsetRules.TryRelease(tracked, 0x2000, 5, 2.5f, out _) && !tracked.ContainsKey(0x2000), "release: a value the game wrote since is left alone (tracking still dropped)");
    OffsetRules.Track(tracked, 0x2000, 5).TryNext(1f, 0.35f, out var w2);
    Check(!OffsetRules.TryRelease(tracked, 0x2000, 6, w2, out _), "release: another object at the address is left alone");
    Check(!OffsetRules.TryRelease(tracked, 0x3000, 5, 1f, out _), "release: an untracked object is left alone");
}

// ---- Second review: NPO-1 replies say when your own plate will not move; NPO-2 unticking a preset needs Ctrl ----
{
    var p = new Profile { IncludeSelf = true, Offset = 1.2f };
    Check(HeightRules.SetHeightReply(p, true, false, 1.2f) == "Your nameplate height set to +1.20 yalms.", "NPO-1 set: plain reply unchanged when it takes effect");
    Check(HeightRules.SetHeightReply(p, true, false, 0f) == "Your nameplate height reset (0 yalms).", "NPO-1 set: reset reply unchanged");

    var unticked = new Profile { IncludeSelf = false, Offset = 1.2f };
    var r1 = HeightRules.SetHeightReply(unticked, true, false, 1.2f);
    Check(r1.Contains("'My character' is unticked") && r1.Contains("does not move"), "NPO-1 set: says 'My character' is unticked, so your plate does not move");

    var mountedOn = new Profile { IncludeSelf = true, Offset = 1.2f, MountedEnabled = true, MountedOffset = 0.5f };
    var r2 = HeightRules.SetHeightReply(mountedOn, true, true, 1.2f);
    Check(r2.Contains("mounted height (+0.50 yalms)") && r2.Contains("until you dismount"), "NPO-1 set: mounted with a mounted height says that one is used until you dismount");
    Check(!HeightRules.SetHeightReply(mountedOn, true, false, 1.2f).Contains("mounted"), "NPO-1 set: not mounted, no mounted note");
    Check(!HeightRules.SetHeightReply(p, true, true, 1.2f).Contains("mounted"), "NPO-1 set: mounted but no separate mounted height, no mounted note");

    var off = HeightRules.SetHeightReply(unticked, false, false, 1.2f);
    Check(off.Contains("Nameplate Offset is off") && off.Contains("'My character' is unticked"), "NPO-1 set: off and unticked both said");

    Check(HeightRules.ToggleReply(p, true, false) == "Nameplate Offset on (your height +1.20 yalms).", "NPO-1 toggle: plain on reply unchanged");
    var t1 = HeightRules.ToggleReply(unticked, true, false);
    Check(t1.Contains("'My character' is unticked") && !t1.Contains("+1.20"), "NPO-1 toggle: unticked says your plate is not lifted, no height claimed");
    Check(HeightRules.ToggleReply(mountedOn, true, true).Contains("+0.50"), "NPO-1 toggle: mounted shows the mounted height in use");
    Check(HeightRules.ToggleReply(p, false, false).StartsWith("Nameplate Offset off;"), "NPO-1 toggle: off reply unchanged");

    Check(HeightRules.PresetClick(hadPreset: false, ctrl: false) == PresetChange.Create, "NPO-2: ticking creates the preset with a plain click");
    Check(HeightRules.PresetClick(hadPreset: true, ctrl: false) == PresetChange.None, "NPO-2: a plain click does not delete the preset");
    Check(HeightRules.PresetClick(hadPreset: true, ctrl: true) == PresetChange.Delete, "NPO-2: Ctrl+click unticks and deletes the preset");
    Check(HeightRules.PresetTooltip(true).Contains("Ctrl+click") && HeightRules.PresetTooltip(true).Contains("deletes"), "NPO-2: tooltip says Ctrl+click unticks and deletes this character's settings");
}

Console.WriteLine(fail == 0 ? "ALL PASS" : $"{fail} FAILED");
return fail;
