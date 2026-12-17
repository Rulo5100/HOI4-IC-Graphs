# DataCollection DLL offsets per game version

Each DataCollection DLL exports four 8-byte variables. They hold addresses (RVAs) inside `hoi4.exe`, and a new game build moves them. If they are stale the game crashes on the first day tick. To make a DLL for a new version, copy the previous DLL, change these four values and name the file `DataCollection_<version>.dll`.

| Export | What it points at | 1.19.4 / 1.19.5 | 1.20.0.0 / 1.20.1.0 | 1.20.2.0 / 1.20.2.1 |
|---|---|---|---|---|
| GetLongString_offset | function that formats the date ("%d:00, %d %s, %d") | 0x57a230 | 0x57b3f0 | 0x57b8d0 |
| CGStateDate_offset | global CGameState pointer | 0x33dd6b0 | 0x33e3b30 | 0x33ee030 |
| CountryDataBase_offset | global pointer to the country tag vector (32-byte entries) | 0x33df288 | 0x33e5708 | 0x33efc08 |
| CGameStateDailyUpdate_offset | function that logs "gamestate.daily" (the hook target) | 0x1eae60 | 0x1eafe0 | 0x1eb200 |

The values sit in the DLL's .data section. File offsets in the current DLLs: 0xE1810, 0xE1818, 0xE1820, 0xE1828 (in the order of the table). Resolve them from the export table rather than trusting these numbers.

## How to find them in a new hoi4.exe

1. GetLongString: find the string ` %d:00, %d %s, %d`, take the function that references it.
2. CGStateDate: find the call sites of GetLongString. The caller loads a global, adds 0x460 and passes it as the first argument. That global is CGStateDate.
3. CountryDataBase: the game's id lookup (it returns `[CGameState + 0x358] + id * 32`) falls back to a global G when there is no game state. The fallback calls a small helper that returns `[vec] + id * 32` after a bounds check against `[vec + 0xc]`, with vec being the value stored at G. That G is the DLL's variable.
4. CGameStateDailyUpdate: find the string `gamestate.daily`, take the function that references it.

Struct offsets the DLL reads (state +0x310 countries, country +8 id and +0xf68 production container, line +0x88 -> +0x408 flags, speed at line +0x30) are unchanged in 1.20.0.0. The flags moved to +0x410 in 1.20.2.0.

1.20.1.0 (26 Nov 2026) has all four addresses at the same RVAs as 1.20.0.0 (found again with the recipe below), and the struct offsets still occur throughout its code, so `DataCollection_1.20.1.0.dll` is an identical copy of the 1.20.0.0 DLL under the new version name.

1.20.2.0 (10 Dec 2026) moved all four addresses. They were found with the recipe below, and the two globals were checked against the running game: the tracker's own scan, which reads the live process, found the same CGameState and tag table addresses. The equipment type flags also moved, from +0x408 to +0x410, so every naval line was counted as military. The DLL reads them in one place (`add rax, 0x408` right before the naval bit mask, file offset 0x155d), and `DataCollection_1.20.2.0.dll` has that changed to 0x410 as well as the four values. The other struct offsets (state +0x310 and +0x468, country +0x8 and +0xf68, line +0x88) were not checked in a running game. The two function addresses were found by their strings only, and the DLL has not been run in a game yet.

1.20.2.1 (16 Dec 2026) has all four addresses at the same RVAs as 1.20.2.0 (found again with the recipe below; `hoi4.exe` is the same size, and the struct offset patterns that can be counted in the code are the same), so `DataCollection_1.20.2.1.dll` is an identical copy of the 1.20.2.0 DLL under the new version name. It has not been run in a game.

## Status

1.20.0.0: verified in game (22 Nov 2026). Logs from a 1936 to 1942 Hearts of Oak 2 campaign were compared tag by tag with saves of the same campaign converted by `converter/saves_to_log.js` (saves from Aug 1939 to Nov 1941). MIL and NAV agree to about 0.1 percent in the median and most values are identical, which confirms the four addresses, the tag table and the speed field. Every logged tag was also checked against the mod's country tag list; no junk tags in that log.

To verify a new DLL the same way: take a save from the running game, convert it with `node converter/saves_to_log.js <save> --all --out check.txt`, and compare its MIL and NAV per tag with the log row for that date (the log samples at 1:00, a save is written at any hour, so compare the same date and the next one). A day or two of lower values for many countries can appear after a save is reloaded; the same dip shows up in a save taken then, so it is the game's own state and not a logging fault.

Known gap: the converter only writes tags in its built-in list, so a mod tag such as INS is logged by the DLL but missing from converted saves.
