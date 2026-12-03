using System;
using System.Collections.Generic;
using System.Globalization;

namespace KosHome.Apps.NameplateOffset;

/// <summary>Pure offset/baseline rules, kept free of game types so tests/NameplateOffset.Tests can link this file.</summary>
internal static class OffsetRules
{
    public const float Min = -1.5f;
    public const float Max = 3f;

    /// <summary>Below this the game's Scale is treated as unusable (the lift is divided by it).</summary>
    public const float MinScale = 0.01f;

    /// <summary>
    ///     How close a read-back value must be to what we last wrote to count as our own write. The field is a float we
    ///     wrote ourselves, so it reads back exactly; the tolerance only absorbs rounding.
    /// </summary>
    public const float Epsilon = 0.0001f;

    /// <summary>Clamps a finite offset into range; NaN/Infinity becomes 0.</summary>
    public static float Sanitize(float offset) => float.IsFinite(offset) ? Math.Clamp(offset, Min, Max) : 0f;

    /// <summary>
    ///     Parses a user-typed offset in yalms; rejects non-numbers and NaN/Infinity. A comma is accepted as the decimal
    ///     separator ("0,35"); text with more than one separator ("1,000.5", "0,3,5") is rejected rather than guessed.
    /// </summary>
    public static bool TryParse(string text, out float offset)
    {
        offset = 0f;
        var separators = 0;
        foreach (var c in text)
        {
            if (c is '.' or ',')
            {
                separators++;
            }
        }

        if (separators > 1)
        {
            return false;
        }

        var ok = float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                 && float.IsFinite(value);
        offset = ok ? Math.Clamp(value, Min, Max) : 0f;
        return ok;
    }

    /// <summary>
    ///     The amount to add to NameplateOffsetScaleMultiplier for an offset in yalms: the game multiplies that field by
    ///     Scale, so the lift is offset / scale. False for a zero/garbage scale, which would turn it into NaN or a launch.
    /// </summary>
    public static bool TryLift(float offset, float scale, out float lift)
    {
        lift = 0f;
        if (!float.IsFinite(scale) || !(scale > MinScale) || !float.IsFinite(offset))
        {
            return false;
        }

        lift = offset / scale;
        return float.IsFinite(lift);
    }

    /// <summary>
    ///     Returns the tracking entry for the object now at <paramref name="address"/>. An address the client has reused
    ///     for a different object (another id) gets a fresh entry, so the new object adopts its own baseline instead of
    ///     inheriting the old one.
    /// </summary>
    public static PlateState Track(Dictionary<nint, PlateState> tracked, nint address, ulong objectId)
    {
        if (tracked.TryGetValue(address, out var entry) && entry.ObjectId == objectId)
        {
            return entry;
        }

        entry = new PlateState { ObjectId = objectId };
        tracked[address] = entry;
        return entry;
    }

    /// <summary>
    ///     Decides whether a tracked plate is put back to its baseline when the lift is removed, and to what. Only when
    ///     we wrote it (adopted), the object table still lists the address, it is still the same object (same id), and
    ///     the field still holds our value; anything else now belongs to the game and is left alone.
    /// </summary>
    public static bool TryRestore(PlateState entry, bool isLive, ulong liveObjectId, float current, out float value)
    {
        value = entry.BaselineY;
        return entry.Adopted
               && isLive
               && liveObjectId == entry.ObjectId
               && MathF.Abs(current - entry.WrittenY) < Epsilon;
    }

    /// <summary>
    ///     An object still listed this frame that no longer gets a lift: drops its tracking and decides, through
    ///     <see cref="TryRestore"/>, whether its plate is put back (same object, still holding our value).
    /// </summary>
    public static bool TryRelease(Dictionary<nint, PlateState> tracked, nint address, ulong objectId, float current, out float value)
    {
        value = 0f;
        return tracked.Remove(address, out var entry) && TryRestore(entry, true, objectId, current, out value);
    }

    /// <summary>
    ///     Per-object state: which object it is, the value the game itself wanted (baseline), and what we last wrote.
    /// </summary>
    internal sealed class PlateState
    {
        public ulong ObjectId;
        public float BaselineY;
        public float WrittenY;
        public bool Adopted;

        /// <summary>
        ///     One frame's decision. <paramref name="current"/> is the live field value, <paramref name="lift"/> the
        ///     amount to add. Returns false when the object must be left alone (never adopted and the field is
        ///     non-finite); otherwise sets <paramref name="write"/> to baseline + lift and records it as written.
        ///     <para>
        ///         Any finite value that is not the one we last wrote came from the game and is adopted as the new baseline
        ///         at once. The client sets this field at model setup and does not rewrite it per frame, so a changed
        ///         value is a real, usually one-shot, game write: waiting for it to repeat would overwrite it the same
        ///         frame and lose it.
        ///     </para>
        /// </summary>
        public bool TryNext(float current, float lift, out float write)
        {
            write = 0f;
            if (!float.IsFinite(lift))
            {
                return false;
            }

            if (!float.IsFinite(current))
            {
                // Never adopt garbage; a plate we already own keeps the baseline it has.
                if (!this.Adopted)
                {
                    return false;
                }
            }
            else if (!this.Adopted || MathF.Abs(current - this.WrittenY) >= Epsilon)
            {
                this.BaselineY = current;
                this.Adopted = true;
            }

            write = this.BaselineY + lift;
            this.WrittenY = write;
            return true;
        }
    }
}
