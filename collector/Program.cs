// HOI4 IC Tracker. Made by Rulo.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HOI4Tracker;

static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    [STAThread]
    static int Main(string[] args)
    {
        string baseDir = AppContext.BaseDirectory;
        var notes = new List<string>();
        var layout = Layout.Load(Path.Combine(baseDir, "tracker_layout.txt"), notes);

        // HOI4_IC_Tracker.exe --probe [--scan]: print what the tracker sees in the running game, then exit
        if (args.Contains("--probe"))
        {
            AttachConsole(-1);
            return Probe(layout, args.Contains("--scan"), notes);
        }
        // HOI4_IC_Tracker.exe --save <file.hoi4>: print the stats the tracker takes from a save
        int si = Array.IndexOf(args, "--save");
        if (si >= 0 && si + 1 < args.Length)
        {
            AttachConsole(-1);
            var sw = Stopwatch.StartNew();
            var r = SaveStats.Read(args[si + 1]);
            if (r == null) { Console.WriteLine("binary or ironman save, not read"); return 1; }
            Console.WriteLine("date" + Game.Stamp(r.Hours) + ", " + r.ByTag.Count + " tags, " + sw.ElapsedMilliseconds + " ms");
            foreach (var t in new[] { "GER", "SOV", "USA", "JAP", "ENG" })
                if (r.ByTag.TryGetValue(t, out var st)) Console.WriteLine(t + " " + string.Join(" ", st.Select(kv => kv.Key + "=" + kv.Value)));
            return 0;
        }

        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001
        Application.SetColorMode(SystemColorMode.Dark);     // dark title bar, combo box and dialogs
#pragma warning restore WFO5001
        var settings = Settings.Load();
        // --screenshot <png> [--out <dir>]: run for a few seconds, save a picture of the window and exit (for docs and tests)
        int shot = Array.IndexOf(args, "--screenshot"), od = Array.IndexOf(args, "--out");
        var tracker = new Tracker { Layout = layout, OutDir = od >= 0 ? args[od + 1] : settings.OutDir ?? DefaultOutDir(baseDir) };
        tracker.Notes.AddRange(notes);
        tracker.Start();
        var page = new[] { Path.Combine(baseDir, "bar_charts.html"), Path.Combine(baseDir, "..", "bar_charts.html") }.FirstOrDefault(File.Exists);
        var server = new LiveServer(tracker, page == null ? Path.Combine(baseDir, "bar_charts.html") : Path.GetFullPath(page));
        server.Start();
        var form = new MainForm(tracker, settings, baseDir, server);
        if (shot >= 0)
        {
            var t = new System.Windows.Forms.Timer { Interval = 4000 };
            t.Tick += (o, e) =>
            {
                t.Stop();
                using var bmp = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                bmp.Save(args[shot + 1]);
                form.Close();
            };
            form.Shown += (o, e) => t.Start();
        }
        Application.Run(form);
        tracker.Stop();
        return 0;
    }

    public static string DefaultOutDir(string baseDir)
    {
        // the repo's (or portable copy's) logging folder next to the exe; the GitHub clone as a fallback
        var clone = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GitHub", "HOI4-IC-Graphs", "logging");
        foreach (var d in new[] { Path.Combine(baseDir, "logging"), Path.Combine(baseDir, "logs"), Path.Combine(baseDir, "..", "logging"), clone })
            if (Directory.Exists(d)) return Path.GetFullPath(d);
        return Path.Combine(baseDir, "logs");
    }

    static int Probe(Layout layout, bool forceScan, List<string> notes)
    {
        notes.ForEach(Console.WriteLine);
        var p = Process.GetProcessesByName("hoi4").FirstOrDefault();
        if (p == null) { Console.WriteLine("hoi4.exe is not running"); return 1; }
        using var mem = new ProcessMemory(p);
        Console.WriteLine("hoi4.exe pid " + p.Id + " base 0x" + mem.Base.ToString("x") + " " + FileVersionInfo.GetVersionInfo(mem.ExePath).ProductVersion);
        if (forceScan) layout.KnownGlobals.Clear();
        var g = new Game(mem, layout);
        var sw = Stopwatch.StartNew();
        if (!g.Locate()) { Console.WriteLine("game state not found (is a campaign loaded?) after " + sw.ElapsedMilliseconds + " ms"); return 2; }
        Console.WriteLine("found by " + g.HowFound + " in " + sw.ElapsedMilliseconds + " ms");
        sw.Restart();
        var s = g.Read();
        Console.WriteLine("read " + s.Countries.Count + " countries in " + sw.ElapsedMilliseconds + " ms, date" + Game.Stamp(s.Hours)); Console.WriteLine("equipment flags at " + g.FlagsHow);
        Console.WriteLine("tag        MIL        NAV        CIV  " + string.Join("  ", layout.Stats.Select(x => x.Code.PadLeft(8))));
        foreach (var c in s.Countries.OrderByDescending(c => c.Mil + c.Nav + c.Civ).Take(int.TryParse(Environment.GetEnvironmentVariable("PROBE_TOP"), out var t) ? t : 15))
            Console.WriteLine(c.Tag + "  " + c.Mil.ToString("0.00").PadLeft(9) + "  " + c.Nav.ToString("0.00").PadLeft(9) + "  " + c.Civ.ToString("0.00").PadLeft(9) + "  " +
                string.Join("  ", c.Stats.Select(v => v.ToString("0.###").PadLeft(8))));
        return 0;
    }
}

sealed class Settings
{
    public string OutDir;
    static string File => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HOI4_IC_Tracker", "settings.txt");
    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            foreach (var l in System.IO.File.ReadAllLines(File))
                if (l.StartsWith("out_dir=")) s.OutDir = l[8..];
        }
        catch { }
        if (s.OutDir != null && !Directory.Exists(s.OutDir)) s.OutDir = null;
        return s;
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File));
            System.IO.File.WriteAllText(File, "out_dir=" + OutDir + "\r\n");
        }
        catch { }
    }
}
