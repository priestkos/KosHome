using System;

namespace KosHome.Apps.OceanFishing.Core;

/// <summary>How much the boat overlay shows.</summary>
public enum OverlayDetail
{
    /// <summary>The header only: timers, points, stop, bait, missions, intuition.</summary>
    Short = 0,

    /// <summary>The header plus the fish tabs.</summary>
    Full = 1,
}

/// <summary>
/// Where the overlay and the card sit. Stored as a gap from the screen's right edge plus a fraction of the screen height,
/// so they stay docked right on any resolution (the FrontlineAdvisor convention). Pure, for the offline harness.
/// </summary>
public static class OverlayLayout
{
    public const float DefaultRightGap = 16f;
    public const float DefaultTopFraction = 0.22f;

    /// <summary>Unscaled widths: the card, the short overlay and the full overlay.</summary>
    public const float CardWidth = 300f;
    public const float ShortWidth = 300f;
    public const float FullWidth = 420f;

    public static float Width(bool boat, OverlayDetail detail, float scale) =>
        (boat ? (detail == OverlayDetail.Full ? FullWidth : ShortWidth) : CardWidth) * (scale > 0 && float.IsFinite(scale) ? scale : 1f);

    /// <summary>Top-left corner for a window of the given size, kept fully on screen.</summary>
    public static (float X, float Y) TopLeft(float screenX, float screenY, float screenW, float screenH,
                                             float winW, float winH, float rightGap, float topFraction)
    {
        var x = screenX + screenW - rightGap - winW;
        var y = screenY + topFraction * screenH;
        return (Clamp(x, screenX, screenX + screenW - winW), Clamp(y, screenY, screenY + screenH - winH));
    }

    /// <summary>The stored form of a corner the user dragged the window to (inverse of <see cref="TopLeft"/>).</summary>
    public static (float RightGap, float TopFraction) FromTopLeft(float screenX, float screenY, float screenW, float screenH,
                                                                  float winW, float x, float y)
    {
        var gap = screenX + screenW - (x + winW);
        var frac = screenH <= 0 ? DefaultTopFraction : (y - screenY) / screenH;
        return (Math.Max(0f, gap), Clamp(frac, 0f, 1f));
    }

    /// <summary>The lower bound wins when the window is bigger than the screen, so its top-left stays visible.</summary>
    private static float Clamp(float v, float lo, float hi) => v > hi ? (hi < lo ? lo : hi) : v < lo ? lo : v;
}
