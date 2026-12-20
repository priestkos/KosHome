using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;

namespace KosHome.Apps.VenueLedger;

/// <summary>
/// One window, three faces: the ledger (list + editor), the board (every venue projected onto one clock)
/// and the export (the exact text that will be pasted elsewhere).
/// </summary>
public sealed class MainWindow : Window, IDisposable
{
    private const string WindowId = "###VenueLedgerMain";

    private const int NameMax = 64;
    private const int UrlMax = 256;
    private const int NoteMax = 1024;
    // The binding reserves maxLength + 1 bytes (Dalamud.Bindings.ImGui InputTextWithHint), so 8 already fit
    // "12:30 am"; 16 leaves room for "12:30 a.m." and "midnight".
    private const int TimeMax = 16;

    private readonly Configuration config;
    private readonly Action save;
    private readonly Action<string> copy;
    private readonly Func<string, string?> export;
    private readonly Func<WorldBook> worlds;
    private readonly Func<string?> currentWorld;

    private static List<TimeZoneInfo>? allZones;

    private string zoneFilter = string.Empty;
    private string filter = string.Empty;
    private bool dirty;
    private DateTime dirtySince;

    /// <summary>Which venue "Confirm delete" would delete; disarmed by any change of selection.</summary>
    private readonly DeleteConfirm deleteConfirm = new();

    private string flash = string.Empty;
    private DateTime flashUntil;
    private string lastExportPath = string.Empty;

    /// <summary>The board, its sort and its export text, rebuilt once a second or on an edit - not every frame.</summary>
    private readonly BoardCache boardCache = new();

    /// <summary>Bumped on every edit, so the cache rebuilds in the same frame the ledger changes.</summary>
    private int editVersion;

    private bool selectSettings;

    // ---- list filter, shared by the ledger list and the board (this session only)
    private ShowFilter show = ShowFilter.All;
    private ListSort sort = ListSort.Ledger;
    private string tagFilter = string.Empty;
    private readonly FilterCache ledgerRows = new();
    private IReadOnlyList<string> allTags = Array.Empty<string>();
    private int allTagsVersion = -1;
    private readonly FilterCache boardRows = new();

    /// <summary>The last deleted venue, restorable until the next delete or the plugin unloads.</summary>
    private readonly DeleteUndo undo = new();

    private string worldFilter = string.Empty;

    // ---- import tab
    private string importText = string.Empty;
    private ImportPreview? importPreview;

    private static readonly string[] ShowNames = { "All venues", "Open now", "Next 12 hours", "Favourites" };
    private static readonly string[] SortNames = { "Ledger order", "Name", "Opens next" };
    private static readonly string[] KindNames = { "House", "Apartment", "FC room" };
    private static readonly string[] ChannelNames = { "Toast", "Chat echo", "Toast + chat echo" };

    public MainWindow(Configuration config, Action save, Action<string> copy, Func<string, string?> export,
        Func<WorldBook> worlds, Func<string?> currentWorld)
        : base("Venue Ledger" + WindowId)
    {
        this.config = config;
        this.save = save;
        this.copy = copy;
        this.export = export;
        this.worlds = worlds;
        this.currentWorld = currentWorld;

        Flags = ImGuiWindowFlags.NoCollapse;
        Size = new Vector2(940, 660) * ImGuiHelpers.GlobalScale;
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(720, 480) * ImGuiHelpers.GlobalScale,
            MaximumSize = new Vector2(4096, 4096),
        };
    }

    public void Dispose()
    {
    }

    public override void OnClose() => Save();

    /// <summary>Doorbell14's opens at a venue (KosHome link); false while Doorbell14 is not loaded, so no row is drawn.</summary>
    public TryStats? DoorbellStats { get; set; }

    public delegate bool TryStats(Venue venue, out LedgerLink.StatsReply? stats);

    /// <summary>A venue was added from outside the window (Doorbell14's Add to VenueLedger): refresh the lists.</summary>
    public void ExternalChange()
    {
        editVersion++;
        Flash("Venue added from Doorbell14.");
    }

    /// <summary>Opens the window on its Settings tab; never closes it.</summary>
    public void OpenSettings()
    {
        IsOpen = true;
        selectSettings = true;
    }

    public override void Draw()
    {
        var now = DateTimeOffset.UtcNow;

        // Typing saves on blur, but a window closed mid-word must not lose the edit: flush a
        // short debounce as well, so the config on disk is never more than a second behind.
        if (dirty && (DateTime.UtcNow - dirtySince).TotalMilliseconds > 900)
        {
            Save();
        }

        var board = boardCache.Get(config.Venues, config.BoardZone, now, config.Use24Hour, editVersion);

        DrawHeader(now, board);

        if (ImGui.BeginTabBar("##venueTabs"))
        {
            if (ImGui.BeginTabItem("Ledger"))
            {
                DrawLedger(board);
                ImGui.EndTabItem();
            }
            else
            {
                deleteConfirm.Disarm();
            }

            if (ImGui.BeginTabItem("Board"))
            {
                DrawBoard(board);
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Export"))
            {
                DrawExport();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Import"))
            {
                DrawImport(now);
                ImGui.EndTabItem();
            }

            var settingsOpen = ImGui.BeginTabItem("Settings", selectSettings ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None);
            selectSettings = false;
            if (settingsOpen)
            {
                DrawSettings(board);
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        DrawFooter();
    }

    // ------------------------------------------------------------------ header

    private void DrawHeader(DateTimeOffset now, BoardView board)
    {
        var local = TimeZoneInfo.ConvertTime(now, ZoneBook.System);
        var clock = local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        var systemClock = "system clock: " + ZoneBook.SystemDescription(now);
        var compare = config.Venues.Count == 0
            ? "no venues yet"
            : config.Venues.Count.ToString(CultureInfo.InvariantCulture) +
              (config.Venues.Count == 1 ? " venue" : " venues") +
              " | compare in " + board.BoardZoneText;

        ImGui.TextUnformatted(clock);
        ImGui.SameLine();
        ImGui.TextDisabled("your time  |  " + compare + "  |  " + systemClock);

        ImGui.Separator();
    }

    // ------------------------------------------------------------------ ledger

    private void DrawLedger(BoardView board)
    {
        var avail = ImGui.GetContentRegionAvail();
        var listWidth = 264f * ImGuiHelpers.GlobalScale;
        var height = MathF.Max(160f, avail.Y - 44f * ImGuiHelpers.GlobalScale);

        using (var list = ImRaii.Child("##venuelist", new Vector2(listWidth, height), true))
        {
            if (list.Success) DrawVenueList(board);
        }

        ImGui.SameLine();

        using (var editor = ImRaii.Child("##venueeditor", new Vector2(0, height), true))
        {
            if (editor.Success) DrawEditor(board);
        }
    }

    private void DrawVenueList(BoardView board)
    {
        Section("Ledger");

        if (config.Venues.Count == 0)
        {
            ImGui.TextDisabled("No venues yet.");
            ImGui.TextDisabled("Press New venue to start one.");
            return;
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "filter (name, location, tag)", ref filter, 40);
        DrawFilterBar(true);

        var shown = 0;

        // The board already holds every venue's status this frame, in ledger order.
        foreach (var row in ledgerRows.Get(board, board.Rows, show, tagFilter, filter, sort, editVersion))
        {
            var venue = row.Venue;
            shown++;

            var status = row.Status;
            var selected = config.SelectedId == venue.Id;

            if (ImGui.Selectable((venue.Favourite ? "* " : string.Empty) + venue.DisplayName + "##" + venue.Id, selected,
                    ImGuiSelectableFlags.None, new Vector2(0, 0)))
            {
                config.SelectedId = venue.Id;
                deleteConfirm.Disarm();
                Save();
            }

            var line = status.Known
                ? (status.IsOpen ? "open - closes in " : "closed - opens in ") + ClockText.Humanize(status.Remaining)
                : status.Error;

            var detail = row.Known ? row.BoardOpenText + "-" + row.BoardCloseText + " your time" : string.Empty;
            if (detail.Length > 0 && (venue.Days & Weekdays.All) != Weekdays.All) detail += " | " + row.DaysText;

            ImGui.Indent(10f * ImGuiHelpers.GlobalScale);
            ImGui.TextDisabled(line);
            if (detail.Length > 0) ImGui.TextDisabled(detail);
            ImGui.Unindent(10f * ImGuiHelpers.GlobalScale);
            ImGui.Spacing();
        }

        if (shown == 0)
        {
            ImGui.TextDisabled(filter.Length > 0 ? "Nothing matches \"" + filter + "\"." : "Nothing matches the filter.");
        }
    }

    /// <summary>Show / tag (and on the ledger, sort) pickers. One state for both lists.</summary>
    private void DrawFilterBar(bool withSort)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var half = withSort ? (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2f : 140f * scale;

        var showIndex = (int)show;
        ImGui.SetNextItemWidth(half);
        if (ImGui.Combo("##show", ref showIndex, ShowNames)) show = (ShowFilter)showIndex;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Next 12 hours: open now, or opening within 12 hours. Favourites: venues marked Favourite.");

        if (withSort)
        {
            ImGui.SameLine();
            var sortIndex = (int)sort;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.Combo("##sort", ref sortIndex, SortNames)) sort = (ListSort)sortIndex;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Order of this list. Opens next puts open venues first.");
        }

        if (allTagsVersion != editVersion)
        {
            allTags = ListView.AllTags(config.Venues);
            allTagsVersion = editVersion;
        }

        var tags = allTags;
        if (tags.Count == 0 && tagFilter.Length == 0) return;

        if (withSort)
        {
            ImGui.SetNextItemWidth(-1);
        }
        else
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(half);
        }

        if (ImGui.BeginCombo("##tag", tagFilter.Length == 0 ? "any tag" : "tag: " + tagFilter))
        {
            if (ImGui.Selectable("any tag", tagFilter.Length == 0)) tagFilter = string.Empty;
            foreach (var tag in tags)
            {
                if (ImGui.Selectable(tag + "##tag_" + tag, string.Equals(tag, tagFilter, StringComparison.OrdinalIgnoreCase)))
                    tagFilter = tag;
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Show only venues with this tag.");
    }

    /// <summary>The rows a filter keeps, worked out again only when the board (once a second) or the filter changes.</summary>
    private sealed class FilterCache
    {
        private BoardView? board;
        private (ShowFilter, string, string, ListSort, int) key;
        private List<VenueRow> rows = new();

        public List<VenueRow> Get(BoardView current, IReadOnlyList<VenueRow> source, ShowFilter show, string tag, string text,
            ListSort sort, int version)
        {
            var wanted = (show, tag, text, sort, version);
            if (ReferenceEquals(current, board) && wanted == key) return rows;

            rows = ListView.Apply(source, show, tag, text, sort, current.Now);
            board = current;
            key = wanted;
            return rows;
        }
    }

    /// <summary>
    /// World picker over the game's public worlds, grouped by data centre. Text that is not a world (older entries,
    /// or a world the sheet does not list) is kept and shown as typed; the filter box can also set free text.
    /// </summary>
    private void DrawWorldCombo(Venue venue, float width)
    {
        var book = worlds();
        var known = book.Find(venue.World);
        var preview = string.IsNullOrWhiteSpace(venue.World)
            ? "world"
            : known?.Label ?? venue.World.Trim() + " (typed)";

        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo("##world", preview, ImGuiComboFlags.HeightLarge))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##worldfilter", "filter, or type a world", ref worldFilter, 32);

            if (ImGui.Selectable("(none)##noworld", string.IsNullOrWhiteSpace(venue.World))) SetWorld(venue, string.Empty);

            var typed = worldFilter.Trim();
            if (typed.Length > 0 && book.Find(typed) is null && ImGui.Selectable("Use \"" + typed + "\" as typed##typedworld"))
                SetWorld(venue, typed);

            var dataCentre = string.Empty;
            foreach (var world in book.Worlds)
            {
                if (typed.Length > 0 && !world.Name.Contains(typed, StringComparison.OrdinalIgnoreCase) &&
                    !world.DataCentre.Contains(typed, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (world.DataCentre != dataCentre)
                {
                    dataCentre = world.DataCentre;
                    ImGui.TextDisabled(dataCentre);
                }

                if (ImGui.Selectable("  " + world.Name + "##w" + world.Id.ToString(CultureInfo.InvariantCulture), ReferenceEquals(world, known)))
                    SetWorld(venue, world.Name);
            }

            ImGui.EndCombo();
        }
        else if (worldFilter.Length > 0)
        {
            worldFilter = string.Empty;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The venue's world, from the game's list of public worlds (data centre in brackets).");
    }

    private void SetWorld(Venue venue, string world)
    {
        venue.World = world;
        worldFilter = string.Empty;
        Save();
    }

    private void DrawEditor(BoardView board)
    {
        var venue = config.Selected;
        if (venue is null)
        {
            Section("Venue");
            ImGui.TextDisabled("Select a venue on the left, or create one with New venue.");
            return;
        }

        var row = board.Rows.FirstOrDefault(r => r.Venue.Id == venue.Id);

        Section("Venue");

        if (!ImGui.BeginTable("##venuefields", 2,
                ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX))
        {
            return;
        }

        ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthFixed, 82f * ImGuiHelpers.GlobalScale);
        ImGui.TableSetupColumn("##field", ImGuiTableColumnFlags.WidthStretch);

        // ---- name
        FieldRow("Name", () =>
        {
            ImGui.SetNextItemWidth(-110f * ImGuiHelpers.GlobalScale);
            var name = venue.Name;
            if (ImGui.InputText("##name", ref name, NameMax))
            {
                venue.Name = name;
                MarkDirty();
            }

            CommitEdit();

            ImGui.SameLine();
            var favourite = venue.Favourite;
            if (ImGui.Checkbox("Favourite", ref favourite))
            {
                venue.Favourite = favourite;
                Save();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Marks the venue with * and lets it raise an opens-soon alert (turn alerts on in Settings).");
        });

        FieldRow("Tags", () =>
        {
            ImGui.SetNextItemWidth(-1);
            var tags = venue.Tags;
            if (ImGui.InputTextWithHint("##tags", "club, café, bathhouse", ref tags, UrlMax))
            {
                venue.Tags = tags;
                MarkDirty();
            }

            CommitEdit();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Free-form tags, separated by commas. Filter by them above the list.");
        });

        // ---- location + travel command
        FieldRow("Location", () =>
        {
            ImGui.SetNextItemWidth(-1);
            var location = venue.Location;
            if (ImGui.InputTextWithHint("##location", "Ward 12, Plot 30, Lavender Beds, Mateus", ref location, UrlMax))
            {
                venue.Location = location;
                MarkDirty();
            }

            CommitEdit();
            DrawTravelLine(venue);
        });

        // ---- structured address
        FieldRow("Address", () =>
        {
            var scale = ImGuiHelpers.GlobalScale;

            DrawWorldCombo(venue, 150f * scale);
            ImGui.SameLine();

            ImGui.SetNextItemWidth(140f * scale);
            var district = string.IsNullOrWhiteSpace(venue.District) ? "district" : venue.District;
            if (ImGui.BeginCombo("##district", district))
            {
                if (ImGui.Selectable("(none)##nodistrict", string.IsNullOrWhiteSpace(venue.District)))
                {
                    venue.District = string.Empty;
                    Save();
                }

                foreach (var option in Districts.Names)
                {
                    if (ImGui.Selectable(option + "##" + option, venue.District == option))
                    {
                        venue.District = option;
                        Save();
                    }
                }

                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(64f * scale);
            var ward = venue.Ward;
            if (ImGui.InputInt("##ward", ref ward, 1, 5))
            {
                venue.Ward = Math.Clamp(ward, 0, Districts.MaxWard);
                MarkDirty();
            }

            CommitEdit();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Ward 1-30. 0 means unknown.");

            if (venue.Kind != PropertyKind.Apartment)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(64f * scale);
                var plot = venue.Plot;
                if (ImGui.InputInt("##plot", ref plot, 1, 5))
                {
                    venue.Plot = Math.Clamp(plot, 0, Districts.MaxPlot);
                    MarkDirty();
                }

                CommitEdit();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Plot 1-60. 0 means unknown.");
            }

            var kind = (int)venue.Kind;
            ImGui.SetNextItemWidth(110f * scale);
            if (ImGui.Combo("##kind", ref kind, KindNames))
            {
                venue.Kind = (PropertyKind)kind;
                Save();
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip("A house plot, an apartment, or an FC room inside a house.");

            if (venue.Kind != PropertyKind.House)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(90f * scale);
                var unit = venue.Unit;
                if (ImGui.InputInt("##unit", ref unit, 1, 10))
                {
                    venue.Unit = Math.Clamp(unit, 0, Address.MaxUnit);
                    MarkDirty();
                }

                CommitEdit();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(venue.Kind == PropertyKind.Apartment
                        ? "Apartment number. 0 means unknown. The travel command needs 1-99: Lifestream reads two digits."
                        : "FC room number. 0 means unknown.");
            }

            if (venue.Kind == PropertyKind.Apartment)
            {
                ImGui.SameLine();
                var subdivision = venue.Subdivision;
                if (ImGui.Checkbox("Subdivision", ref subdivision))
                {
                    venue.Subdivision = subdivision;
                    Save();
                }

                if (ImGui.IsItemHovered()) ImGui.SetTooltip("The apartment building in the ward's subdivision.");
            }

            ImGui.TextDisabled(venue.Kind == PropertyKind.Apartment
                ? "The address is optional - district, ward and apartment number (1-99) build the travel command."
                : "The address is optional - district, ward and plot build the travel command.");

            var warning = worlds().DataCentreWarning(venue.World, currentWorld());
            if (warning is not null) ImGui.TextUnformatted(warning);
        });

        // ---- website
        FieldRow("Website", () =>
        {
            ImGui.SetNextItemWidth(-90f * ImGuiHelpers.GlobalScale);
            var website = venue.Website;
            if (ImGui.InputTextWithHint("##website", "https://", ref website, UrlMax))
            {
                venue.Website = website;
                MarkDirty();
            }

            CommitEdit();
            ImGui.SameLine();
            if (ImGui.Button("Open##website")) OpenLink(venue.Website);

            ImGui.SameLine();
            if (ImGui.Button("Copy##website")) Copy(venue.Website, "Website copied.");
        });

        // ---- discord
        FieldRow("Discord", () =>
        {
            ImGui.SetNextItemWidth(-90f * ImGuiHelpers.GlobalScale);
            var discord = venue.Discord;
            if (ImGui.InputTextWithHint("##discord", "https://discord.gg/", ref discord, UrlMax))
            {
                venue.Discord = discord;
                MarkDirty();
            }

            CommitEdit();
            ImGui.SameLine();
            if (ImGui.Button("Open##discord")) OpenLink(venue.Discord);

            ImGui.SameLine();
            if (ImGui.Button("Copy##discord")) Copy(venue.Discord, "Discord invite copied.");
        });

        // ---- hours
        FieldRow("Opens", () => DrawHourRow(venue, true, row));

        FieldRow("Closes", () => DrawHourRow(venue, false, row));

        FieldRow("Days", () => DrawDays(venue));

        FieldRow("Schedule", () =>
        {
            if (row is null) return;

            if (!row.Known)
            {
                ImGui.TextUnformatted(row.Error);
                return;
            }

            var text = row.OwnOpenText + "-" + row.OwnCloseText + " " + row.OwnZoneText +
                       "   ->   " + row.BoardOpenText + "-" + row.BoardCloseText +
                       (row.BoardDayText.Length > 0 ? " " + row.BoardDayText : string.Empty) +
                       " " + row.BoardLabel +
                       "   (" + row.LengthText + ")";

            ImGui.TextUnformatted(text);
            ImGui.TextUnformatted(row.StatusText);
        });

        // ---- Doorbell14 (only while it is loaded)
        if (DoorbellStats is { } ask && ask(venue, out var opens))
        {
            FieldRow("Doorbell14", () =>
            {
                ImGui.TextUnformatted(LedgerLink.Describe(opens, DateTimeOffset.UtcNow, ZoneBook.Resolve(config.BoardZone), config.Use24Hour));
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Your venue opens logged by Doorbell14 at this address (/db14, History tab).");
            });
        }

        // ---- notes
        FieldRow("Notes", () =>
        {
            var notes = venue.Notes;
            if (ImGui.InputTextMultiline("##notes", ref notes, NoteMax, new Vector2(-1, 84f * ImGuiHelpers.GlobalScale)))
            {
                venue.Notes = notes;
                MarkDirty();
            }

            CommitEdit();
        });

        ImGui.EndTable();
    }

    private void DrawHourRow(Venue venue, bool open, VenueRow? row)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var text = open ? venue.OpenTime : venue.CloseTime;

        ImGui.SetNextItemWidth(78f * scale);
        if (ImGui.InputTextWithHint(open ? "##opentime" : "##closetime", "20:00", ref text, TimeMax))
        {
            if (open) venue.OpenTime = text;
            else venue.CloseTime = text;
            MarkDirty();
        }

        if (ImGui.IsItemDeactivatedAfterEdit()) Save();

        if (ClockText.FieldError(text, closing: !open) is { } error && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(error);
        }

        ImGui.SameLine();
        DrawZoneCombo(open ? "##openzone" : "##closezone", open ? venue.OpenZone : venue.CloseZone, id =>
        {
            if (open) venue.OpenZone = id;
            else venue.CloseZone = id;
        });

        if (open && row is { Known: true })
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(" + row.LengthText + " session)");
        }
    }

    /// <summary>Seven toggles, Monday first. The days are the opening zone's: Friday 22:00 ET is Friday's session.</summary>
    private void DrawDays(Venue venue)
    {
        foreach (var day in Weekdays.Order)
        {
            var on = Weekdays.Includes(venue.Days, day);
            if (ImGui.Checkbox(Weekdays.Short(day) + "##day" + (int)day, ref on))
            {
                venue.Days = Weekdays.Set(venue.Days, day, on);
                Save();
            }

            ImGui.SameLine();
        }

        var zone = ZoneBook.Resolve(venue.OpenZone);
        ImGui.TextDisabled("(" + ZoneBook.Label(zone) + " days)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Days are read in the opening time's zone: a Friday 22:00-02:00 session is Friday's,\n" +
                             "even where it is already Saturday on your clock.");
        }
    }

    /// <summary>Zone picker: empty id means the system zone. <paramref name="set"/> receives the chosen id; Save follows.</summary>
    private void DrawZoneCombo(string id, string currentId, Action<string> set)
    {
        var zone = ZoneBook.Resolve(currentId);
        var at = DateTimeOffset.UtcNow;
        var preview = (string.IsNullOrWhiteSpace(currentId) ? "System - " : string.Empty) + ZoneBook.Describe(zone, at);

        ImGui.SetNextItemWidth(272f * ImGuiHelpers.GlobalScale);
        ImGui.PushID(id);

        if (ImGui.BeginCombo("##zonecombo", preview))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##zonefilter", "filter zones", ref zoneFilter, 32);

            if (ImGui.Selectable("System - " + ZoneBook.SystemDescription(at) + "##system", string.IsNullOrWhiteSpace(currentId)))
            {
                SetZone(set, string.Empty);
            }

            foreach (var common in ZoneBook.Common)
            {
                var candidate = ZoneBook.ResolveOrNull(common);
                if (candidate is null) continue;
                if (!ZoneMatches(zoneFilter, common, candidate)) continue;

                if (ImGui.Selectable(ZoneBook.Describe(candidate, at) + "##c_" + common,
                        string.Equals(ZoneBook.IanaId(zone), common, StringComparison.OrdinalIgnoreCase)))
                {
                    SetZone(set, ZoneBook.IanaId(candidate));
                }
            }

            ImGui.Separator();

            foreach (var candidate in Zones())
            {
                var iana = ZoneBook.IanaId(candidate);
                if (!ZoneMatches(zoneFilter, iana, candidate)) continue;

                if (ImGui.Selectable(ZoneBook.Describe(candidate, at) + "##z_" + iana,
                        string.Equals(ZoneBook.IanaId(zone), iana, StringComparison.OrdinalIgnoreCase)))
                {
                    SetZone(set, iana);
                }
            }

            ImGui.EndCombo();
        }
        else if (zoneFilter.Length > 0)
        {
            zoneFilter = string.Empty;
        }

        ImGui.PopID();
    }

    private static bool ZoneMatches(string filter, string iana, TimeZoneInfo zone)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        filter = filter.Trim();

        return iana.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
               zone.Id.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
               ZoneBook.Label(zone).Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<TimeZoneInfo> Zones()
    {
        if (allZones is not null) return allZones;

        var now = DateTimeOffset.UtcNow;
        allZones = TimeZoneInfo.GetSystemTimeZones()
            .OrderBy(z => z.GetUtcOffset(now))
            .ThenBy(z => ZoneBook.IanaId(z), StringComparer.OrdinalIgnoreCase)
            .ToList();

        return allZones;
    }

    private void SetZone(Action<string> set, string id)
    {
        set(id);
        zoneFilter = string.Empty;
        Save();
    }

    private void DrawTravelLine(Venue venue)
    {
        var command = Travel.Command(venue);
        var preview = Travel.Preview(venue);

        if (command is not null)
        {
            ImGui.TextUnformatted(preview);
        }
        else
        {
            ImGui.TextDisabled(preview);
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(preview.Length == 0))
        {
            if (ImGui.Button("Copy travel##travel"))
            {
                Copy(preview, command is null ? "Location copied." : "Lifestream command copied.");
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(command is null
                ? "Copies the location text. Add district, ward and plot (or apartment number) for a /li command."
                : "Paste into chat: Lifestream teleports there.");
        }

        if (command is not null && venue.Kind == PropertyKind.FcRoom)
        {
            ImGui.TextDisabled("The command goes to the house; the FC room" +
                               (venue.Unit > 0 ? " (" + venue.Unit.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty) +
                               " is inside.");
        }
    }

    private void FieldRow(string label, Action body)
    {
        ImGui.TableNextRow();

        ImGui.TableSetColumnIndex(0);
        ImGui.TextDisabled(label);

        ImGui.TableSetColumnIndex(1);
        body();
    }

    // ------------------------------------------------------------------ board

    private void DrawBoard(BoardView board)
    {
        var avail = ImGui.GetContentRegionAvail();
        var height = MathF.Max(160f, avail.Y - 44f * ImGuiHelpers.GlobalScale);

        using var child = ImRaii.Child("##board", new Vector2(0, height), true);
        if (!child.Success) return;

        Section("Board");

        var use24 = config.Use24Hour;
        if (ImGui.Checkbox("24h", ref use24))
        {
            config.Use24Hour = use24;
            Save();
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Show every time on this board as 24-hour or 12-hour.");

        ImGui.SameLine();
        DrawFilterBar(false);

        ImGui.TextDisabled("Every venue's hours projected onto " + board.BoardZoneText + ". The line marks now.");

        if (board.Rows.Count == 0)
        {
            ImGui.TextDisabled("Nothing to show yet - add a venue in the Ledger tab.");
            return;
        }

        var shownRows = boardRows.Get(board, boardCache.Sorted(), show, tagFilter, string.Empty, ListSort.Ledger, editVersion);
        if (shownRows.Count == 0)
        {
            ImGui.TextDisabled("No venue matches the filter.");
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp |
                                      ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.NoPadOuterX;

        if (!ImGui.BeginTable("##boardtable", 6, flags)) return;

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TableSetupColumn("Venue", ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn("Hours", ImGuiTableColumnFlags.WidthFixed, 132f * scale);
        ImGui.TableSetupColumn("Your time", ImGuiTableColumnFlags.WidthFixed, 120f * scale);
        ImGui.TableSetupColumn("Length", ImGuiTableColumnFlags.WidthFixed, 56f * scale);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("Today", ImGuiTableColumnFlags.WidthFixed, 170f * scale);
        ImGui.TableHeadersRow();

        foreach (var row in shownRows)
        {
            ImGui.TableNextRow();
            ImGui.PushID(row.Venue.Id);

            ImGui.TableSetColumnIndex(0);
            ImGui.TextUnformatted((row.Venue.Favourite ? "* " : string.Empty) + row.Venue.DisplayName);
            if ((row.Venue.Days & Weekdays.All) != Weekdays.All) ImGui.TextDisabled(row.DaysText);

            ImGui.TableSetColumnIndex(1);
            if (row.Known)
            {
                ImGui.TextUnformatted(row.OwnOpenText + "-" + row.OwnCloseText + " " + row.OwnZoneText);
            }
            else
            {
                ImGui.TextUnformatted("-");
            }

            ImGui.TableSetColumnIndex(2);
            if (row.Known)
            {
                ImGui.TextUnformatted(row.BoardOpenText + "-" + row.BoardCloseText +
                                      (row.BoardDayText.Length > 0 ? " " + row.BoardDayText : string.Empty));
            }
            else
            {
                ImGui.TextUnformatted(row.Error);
            }

            ImGui.TableSetColumnIndex(3);
            ImGui.TextUnformatted(row.Known ? row.LengthText : "-");

            ImGui.TableSetColumnIndex(4);
            ImGui.TextUnformatted(row.StatusText);

            ImGui.TableSetColumnIndex(5);
            DrawDayStrip(row, board, 160f * scale, 16f * scale);

            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private static void DrawDayStrip(VenueRow row, BoardView board, float width, float height)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width, height));

        var topLeft = pos;
        var bottomRight = pos + new Vector2(width, height);

        draw.AddRectFilled(topLeft, bottomRight, ImGui.GetColorU32(ImGuiCol.FrameBg));
        draw.AddRect(topLeft, bottomRight, ImGui.GetColorU32(ImGuiCol.Border));

        var span = (board.DayEnd - board.DayStart).TotalSeconds;
        if (span <= 0) return;

        // Gridlines at real local 06/12/18, which drift off the quarter marks on a 23 or 25 hour day.
        var boardDate = TimeZoneInfo.ConvertTime(board.DayStart, board.BoardZone).Date;
        for (var hour = 6; hour < 24; hour += 6)
        {
            var at = ZoneBook.AtLocal(boardDate.AddHours(hour), board.BoardZone);
            var x = pos.X + width * (float)((at - board.DayStart).TotalSeconds / span);
            draw.AddLine(new Vector2(x, topLeft.Y + 1f), new Vector2(x, bottomRight.Y - 1f),
                ImGui.GetColorU32(ImGuiCol.Separator));
        }

        foreach (var (start, end) in row.Segments)
        {
            var x0 = (float)((start - board.DayStart).TotalSeconds / span) * width;
            var x1 = (float)((end - board.DayStart).TotalSeconds / span) * width;
            var from = new Vector2(topLeft.X + Math.Clamp(x0, 0f, width - 1f), topLeft.Y + 2f);
            var to = new Vector2(topLeft.X + Math.Clamp(x1, 1f, width), bottomRight.Y - 2f);
            if (to.X <= from.X) continue;

            // Only the piece holding now takes the accent; last night's tail and tonight's later session stay grey.
            draw.AddRectFilled(from, to, ImGui.GetColorU32(Board.SegmentLive((start, end), board.Now) ? ImGuiCol.ButtonActive : ImGuiCol.ButtonHovered));
        }

        var nowX = (float)((board.Now - board.DayStart).TotalSeconds / span) * width;
        if (nowX is >= 0f && nowX <= width)
        {
            draw.AddLine(new Vector2(topLeft.X + nowX, topLeft.Y), new Vector2(topLeft.X + nowX, bottomRight.Y),
                ImGui.GetColorU32(ImGuiCol.Text), 1.5f);
        }
    }

    // ------------------------------------------------------------------ export

    private void DrawExport()
    {
        var options = new ExportOptions
        {
            IncludeTravel = config.IncludeTravelInExport,
            IncludeNotes = config.IncludeNotesInExport,
        };

        var text = boardCache.Export(options);

        Section("Export");

        var includeTravel = config.IncludeTravelInExport;
        if (ImGui.Checkbox("Include travel commands", ref includeTravel))
        {
            config.IncludeTravelInExport = includeTravel;
            Save();
        }

        ImGui.SameLine();
        var includeNotes = config.IncludeNotesInExport;
        if (ImGui.Checkbox("Include notes", ref includeNotes))
        {
            config.IncludeNotesInExport = includeNotes;
            Save();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("24-hour is set on the board.");

        ImGui.Spacing();

        var avail = ImGui.GetContentRegionAvail();
        var height = MathF.Max(120f, avail.Y - 96f * ImGuiHelpers.GlobalScale);

        using (var preview = ImRaii.Child("##exportpreview", new Vector2(0, height), true))
        {
            if (preview.Success)
            {
                ImGui.PushTextWrapPos(0f);
                ImGui.TextUnformatted(text);
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.Spacing();

        if (ImGui.Button("Copy list", new Vector2(120f * ImGuiHelpers.GlobalScale, 0)))
        {
            Copy(text, "Full venue list copied.");
        }

        ImGui.SameLine();
        if (ImGui.Button("Save .txt", new Vector2(120f * ImGuiHelpers.GlobalScale, 0)))
        {
            var path = export(text);
            if (path is null)
            {
                Flash("Writing the file failed - see /xllog.");
            }
            else
            {
                lastExportPath = path;
                Flash("Saved to " + path);
            }
        }

        if (lastExportPath.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(lastExportPath);
        }
    }

    // ------------------------------------------------------------------ settings

    private void DrawSettings(BoardView board)
    {
        Section("Settings");

        ImGui.TextUnformatted("Compare in");
        ImGui.SameLine(150f * ImGuiHelpers.GlobalScale);
        DrawZoneCombo("##boardzone", config.BoardZone, id => config.BoardZone = id);
        ImGui.TextDisabled("The clock the Board, the \"your time\" column, the export and /venue list convert into.");

        ImGui.Spacing();
        ImGui.TextUnformatted("New venues start in");
        ImGui.SameLine(150f * ImGuiHelpers.GlobalScale);
        DrawZoneCombo("##newvenuezone", config.NewVenueZone, id => config.NewVenueZone = id);
        ImGui.TextDisabled("The opening and closing zone a venue made with New venue begins with. Existing venues keep theirs.");

        ImGui.Spacing();
        var use24 = config.Use24Hour;
        if (ImGui.Checkbox("24-hour clock", ref use24))
        {
            config.Use24Hour = use24;
            Save();
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Board clock now: " + board.BoardZoneText);

        Section("Opens-soon alerts");

        var alerts = config.AlertsEnabled;
        if (ImGui.Checkbox("Alert before a favourite opens", ref alerts))
        {
            config.AlertsEnabled = alerts;
            Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Once per session, shown only to you (nothing is sent). Mark venues with Favourite in the Ledger.");

        using (ImRaii.Disabled(!config.AlertsEnabled))
        {
            ImGui.SetNextItemWidth(110f * ImGuiHelpers.GlobalScale);
            var minutes = config.AlertMinutes;
            if (ImGui.InputInt("minutes before##alertminutes", ref minutes, 1, 5))
            {
                config.AlertMinutes = AlertPlanner.ClampLead(minutes);
                MarkDirty();
            }

            CommitEdit();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("How long before opening the alert fires (1-" +
                                 AlertPlanner.MaxLeadMinutes.ToString(CultureInfo.InvariantCulture) + ").");

            ImGui.SetNextItemWidth(180f * ImGuiHelpers.GlobalScale);
            var channel = (int)config.AlertChannel;
            if (ImGui.Combo("shown as##alertchannel", ref channel, ChannelNames))
            {
                config.AlertChannel = (AlertChannel)channel;
                Save();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("A Dalamud toast, a line in your own chat log (not sent to anyone), or both.");
        }
    }

    // ------------------------------------------------------------------ import

    private void DrawImport(DateTimeOffset now)
    {
        Section("Import");
        ImGui.TextDisabled("Paste text from this app's Export, or listing lines like \"Club Nebula - Fri 9pm-1am ET\". " +
                           "Nothing changes until you press Apply.");

        var scale = ImGuiHelpers.GlobalScale;
        var avail = ImGui.GetContentRegionAvail();
        var boxHeight = importPreview is null ? MathF.Max(120f, avail.Y - 80f * scale) : 110f * scale;

        if (ImGui.InputTextMultiline("##importtext", ref importText, 65536, new Vector2(-1, boxHeight)))
            importPreview = null;

        if (ImGui.Button("Preview", new Vector2(100f * scale, 0)))
            importPreview = Importer.Preview(importText, config.Venues, now);

        ImGui.SameLine();
        if (ImGui.Button("Clear", new Vector2(80f * scale, 0)))
        {
            importText = string.Empty;
            importPreview = null;
        }

        var preview = importPreview;
        if (preview is null) return;

        ImGui.SameLine();
        ImGui.TextDisabled((preview.Format == ImportFormat.Export ? "Venue Ledger export: " : "Listing lines: ") +
                           preview.Count(ImportKind.New).ToString(CultureInfo.InvariantCulture) + " new, " +
                           preview.Count(ImportKind.Changed).ToString(CultureInfo.InvariantCulture) + " changed, " +
                           preview.Count(ImportKind.Duplicate).ToString(CultureInfo.InvariantCulture) + " already in the ledger, " +
                           preview.Problems.Count.ToString(CultureInfo.InvariantCulture) + " refused.");

        var listHeight = MathF.Max(80f, ImGui.GetContentRegionAvail().Y - 40f * scale);
        using (var list = ImRaii.Child("##importpreview", new Vector2(0, listHeight), true))
        {
            if (list.Success)
            {
                for (var i = 0; i < preview.Items.Count; i++)
                {
                    var item = preview.Items[i];
                    ImGui.PushID(i);

                    if (item.Kind == ImportKind.Duplicate)
                    {
                        ImGui.TextDisabled("already in the ledger - " + item.Venue.DisplayName);
                    }
                    else
                    {
                        var selected = item.Selected;
                        var label = (item.Kind == ImportKind.New ? "add - " : "overwrite - ") + item.Venue.DisplayName;
                        if (ImGui.Checkbox(label, ref selected)) item.Selected = selected;

                        if (ImGui.IsItemHovered())
                        {
                            ImGui.SetTooltip(item.Kind == ImportKind.New
                                ? "Adds this venue."
                                : "Replaces only the listed fields of your existing venue; everything else stays.");
                        }

                        if (item.Kind == ImportKind.Changed)
                        {
                            ImGui.SameLine();
                            ImGui.TextDisabled("changes: " + string.Join(", ", item.Changes));
                        }
                    }

                    ImGui.Indent(24f * scale);
                    ImGui.TextDisabled(ImportSummary(item.Venue));
                    if (item.Note.Length > 0) ImGui.TextDisabled(item.Note);
                    ImGui.Unindent(24f * scale);

                    ImGui.PopID();
                }

                if (preview.Problems.Count > 0)
                {
                    ImGui.Spacing();
                    ImGui.TextUnformatted("Refused (nothing was guessed):");
                    foreach (var problem in preview.Problems) ImGui.TextWrapped(problem);
                }
            }
        }

        var ticked = preview.Items.Count(i => i.Selected && i.Kind != ImportKind.Duplicate);
        using (ImRaii.Disabled(ticked == 0))
        {
            if (ImGui.Button("Apply " + ticked.ToString(CultureInfo.InvariantCulture) + " ticked", new Vector2(140f * scale, 0)))
            {
                var applied = Importer.Apply(preview, config);
                Save();
                importPreview = Importer.Preview(importText, config.Venues, now);
                Flash("Imported " + applied.ToString(CultureInfo.InvariantCulture) + (applied == 1 ? " venue." : " venues."));
            }
        }
    }

    private static string ImportSummary(Venue venue)
    {
        var hours = venue.OpenTime + "-" + venue.CloseTime + " " +
                    (venue.OpenZone == venue.CloseZone ? venue.OpenZone : venue.OpenZone + " -> " + venue.CloseZone);
        return hours + " | " + Weekdays.Describe(venue.Days);
    }

    // ------------------------------------------------------------------ footer

    private void DrawFooter()
    {
        ImGui.Spacing();
        ImGui.Separator();

        var scale = ImGuiHelpers.GlobalScale;

        if (ImGui.Button("New venue", new Vector2(120f * scale, 0)))
        {
            config.AddVenue();
            Save();
            Flash("Venue added.");
        }

        var venue = config.Selected;
        var armed = deleteConfirm.IsArmed(config.SelectedId);

        ImGui.SameLine();
        using (ImRaii.Disabled(venue is null))
        {
            if (ImGui.Button("Duplicate", new Vector2(100f * scale, 0)) && venue is not null)
            {
                var copyOf = venue.Copy();
                config.Venues.Insert(config.Venues.IndexOf(venue) + 1, copyOf);
                config.SelectedId = copyOf.Id;
                Save();
                Flash("Venue duplicated.");
            }

            ImGui.SameLine();

            if (!armed)
            {
                if (ImGui.Button("Delete", new Vector2(80f * scale, 0)) && venue is not null)
                {
                    deleteConfirm.Arm(venue);
                }
            }
            else if (ImGui.Button("Confirm delete", new Vector2(120f * scale, 0)))
            {
                // Only the venue Delete was pressed on, and only while it is still selected.
                if (deleteConfirm.Take(config) is { } target)
                {
                    undo.Delete(config, target);
                    Save();
                    Flash("Venue deleted.");
                }
            }

            if (armed)
            {
                ImGui.SameLine();
                if (ImGui.Button("Cancel", new Vector2(70f * scale, 0)))
                {
                    deleteConfirm.Disarm();
                }
            }
        }

        if (undo.CanUndo && !armed)
        {
            ImGui.SameLine();
            if (ImGui.Button("Undo delete", new Vector2(110f * scale, 0)))
            {
                var restored = undo.Restore(config);
                Save();
                if (restored is not null) Flash("Restored " + restored.DisplayName + ".");
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Bring back " + undo.Name + ". Only the last delete, kept until the plugin unloads.");
        }

        if (dirty)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("unsaved");
        }

        if (flash.Length > 0 && DateTime.UtcNow < flashUntil)
        {
            ImGui.SameLine();
            ImGui.TextUnformatted(flash);
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Section heading in the stock style - these bindings ship no SeparatorText.</summary>
    private static void Section(string label)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(label);
        ImGui.Separator();
    }

    private void MarkDirty()
    {
        editVersion++;
        dirty = true;
        dirtySince = DateTime.UtcNow;
    }

    private void CommitEdit()
    {
        if (!ImGui.IsItemDeactivatedAfterEdit()) return;
        Save();
    }

    private void Copy(string text, string message)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            Flash("Nothing to copy.");
            return;
        }

        copy(text.Trim());
        Flash(message);
    }

    private void OpenLink(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            Flash("Nothing to open.");
            return;
        }

        var target = Links.Normalize(url);
        if (target is null)
        {
            Flash("Only web (http/https) and discord:// links open.");
            return;
        }

        try
        {
            Util.OpenLink(target);
        }
        catch (Exception)
        {
            Flash("Could not open that link.");
        }
    }

    private void Flash(string message)
    {
        flash = message;
        flashUntil = DateTime.UtcNow.AddSeconds(4);
    }

    private void Save()
    {
        editVersion++;
        dirty = false;
        save();
    }
}
