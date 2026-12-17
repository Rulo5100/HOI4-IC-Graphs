// HOI4 IC Tracker. Made by Rulo.
using System.Globalization;
using System.Text;

namespace HOI4Tracker;

/// Joins several logs of one campaign (a crash, a restart, the tracker started late, ...) into one.
/// Rows are grouped by in-game day. Inside a file a later block for the same day wins (a reloaded save replays days);
/// across files the most recently written file wins. The result is sorted by date.
static class Merge
{
    static readonly string[] MON = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

    public sealed class Result
    {
        public string File;
        public int Days, Replaced, MissingDays;
        public string First, Last;
        public override string ToString() =>
            Path.GetFileName(File) + ": " + Days + " days (" + First + " to " + Last + ")" +
            (Replaced > 0 ? ", " + Replaced + (Replaced == 1 ? " overlapping day" : " overlapping days") + " taken from the newer file" : "") +
            (MissingDays > 0 ? ", " + MissingDays + (MissingDays == 1 ? " day" : " days") + " missing in between" : ", no gaps");
    }

    // " 1:00, 2 Jan, 1936 GER MIL 1 222.127010" -> 19360102
    static int DayKey(string line)
    {
        int c1 = line.IndexOf(','); if (c1 < 0) return 0;
        int c2 = line.IndexOf(',', c1 + 1); if (c2 < 0) return 0;
        var dm = line.AsSpan(c1 + 1, c2 - c1 - 1).Trim();
        int sp = dm.IndexOf(' '); if (sp < 0) return 0;
        if (!int.TryParse(dm[..sp], out int d)) return 0;
        int m = Array.IndexOf(MON, dm[(sp + 1)..].Trim().ToString()) + 1; if (m == 0) return 0;
        var rest = line.AsSpan(c2 + 1).TrimStart();
        int sp2 = rest.IndexOf(' ');
        if (!int.TryParse(sp2 < 0 ? rest : rest[..sp2], out int y)) return 0;
        return y * 10000 + m * 100 + d;
    }

    static readonly int[] ML = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
    static int Ordinal(int key) { int y = key / 10000, m = key / 100 % 100, d = key % 100, n = y * 365 + d; for (int i = 0; i < m - 1; i++) n += ML[i]; return n; }
    static string Pretty(int key) => key % 100 + " " + MON[key / 100 % 100 - 1] + " " + key / 10000;

    public static Result Run(IEnumerable<string> files, string outDir)
    {
        var list = files.Distinct().OrderBy(f => System.IO.File.GetLastWriteTime(f)).ToList();
        if (list.Count < 2) throw new InvalidOperationException("pick at least two logs");
        var days = new SortedDictionary<int, List<string>>();
        int replaced = 0;
        foreach (var f in list)
        {
            var mine = new Dictionary<int, List<string>>();
            int curKey = -1; List<string> cur = null;
            foreach (var raw in System.IO.File.ReadLines(f, Encoding.Latin1))
            {
                if (raw.Length == 0) continue;
                int k = DayKey(raw);
                if (k == 0) continue;
                if (k != curKey) { curKey = k; cur = new List<string>(); mine[k] = cur; }   // a new block for this day replaces an earlier one
                cur.Add(raw.TrimEnd('\r'));
            }
            foreach (var kv in mine)
            {
                if (days.ContainsKey(kv.Key)) replaced++;
                days[kv.Key] = kv.Value;
            }
        }
        if (days.Count == 0) throw new InvalidOperationException("no log rows found");
        int first = days.Keys.First(), last = days.Keys.Last();
        int missing = Ordinal(last) - Ordinal(first) + 1 - days.Count;

        // name: the shared mod prefix of the inputs (text before the first "_"), else "merged"
        var prefixes = list.Select(f => Path.GetFileNameWithoutExtension(f).Split('_')[0]).Distinct().ToList();
        string mod = prefixes.Count == 1 && prefixes[0] != "output" ? prefixes[0] : "merged";
        string Ymd(int k) => (k / 10000) + "-" + (k / 100 % 100).ToString("00") + "-" + (k % 100).ToString("00");
        string name = (mod == "merged" ? "merged_" : mod + "_merged_") + Ymd(first) + "_to_" + Ymd(last);
        string path = Path.Combine(outDir, name + ".txt");
        for (int n = 2; System.IO.File.Exists(path); n++) path = Path.Combine(outDir, name + "_" + n + ".txt");

        Directory.CreateDirectory(outDir);
        using (var w = new StreamWriter(path, false, Encoding.Latin1) { NewLine = "\r\n" })
            foreach (var kv in days) foreach (var l in kv.Value) w.WriteLine(l);
        return new Result { File = path, Days = days.Count, Replaced = replaced, MissingDays = missing, First = Pretty(first), Last = Pretty(last) };
    }
}
