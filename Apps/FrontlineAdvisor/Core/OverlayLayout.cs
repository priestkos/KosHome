using System;

namespace KosHome.Apps.FrontlineAdvisor.Core;

/// <summary>How much the on-screen overlay shows.</summary>
public enum OverlayDetail
{
    /// <summary>The focus team and the time left.</summary>
    Minimal = 0,

    /// <summary>Minimal plus the three score bars with their rates and a one-line reason.</summary>
    Compact = 1,

    /// <summary>Compact plus the threat line, your posture and the map tip.</summary>
    Full = 2,
}

/// <summary>
/// Where the overlay sits. The position is stored as a gap from the screen's right edge and a fraction of the screen
/// height, so it stays docked to the right on any resolution. Pure: no ImGui types, so the offline harness tests it.
/// </summary>
public static class OverlayLayout
{
    public const float DefaultRightGap = 16f;
    public const float DefaultTopFraction = 0.28f;

    /// <summary>Top-left corner for a window of the given size, kept fully on screen.</summary>
    public static (float X, float Y) TopLeft(
        float screenX, float screenY, float screenW, float screenH,
        float winW, float winH, float rightGap, float topFraction)
    {
        var x = screenX + screenW - rightGap - winW;
        var y = screenY + topFraction * screenH;
        return (Clamp(x, screenX, screenX + screenW - winW), Clamp(y, screenY, screenY + screenH - winH));
    }

    /// <summary>The stored form of a top-left corner the user dragged the window to (inverse of <see cref="TopLeft"/>).</summary>
    public static (float RightGap, float TopFraction) FromTopLeft(
        float screenX, float screenY, float screenW, float screenH,
        float winW, float x, float y)
    {
        var gap = screenX + screenW - (x + winW);
        var frac = screenH <= 0 ? DefaultTopFraction : (y - screenY) / screenH;
        return (Math.Max(0f, gap), Clamp(frac, 0f, 1f));
    }

    /// <summary>Lower bound wins when the window is bigger than the screen, so the top-left corner stays visible.</summary>
    private static float Clamp(float v, float lo, float hi) => v > hi ? (hi < lo ? lo : hi) : v < lo ? lo : v;
}
