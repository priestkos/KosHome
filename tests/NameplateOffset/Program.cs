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

Console.WriteLine(fail == 0 ? "ALL PASS" : $"{fail} FAILED");
return fail;
