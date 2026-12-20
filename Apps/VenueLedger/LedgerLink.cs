using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace KosHome.Apps.VenueLedger;

/// <summary>
/// The IPC contract with Doorbell14, version 1, kept free of Dalamud types so the offline harness runs it. Every
/// payload is a JSON string; Doorbell14 keeps the same shape (Doorbell14/Core/Ledger.cs).
/// <list type="bullet">
/// <item><c>KosHome.VenueLedger.ApiVersion</c> () -> int</item>
/// <item><c>KosHome.VenueLedger.FindByAddress</c> (address) -> venue reply, or "" when no ledger venue is there</item>
/// <item><c>KosHome.VenueLedger.AddVenue</c> (address, name) -> the venue id ("" when it could not be added)</item>
/// <item><c>Doorbell14.ApiVersion</c> () -> int</item>
/// <item><c>Doorbell14.OpensAt</c> (address) -> Doorbell14's opens there, or "" when it has none</item>
/// </list>
/// Address: <c>{"World","District","Ward","Plot","Kind","Unit","Subdivision"}</c>, Kind as <see cref="PropertyKind"/>.
/// </summary>
public static class LedgerLink
{
    public const int Version = 1;
    public const string ApiVersion = "KosHome.VenueLedger.ApiVersion";
    public const string FindByAddress = "KosHome.VenueLedger.FindByAddress";
    public const string AddVenue = "KosHome.VenueLedger.AddVenue";
    public const string DoorbellVersion = "Doorbell14.ApiVersion";
    public const string DoorbellOpensAt = "Doorbell14.OpensAt";

    /// <summary>Longest venue name taken over IPC: the editor's name field cap (MainWindow.NameMax).</summary>
    public const int NameMax = 64;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public sealed class AddressDto
    {
        public string World { get; set; } = string.Empty;
        public string District { get; set; } = string.Empty;
        public int Ward { get; set; }
        public int Plot { get; set; }
        public int Kind { get; set; }
        public int Unit { get; set; }
        public bool Subdivision { get; set; }
    }

    public sealed class VenueReply
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool Open { get; set; }
        public DateTimeOffset? Opens { get; set; }
        public DateTimeOffset? Closes { get; set; }
    }

    public sealed class StatsReply
    {
        public int Count { get; set; }
        public bool Running { get; set; }
        public LastOpen? Last { get; set; }
    }

    public sealed class LastOpen
    {
        public DateTimeOffset OpenedAt { get; set; }
        public DateTimeOffset? ClosedAt { get; set; }
        public int Guests { get; set; }
        public int Peak { get; set; }
        public int Entries { get; set; }
        public int Inside { get; set; }
    }

    /// <summary>
    /// Reads an address, folding the district onto its canonical name. Null for anything that cannot name exactly one
    /// place (unknown district, ward or plot out of range, unknown kind).
    /// </summary>
    public static AddressDto? ParseAddress(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        AddressDto? a;
        try
        {
            a = JsonSerializer.Deserialize<AddressDto>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (a is null || string.IsNullOrWhiteSpace(a.World) || Districts.Match(a.District) is not { } district) return null;
        if (a.Ward is < 1 or > Districts.MaxWard || !Enum.IsDefined(typeof(PropertyKind), a.Kind)) return null;
        var kind = (PropertyKind)a.Kind;
        if (kind != PropertyKind.Apartment && a.Plot is < 1 or > Districts.MaxPlot) return null;
        if (kind != PropertyKind.House && a.Unit is < 1 or > Address.MaxUnit) return null;
        a.World = a.World.Trim();
        a.District = district;
        if (kind == PropertyKind.House) a.Unit = 0;
        if (kind == PropertyKind.Apartment) a.Plot = 0;
        if (kind != PropertyKind.Apartment) a.Subdivision = false;
        return a;
    }

    /// <summary>The same place: an FC room is its own place, a workshop comes in as its house.</summary>
    public static bool IsAt(Venue v, AddressDto a)
    {
        if (!string.Equals(v.World?.Trim(), a.World, StringComparison.OrdinalIgnoreCase)) return false;
        if (Districts.Match(v.District) != a.District || v.Ward != a.Ward || (int)v.Kind != a.Kind) return false;
        return (PropertyKind)a.Kind switch
        {
            PropertyKind.House => v.Plot == a.Plot,
            PropertyKind.FcRoom => v.Plot == a.Plot && v.Unit == a.Unit,
            _ => v.Unit == a.Unit && v.Subdivision == a.Subdivision,
        };
    }

    /// <summary>
    /// The ledger venue at an address: the exact place first; for an FC room with no entry of its own, its house.
    /// Several venues at one place (say, different nights): the one in its hours now, else the first in ledger order.
    /// </summary>
    public static Venue? Find(IReadOnlyList<Venue> venues, AddressDto a, DateTimeOffset now)
    {
        var here = venues.Where(v => IsAt(v, a)).ToList();
        if (here.Count == 0 && (PropertyKind)a.Kind == PropertyKind.FcRoom)
        {
            var house = new AddressDto { World = a.World, District = a.District, Ward = a.Ward, Plot = a.Plot, Kind = (int)PropertyKind.House };
            here = venues.Where(v => IsAt(v, house)).ToList();
        }

        if (here.Count <= 1) return here.FirstOrDefault();
        return here.FirstOrDefault(v => Scheduler.Status(v, now).State == VenueState.Open) ?? here[0];
    }

    /// <summary>FindByAddress's reply for a found venue: its name and whether its hours say open now.</summary>
    public static string Reply(Venue v, DateTimeOffset now)
    {
        var status = Scheduler.Status(v, now);
        var known = string.IsNullOrEmpty(status.Error) && status.Session is not null;
        return JsonSerializer.Serialize(new VenueReply
        {
            Id = v.Id,
            Name = v.Name?.Trim() ?? string.Empty,
            Open = known && status.State == VenueState.Open,
            Opens = known ? status.Session!.Opens : null,
            Closes = known ? status.Session!.Closes : null,
        });
    }

    /// <summary>The whole FindByAddress answer: "" for a bad address or no venue there.</summary>
    public static string Answer(IReadOnlyList<Venue> venues, string? json, DateTimeOffset now) =>
        ParseAddress(json) is { } a && Find(venues, a, now) is { } v ? Reply(v, now) : string.Empty;

    /// <summary>
    /// AddVenue: a venue at the exact address, unless one is already there (its id comes back and nothing is added).
    /// Null for a bad address or a blank name. <paramref name="added"/> is the new venue, or null.
    /// </summary>
    public static string? Add(Configuration config, string? addressJson, string? name, out Venue? added)
    {
        added = null;
        if (ParseAddress(addressJson) is not { } a) return null;
        name = new string((name ?? string.Empty).Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (name.Length == 0) return null;
        if (name.Length > NameMax) name = name[..NameMax];
        if (config.Venues.FirstOrDefault(v => IsAt(v, a)) is { } existing) return existing.Id;

        var venue = config.AddVenue();
        venue.Name = name;
        venue.World = a.World;
        venue.District = a.District;
        venue.Ward = a.Ward;
        venue.Plot = a.Plot;
        venue.Kind = (PropertyKind)a.Kind;
        venue.Unit = a.Unit;
        venue.Subdivision = a.Subdivision;
        venue.Location = Address.Describe(venue);
        added = venue;
        return venue.Id;
    }

    /// <summary>The address Doorbell14 is asked about for a ledger venue; null when the venue's address is incomplete.</summary>
    public static string? AddressOf(Venue v)
    {
        if (string.IsNullOrWhiteSpace(v.World) || Districts.Match(v.District) is not { } district || v.Ward is < 1 or > Districts.MaxWard)
            return null;
        if (v.Kind != PropertyKind.Apartment && v.Plot is < 1 or > Districts.MaxPlot) return null;
        if (v.Kind != PropertyKind.House && v.Unit is < 1 or > Address.MaxUnit) return null;
        return JsonSerializer.Serialize(new AddressDto
        {
            World = v.World.Trim(),
            District = district,
            Ward = v.Ward,
            Plot = v.Kind == PropertyKind.Apartment ? 0 : v.Plot,
            Kind = (int)v.Kind,
            Unit = v.Kind == PropertyKind.House ? 0 : v.Unit,
            Subdivision = v.Kind == PropertyKind.Apartment && v.Subdivision,
        });
    }

    public static StatsReply? ParseStats(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<StatsReply>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The venue page's Doorbell14 line: "3 opens · last 2026-12-20 21:00, 1h 32m, 14 guests, peak 11", or
    /// "running since 21:00 · 9 guests inside, 14 so far, peak 11 · 3 opens". Times in <paramref name="zone"/>.
    /// </summary>
    public static string Describe(StatsReply? s, DateTimeOffset now, TimeZoneInfo zone, bool use24Hour)
    {
        if (s is null || s.Count <= 0 || s.Last is not { } last) return "No Doorbell14 opens here yet.";
        var opens = s.Count == 1 ? "1 open" : s.Count.ToString(CultureInfo.InvariantCulture) + " opens";
        var at = TimeZoneInfo.ConvertTime(last.OpenedAt, zone);
        var clock = ClockText.Format(at.Hour * 60 + at.Minute, use24Hour);
        if (s.Running)
        {
            return "running since " + clock + " · " + last.Inside.ToString(CultureInfo.InvariantCulture) + " guests inside, " +
                   last.Guests.ToString(CultureInfo.InvariantCulture) + " so far, peak " + last.Peak.ToString(CultureInfo.InvariantCulture) +
                   " · " + opens;
        }

        var length = last.ClosedAt is { } c && c > last.OpenedAt ? ", " + ClockText.Length(c - last.OpenedAt) : string.Empty;
        return opens + " · last " + at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + clock + length + ", " +
               last.Guests.ToString(CultureInfo.InvariantCulture) + " guests, peak " + last.Peak.ToString(CultureInfo.InvariantCulture);
    }
}
