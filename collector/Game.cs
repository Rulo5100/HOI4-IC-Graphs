// HOI4 IC Tracker. Made by Rulo.
using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace HOI4Tracker;

/// One per-country number read from the country object: follow Path (every step but the last is a pointer), read an
/// int32 there and divide by Scale.
sealed class StatDef
{
    public string Code;       // the metric name written in the log (MIL, STAB, ...)
    public ulong[] Path;
    public double Scale;
    public override string ToString() => Code + " = " + string.Join(">", Path.Select(p => "0x" + p.ToString("x"))) + " / " + Scale;
}

/// Struct offsets inside the game. They stayed the same from 1.19 to 1.20; a later build may move them, in which case
/// they can be overridden in tracker_layout.txt next to the exe without rebuilding.
sealed class Layout
{
    public ulong GsCountries = 0x310, GsHours = 0x468;
    public ulong CountryId = 0x8, CountryProduction = 0xF68;
    public ulong ProdLines = 0x58, ProdLineCount = 0x64, ProdConstruction = 0x70, ProdConstructionCount = 0x7C;
    public ulong LineSpeed = 0x30, LineEquipment = 0x88;
    // equipment type flags: 0x408 up to 1.20.1.0, 0x410 from 1.20.2.0. 0 = pick the right one from the live game
    // (see Game.DetectFlags); a value in tracker_layout.txt is used as it is.
    public ulong EquipmentFlags = 0;
    public static readonly ulong[] EquipmentFlagsCandidates = { 0x408, 0x410 };
    public ulong NavalMask = 0x80004003c1;
    public double SpeedScale = 100000;
    public List<StatDef> Stats = new()
    {
        new StatDef { Code = "STAB", Path = new ulong[] { 0x10D0 }, Scale = 100000 },
        new StatDef { Code = "WSUP", Path = new ulong[] { 0x10D8 }, Scale = 100000 },
    };
    // global variables (RVAs in hoi4.exe) already known for released builds; tried before the scan
    public List<(ulong state, ulong tags)> KnownGlobals = new()
    {
        (0x33ee030, 0x33efc08),   // 1.20.2.0
        (0x33e3b30, 0x33e5708),   // 1.20.0.0
        (0x33dd6b0, 0x33df288),   // 1.19.4 / 1.19.5
    };

    static ulong Num(string s)
    {
        s = s.Trim();
        return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? ulong.Parse(s[2..], NumberStyles.HexNumber) : ulong.Parse(s);
    }

    /// tracker_layout.txt: lines "Name = value" for the fields above, "stat CODE = 0x10d0>0x20 / 100000" to add or
    /// replace a stat, "globals = 0x33e3b30, 0x33e5708" to add a known pair. # starts a comment.
    public static Layout Load(string file, List<string> notes)
    {
        var l = new Layout();
        if (!File.Exists(file)) return l;
        foreach (var raw in File.ReadAllLines(file))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            try
            {
                int eq = line.IndexOf('=');
                string key = line[..eq].Trim(), val = line[(eq + 1)..].Trim();
                if (key.StartsWith("stat ", StringComparison.OrdinalIgnoreCase))
                {
                    var code = key[5..].Trim().ToUpperInvariant();
                    var parts = val.Split('/');
                    var sd = new StatDef { Code = code, Path = parts[0].Split('>').Select(Num).ToArray(), Scale = parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 1 };
                    l.Stats.RemoveAll(s => s.Code == code);
                    l.Stats.Add(sd);
                }
                else if (key.Equals("globals", StringComparison.OrdinalIgnoreCase))
                {
                    var p = val.Split(',');
                    l.KnownGlobals.Insert(0, (Num(p[0]), Num(p[1])));
                }
                else
                {
                    var f = typeof(Layout).GetField(key);
                    if (f == null) { notes.Add("tracker_layout.txt: unknown key " + key); continue; }
                    object v = f.FieldType == typeof(double) ? (object)double.Parse(val, CultureInfo.InvariantCulture) : (object)Num(val);
                    f.SetValue(l, v);
                }
            }
            catch (Exception e) { notes.Add("tracker_layout.txt: cannot read \"" + raw + "\" (" + e.Message + ")"); }
        }
        return l;
    }
}

sealed class CountrySample
{
    public string Tag;
    public double Mil, Nav, Civ;
    public double[] Stats;
}

sealed class Sample
{
    public int Hours;
    public List<CountrySample> Countries = new();
}

/// Finds the game state and tag table in a running hoi4.exe and reads every country's numbers.
sealed class Game
{
    public readonly ProcessMemory Mem;
    public readonly Layout L;
    public ulong StateGlobal, TagGlobal;    // absolute addresses of the two global pointers
    public string HowFound = "";
    ulong flagsOff;                         // equipment flags offset in use (Layout.EquipmentFlags or detected)
    public string FlagsHow = "";

    public Game(ProcessMemory mem, Layout layout) { Mem = mem; L = layout; }

    public ulong GameState => StateGlobal == 0 ? 0 : Mem.Ptr(StateGlobal);

    /// true once both globals are known. A game has to be loaded (in the main menu the state pointer is empty).
    public bool Locate()
    {
        foreach (var (s, t) in L.KnownGlobals)
        {
            if (IsGameState(Mem.Ptr(Mem.Base + s)) && IsTagTable(Mem.Ptr(Mem.Base + t)))
            {
                StateGlobal = Mem.Base + s; TagGlobal = Mem.Base + t;
                HowFound = "known addresses (0x" + s.ToString("x") + ", 0x" + t.ToString("x") + ")";
                return true;
            }
        }
        return Scan();
    }

    /// Look through hoi4.exe's .data section for the two globals by what they point at. Works on game builds the
    /// tracker has never seen, as long as the struct layout above still holds.
    bool Scan()
    {
        var (dataRva, dataSize) = DataSection();
        if (dataSize == 0) return false;
        var blob = new byte[dataSize];
        // read in pages so one unreadable page does not fail the whole section
        for (int off = 0; off < dataSize; off += 0x1000)
        {
            int n = Math.Min(0x1000, dataSize - off);
            Mem.Read(Mem.Base + dataRva + (ulong)off, blob.AsSpan(off, n));
        }
        ulong lo = Mem.Base, hi = Mem.Base + 0x8000000;
        ulong foundS = 0, foundT = 0;
        var seen = new Dictionary<ulong, (bool s, bool t)>();
        for (int off = 0; off + 8 <= dataSize && (foundS == 0 || foundT == 0); off += 8)
        {
            ulong v = BinaryPrimitives.ReadUInt64LittleEndian(blob.AsSpan(off));
            if (v < 0x100000 || v > 0x7FF000000000 || (v & 7) != 0 || (v >= lo && v < hi)) continue;
            if (!seen.TryGetValue(v, out var r))
            {
                r = (IsGameState(v), IsTagTable(v));
                seen[v] = r;
            }
            ulong at = Mem.Base + dataRva + (ulong)off;
            if (r.s && foundS == 0) foundS = at;
            if (r.t && foundT == 0) foundT = at;
        }
        if (foundS == 0 || foundT == 0) return false;
        StateGlobal = foundS; TagGlobal = foundT;
        HowFound = "scan (0x" + (foundS - Mem.Base).ToString("x") + ", 0x" + (foundT - Mem.Base).ToString("x") + ")";
        return true;
    }

    (uint rva, int size) DataSection()
    {
        var hdr = Mem.Bytes(Mem.Base, 0x1000);
        if (hdr == null) return (0, 0);
        int pe = BitConverter.ToInt32(hdr, 0x3C);
        int nsec = BitConverter.ToUInt16(hdr, pe + 6), optSize = BitConverter.ToUInt16(hdr, pe + 20);
        int sec = pe + 24 + optSize;
        for (int i = 0; i < nsec; i++, sec += 40)
        {
            var name = Encoding.ASCII.GetString(hdr, sec, 8).TrimEnd('\0');
            if (name == ".data") return (BitConverter.ToUInt32(hdr, sec + 12), BitConverter.ToInt32(hdr, sec + 8));
        }
        return (0, 0);
    }

    bool IsGameState(ulong gs)
    {
        if (gs == 0) return false;
        int h = Mem.I32(gs + L.GsHours);
        if (h < 6800 * 8760 || h > 7300 * 8760) return false;           // years 1800 to 2300
        ulong data = Mem.Ptr(gs + L.GsCountries);
        int n = Mem.I32(gs + L.GsCountries + 8);
        if (data == 0 || n < 2 || n > 5000) return false;
        return Mem.I32(Mem.Ptr(data) + L.CountryId) == 0 && Mem.I32(Mem.Ptr(data + 8) + L.CountryId) == 1;
    }

    bool IsTagTable(ulong vec)
    {
        if (vec == 0) return false;
        ulong data = Mem.Ptr(vec);
        int n = Mem.I32(vec + 8);
        if (data == 0 || n < 10 || n > 20000) return false;
        for (int i = 1; i <= 5; i++) if (ReadTag(data, i) == null) return false;
        return true;
    }

    // entries are 32-byte MSVC std::string; tags are short so they sit in the inline buffer
    string ReadTag(ulong data, int id)
    {
        var e = Mem.Bytes(data + (ulong)id * 32, 32);
        if (e == null) return null;
        long size = BitConverter.ToInt64(e, 16), cap = BitConverter.ToInt64(e, 24);
        if (size != 3 || cap != 15) return null;
        for (int k = 0; k < 3; k++) { byte c = e[k]; if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return null; }
        return Encoding.ASCII.GetString(e, 0, 3);
    }

    public int Hours()
    {
        ulong gs = GameState;
        return gs == 0 ? 0 : Mem.I32(gs + L.GsHours);
    }

    public Sample Read()
    {
        ulong gs = GameState;
        if (gs == 0) return null;
        var s = new Sample { Hours = Mem.I32(gs + L.GsHours) };
        ulong data = Mem.Ptr(gs + L.GsCountries);
        int n = Mem.I32(gs + L.GsCountries + 8);
        ulong tags = Mem.Ptr(Mem.Ptr(TagGlobal));
        int tagCount = Mem.I32(Mem.Ptr(TagGlobal) + 8);
        if (data == 0 || n <= 0 || n > 5000 || tags == 0) return null;
        var ptrs = Mem.Bytes(data, n * 8);
        if (ptrs == null) return null;
        if (flagsOff == 0) DetectFlags(ptrs, n);
        for (int k = 1; k < n; k++)
        {
            ulong c = BitConverter.ToUInt64(ptrs, k * 8);
            if (c == 0) continue;
            int id = Mem.I32(c + L.CountryId);
            if (id <= 0 || id >= tagCount) continue;
            var tag = ReadTag(tags, id);
            if (tag == null) continue;
            var cs = new CountrySample { Tag = tag, Stats = new double[L.Stats.Count] };
            ulong prod = Mem.Ptr(c + L.CountryProduction);
            if (prod != 0)
            {
                long mil = 0, nav = 0, civ = 0;
                SumLines(prod + L.ProdLines, Mem.I32(prod + L.ProdLineCount), true, ref mil, ref nav);
                long dummy = 0;
                SumLines(prod + L.ProdConstruction, Mem.I32(prod + L.ProdConstructionCount), false, ref civ, ref dummy);
                cs.Mil = mil / L.SpeedScale; cs.Nav = nav / L.SpeedScale; cs.Civ = civ / L.SpeedScale;
            }
            for (int i = 0; i < L.Stats.Count; i++) cs.Stats[i] = ReadStat(c, L.Stats[i]);
            s.Countries.Add(cs);
        }
        return s;
    }

    void SumLines(ulong arrField, int count, bool split, ref long a, ref long b)
    {
        if (count <= 0 || count > 10000) return;
        ulong arr = Mem.Ptr(arrField);
        var lines = arr == 0 ? null : Mem.Bytes(arr, count * 8);
        if (lines == null) return;
        for (int i = 0; i < count; i++)
        {
            ulong ln = BitConverter.ToUInt64(lines, i * 8);
            if (ln == 0) continue;
            if (!Mem.TryRead<int>(ln + L.LineSpeed, out int speed)) continue;
            if (split)
            {
                ulong eq = Mem.Ptr(ln + L.LineEquipment);
                bool naval = eq != 0 && (Mem.Ptr(eq + FlagsOffset) & L.NavalMask) != 0;
                if (naval) b += speed; else a += speed;
            }
            else a += speed;
        }
    }

    /// The type flags are a small bit field (one or two bits set per equipment type); the fields next to them are
    /// pointers or counters. Score each candidate offset over the equipment of every production line in the game
    /// and keep the one where nearly every equipment has such a value. A game update that adds a field in front
    /// of the flags (1.20.2.0 moved them from 0x408 to 0x410) is then picked up without a new build.
    void DetectFlags(byte[] ptrs, int n)
    {
        if (L.EquipmentFlags != 0) { flagsOff = L.EquipmentFlags; FlagsHow = "0x" + flagsOff.ToString("x") + " (tracker_layout.txt)"; return; }
        var eqs = new HashSet<ulong>();
        for (int k = 1; k < n && eqs.Count < 400; k++)
        {
            ulong c = BitConverter.ToUInt64(ptrs, k * 8);
            ulong prod = c == 0 ? 0 : Mem.Ptr(c + L.CountryProduction);
            if (prod == 0) continue;
            int count = Mem.I32(prod + L.ProdLineCount);
            if (count <= 0 || count > 10000) continue;
            var lines = Mem.Bytes(Mem.Ptr(prod + L.ProdLines), count * 8);
            if (lines == null) continue;
            for (int i = 0; i < count; i++)
            {
                ulong ln = BitConverter.ToUInt64(lines, i * 8);
                ulong eq = ln == 0 ? 0 : Mem.Ptr(ln + L.LineEquipment);
                if (eq != 0) eqs.Add(eq);
            }
        }
        ulong best = Layout.EquipmentFlagsCandidates[0];
        int bestScore = -1;
        foreach (var off in Layout.EquipmentFlagsCandidates)
        {
            int score = 0;
            foreach (var eq in eqs)
            {
                ulong v = Mem.Ptr(eq + off);
                if (v != 0 && v < 0x10000000000UL && System.Numerics.BitOperations.PopCount(v) <= 2) score++;
            }
            if (score > bestScore) { best = off; bestScore = score; }
        }
        // with too few lines to judge (a game just loaded), use the best guess but look again next read
        if (eqs.Count >= 20) flagsOff = best; else lastGuess = best;
        FlagsHow = "0x" + best.ToString("x") + " (" + Math.Max(bestScore, 0) + " of " + eqs.Count + " equipment fit)";
    }
    ulong lastGuess;
    ulong FlagsOffset => flagsOff != 0 ? flagsOff : lastGuess != 0 ? lastGuess : Layout.EquipmentFlagsCandidates[0];

    double ReadStat(ulong c, StatDef d)
    {
        ulong a = c;
        for (int i = 0; i < d.Path.Length - 1; i++) { a = Mem.Ptr(a + d.Path[i]); if (a == 0) return 0; }
        return Mem.I32(a + d.Path[^1]) / d.Scale;
    }

    // ---- dates: the game counts hours from year -5000 (no leap years) ----
    static readonly int[] ML = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
    static readonly string[] MON = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    public static (int y, int m, int d, int h) Date(int hours)
    {
        int y = hours / 8760 - 5000, r = hours % 8760, doy = r / 24, h = r % 24 + 1, m = 0;
        while (doy >= ML[m]) { doy -= ML[m]; m++; }
        return (y, m + 1, doy + 1, h);
    }
    /// " 1:00, 2 Jan, 1936" like the old collector's log
    public static string Stamp(int hours)
    {
        var (y, m, d, h) = Date(hours);
        return " " + h + ":00, " + d + " " + MON[m - 1] + ", " + y;
    }
    public static string Pretty(int hours)
    {
        var (y, m, d, _) = Date(hours);
        return d + " " + MON[m - 1] + " " + y;
    }
}
