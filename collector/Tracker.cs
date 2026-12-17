// HOI4 IC Tracker. Made by Rulo.
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace HOI4Tracker;

/// Background loop: wait for hoi4.exe, find the game state, then write one row set per in-game day.
sealed class Tracker
{
    public enum Phase { NoGame, WaitingForCampaign, Tracking, Error }

    public volatile Phase State = Phase.NoGame;
    public volatile string Status = "Waiting for hoi4.exe";
    public string LogFile;
    public int DaysLogged, Reloads;
    public int LastHours;
    public string GameVersion = "";
    public string Found = "";
    public Sample Last;                               // most recent sample (for the window)
    public readonly List<string> Notes = new();
    public string OutDir;
    public Layout Layout;

    readonly object fileLock = new();
    Thread thread;
    volatile bool stop;
    readonly HashSet<string> everLogged = new();

    // stats taken from the newest save (the game's autosave or a manual save), repeated every day until the next save
    public static string SaveDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Paradox Interactive", "Hearts of Iron IV", "save games");
    volatile SaveStats.Result saveStats;
    public string SaveNote = "";
    DateTime saveSeen = DateTime.Now, nextSaveCheck;
    volatile bool readingSave;

    void CheckSaves()
    {
        if (readingSave || DateTime.Now < nextSaveCheck) return;
        nextSaveCheck = DateTime.Now.AddSeconds(2);
        try
        {
            if (!Directory.Exists(SaveDir)) return;
            var f = new DirectoryInfo(SaveDir).GetFiles("*.hoi4").OrderByDescending(x => x.LastWriteTime).FirstOrDefault();
            if (f == null || f.LastWriteTime <= saveSeen) return;
            // wait until the game has finished writing it
            if (DateTime.Now - f.LastWriteTime < TimeSpan.FromSeconds(2)) return;
            saveSeen = f.LastWriteTime;
            readingSave = true;
            Task.Run(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    var r = SaveStats.Read(f.FullName);
                    if (r == null) SaveNote = f.Name + " is a binary or ironman save; set save_as_binary=no in settings.txt for factory and manpower stats";
                    else { saveStats = r; SaveNote = "stats from " + f.Name + " (" + Game.Pretty(r.Hours) + ", read in " + sw.ElapsedMilliseconds + " ms)"; }
                }
                catch (Exception e) { SaveNote = "could not read " + f.Name + ": " + e.Message; }
                finally { readingSave = false; }
            });
        }
        catch { }
    }

    public void Start() { thread = new Thread(Run) { IsBackground = true, Name = "tracker" }; thread.Start(); }
    public void Stop() { stop = true; thread?.Join(2000); }

    void Run()
    {
        while (!stop)
        {
            try { RunOnce(); }
            catch (Exception e) { State = Phase.Error; Status = "Error: " + e.Message; Thread.Sleep(3000); }
        }
    }

    // logs the older analyzer writes into the game folder while the tracker runs are copied into the log folder as
    // <mod>_analyzer_<its date>.txt and kept up to date
    readonly DateTime started = DateTime.Now;
    DateTime nextSync;
    readonly Dictionary<string, (long size, string dest)> synced = new();
    public string AnalyzerNote = "";
    void SyncAnalyzerLogs()
    {
        if (GameDir == null || DateTime.Now < nextSync) return;
        nextSync = DateTime.Now.AddSeconds(10);
        try
        {
            foreach (var f in new DirectoryInfo(GameDir).GetFiles("output_*.txt"))
            {
                if (f.LastWriteTime < started) continue;
                synced.TryGetValue(f.FullName, out var known);
                if (known.size == f.Length) continue;
                string dest = known.dest ?? Path.Combine(OutDir, ReadModName() + "_analyzer_" + f.Name["output_".Length..]);
                Directory.CreateDirectory(OutDir);
                using (var src = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.Read))
                    src.CopyTo(dst);
                synced[f.FullName] = (f.Length, dest);
                AnalyzerNote = "analyzer log copied to " + Path.GetFileName(dest);
            }
        }
        catch { }
    }

    void RunOnce()
    {
        SyncAnalyzerLogs();
        var p = Process.GetProcessesByName("hoi4").FirstOrDefault();
        if (p == null) { State = Phase.NoGame; Status = "Waiting for hoi4.exe"; Thread.Sleep(1000); return; }
        using var mem = new ProcessMemory(p);
        GameVersion = ReadGameVersion(mem.ExePath);
        GameDir = Path.GetDirectoryName(mem.ExePath);
        var game = new Game(mem, Layout);
        State = Phase.WaitingForCampaign; Status = "hoi4.exe found, waiting for a campaign to load";
        int lastDay = -1;
        var sw = Stopwatch.StartNew();
        while (!stop && !mem.HasExited)
        {
            if (game.StateGlobal == 0)
            {
                if (!game.Locate()) { Thread.Sleep(1500); continue; }
                Found = game.HowFound;
            }
            CheckSaves();
            SyncAnalyzerLogs();
            int h = game.Hours();
            if (h == 0) { State = Phase.WaitingForCampaign; Status = "In the menu, waiting for a campaign"; lastDay = -1; Thread.Sleep(500); continue; }
            int day = h / 24;
            if (day != lastDay)
            {
                if (lastDay >= 0 && day < lastDay) Reloads++;        // a save was loaded: keep writing, later rows win in the charts and merges
                var s = game.Read();
                if (s != null && s.Countries.Count > 0)
                {
                    // the first reading after attaching or loading may come before the game's own day update
                    // (production not computed yet), so only real day changes are written
                    bool first = lastDay < 0 || day < lastDay || day > lastDay + 3;    // attach, or a save was loaded
                    if (!first) { Write(s); DaysLogged++; }
                    Last = s; LastHours = s.Hours;
                    lastDay = day;
                    State = Phase.Tracking; Status = first ? "Waiting for the next in-game day" : "Tracking " + Game.Pretty(s.Hours);
                }
            }
            Thread.Sleep(10);
        }
        State = Phase.NoGame; Status = "hoi4.exe closed, waiting for it again";
    }

    public string ModName = "", GameDir;
    static readonly string UserDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Paradox Interactive", "Hearts of Iron IV");

    /// Name of the enabled mod from the launcher's dlc_load.json and the mod's descriptor ("Vanilla" without mods,
    /// "First+2" with three mods). Made safe for a file name, with no "_" so it can be split off again.
    public static string ReadModName()
    {
        try
        {
            var json = File.ReadAllText(Path.Combine(UserDir, "dlc_load.json"));
            var block = System.Text.RegularExpressions.Regex.Match(json, "\"enabled_mods\"\\s*:\\s*\\[(.*?)\\]", System.Text.RegularExpressions.RegexOptions.Singleline);
            var mods = System.Text.RegularExpressions.Regex.Matches(block.Groups[1].Value, "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            if (mods.Count == 0) return "Vanilla";
            string name = Path.GetFileNameWithoutExtension(mods[0]);
            var desc = Path.Combine(UserDir, mods[0].Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(desc))
            {
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(desc), "^\\s*name\\s*=\\s*\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.Multiline);
                if (m.Success) name = m.Groups[1].Value;
            }
            var safe = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '_' || char.IsWhiteSpace(c) ? '-' : c).ToArray()).Trim('-');
            while (safe.Contains("--")) safe = safe.Replace("--", "-");
            if (safe.Length > 40) safe = safe[..40];
            if (safe.Length == 0) safe = "Mod";
            return mods.Count > 1 ? safe + "+" + (mods.Count - 1) : safe;
        }
        catch { return "HOI4"; }
    }

    // "rawVersion": "1.20.0.0" in launcher-settings.json next to hoi4.exe
    public static string ReadGameVersion(string exe)
    {
        try
        {
            var f = Path.Combine(Path.GetDirectoryName(exe), "launcher-settings.json");
            var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), "\"rawVersion\"\\s*:\\s*\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : "";
        }
        catch { return ""; }
    }

    void Write(Sample s)
    {
        lock (fileLock)
        {
            if (LogFile == null)
            {
                Directory.CreateDirectory(OutDir);
                // <mod>_<real date and time>.txt, for example BFFU-DEV_2026-11-23_01-14.txt
                ModName = ReadModName();
                string stem = ModName + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm", CultureInfo.InvariantCulture);
                LogFile = Path.Combine(OutDir, stem + ".txt");
                for (int n = 2; File.Exists(LogFile); n++) LogFile = Path.Combine(OutDir, stem + "_" + n + ".txt");
            }
            var sb = new StringBuilder(s.Countries.Count * 800);
            string stamp = Game.Stamp(s.Hours);
            // use the save's stats only for days at or after the save and at most 45 days later (a monthly autosave
            // refreshes them); after loading an older save they stop until the next save comes in
            var ss = saveStats;
            if (ss != null && (s.Hours < ss.Hours - 24 || s.Hours - ss.Hours > 45 * 24)) ss = null;
            void Row(string tag, string type, double v) =>
                sb.Append(stamp).Append(' ').Append(tag).Append(' ').Append(type).Append(" 1 ")
                  .Append(v.ToString("0.000000", CultureInfo.InvariantCulture)).Append("     \r\n");
            foreach (var c in s.Countries)
            {
                // countries that do not exist yet have no production; once a tag was written it stays in the log
                if (c.Mil == 0 && c.Nav == 0 && c.Civ == 0 && !everLogged.Contains(c.Tag)) continue;
                everLogged.Add(c.Tag);
                Row(c.Tag, "MIL", c.Mil); Row(c.Tag, "NAV", c.Nav); Row(c.Tag, "CIV", c.Civ);
                for (int i = 0; i < Layout.Stats.Count; i++) Row(c.Tag, Layout.Stats[i].Code, c.Stats[i]);
                if (ss != null && ss.ByTag.TryGetValue(c.Tag, out var st))
                    foreach (var code in SaveStats.Codes)
                        if (!Layout.Stats.Any(x => x.Code == code)) Row(c.Tag, code, st[code]);
            }
            File.AppendAllText(LogFile, sb.ToString(), Encoding.ASCII);
        }
    }

    /// Start a new log file at the next day (for example after switching campaigns).
    public void NewFile() { lock (fileLock) { LogFile = null; everLogged.Clear(); DaysLogged = 0; Reloads = 0; } }
}
