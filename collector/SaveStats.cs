// HOI4 IC Tracker. Made by Rulo.
using System.Globalization;
using System.Text;

namespace HOI4Tracker;

/// Reads the per-country stats that are not in game memory at a known place (factories, manpower, divisions, ...)
/// from a plaintext save. Same rules as converter/saves_to_log.js.
static class SaveStats
{
    public static readonly string[] Codes = { "FCIV", "FMIL", "FDOC", "MANP", "DIVS", "SHIP", "CONV", "FUEL", "CMDP" };
    static readonly Dictionary<string, string> BuildingStat = new() { ["industrial_complex"] = "FCIV", ["arms_factory"] = "FMIL", ["dockyard"] = "FDOC" };

    public sealed class Result
    {
        public int Hours;                                     // the save's in-game date, same scale as the game's clock
        public Dictionary<string, Dictionary<string, double>> ByTag = new();
    }

    static double Num(string s, int from)
    {
        int end = from;
        while (end < s.Length && s[end] != '\r' && s[end] != ' ' && s[end] != '\t') end++;
        return double.TryParse(s.AsSpan(from, end - from), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// null when the file is not a plaintext save (binary or zipped ironman saves are skipped)
    public static Result Read(string file)
    {
        byte[] head = new byte[8];
        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) fs.ReadExactly(head);
        if (Encoding.ASCII.GetString(head, 0, 7) == "HOI4bin" || (head[0] == 0x50 && head[1] == 0x4B)) return null;
        string[] lines;
        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var sr = new StreamReader(fs, Encoding.Latin1))
            lines = sr.ReadToEnd().Split('\n');

        var r = new Result();
        // date="1936.7.1.1"
        for (int i = 0; i < Math.Min(lines.Length, 200); i++)
        {
            if (!lines[i].StartsWith("date=\"")) continue;
            var p = lines[i][6..].TrimEnd('\r', '"').Split('.');
            int y = int.Parse(p[0]), m = int.Parse(p[1]), d = int.Parse(p[2]), h = int.Parse(p[3]);
            int[] ml = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
            int doy = d - 1; for (int k = 0; k < m - 1; k++) doy += ml[k];
            r.Hours = (y + 5000) * 8760 + doy * 24 + (h - 1);
            break;
        }
        Dictionary<string, double> Get(string tag)
        {
            if (!r.ByTag.TryGetValue(tag, out var s)) { s = Codes.ToDictionary(c => c, c => 0.0); r.ByTag[tag] = s; }
            return s;
        }

        int idx = Array.FindIndex(lines, l => l == "states={" || l == "states={\r");
        if (idx >= 0) ReadStates(lines, idx + 1, Get);

        idx = Array.FindIndex(lines, l => l == "countries={" || l == "countries={\r");
        if (idx < 0) return r;
        Dictionary<string, double> cur = null;
        string sub = "", subB = "";
        for (int i = idx + 1; i < lines.Length; i++)
        {
            string ln = lines[i];
            if (ln.Length == 0) continue;
            if (ln[0] != '\t')
            {
                if (ln[0] >= 'a' && ln[0] <= 'z' && ln.Contains("={")) break;
                continue;
            }
            if (ln.Length >= 6 && ln[1] != '\t' && ln[4] == '=' && ln[5] == '{' && IsTag(ln, 1))
            {
                cur = Get(ln.Substring(1, 3)); sub = ""; continue;
            }
            if (cur == null) continue;
            if (ln.Length > 2 && ln[1] == '\t' && ln[2] != '\t')
            {
                int eq = ln.IndexOf('=');
                sub = eq > 0 ? ln[2..eq] : ""; subB = "";
                if (eq > 0 && eq + 1 < ln.Length && ln[eq + 1] != '{')
                {
                    if (sub == "command_power") cur["CMDP"] = Num(ln, eq + 1);
                    else if (sub == "num_ships") cur["SHIP"] = Num(ln, eq + 1);
                }
                continue;
            }
            if (ln.Length > 3 && ln[1] == '\t' && ln[2] == '\t' && ln[3] != '\t')
            {
                int eq = ln.IndexOf('=');
                subB = eq > 0 ? ln[3..eq] : "";
                if (sub == "units" && ln.StartsWith("\t\t\tdivision={")) cur["DIVS"]++;
                else if (sub == "fuel_status" && subB == "fuel") cur["FUEL"] = Num(ln, eq + 1);
                continue;
            }
            if (sub == "buildings" && BuildingStat.TryGetValue(subB, out var code) && ln.StartsWith("\t\t\t\tlevel="))
                cur[code] += Num(ln, 10);                                                   // off-map factories
            else if (sub == "convoys" && ln.StartsWith("\t\t\t\t\tamount="))
                cur["CONV"] += Num(ln, 12);
        }
        return r;
    }

    static bool IsTag(string s, int at)
    {
        for (int k = at; k < at + 3; k++) { char c = s[k]; if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false; }
        return true;
    }

    // factories go to the controller, manpower to the owner
    static void ReadStates(string[] lines, int i, Func<string, Dictionary<string, double>> get)
    {
        string owner = null, controller = null, bld = "";
        bool inBuildings = false, inPool = false, open = false;
        double fciv = 0, fmil = 0, fdoc = 0, manp = 0;
        void Commit()
        {
            if (!open || owner == null) return;
            var c = get(controller ?? owner); c["FCIV"] += fciv; c["FMIL"] += fmil; c["FDOC"] += fdoc;
            get(owner)["MANP"] += manp;
        }
        for (; i < lines.Length; i++)
        {
            string ln = lines[i];
            if (ln.Length == 0) continue;
            if (ln[0] != '\t') { if (ln[0] == '}') break; continue; }
            if (ln.Length > 1 && ln[1] != '\t')
            {
                if (ln.Length > 2 && char.IsDigit(ln[1]) && ln.Contains("={"))
                {
                    Commit(); open = true; owner = controller = null; fciv = fmil = fdoc = manp = 0;
                }
                continue;
            }
            if (!open) continue;
            if (ln.Length > 2 && ln[2] != '\t')
            {
                inBuildings = ln.StartsWith("\t\tbuildings={"); inPool = ln.StartsWith("\t\tmanpower_pool={");
                if (ln.StartsWith("\t\towner=\"")) owner = ln.Substring(9, 3);
                else if (ln.StartsWith("\t\tcontroller=\"")) controller = ln.Substring(14, 3);
                continue;
            }
            if (inBuildings)
            {
                if (ln.Length > 3 && ln[3] != '\t') { int eq = ln.IndexOf('='); bld = eq > 0 ? ln[3..eq] : ""; }
                else if (BuildingStat.TryGetValue(bld, out var code) && ln.StartsWith("\t\t\t\tlevel="))
                {
                    double v = Num(ln, 10);
                    if (code == "FCIV") fciv += v; else if (code == "FMIL") fmil += v; else fdoc += v;
                }
            }
            else if (inPool && ln.StartsWith("\t\t\tavailable=")) manp += Num(ln, 13);
        }
        Commit();
    }
}
