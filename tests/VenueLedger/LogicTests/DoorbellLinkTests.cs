using System;
using System.Collections.Generic;
using System.Linq;
using KosHome.Apps.VenueLedger;

namespace KosHome.Apps.VenueLedger.LogicTests;

/// <summary>
/// The Doorbell14 link. The JSON literals are what Doorbell14 0.5.0 sends and expects (its Core/Ledger.cs, captured
/// 2026-12-20), so a change on either side that breaks the contract fails here.
/// </summary>
internal static partial class Program
{
    private const string GobletPlot8 = "{\"World\":\"Ultros\",\"District\":\"The Goblet\",\"Ward\":12,\"Plot\":8,\"Kind\":0,\"Unit\":0,\"Subdivision\":false}";
    private const string GobletRoom3 = "{\"World\":\"Ultros\",\"District\":\"The Goblet\",\"Ward\":12,\"Plot\":8,\"Kind\":2,\"Unit\":3,\"Subdivision\":false}";
    private const string MistFlat41 = "{\"World\":\"Ultros\",\"District\":\"Mist\",\"Ward\":5,\"Plot\":0,\"Kind\":1,\"Unit\":41,\"Subdivision\":true}";

    private static void DoorbellLink()
    {
        var now = new DateTimeOffset(2026, 12, 20, 21, 30, 0, TimeSpan.Zero);

        // ---- addresses
        var a = LedgerLink.ParseAddress(GobletPlot8);
        Eq(a?.District, "The Goblet", "district kept canonical");
        Eq(LedgerLink.ParseAddress(GobletPlot8.Replace("The Goblet", "goblet"))?.District, "The Goblet", "a district alias folds onto the canonical name");
        Eq(LedgerLink.ParseAddress(GobletPlot8.Replace("The Goblet", "Gob")), null, "a partial district is no address");
        Eq(LedgerLink.ParseAddress(GobletPlot8.Replace("\"Ward\":12", "\"Ward\":31")), null, "ward 31 is out of range");
        Eq(LedgerLink.ParseAddress(GobletPlot8.Replace("\"Plot\":8", "\"Plot\":61")), null, "plot 61 is out of range");
        Eq(LedgerLink.ParseAddress(GobletPlot8.Replace("\"Kind\":0", "\"Kind\":7")), null, "unknown kind");
        Eq(LedgerLink.ParseAddress(GobletRoom3.Replace("\"Unit\":3", "\"Unit\":0")), null, "an FC room needs its number");
        Eq(LedgerLink.ParseAddress("{"), null, "broken JSON");
        Eq(LedgerLink.ParseAddress(""), null, "empty");

        // ---- add
        var config = new Configuration();
        var id = LedgerLink.Add(config, GobletPlot8, "  Moonlit\u0007 Lounge ", out var added);
        Eq(id is { Length: > 0 } && added is not null, true, "Doorbell14 adds a venue");
        Eq(added!.Name, "Moonlit Lounge", "name trimmed, control characters dropped");
        Eq((added.World, added.District, added.Ward, added.Plot, added.Kind, added.Unit), ("Ultros", "The Goblet", 12, 8, PropertyKind.House, 0), "address fields");
        Eq(added.Location, "World Ultros · The Goblet · Ward 12 · Plot 8", "location line filled from the address");
        Eq(config.SelectedId, id, "the new venue is selected, ready to edit");
        Eq(LedgerLink.Add(config, GobletPlot8, "Other", out var none), id, "same address again: the same venue");
        Eq(none is null && config.Venues.Count == 1, true, "no duplicate");
        Eq(LedgerLink.Add(config, GobletRoom3, " ", out _), null, "a blank name is refused");
        Eq(LedgerLink.Add(config, "{", "x", out _), null, "a bad address is refused");
        Eq(LedgerLink.Add(config, GobletRoom3, new string('x', 100), out var longName)!.Length > 0 && longName!.Name.Length == 64, true, "name capped at the editor's 64");
        config.Remove(longName!);
        var flatId = LedgerLink.Add(config, MistFlat41, "Flat 41", out var flat);
        Eq((flat!.Kind, flat.Unit, flat.Subdivision, flat.Ward, flat.Plot), (PropertyKind.Apartment, 41, true, 5, 0), "apartment fields");

        // ---- find
        added.OpenTime = "21:00"; added.CloseTime = "01:00"; added.OpenZone = added.CloseZone = "UTC"; added.Days = Weekdays.All;
        Eq(LedgerLink.Find(config.Venues, a!, now)?.Id, id, "found by address");
        Eq(LedgerLink.Find(config.Venues, LedgerLink.ParseAddress(GobletRoom3)!, now)?.Id, id, "an FC room with no entry of its own: its house");
        Eq(LedgerLink.Find(config.Venues, LedgerLink.ParseAddress(GobletPlot8.Replace("Ultros", "ULTROS"))!, now)?.Id, id, "world in any case");
        Eq(LedgerLink.Find(config.Venues, LedgerLink.ParseAddress(GobletPlot8.Replace("\"Plot\":8", "\"Plot\":9"))!, now), null, "next plot: none");
        Eq(LedgerLink.Find(config.Venues, LedgerLink.ParseAddress(MistFlat41)!, now)?.Id, flatId, "apartment found");
        Eq(LedgerLink.Find(config.Venues, LedgerLink.ParseAddress(MistFlat41.Replace("true", "false"))!, now), null, "the other apartment building: none");
        var room = LedgerLink.Add(config, GobletRoom3, "Room Three", out _);
        Eq(LedgerLink.Find(config.Venues, LedgerLink.ParseAddress(GobletRoom3)!, now)?.Id, room, "an FC room with its own entry: that one");
        Eq(LedgerLink.Find(config.Venues, LedgerLink.ParseAddress(GobletRoom3.Replace("\"Unit\":3", "\"Unit\":4"))!, now)?.Id, id,
            "another room of that house: not room 3's entry, the house");
        // Two venues at one place: the one in its hours now wins over ledger order.
        var second = config.AddVenue();
        (second.Name, second.World, second.District, second.Ward, second.Plot) = ("Sunday Brunch", "Ultros", "The Goblet", 12, 8);
        (second.OpenTime, second.CloseTime, second.OpenZone, second.CloseZone) = ("10:00", "12:00", "UTC", "UTC");
        config.Venues.Remove(second);
        config.Venues.Insert(0, second);
        Eq(LedgerLink.Find(config.Venues, a!, now)?.Id, id, "two at one address: the one open now");
        Eq(LedgerLink.Find(config.Venues, a!, now.AddHours(14))?.Id, second.Id, "neither open: the first in ledger order");
        config.Venues.Remove(second);

        // ---- the reply Doorbell14 reads
        var reply = LedgerLink.Answer(config.Venues, GobletPlot8, now);
        Eq(reply, "{\"Id\":\"" + id + "\",\"Name\":\"Moonlit Lounge\",\"Open\":true,\"Opens\":\"2026-12-20T21:00:00+00:00\",\"Closes\":\"2026-12-21T01:00:00+00:00\"}", "reply shape and session");
        Eq(LedgerLink.Answer(config.Venues, GobletPlot8, now.AddHours(4)).Contains("\"Open\":false,\"Opens\":\"2026-12-21T21:00:00+00:00\""), true, "closed: the next session");
        added.OpenTime = "soon";
        Eq(LedgerLink.Answer(config.Venues, GobletPlot8, now).Contains("\"Open\":false,\"Opens\":null,\"Closes\":null"), true, "unreadable hours: not open, no times");
        added.OpenTime = "21:00";
        Eq(LedgerLink.Answer(config.Venues, "{}", now), string.Empty, "bad address: empty answer");

        // ---- the question VenueLedger asks Doorbell14, and its answer
        Eq(LedgerLink.AddressOf(added), GobletPlot8, "a house venue's question is Doorbell14's own address JSON");
        Eq(LedgerLink.AddressOf(flat), MistFlat41, "an apartment's question");
        flat.Plot = 12; // left over from editing it as a house first
        Eq(LedgerLink.AddressOf(flat), MistFlat41, "an apartment's question carries no plot");
        flat.Plot = 0;
        Eq(LedgerLink.AddressOf(new Venue { Name = "no address" }), null, "no address: nothing to ask");
        var stats = LedgerLink.ParseStats("{\"Count\":3,\"Running\":true,\"Last\":{\"OpenedAt\":\"2026-12-20T21:00:00+00:00\",\"ClosedAt\":null,\"Guests\":14,\"Peak\":11,\"Entries\":12,\"Inside\":9}}");
        Eq(LedgerLink.Describe(stats, now, TimeZoneInfo.Utc, true), "running since 21:00 · 9 guests inside, 14 so far, peak 11 · 3 opens", "running line");
        var closed = LedgerLink.ParseStats("{\"Count\":1,\"Running\":false,\"Last\":{\"OpenedAt\":\"2026-12-20T21:00:00+00:00\",\"ClosedAt\":\"2026-12-20T22:32:00+00:00\",\"Guests\":14,\"Peak\":11,\"Entries\":12,\"Inside\":0}}");
        Eq(LedgerLink.Describe(closed, now, TimeZoneInfo.Utc, false), "1 open · last 2026-12-20 9:00 PM, 1h 32m, 14 guests, peak 11", "closed line, 12-hour clock (ClockText.Format)");
        Eq(LedgerLink.Describe(LedgerLink.ParseStats(""), now, TimeZoneInfo.Utc, true), "No Doorbell14 opens here yet.", "no opens");
        Eq(LedgerLink.ParseStats("{"), null, "broken stats JSON");
    }
}
