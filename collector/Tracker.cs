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

    void RunOnce()
    {
        var p = Process.GetProcessesByName("hoi4").FirstOrDefault();
        if (p == null) { State = Phase.NoGame; Status = "Waiting for hoi4.exe"; Thread.Sleep(1000); return; }
        using var mem = new ProcessMemory(p);
        GameVersion = ReadGameVersion(mem.ExePath);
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
            int h = game.Hours();
            if (h == 0) { State = Phase.WaitingForCampaign; Status = "In the menu, waiting for a campaign"; lastDay = -1; Thread.Sleep(500); continue; }
            int day = h / 24;
            if (day != lastDay)
            {
                if (lastDay >= 0 && day < lastDay) Reloads++;        // a save was loaded: keep writing, later rows win in the charts
                var s = game.Read();
                if (s != null && s.Countries.Count > 0)
                {
                    Write(s);
                    Last = s; LastHours = s.Hours; DaysLogged++;
                    lastDay = day;
                    State = Phase.Tracking; Status = "Tracking " + Game.Pretty(s.Hours);
                }
            }
            Thread.Sleep(10);
        }
        State = Phase.NoGame; Status = "hoi4.exe closed, waiting for it again";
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
                LogFile = Path.Combine(OutDir, "output_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".txt");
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
