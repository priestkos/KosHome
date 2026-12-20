// VenueLedger sample for the stills and the walkthrough. Every string is what the app's own code prints for these four
// venues at KosHome's shared sample instant, 2026-11-17 16:00 UTC (Tuesday 21:30 on an IST system clock): Board.Build,
// Travel.Preview, ZoneBook, and LedgerLink.Describe for a running Doorbell14 open (the 5th; 21:00 start, 12 guests so
// far, 9 inside, peak 9). Venue names are made up; the address is the one Doorbell14's own mock-ups use.
window.VL_SAMPLE = {
  clock: "21:30:00",
  header: "your time  |  4 venues | compare in IST \u00b7 Asia/Kolkata UTC+05:30  |  system clock: IST \u00b7 Asia/Kolkata UTC+05:30",
  selected: 0,
  list: [
    ["* Moonlit Lounge", "open - closes in 3h 30m", "21:00-01:00 your time | Tue-Sat (IST)"],
    ["Gilded Quill Cafe", "closed - opens in 8h 0m", "05:30-09:30 your time"],
    ["Starfall Bathhouse", "closed - opens in 3d 21h", "18:30-22:30 your time | Sat (JST)"],
    ["* Ashen Rose", "closed - opens in 3d 3h", "00:30-04:30 your time | Fri, Sat (CET)"],
  ],
  editor: {
    name: "Moonlit Lounge", favourite: true, tags: "club, lounge",
    location: "World Ultros \u00b7 The Goblet \u00b7 Ward 12 \u00b7 Plot 8", travel: "/li ultros goblet 12 8",
    world: "Ultros (Primal)", district: "The Goblet", ward: "12", plot: "8", kind: "House",
    addressHint: "The address is optional - district, ward and plot build the travel command.",
    website: "https://moonlit.example", discord: "https://discord.gg/example",
    opens: "21:00", closes: "01:00", zone: "System - IST \u00b7 Asia/Kolkata UTC+05:30", length: "(4h session)",
    days: ["Tue", "Wed", "Thu", "Fri", "Sat"], daysLabel: "(IST days)",
    schedule: "21:00-01:00 IST   ->   21:00-01:00 +1d IST   (4h)", status: "OPEN - closes in 3h 30m",
    doorbell: "running since 21:00 \u00b7 9 guests inside, 12 so far, peak 9 \u00b7 5 opens",
    notes: "Doors at 9. Formal on Saturdays.",
  },
  tooltip: "Your venue opens logged by Doorbell14 at this address (/db14, History tab).",
};
