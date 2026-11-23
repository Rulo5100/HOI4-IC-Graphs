# HOI4 IC Tracker

`HOI4_IC_Tracker.exe` is the collector made for this repo (source in `collector/`, C#). It replaces the injected DataCollection DLL:

* It reads the running game from outside with ReadProcessMemory. Nothing is injected or written into `hoi4.exe`, so it cannot crash the game, and it can be started and closed at any time.
* It finds the game state by itself. Known addresses are tried first; if they do not fit (a new game build), it scans `hoi4.exe`'s data section for the two global pointers by what they point at (about 0.4 s). No new DLL is needed after a game update as long as the struct layout below holds.
* It writes the same log format as the analyzer DLL, so every log opens in `bar_charts.html`, plus extra stats.
* It uses about 30 to 50 MB of RAM. It needs the .NET 10 Desktop Runtime; if that is missing, Windows shows a download link the first time it starts.

## What it logs

One row set per in-game day, for every country that has production:

| Code | Meaning | Source |
|---|---|---|
| MIL | military production output (sum of line speeds), as the DLL logged | memory, daily |
| NAV | naval production output | memory, daily |
| CIV | civilian construction output | memory, daily |
| STAB | stability (stored base value, 0 to 1) | memory, daily |
| WSUP | war support (stored base value, 0 to 1) | memory, daily |
| FCIV FMIL FDOC | civilian factories, military factories, dockyards in controlled states plus off-map ones | newest save |
| MANP | available manpower (owned states' pools) | newest save |
| DIVS SHIP CONV | divisions, ships, convoys | newest save |
| FUEL CMDP | fuel stock, command power | newest save |

The save stats are read from the newest `.hoi4` file in `Documents\Paradox Interactive\Hearts of Iron IV\save games` (the monthly autosave is enough) and repeated every day until the next save, for at most 45 days. Saves must be plaintext (`save_as_binary=no` in `settings.txt`); ironman saves are skipped. After loading an older save the save stats pause until the next save.

When a save is loaded (the date goes back) the tracker keeps writing to the same file. The charts keep the last row written for each date, so the replayed branch replaces the old one.

## Window

Start HOI4, open the charts, open or change the log folder, start a new log. The bars show the top countries of the last day for any logged metric. Logs go to the `logging` folder next to the exe by default (Change folder remembers another one in `%LOCALAPPDATA%\HOI4_IC_Tracker\settings.txt`).

In `bar_charts.html`, **● Live** (Chrome or Edge) picks the log the tracker is writing and redraws every few seconds as days come in.

## Command line

* `HOI4_IC_Tracker.exe --probe` prints what it reads from the running game (addresses found, top countries). `--probe --scan` ignores the known addresses and tests the scan.
* `HOI4_IC_Tracker.exe --save <file.hoi4>` prints the stats it takes from a save.
* `--out <folder>` sets the log folder for this run. `--screenshot <file.png>` saves a picture of the window after 4 s and exits.

## Layout and tracker_layout.txt

Offsets inside the game (hex). They are the same in 1.19.x and 1.20.0.0.

| Field | Offset |
|---|---|
| game state: countries vector (pointer, int count) | +0x310 |
| game state: hours since year -5000 (int, no leap years) | +0x468 |
| country: id (index into the tag table) | +0x8 |
| country: production (pointer) | +0xF68 |
| production: lines (pointer array, count at +0x64) | +0x58 |
| production: construction lines (pointer array, count at +0x7C) | +0x70 |
| line: speed (int, divided by 100000) | +0x30 |
| line: equipment (pointer), equipment: type flags at +0x408, naval if flags & 0x80004003c1 | +0x88 |
| country: stability, war support (int / 100000) | +0x10D0, +0x10D8 |

The tag table global points to a vector of 32-byte strings indexed by country id.

If a game update moves one of these, put the new value in `tracker_layout.txt` next to the exe instead of rebuilding, for example:

```
CountryProduction = 0xF70
stat STAB = 0x10E0 / 100000
stat XXXX = 0x1200>0x18 / 1000      # follow the pointer at +0x1200, read the int at +0x18
globals = 0x33e3b30, 0x33e5708        # RVAs of the game state and tag table globals
```

Any `stat` line adds a daily metric with that code to the log.
