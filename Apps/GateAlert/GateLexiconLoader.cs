using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using KosHome.Apps.GateAlert.Core;
using Lumina.Excel.Sheets;

namespace KosHome.Apps.GateAlert;

/// <summary>
/// Reads the attendant's words in the client's language from the game's own sheets, so a Japanese, German or
/// French client is read too. Read-only sheet access; any failure falls back to the English constants.
///
/// Row ids, checked in the installed client's sheets (Lumina) and on xivapi v2:
///   ENpcResident 1010448 = the Gold Saucer attendant (Singular "Gold Saucer attendant").
///   GoldSaucerTextData 91/71/161/171/181 = Cliffhanger / Any Way the Wind Blows / Leap of Faith / Air Force One /
///   The Slice Is Right.
///   NpcYell 2450 = the named start template, 2485 = the generic start, 6891 / 2451 / 2452 = entries closed /
///   concluded / main-stage entries closed.
/// Unverified: that the chat sender on a non-English client is that ENpcResident name (only the English one is
/// known to match the line's sender); see README.
/// </summary>
internal static class GateLexiconLoader
{
    private static readonly (uint Row, string Canonical)[] GateNameRows =
    [
        (91, "Cliffhanger"),
        (71, "Any Way the Wind Blows"),
        (161, "Leap of Faith"),
        (171, "Air Force One"),
        (181, "The Slice Is Right"),
    ];

    private const uint AttendantRow = 1010448;
    private const uint NamedStartRow = 2450;
    private const uint GenericStartRow = 2485;
    private static readonly uint[] EndRows = [6891, 2451, 2452];

    public static GateLexicon Load(IDataManager data, IPluginLog log)
    {
        try
        {
            string? attendant = null;
            if (data.GetExcelSheet<ENpcResident>().TryGetRow(AttendantRow, out var npc))
                attendant = npc.Singular.ExtractText();

            var names = new List<KeyValuePair<string, string>>();
            var gst = data.GetExcelSheet<GoldSaucerTextData>();
            foreach (var (row, canonical) in GateNameRows)
                if (gst.TryGetRow(row, out var text))
                    names.Add(new(canonical, text.Text.ExtractText()));

            var yells = data.GetExcelSheet<NpcYell>();
            string Yell(uint row) => yells.TryGetRow(row, out var y) ? y.Text.ExtractText() : string.Empty;

            IReadOnlyList<string> places = yells.TryGetRow(NamedStartRow, out var start)
                ? GateLexicon.SwitchCases(start.Text.ToMacroString(), "lnum1")
                : [];

            var lexicon = GateLexicon.WithClientText(attendant, names, [Yell(GenericStartRow)], EndRows.Select(Yell), places);
            log.Debug($"GateAlert: client text loaded ({lexicon.Attendants.Count} sender names, {lexicon.GateNames.Count} GATE names, {lexicon.Locations.Count} places)");
            return lexicon;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "GateAlert: could not read the client's GATE text; using English only");
            return GateLexicon.English;
        }
    }
}
