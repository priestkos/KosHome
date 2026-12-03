using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace KosHome.Apps.WorldClock14;

/// <summary>Zone list, base zone and the shape of the copied line. Saves on every discrete edit and on close.</summary>
public sealed class ConfigWindow : Window, IDisposable
{
    // Built once: the picker drew a fresh 25-entry list every frame.
    private static readonly List<ZonePreset> Presets = Defaults.Presets();

    private readonly Configuration config;
    private readonly Action<string>? requestCopy;

    private int presetIndex;
    private bool customMode;
    private string customLabel = "Zone";
    private string customId = "Asia/Tokyo";

    // "Reset to defaults" wipes zones, base zone and format: the first click only arms it.
    private readonly TwoStepConfirm resetConfirm = new();

    // Drag-to-reorder: the grab handle starts it, the rows' edges (this frame) say where the mouse is.
    private readonly DragReorder drag = new();
    private readonly List<float> rowTops = new();
    private readonly List<float> rowBottoms = new();

    public ConfigWindow(Configuration config, Action<string>? requestCopy = null)
        : base("WorldClock14 settings###WorldClock14Config")
    {
        this.config = config;
        this.requestCopy = requestCopy;

        Flags = ImGuiWindowFlags.NoCollapse;
        Size = new Vector2(620, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(520, 320),
            MaximumSize = new Vector2(1100, 1000),
        };
    }

    public override void Draw()
    {
        DrawZones();
        ImGui.Spacing();
        DrawAddZone();
        ImGui.Spacing();
        DrawBaseZone();
        ImGui.Spacing();
        DrawFormat();
        ImGui.Spacing();
        DrawWidgetOptions();
        ImGui.Spacing();
        DrawPreview();
        ImGui.Spacing();
        DrawFooter();
    }

    // ------------------------------------------------------------------ zones

    private void DrawZones()
    {
        ImGui.TextUnformatted("Zones");
        ImGui.TextUnformatted("Order is the order they appear in the copied line. Drag a row by its handle, or use ^ and v.");

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.NoPadOuterX;
        if (!ImGui.BeginTable("##tzconfigzones", 6, flags)) return;

        ImGui.TableSetupColumn("##grab", ImGuiTableColumnFlags.WidthFixed, 20 * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("On", ImGuiTableColumnFlags.WidthFixed, 26 * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("Label", ImGuiTableColumnFlags.WidthFixed, 96 * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Now", ImGuiTableColumnFlags.WidthFixed, 78 * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("##row", ImGuiTableColumnFlags.WidthFixed, 96 * ImGuiHelpers.GlobalScale);

        rowTops.Clear();
        rowBottoms.Clear();
        for (var i = 0; i < config.Zones.Count; i++) DrawZoneRow(i);

        ImGui.EndTable();
        // Each row ends where the next begins; the last one at the table's bottom edge.
        for (var i = 0; i < rowTops.Count; i++)
            rowBottoms.Add(i + 1 < rowTops.Count ? rowTops[i + 1] : ImGui.GetItemRectMax().Y);
        UpdateDrag();
    }

    /// <summary>While the handle is held, the dragged zone follows the mouse; on release the new order is saved once.</summary>
    private void UpdateDrag()
    {
        if (drag.Dragging < 0) return;

        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            drag.Update(config.Zones, ImGui.GetMousePos().Y, rowTops, rowBottoms);
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNs);
        }
        else if (drag.End())
        {
            Save();
        }
    }

    private void DrawZoneRow(int index)
    {
        if (index < 0 || index >= config.Zones.Count) return;
        var zone = config.Zones[index];
        if (zone is null) return;

        ImGui.TableNextRow();

        ImGui.TableSetColumnIndex(0);
        rowTops.Add(ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().CellPadding.Y);
        ImGui.PushID(index);
        if (index == drag.Dragging)
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, ImGui.GetColorU32(ImGuiCol.HeaderActive));
        ImGui.Button("=##grab", new Vector2(18, 0) * ImGuiHelpers.GlobalScale);
        if (ImGui.IsItemActivated()) drag.Begin(index, config.Zones.Count);
        if (ImGui.IsItemHovered() && drag.Dragging < 0) ImGui.SetTooltip("Drag to move this zone up or down.");
        ImGui.PopID();

        ImGui.TableSetColumnIndex(1);
        ImGui.PushID(index);
        var enabled = zone.Enabled;
        if (ImGui.Checkbox("##enabled", ref enabled))
        {
            zone.Enabled = enabled;
            Save();
        }
        ImGui.PopID();

        ImGui.TableSetColumnIndex(2);
        ImGui.PushID(index);
        ImGui.SetNextItemWidth(-1);
        var label = zone.Label;
        if (ImGui.InputText("##label", ref label, 24)) zone.Label = label;
        if (ImGui.IsItemDeactivatedAfterEdit()) Save();

        ImGui.TableSetColumnIndex(3);
        if (zone.IsFixed)
        {
            ImGui.SetNextItemWidth(-1);
            var minutes = zone.FixedOffsetMinutes;
            if (ImGui.InputInt("##minutes", ref minutes, 15, 60))
                zone.FixedOffsetMinutes = ZoneResolver.ClampFixedOffset(minutes);
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                zone.FixedOffsetMinutes = ZoneResolver.ClampFixedOffset(zone.FixedOffsetMinutes);
                Save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Fixed offset from UTC in minutes (330 = +05:30). Clamped to ±14 hours. Fixed zones never shift for DST.");
        }
        else if (zone.IsLocal)
        {
            ImGui.TextUnformatted("system local");
        }
        else
        {
            ImGui.SetNextItemWidth(-1);
            var id = zone.Id;
            if (ImGui.InputText("##zoneid", ref id, 64)) zone.Id = id;
            if (ImGui.IsItemDeactivatedAfterEdit()) Save();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("IANA id (Asia/Tokyo) or Windows id (Tokyo Standard Time).");

            var resolved = ZoneResolver.ResolveId(zone.Id);
            if (resolved is null && zone.Id.Trim().Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextUnformatted("unknown zone");
            }
        }

        ImGui.TableSetColumnIndex(4);
        var live = ZoneResolver.Resolve(zone);
        if (live is null)
        {
            ImGui.TextUnformatted("--");
        }
        else
        {
            var offset = live.GetUtcOffset(DateTimeOffset.UtcNow);
            ImGui.TextUnformatted((offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm"));
        }

        ImGui.TableSetColumnIndex(5);
        DrawRowButtons(index);
        ImGui.PopID();
    }

    private void DrawRowButtons(int index)
    {
        const float width = 28f;

        using (ImRaii.Disabled(index == 0))
        {
            if (ImGui.Button("^##up", new Vector2(width, 0) * ImGuiHelpers.GlobalScale)) Move(index, index - 1);
        }

        ImGui.SameLine();

        using (ImRaii.Disabled(index >= config.Zones.Count - 1))
        {
            if (ImGui.Button("v##down", new Vector2(width, 0) * ImGuiHelpers.GlobalScale)) Move(index, index + 1);
        }

        ImGui.SameLine();

        if (ImGui.Button("X##del", new Vector2(width, 0) * ImGuiHelpers.GlobalScale)) RemoveAt(index);
    }

    private void Move(int from, int to)
    {
        if (to < 0 || to >= config.Zones.Count) return;
        (config.Zones[from], config.Zones[to]) = (config.Zones[to], config.Zones[from]);
        Save();
    }

    private void RemoveAt(int index)
    {
        config.Zones.RemoveAt(index);
        Save();
    }

    // ----------------------------------------------------------------- add zone

    private void DrawAddZone()
    {
        var presets = Presets;

        ImGui.TextUnformatted("Add a zone");

        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
        var preview = customMode
            ? "Custom..."
            : $"{presets[presetIndex].Label}  ({presets[presetIndex].Describe()})";
        if (ImGui.BeginCombo("##tzpreset", preview))
        {
            for (var i = 0; i < presets.Count; i++)
            {
                var name = $"{presets[i].Label}  ({presets[i].Describe()})";
                if (ImGui.Selectable($"{name}##preset{i}", !customMode && i == presetIndex))
                {
                    presetIndex = i;
                    customMode = false;
                }
            }

            if (ImGui.Selectable("Custom...", customMode)) customMode = true;
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Button("Add"))
        {
            if (customMode)
            {
                if (customId.Trim().Length > 0)
                {
                    config.Zones.Add(TimeZoneEntry.Iana(customLabel.Trim(), customId.Trim()));
                    Save();
                }
            }
            else
            {
                config.Zones.Add(Defaults.FromPreset(presets[presetIndex]));
                Save();
            }
        }

        if (customMode)
        {
            ImGui.SetNextItemWidth(140 * ImGuiHelpers.GlobalScale);
            ImGui.InputText("Label##customlabel", ref customLabel, 24);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("Zone id##customid", ref customId, 64);
            if (customId.Trim().Length > 0 && ZoneResolver.ResolveId(customId) is null)
            {
                ImGui.TextUnformatted($"\"{customId}\" is not a zone id this machine knows.");
            }
        }
    }

    // ---------------------------------------------------------------- base zone

    private void DrawBaseZone()
    {
        ImGui.TextUnformatted("Base zone");
        ImGui.TextUnformatted("A time you type is read as being in this zone.");

        UiHelpers.BaseZoneCombo(config, "##tzconfigbase");

        DrawDateOrder();
    }

    private void DrawDateOrder()
    {
        ImGui.Spacing();
        ImGui.TextUnformatted("Short dates");
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("##tzdateorder", DateOrders.Name(config.DateOrder)))
        {
            foreach (var order in DateOrderChoices)
            {
                if (ImGui.Selectable(DateOrders.Name(order), config.DateOrder == order))
                {
                    config.DateOrder = order;
                    Save();
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("How a typed date with no year, like 07/10, is read. Auto follows your system date format.");

        ImGui.SameLine();
        ImGui.TextDisabled(DateOrders.Describe(config.DateOrder, CultureInfo.CurrentCulture));

        var next = config.NextOccurrence;
        if (ImGui.Checkbox("A time that has already passed today means tomorrow##tznext", ref next))
        {
            config.NextOccurrence = next;
            Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Off: 20:00 is always today's 20:00. On: once today's has passed, tomorrow's. A typed date, weekday or \"today\" is never moved.");
    }

    private static readonly DateOrder[] DateOrderChoices = { DateOrder.Auto, DateOrder.DayMonth, DateOrder.MonthDay };

    // ------------------------------------------------------------------- format

    private void DrawFormat()
    {
        ImGui.TextUnformatted("Copied line");

        var use24 = config.Format.Use24Hour;
        if (ImGui.Checkbox("24-hour times##f24", ref use24))
        {
            config.Format.Use24Hour = use24;
            Save();
        }

        var day = config.Format.ShowDayWhenDifferent;
        if (ImGui.Checkbox("Add the weekday when a zone lands on another day##fday", ref day))
        {
            config.Format.ShowDayWhenDifferent = day;
            Save();
        }

        var dateInstead = config.Format.ShowDateWhenDifferent;
        if (ImGui.Checkbox("Add the date instead of the weekday##fdate", ref dateInstead))
        {
            config.Format.ShowDateWhenDifferent = dateInstead;
            Save();
        }

        DrawCopyStyle();

        var multi = config.Format.MultiLine;
        if (ImGui.Checkbox("One zone per line##fmulti", ref multi))
        {
            config.Format.MultiLine = multi;
            Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("FFXIV's chat box takes the single-line version best.");

        ImGui.SetNextItemWidth(120 * ImGuiHelpers.GlobalScale);
        var separator = config.Format.Separator;
        if (ImGui.InputText("Separator##fsep", ref separator, 16)) config.Format.Separator = separator;
        if (ImGui.IsItemDeactivatedAfterEdit()) Save();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        var prefix = config.Format.Prefix;
        if (ImGui.InputText("Prefix##fpre", ref prefix, 32)) config.Format.Prefix = prefix;
        if (ImGui.IsItemDeactivatedAfterEdit()) Save();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        var suffix = config.Format.Suffix;
        if (ImGui.InputText("Suffix##fsuf", ref suffix, 32)) config.Format.Suffix = suffix;
        if (ImGui.IsItemDeactivatedAfterEdit()) Save();
    }

    private static readonly string[] CopyStyleNames = { "Zone line", "Discord timestamp" };
    private static readonly DiscordStyle[] DiscordChoices = { DiscordStyle.LongDateTime, DiscordStyle.ShortTime, DiscordStyle.Relative };

    /// <summary>Copy as the zone line (default) or as one Discord timestamp, with its style.</summary>
    private void DrawCopyStyle()
    {
        var copy = FormatOptions.NormalizeCopy(config.Format.Copy);
        ImGui.SetNextItemWidth(170 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("Copy as##fcopy", CopyStyleNames[(int)copy]))
        {
            for (var i = 0; i < CopyStyleNames.Length; i++)
            {
                if (ImGui.Selectable(CopyStyleNames[i], (int)copy == i))
                {
                    config.Format.Copy = (CopyStyle)i;
                    Save();
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Discord timestamp copies <t:...>, which Discord shows in each reader's own time zone. In game chat it stays as that text.");

        if (copy != CopyStyle.Discord) return;

        ImGui.SameLine();
        ImGui.SetNextItemWidth(190 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("##fdiscord", ChatFormatter.DiscordStyleName(config.Format.Discord)))
        {
            foreach (var style in DiscordChoices)
            {
                if (ImGui.Selectable(ChatFormatter.DiscordStyleName(style), FormatOptions.NormalizeDiscord(config.Format.Discord) == style))
                {
                    config.Format.Discord = style;
                    Save();
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("t: 16:30.  F: Wednesday, 7 October 2026 16:30.  R: in 2 hours. Discord words it in the reader's language.");
    }

    // ------------------------------------------------------------------ widget

    private void DrawWidgetOptions()
    {
        ImGui.TextUnformatted("Home widget");
        var showEt = config.ShowEorzeaRow;
        if (ImGui.Checkbox("Show Eorzea time (ET)##tzet", ref showEt))
        {
            config.ShowEorzeaRow = showEt;
            Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Adds an ET row under your zones. One Eorzean hour is 175 real seconds; /tz ET 20:00 finds the next time it comes round.");
    }

    // ------------------------------------------------------------------ preview

    private void DrawPreview()
    {
        ImGui.TextUnformatted("Preview");

        var baseZone = ZoneResolver.ResolveBaseOrLocal(config.BaseZone);
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, baseZone).Date;
        var sample = today.AddHours(20);

        string header;
        string preview;

        if (Converter.TryResolveInstant(sample, baseZone, out var instant, out _, out var error))
        {
            var rows = Converter.Convert(instant, baseZone, config.Zones);
            header = TimeFmt.Full(TimeZoneInfo.ConvertTime(instant, baseZone), config.Format.Use24Hour)
                     + "  in " + config.BaseZone.DisplayLabel;
            preview = ChatFormatter.Build(rows, config.Format);
        }
        else
        {
            header = "Can't preview right now.";
            preview = error;
        }

        ImGui.TextUnformatted(header);

        using (var child = ImRaii.Child("##preview", new Vector2(0, 54 * ImGuiHelpers.GlobalScale), true))
        {
            if (child.Success)
            {
                if (preview.Length == 0)
                {
                ImGui.TextUnformatted("No enabled zones - add one above.");
                }
                else
                {
                    ImGui.TextWrapped(preview);
                }
            }
        }

        if (requestCopy is not null && preview.Length > 0)
        {
            if (ImGui.Button("Copy preview")) requestCopy(preview);
        }
    }

    private void DrawFooter()
    {
        ImGui.Separator();

        if (ImGui.Button(resetConfirm.Armed ? "Confirm reset" : "Reset to defaults") && resetConfirm.Click())
        {
            config.Zones = Defaults.CreateZones();
            config.BaseZone = TimeZoneEntry.Local("Local");
            config.Format = new FormatOptions();
            config.DateOrder = DateOrder.Auto;
            Save();
        }

        if (resetConfirm.Armed)
        {
            ImGui.SameLine();
            if (ImGui.Button("Cancel##tzresetcancel")) resetConfirm.Cancel();
            ImGui.SameLine();
            ImGui.TextUnformatted("Replaces your zones, base zone, date order and copied-line format.");
            return;
        }

        ImGui.SameLine();
        ImGui.TextUnformatted(config.BaseZone.IsLocal
            ? "Saved automatically."
            : $"Saved automatically. Base: {config.BaseZone.Describe()}");
    }

    private void Save() => config.Save();

    public override void OnClose()
    {
        resetConfirm.Cancel();
        drag.End();
        config.Save();
    }

    public void Dispose() { }
}
