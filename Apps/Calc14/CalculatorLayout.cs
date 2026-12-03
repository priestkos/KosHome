using System;

namespace KosHome.Apps.Calc14;

/// <summary>Sizing for the 4-column key grid.</summary>
public static class CalculatorLayout
{
    public const int Columns = 4;

    /// <summary>Square key size that fits <paramref name="available"/> width with item spacing between keys, never
    /// larger than <paramref name="max"/> and never below 1 px.</summary>
    public static float KeySize(float available, float spacing, float max)
    {
        var fit = (available - spacing * (Columns - 1)) / Columns;
        return MathF.Max(1f, MathF.Min(max, fit));
    }
}
