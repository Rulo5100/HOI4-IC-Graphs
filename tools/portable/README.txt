HOI4 IC GRAPHS (portable)
Made by Rulo. Based on HOI4-IC-Graphs (BSD 3-Clause, see LICENSE.txt).
No git or Python needed. Unzip anywhere and use.

WHAT IS IN HERE
  bar_charts.html          The charts. Opens in any browser, works offline, nothing is uploaded.
  HOI4_IC_Tracker.exe      The collector. Reads the running game from outside, nothing is injected.
                           Needs the .NET 10 Desktop Runtime (Windows offers the download the first time if it is missing).
  HOI4_Analyzer.exe        The older collector (HOI4 IC Analyzer v3.1.0 by zVSciy, third party). Manual in docs\.
  DataCollection\          DLLs for the older collector (1.19.4 fixed, 1.19.5, 1.20.0.0, 1.20.1.0, 1.20.2.0, 1.20.2.1).
  convert_saves.bat        Turns a folder of saves (for example monthly autosaves) into a log. Needs Node.js.
  converter\               The scripts convert_saves.bat uses.
  logs\                    Example log. Logs from the tracker and converted logs land here too.

COLLECT FROM A GAME
  1. Start HOI4_IC_Tracker.exe and leave it open (or click Start HOI4 in it).
  2. Load a campaign (vanilla or any mod). Tracking starts by itself, also after game updates.
  3. Every in-game day it writes IC (military, naval, civilian), stability and war support to logs\<mod>_<date>.txt.
     Factories, manpower, divisions, ships, convoys, fuel and command power come from the newest save
     (the monthly autosave is enough; saves must not be binary: save_as_binary=no in settings.txt).
  Details: docs\tracker.md

VIEW THE CHARTS
  Click Charts in the tracker: the page opens in your browser and follows the game by itself. Its Log menu
  opens older logs and Merge joins the logs of one campaign (after a crash or restart) into one.
  Without the tracker, open bar_charts.html and load a log. The Metric menu switches between IC and the country stats.

LOGS FROM SAVES (no collector needed)
  Install Node.js (https://nodejs.org), then drag a folder of .hoi4 saves onto convert_saves.bat.
  Only saves dated the 1st of a month are used, so monthly autosaves work best.
  The result goes to logs\<folder name>_daily.txt. Zipped ironman saves are not supported.

NOTES
  The analyzer is proprietary software (source is private), included unmodified from
  https://github.com/zVSciy/Hoi4GraphToolReleases/releases/tag/v3.1.0
  It injects a DLL into hoi4.exe to read IC, so some antivirus tools may flag it.
  Source and full history: https://github.com/otti086-Org/HOI4-IC-Graphs
