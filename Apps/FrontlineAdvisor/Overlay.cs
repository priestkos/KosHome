using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using KosHome.Apps.FrontlineAdvisor.Core;

namespace KosHome.Apps.FrontlineAdvisor;

/// <summary>
/// The on-screen overlay: who to focus, docked to the right edge, shown only during a Frontline match (or while the
/// settings preview is on). KosHome calls <see cref="Draw"/> every frame from outside the tablet. Draws only state the
/// plugin already computed; no game reads here.
/// </summary>
internal sealed class Overlay : IDisposable
{
    private static readonly Vector4 TextMain = new(0.95f, 0.96f, 1f, 1f);
    private static readonly Vector4 TextDim = new(0.70f, 0.74f, 0.84f, 1f);
    private static readonly Vector4 ThreatColour = new(0.95f, 0.66f, 0.30f, 1f);
    private static readonly Vector4 Accent = new(0.98f, 0.80f, 0.28f, 1f);

    private readonly Plugin plugin;
    private readonly IFontHandle bigFont;

    // The window's height comes from its content, so the docking maths uses last frame's size.
    private Vector2 lastSize = new(250, 140);

    // Advisor.Short is pure; rebuild only when the tracker publishes a new analysis or the team changes.
    private MatchAnalysis? callsFor;
    private GrandCompanyTeam? callsTeam;
    private Calls? calls;

    private MatchAnalysis? preview;

    public Overlay(Plugin plugin, IDalamudPluginInterface pluginInterface)
    {
        this.plugin = plugin;
        bigFont = pluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamilyAndSize.Axis18));
    }

    /// <summary>Settings toggle: draw sample data outside a match so the overlay can be placed. Not saved.</summary>
    public bool Preview { get; set; }

    public void Draw()
    {
        var config = plugin.Config;
        if (!config.OverlayEnabled) return;

        MatchAnalysis analysis;
        var isPreview = false;
        if (plugin.InFrontline && plugin.Tracker.Latest is { } live)
        {
            analysis = live;
        }
        else if (Preview)
        {
            analysis = preview ??= SampleAnalysis();
            isPreview = true;
        }
        else
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var width = config.OverlayDetail switch
        {
            OverlayDetail.Minimal => 200f,
            OverlayDetail.Full => 290f,
            _ => 250f,
        } * scale;

        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
                    | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;
        if (config.OverlayLocked) flags |= ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoMove;

        var viewport = ImGui.GetMainViewport();
        var (x, y) = OverlayLayout.TopLeft(viewport.Pos.X, viewport.Pos.Y, viewport.Size.X, viewport.Size.Y,
            width, lastSize.Y, config.OverlayRightGap, config.OverlayTopFraction);

        // Locked: pinned every frame. Unlocked: placed when it appears, then the user drags it.
        ImGui.SetNextWindowPos(new Vector2(x, y), config.OverlayLocked ? ImGuiCond.Always : ImGuiCond.Appearing);
        ImGui.SetNextWindowSize(new Vector2(width, 0), ImGuiCond.Always); // 0 height = fit the content
        ImGui.SetNextWindowBgAlpha(config.OverlayOpacity);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, config.OverlayLocked ? 0f : 1.5f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 6f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8) * scale);
        ImGui.PushStyleColor(ImGuiCol.Border, Accent);
        try
        {
            ImGui.Begin("Frontline overlay###KosFrontlineOverlay", flags);
            try
            {
                DrawBody(analysis, isPreview, config);
                lastSize = ImGui.GetWindowSize();
                if (!config.OverlayLocked) RememberDraggedPosition(viewport, config);
            }
            finally
            {
                ImGui.End();
            }
        }
        finally
        {
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }
    }

    private void RememberDraggedPosition(ImGuiViewportPtr viewport, Configuration config)
    {
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) return; // save once, when the drag ends

        var pos = ImGui.GetWindowPos();
        var (gap, frac) = OverlayLayout.FromTopLeft(viewport.Pos.X, viewport.Pos.Y, viewport.Size.X, viewport.Size.Y,
            lastSize.X, pos.X, pos.Y);
        if (Math.Abs(gap - config.OverlayRightGap) < 0.5f && Math.Abs(frac - config.OverlayTopFraction) < 0.0005f) return;

        config.OverlayRightGap = gap;
        config.OverlayTopFraction = frac;
        plugin.SaveConfiguration();
    }

    private void DrawBody(MatchAnalysis a, bool isPreview, Configuration config)
    {
        var team = plugin.LocalTeam;
        if (calls is null || !ReferenceEquals(callsFor, a) || callsTeam != team)
        {
            calls = Advisor.Short(a, team);
            callsFor = a;
            callsTeam = team;
        }

        var c = calls;
        var detail = config.OverlayDetail;

        // Header: label left, match clock right.
        var label = isPreview ? "FOCUS  \u00b7  preview" : team is { } me ? $"FOCUS  \u00b7  you: {me.Brief()}" : "FOCUS";
        var clock = Advisor.FormatClock(a.TimeLeftMinutes);
        ImGui.TextColored(TextDim, label);
        ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(clock).X);
        ImGui.TextColored(TextMain, clock);

        // The call, big and in the company's colour.
        var focusColour = TextMain;
        if (c.Focus is { } f)
        {
            var (r, g, b) = f.Colour();
            focusColour = new Vector4(r, g, b, 1f);
        }

        if (bigFont.Available)
        {
            using (bigFont.Push())
                ImGui.TextColored(focusColour, c.FocusLine);
        }
        else
        {
            ImGui.TextColored(focusColour, c.FocusLine);
        }

        if (detail == OverlayDetail.Minimal)
        {
            DrawUnlockedHint(config);
            return;
        }

        ImGui.PushStyleColor(ImGuiCol.Text, TextDim);
        ImGui.TextWrapped(c.Reason);
        ImGui.PopStyleColor();

        // Danshig Naadam: capture or fight, in one line under the focus.
        var play = isPreview ? null : plugin.PlayCall;
        if (play is not null)
        {
            ImGui.Spacing();
            ImGui.TextColored(PlayColour(play.Kind), play.Tag);
            ImGui.SameLine();
            Wrapped(play.Line, TextMain);
        }

        ImGui.Spacing();
        DrawBars(a, c.Focus);

        if (detail == OverlayDetail.Full)
        {
            ImGui.Spacing();
            if (c.ThreatLine is not null) Wrapped(c.ThreatLine, ThreatColour);
            if (c.PostureLine is not null) Wrapped(c.PostureLine, TextMain);
            if (c.MapTip.Length > 0) Wrapped(c.MapTip, TextDim);
        }

        DrawUnlockedHint(config);
    }

    private void DrawBars(MatchAnalysis a, GrandCompanyTeam? focus)
    {
        var s = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetTextLineHeight() + 4 * s;
        var target = a.Map?.Target ?? Math.Max(1, a.Standings.Count > 0 ? a.Standings[0].Score : 1);
        var me = plugin.LocalTeam;
        var rounding = 3 * s;

        foreach (var row in a.Standings)
        {
            var min = ImGui.GetCursorScreenPos();
            var max = new Vector2(min.X + width, min.Y + height);
            var (r, g, b) = row.Team.Colour();

            draw.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.08f)), rounding);
            var fill = Math.Clamp(row.Score / (float)target, 0f, 1f);
            if (fill > 0f)
                draw.AddRectFilled(min, new Vector2(min.X + width * fill, max.Y), ImGui.GetColorU32(new Vector4(r, g, b, 0.45f)), rounding);
            if (row.Team == focus)
                draw.AddRect(min, max, ImGui.GetColorU32(new Vector4(r, g, b, 1f)), rounding, ImDrawFlags.None, 1.5f * s);

            var name = me == row.Team ? $"{row.Team.Brief()} (you)" : row.Team.Brief();
            draw.AddText(new Vector2(min.X + 6 * s, min.Y + 2 * s), ImGui.GetColorU32(TextMain), $"{name}  {row.Score:N0}");

            var rising = row.PerMinute >= 1.0;
            var rate = row.PerMinute is >= 0.5 or <= -0.5 ? $"{row.PerMinute:+0;-0}/min" : "\u2013";
            var rateWidth = ImGui.CalcTextSize(rate).X;
            draw.AddText(new Vector2(max.X - rateWidth - 6 * s, min.Y + 2 * s), ImGui.GetColorU32(rising ? ThreatColour : TextDim), rate);

            ImGui.Dummy(new Vector2(width, height));
        }
    }

    internal static Vector4 PlayColour(PlayKind kind) => kind switch
    {
        PlayKind.Capture => new Vector4(0.45f, 0.85f, 0.50f, 1f),
        PlayKind.Fight => new Vector4(0.95f, 0.44f, 0.44f, 1f),
        PlayKind.Deny => ThreatColour,
        _ => TextDim,
    };

    private static void DrawUnlockedHint(Configuration config)
    {
        if (config.OverlayLocked) return;
        ImGui.Spacing();
        Wrapped("Unlocked: drag to move. Lock it in settings or /fla overlay lock.", Accent);
    }

    private static void Wrapped(string text, Vector4 colour)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, colour);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>Made-up Seal Rock standings for the placement preview: Adders surging towards 700 with 9 minutes left.</summary>
    private static MatchAnalysis SampleAnalysis()
    {
        var start = DateTime.UtcNow.AddSeconds(-90);
        var samples = new List<ScoreSample>();
        for (var t = 0; t <= 90; t += 3)
            samples.Add(ScoreSample.Of(start.AddSeconds(t), 420 + t / 6, 380 + t, 250 + t / 9));
        return Analyzer.Analyze(samples[^1], samples, MapCatalog.ByName("Seize"), 90, 9.0);
    }

    public void Dispose() => bigFont.Dispose();
}
