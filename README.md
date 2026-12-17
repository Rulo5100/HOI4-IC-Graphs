Made by Rulo. Based on HOI4-IC-Graphs (https://github.com/otti086-Org/HOI4-IC-Graphs, BSD 3-Clause, see LICENSE.txt).

NOTE: This repository uses Git LFS. Downloading the .zip file from GitHub will not work, you need to clone the git.

NO GIT? Use HOI4-IC-Graphs-portable.zip (about 19 MB) instead. It has everything below and needs no git or install. Unzip it and read README.txt inside.
To build it from a clone: pwsh tools\build_portable.ps1 (the zip is written to dist\).

HOW TO USE:
1. Clone the Git with Github Desktop (downloading the .zip does not work)
2. Start HOI4_IC_Tracker.exe and leave it open (needs the .NET 10 Desktop Runtime; Windows offers the download if it is missing)
3. Start hoi4 (works with vanilla and all mods) and load a campaign. The tracker reads the game from outside (nothing is injected) and finds the game data by itself, also after game updates.
4. While the game runs, a log named after the mod and date (for example BFFU-DEV_2026-11-23_01-14.txt) is written to the logging folder: IC every day, plus stability, war support, factories, manpower, divisions, ships, convoys, fuel and command power (the last ones from the autosaves). See docs/tracker.md.
5. Click Charts in the tracker: the chart page opens and follows the game by itself. The Log menu there opens older logs, Merge joins the logs of one campaign, and the Metric menu switches between IC and the country stats. bar_charts.html can also be opened directly and a log loaded by hand.

The older collector, HOI4_Analyzer.exe with the DataCollection DLLs, still works and is described below.

NEW GAME VERSION?
HOI4_IC_Tracker.exe needs nothing new: it finds the game data by scanning. The rest of this section is about the older analyzer.
The analyzer only starts with a DLL made for the exact game version, and it ships DLLs up to 1.19.4.
Newer versions are in the DataCollection folder next to HOI4_Analyzer.exe (1.19.5, 1.20.0.0, 1.20.1.0, 1.20.2.0 and 1.20.2.1). The analyzer lists every DLL in that folder, so there is nothing to add; with "auto select version" on it picks the one matching the game.
Each game build moves the addresses the DLL hooks, so a DLL only works for the exact version in its file name. DataCollection_1.19.4.dll is the fixed 1.19.4 build (the older one crashed on the first day tick on 1.19.4.2). DataCollection_1.20.0.0.dll is the 1.19.5 DLL with the four addresses (GetLongString, CGStateDate, CountryDataBase, CGameStateDailyUpdate) changed to the 1.20.0.0 ones; see docs/dll_offsets.md. 1.20.1.0 kept all four addresses, so DataCollection_1.20.1.0.dll is the same file under the new version name. 1.20.2.0 moved them and also the offset the DLL uses to tell ships from land equipment, so DataCollection_1.20.2.0.dll has both changed (not yet run in a game). 1.20.2.1 kept them all, so DataCollection_1.20.2.1.dll is the same file under the new version name.

ABOUT THE ANALYZER
HOI4_Analyzer.exe is HOI4 IC Analyzer v3.1.0 by zVSciy, included unmodified. It is third-party, proprietary software (the source is private) from https://github.com/zVSciy/Hoi4GraphToolReleases/releases/tag/v3.1.0
   SHA256 of HOI4_Analyzer_Rust_v3.1.0.zip: FEA03276DB2BAE2AF3C1714C2E01FB6FBD7C3489DDE79915E56003B2CEDBC0EA
   SHA256 of HOI4_Analyzer.exe: 88E8675DD6C13BBDC97C0C55497F3722F5D24073CC8F00CA7254F1F5AC74FFF3
Its own manual is docs/HOI4_Analyzer.md. It replaces the old gui.exe collector (removed here; it is still in upstream and in this repo's history).

FOLDERS
  bar_charts.html     the charts (single offline file)
  HOI4_IC_Tracker.exe the collector (source in collector, build with pwsh tools\build_tracker.ps1)
  HOI4_Analyzer.exe   the older collector (injects a DataCollection DLL)
  DataCollection      DLLs for game versions the analyzer does not ship
  converter           saves_to_log.js: turn a folder of saves into a log with IC and the country stats (node converter/saves_to_log.js <folder> --daily)
  ic_calculator       IC Calculator source; after editing, run node ic_calculator/inject_ic.js to rebuild bar_charts.html
  logging             saved logs
  docs                tracker.md, the analyzer manual, dll_offsets.md
  tools               build_portable.ps1, build_tracker.ps1 and dev scripts

https://github.com/otti086-Org/HOI4-IC-Graphs
