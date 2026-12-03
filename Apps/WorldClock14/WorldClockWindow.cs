using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace KosHome.Apps.WorldClock14;

/// <summary>
/// The main window. Nothing in this class touches the game: no hooks, no native pointers, no game memory.
/// The worst it can do is draw badly, which is the point of keeping the conversion in TimeConversion.cs.
/// </summary>
public sealed class WorldClockWindow : Window, IDisposable
{
    private const float FlashSeconds = 2.5f;

    private readonly Configuration config;
    private readonly Action<string> requestCopy;
    private readonly Action openSettings;

    private string input = string.Empty;
    private bool liveNow = true;
    private string flash = string.Empty;
    private double flashUntil;

    // Rebuilt per second / per input or settings change, not per frame (see ClockView).
    private readonly ClockView view = new();
    private readonly ClockView widgetView = new();

    // ImGui ids built once instead of an interpolated string per row per frame.
    private static readonly List<string> CopyIds = new();
    private static readonly List<string> RowIds = new();
    private static readonly Func<string, float> MeasureText = static text => ImGui.CalcTextSize(text).X;
    private readonly Dictionary<(string Text, int Width), string> fittedLabels = new();

    public WorldClockWindow(Configuration config, Action<string> requestCopy, Action openSettings)
        : base("WorldClock14###WorldClock14Main")
    {
        this.config = config;
        this.requestCopy = requestCopy;
        this.openSettings = openSettings;

        Size = new Vector2(420, 380);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 240),
            MaximumSize = new Vector2(900, 1000),
        };
    }

    /// <summary>Used by /tz when the argument could not be read, so the user sees why instead of a silent no-op.</summary>
    public void ShowError(string message, string source)
    {
        // The view re-reads the same input next frame and shows the same message as its note.
        input = source;
        liveNow = false;
        IsOpen = true;
    }

    public override void Draw()
    {
        DrawModeRow();
        if (!liveNow) DrawInputRow();
        DrawBaseZoneRow();

        ImGui.Spacing();
        view.Update(DateTimeOffset.UtcNow, liveNow, input, config.BaseZone, config.Zones, config.Format, config.Input());
        DrawResults();

        ImGui.Spacing();
        DrawFooter();
    }

    private void DrawModeRow()
    {
        if (ImGui.RadioButton("Live now##modeNow", liveNow)) liveNow = true;
        ImGui.SameLine();
        if (ImGui.RadioButton("Custom time##modeCustom", !liveNow)) liveNow = false;

        var label = "Settings";
        var width = ImGui.CalcTextSize(label).X + 18 * ImGuiHelpers.GlobalScale;
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetWindowContentRegionMax().X - width);
        if (ImGui.Button($"{label}##openSettings", new Vector2(width, 0))) openSettings();
    }

    private void DrawInputRow()
    {
        ImGui.Spacing();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##tzinput", "20:00  ·  8pm JST  ·  Wed 21:00  ·  in 2h  ·  ET 20:00 (Eorzea)", ref input, 64);
    }

    private void DrawBaseZoneRow()
    {
        ImGui.TextUnformatted("Times are read in");
        UiHelpers.BaseZoneCombo(config, "##tzbase");
    }

    private static string IdFor(List<string> ids, string prefix, int index)
    {
        while (ids.Count <= index) ids.Add(prefix + ids.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return ids[index];
    }

    private void DrawResults()
    {
        var rows = view.Rows;
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
        if (!ImGui.BeginTable("##tzrows", 3, flags)) return;

        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthFixed, 96 * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("##copy", ImGuiTableColumnFlags.WidthFixed, 62 * ImGuiHelpers.GlobalScale);

        for (var i = 0; i < rows.Count; i++) DrawResultRow(rows[i], i);

        ImGui.EndTable();
    }

    private void DrawResultRow(ConversionRow row, int index)
    {
        ImGui.TableNextRow();

        ImGui.TableSetColumnIndex(0);
        ImGui.TextUnformatted(row.Label);
        var hovered = ImGui.IsItemHovered();

        ImGui.TableSetColumnIndex(1);
        if (!row.Ok)
        {
            ImGui.TextWrapped(row.Error);
        }
        else
        {
            ImGui.TextUnformatted(view.Times[index]);
            hovered |= ImGui.IsItemHovered();

            if (row.DeltaText.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(row.DeltaText);
                hovered |= ImGui.IsItemHovered();
            }
        }

        // A typed time: how far it is from now ("in 2h 15m" / "3h ago"). Live rows are now, so they have none.
        if (row.Ok && hovered && view.Relative.Length > 0) ImGui.SetTooltip(view.Relative);

        ImGui.TableSetColumnIndex(2);
        if (!row.Ok) return;

        if (ImGui.Button(IdFor(CopyIds, "Copy##tzcopy", index), new Vector2(-1, 0)))
        {
            var text = ChatFormatter.RowText(row, config.Format);
            RequestCopy(text, text);
        }
    }

    private void DrawFooter()
    {
        var copyable = view.Copyable;
        var text = view.Line;

        ImGui.BeginDisabled(!copyable);
        if (ImGui.Button("Copy for chat", new Vector2(-1, 0)) && copyable) RequestCopy(text, text);
        ImGui.EndDisabled();

        if (flash.Length > 0 && ImGui.GetTime() < flashUntil)
        {
            ImGui.TextWrapped(flash);
        }
        else if (view.Note.Length > 0)
        {
            ImGui.TextWrapped(view.Note);
        }

        if (view.Echo.Length > 0) ImGui.TextDisabled(view.Echo);
    }

    private void RequestCopy(string text, string flashText)
    {
        if (text.Length == 0) return;

        requestCopy(text);

        var flat = flashText.Replace('\n', ' ');
        flash = "Copied: " + (flat.Length > 68 ? flat[..65] + "..." : flat);
        flashUntil = ImGui.GetTime() + FlashSeconds;
    }

    /// <summary>
    /// KosHome's home-screen widget: every zone live, a row click copies that zone's line, and the header has copy all,
    /// the full converter (custom times) and settings. Same rows, formatting and copy path as the window. Drawn on the
    /// draw list like the clock card above it, inside <see cref="WidgetFrame.Width"/>: the window's content region is
    /// wider than the card, so nothing here measures against it.
    /// </summary>
    public void DrawWidget(WidgetFrame frame, Action openConverter)
    {
        widgetView.Update(DateTimeOffset.UtcNow, true, string.Empty, config.BaseZone, config.Zones, config.Format, config.Input());
        var rows = widgetView.Rows;
        var s = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var colors = ImGui.GetStyle().Colors;
        var ink = colors[(int)ImGuiCol.Text];
        var accent = colors[(int)ImGuiCol.CheckMark];
        uint Ink(float a) => ImGui.GetColorU32(ink with { W = ink.W * a }); // GetColorU32 applies the card's fade
        var width = frame.Width;
        var origin = ImGui.GetCursorScreenPos();
        var line = ImGui.GetTextLineHeight();
        var now = ImGui.GetTime();

        // Header: the title (or what was just copied) on the left, three round icon buttons on the right.
        var button = ImGui.GetFrameHeight();
        var gap = 4 * s;
        var buttonsX = origin.X + width - 3 * button - 2 * gap;
        var flashing = flash.Length > 0 && now < flashUntil;
        ImGui.PushClipRect(origin, new Vector2(buttonsX - gap, origin.Y + button), true);
        draw.AddText(new Vector2(origin.X, origin.Y + (button - line) / 2), flashing ? ImGui.GetColorU32(accent) : Ink(0.6f),
                     flashing ? flash : "WORLD CLOCK");
        ImGui.PopClipRect();

        var copyable = widgetView.Copyable;
        ImGui.SetCursorScreenPos(new Vector2(buttonsX, origin.Y));
        if (GhostButton("##wcAll", FontAwesomeIcon.Copy, "Copy every zone for chat", copyable))
            RequestCopy(widgetView.Line, "every zone");
        ImGui.SameLine(0, gap);
        if (GhostButton("##wcConvert", FontAwesomeIcon.ExchangeAlt, "Convert another time (/tz)")) openConverter();
        ImGui.SameLine(0, gap);
        if (GhostButton("##wcSettings", FontAwesomeIcon.Cog, "Zones and format (/tzconfig)")) openSettings();

        var y = origin.Y + button + 4 * s;
        if (rows.Count == 0)
        {
            ImGui.SetCursorScreenPos(new Vector2(origin.X, y));
            ImGui.TextDisabled("No zones switched on: add some in settings."); // wraps at the card edge (host's wrap pos)
            y = ImGui.GetCursorScreenPos().Y;
        }

        // One row per zone: label (and a day marker when it is another day) on the left, the time large on the right.
        var rowH = MathF.Round(MathF.Max(line * 1.8f, 28 * s));
        var big = line * 1.4f;
        var inset = 6 * s;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var min = new Vector2(origin.X, y);
            var max = min + new Vector2(width, rowH);
            var mid = min.Y + rowH / 2;
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton(IdFor(RowIds, "##wcRow", i), new Vector2(width, rowH));
            var hovered = ImGui.IsItemHovered();
            var held = ImGui.IsItemActive();
            if (hovered) ImGui.SetTooltip(widgetView.Tooltips[i]);

            if (i > 0) draw.AddLine(new Vector2(min.X + inset, min.Y), new Vector2(max.X - inset, min.Y), Ink(0.07f), s);
            var hl = new Vector2(inset, 0);
            if (row.Ok && (hovered || held)) draw.AddRectFilled(min - hl, max + hl, Ink(held ? 0.10f : 0.05f), 10 * s);
            var sinceCopy = (float)(now - copiedAt);
            if (i == copiedRow && sinceCopy is >= 0 and < 0.6f)
                draw.AddRectFilled(min - hl, max + hl, ImGui.GetColorU32(accent with { W = accent.W * 0.22f * (1 - sinceCopy / 0.6f) }), 10 * s);

            if (!row.Ok)
            {
                // A long label keeps room for the reason; the reason is right-aligned and cut at the label.
                var label = FitLabel(row.Label, width * 0.6f);
                var labelW = ImGui.CalcTextSize(label).X;
                draw.AddText(new Vector2(min.X, mid - line / 2), Ink(0.5f), label);
                var errW = ImGui.CalcTextSize(row.Error).X;
                ImGui.PushClipRect(new Vector2(min.X + labelW + 12 * s, min.Y), max, true);
                draw.AddText(new Vector2(MathF.Max(min.X + labelW + 12 * s, max.X - errW), mid - line / 2), Ink(0.45f), row.Error);
                ImGui.PopClipRect();
            }
            else
            {
                // The time first, right-aligned: "3:15" large and "PM" at text size beside it.
                var main = widgetView.TimeMain[i];
                var suffix = widgetView.TimeSuffix[i];
                var right = max.X;
                if (suffix.Length > 0)
                {
                    var sw = ImGui.CalcTextSize(suffix).X;
                    draw.AddText(new Vector2(right - sw, mid - line / 2), Ink(0.6f), suffix);
                    right -= sw + 4 * s;
                }

                var timeLeft = DrawLarge(draw, frame.DisplayFont, main, big, new Vector2(right, mid), Ink(1f));

                // Then the label and day marker in the room left of it: a long label is cut with "..." and clipped,
                // so it can never draw under the time.
                var deltaW = row.DeltaText.Length > 0 ? ImGui.CalcTextSize(row.DeltaText).X : 0f;
                var room = TextFit.LabelRoom(min.X, timeLeft, deltaW, 8 * s);
                var label = FitLabel(row.Label, room);
                var labelW = ImGui.CalcTextSize(label).X;
                ImGui.PushClipRect(min, new Vector2(MathF.Max(min.X, timeLeft - 4 * s), max.Y), true);
                draw.AddText(new Vector2(min.X, mid - line / 2), Ink(0.9f), label);
                if (deltaW > 0)
                    draw.AddText(new Vector2(min.X + labelW + 8 * s, mid - line / 2), ImGui.GetColorU32(accent), row.DeltaText);
                ImGui.PopClipRect();
            }

            if (clicked && row.Ok)
            {
                RequestCopy(ChatFormatter.RowText(row, config.Format), row.Label);
                copiedRow = i;
                copiedAt = now;
            }

            y += rowH;
        }

        if (config.ShowEorzeaRow) y = DrawEorzeaRow(frame, draw, new Vector2(origin.X, y), width, rowH, rows.Count > 0, ink);

        ImGui.SetCursorScreenPos(new Vector2(origin.X, y));
        ImGui.Dummy(new Vector2(width, 0));
    }

    /// <summary>The optional ET row under the zones: "Eorzea" on the left, the Eorzea time large on the right, in the
    /// same layout as a zone row. Display only (no copy). Returns the y below it.</summary>
    private float DrawEorzeaRow(WidgetFrame frame, ImDrawListPtr draw, Vector2 min, float width, float rowH, bool lineAbove, Vector4 inkColor)
    {
        uint Ink(float a) => ImGui.GetColorU32(inkColor with { W = inkColor.W * a }); // GetColorU32 applies the card's fade
        var s = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        var mid = min.Y + rowH / 2;
        var max = min + new Vector2(width, rowH);
        ImGui.SetCursorScreenPos(min);
        ImGui.Dummy(new Vector2(width, rowH));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Eorzea time (ET): one Eorzean hour is 175 real seconds.  /tz ET 20:00 finds the next time it comes round.");

        if (lineAbove) draw.AddLine(new Vector2(min.X + 6 * s, min.Y), new Vector2(max.X - 6 * s, min.Y), Ink(0.07f), s);

        var text = widgetView.Eorzea;
        var space = text.IndexOf(' ');
        var right = max.X;
        if (space > 0)
        {
            var suffix = text[(space + 1)..];
            var sw = ImGui.CalcTextSize(suffix).X;
            draw.AddText(new Vector2(right - sw, mid - line / 2), Ink(0.6f), suffix);
            right -= sw + 4 * s;
        }

        var timeLeft = DrawLarge(draw, frame.DisplayFont, space > 0 ? text[..space] : text, line * 1.4f, new Vector2(right, mid), Ink(0.75f));
        ImGui.PushClipRect(min, new Vector2(MathF.Max(min.X, timeLeft - 4 * s), max.Y), true);
        draw.AddText(new Vector2(min.X, mid - line / 2), Ink(0.6f), "Eorzea");
        ImGui.PopClipRect();
        return min.Y + rowH;
    }

    private int copiedRow = -1;
    private double copiedAt = double.NegativeInfinity;

    /// <summary>Text at <paramref name="size"/> px, right edge and vertical centre on <paramref name="rightMid"/>, in the
    /// display font when it is built (the default font scaled up until then). Returns the text's left edge.</summary>
    private static float DrawLarge(ImDrawListPtr draw, IFontHandle? font, string text, float size, Vector2 rightMid, uint color)
    {
        using (font is { Available: true } ? font.Push() : null)
        {
            var f = ImGui.GetFont();
            var t = ImGui.CalcTextSize(text) * (size / ImGui.GetFontSize());
            draw.AddText(f, size, new Vector2(rightMid.X - t.X, rightMid.Y - t.Y / 2), color, text);
            return rightMid.X - t.X;
        }
    }

    /// <summary>The label cut to <paramref name="room"/> px with "...", remembered per label and whole-pixel width so the
    /// cut is worked out once rather than every frame. A label that fits is returned as is.</summary>
    private string FitLabel(string label, float room)
    {
        if (ImGui.CalcTextSize(label).X <= room) return label;

        var key = (label, (int)room);
        if (fittedLabels.TryGetValue(key, out var fitted)) return fitted;
        if (fittedLabels.Count > 256) fittedLabels.Clear(); // labels and widths change rarely; keep it bounded anyway
        fitted = TextFit.Ellipsize(label, (int)room, MeasureText);
        fittedLabels[key] = fitted;
        return fitted;
    }

    /// <summary>A round, borderless icon button in the tablet's style: the glyph alone, a soft disc on hover.</summary>
    private static bool GhostButton(string id, FontAwesomeIcon icon, string tooltip, bool enabled = true)
    {
        var size = new Vector2(ImGui.GetFrameHeight());
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size) && enabled;
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var draw = ImGui.GetWindowDrawList();
        var ink = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var centre = min + size / 2;
        if (enabled && (hovered || held))
            draw.AddCircleFilled(centre, size.X / 2, ImGui.GetColorU32(ink with { W = ink.W * (held ? 0.16f : 0.09f) }), 24);

        var text = icon.ToIconString();
        var glyph = size.X * 0.46f;
        var color = ImGui.GetColorU32(ink with { W = ink.W * (!enabled ? 0.25f : hovered ? 1f : 0.65f) });
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var g = ImGui.CalcTextSize(text) * (glyph / ImGui.GetFontSize());
            draw.AddText(UiBuilder.IconFont, glyph, centre - g / 2, color, text);
        }

        if (hovered) ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public void Dispose() { }
}
