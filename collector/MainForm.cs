// HOI4 IC Tracker. Made by Rulo.
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace HOI4Tracker;

sealed class MainForm : Form
{
    static readonly Color Bg = Color.FromArgb(24, 26, 30), Panel = Color.FromArgb(34, 37, 43), Line = Color.FromArgb(52, 56, 64),
        Fg = Color.FromArgb(236, 238, 242), Muted = Color.FromArgb(150, 156, 168), Accent = Color.FromArgb(120, 170, 255),
        Good = Color.FromArgb(90, 200, 130), Warn = Color.FromArgb(240, 180, 70), Bad = Color.FromArgb(235, 95, 90);

    readonly Tracker tracker;
    readonly Settings settings;
    readonly string baseDir;
    readonly Label status, date, info, saveInfo, file;
    readonly BarPanel bars;
    readonly ComboBox metric;
    readonly System.Windows.Forms.Timer timer;
    Color dot = Muted;

    readonly LiveServer server;

    public MainForm(Tracker t, Settings s, string dir, LiveServer srv)
    {
        tracker = t; settings = s; baseDir = dir; server = srv;
        Text = "HOI4 IC Tracker";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        BackColor = Bg; ForeColor = Fg;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(580, 660);
        MinimumSize = new Size(440, 520);
        DoubleBuffered = true;

        var head = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Panel, Padding = new Padding(18, 12, 18, 10) };
        status = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI Semibold", 12f), Padding = new Padding(20, 0, 0, 0) };
        status.Paint += (o, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(dot);
            e.Graphics.FillEllipse(b, 2, 8, 11, 11);
        };
        date = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 30, Font = new Font("Segoe UI", 16f, FontStyle.Bold), ForeColor = Fg };
        info = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 20, ForeColor = Muted, AutoEllipsis = true };
        saveInfo = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 20, ForeColor = Muted, AutoEllipsis = true, Font = new Font("Segoe UI", 8.5f) };
        head.Controls.Add(saveInfo); head.Controls.Add(info); head.Controls.Add(date); head.Controls.Add(status);
        head.Height = 116;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 10, 14, 4), BackColor = Bg, WrapContents = true };
        buttons.Controls.Add(Btn("Start HOI4", (o, e) => Open("steam://rungameid/394360")));
        buttons.Controls.Add(Btn("Charts", (o, e) => OpenCharts()));
        buttons.Controls.Add(Btn("Open logs", (o, e) => Open(tracker.OutDir)));
        buttons.Controls.Add(Btn("Change folder", (o, e) => ChangeFolder()));
        buttons.Controls.Add(Btn("New log", (o, e) => { tracker.NewFile(); }));
        buttons.Controls.Add(Btn("Merge logs", (o, e) => MergeLogs()));

        var sel = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(16, 4, 16, 0), BackColor = Bg };
        sel.Controls.Add(new Label { Text = "Top countries by", AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 6, 6, 0) });
        metric = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, BackColor = Panel, ForeColor = Fg, FlatStyle = FlatStyle.Flat };
        metric.Items.AddRange(new object[] { "Total IC", "Military IC", "Naval IC", "Civilian IC (construction)" });
        foreach (var st in t.Layout.Stats) metric.Items.Add(st.Code);
        metric.SelectedIndex = 0;
        metric.SelectedIndexChanged += (o, e) => bars.Invalidate();
        sel.Controls.Add(metric);

        bars = new BarPanel { Dock = DockStyle.Fill, BackColor = Bg };
        bars.Paint += PaintBars;

        file = new Label { Dock = DockStyle.Bottom, Height = 40, ForeColor = Muted, Padding = new Padding(16, 4, 16, 6), BackColor = Panel, AutoEllipsis = true };
        file.Cursor = Cursors.Hand;
        file.Click += (o, e) => { if (tracker.LogFile != null) Process.Start("explorer.exe", "/select,\"" + tracker.LogFile + "\""); };

        var credit = new Label { Text = "Made by Rulo", Dock = DockStyle.Bottom, Height = 22, ForeColor = Muted, Padding = new Padding(16, 2, 16, 4), BackColor = Panel, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 8.5f) };
        Controls.Add(bars); Controls.Add(sel); Controls.Add(buttons); Controls.Add(head); Controls.Add(file); Controls.Add(credit);

        timer = new System.Windows.Forms.Timer { Interval = 250 };
        timer.Tick += (o, e) => Refresh2();
        timer.Start();
        Refresh2();
    }

    Button Btn(string text, EventHandler h)
    {
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = Fg, Margin = new Padding(0, 0, 8, 0), Padding = new Padding(6, 2, 6, 2), Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = Line; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(44, 60, 92);
        b.Click += h;
        return b;
    }

    static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch (Exception e) { MessageBox.Show(e.Message); } }

    void MergeLogs()
    {
        using var d = new OpenFileDialog
        {
            Title = "Pick the logs of one campaign to merge (Ctrl+click for several)",
            Filter = "IC logs (*.txt)|*.txt", Multiselect = true, InitialDirectory = tracker.OutDir,
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (d.FileNames.Length < 2) { MessageBox.Show(this, "Pick at least two logs.", "Merge logs"); return; }
        try
        {
            Cursor = Cursors.WaitCursor;
            var r = Merge.Run(d.FileNames, tracker.OutDir);
            Cursor = Cursors.Default;
            MessageBox.Show(this, "Merged " + d.FileNames.Length + " logs into\n" + r + "\n\nWhere logs overlap, the most recently written one is kept. The originals are unchanged.", "Merge logs");
        }
        catch (Exception e) { Cursor = Cursors.Default; MessageBox.Show(this, e.Message, "Merge logs"); }
    }

    void OpenCharts()
    {
        if (server?.Url != null) { Open(server.Url); return; }
        foreach (var p in new[] { Path.Combine(baseDir, "bar_charts.html"), Path.Combine(baseDir, "..", "bar_charts.html") })
            if (File.Exists(p)) { Open(Path.GetFullPath(p)); return; }
        MessageBox.Show("bar_charts.html was not found next to the tracker.");
    }

    void ChangeFolder()
    {
        using var d = new FolderBrowserDialog { SelectedPath = tracker.OutDir, Description = "Folder for the IC logs" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        tracker.OutDir = d.SelectedPath; tracker.NewFile();
        settings.OutDir = d.SelectedPath; settings.Save();
        Refresh2();
    }

    int lastShown = -1;
    void Refresh2()
    {
        dot = tracker.State switch { Tracker.Phase.Tracking => Good, Tracker.Phase.WaitingForCampaign => Warn, Tracker.Phase.Error => Bad, _ => Muted };
        status.Text = tracker.State switch
        {
            Tracker.Phase.Tracking => "Tracking",
            Tracker.Phase.WaitingForCampaign => "Game found",
            Tracker.Phase.Error => "Problem",
            _ => "Waiting for HOI4",
        };
        status.Invalidate();
        date.Text = tracker.LastHours > 0 ? Game.Pretty(tracker.LastHours) : "";
        var parts = new List<string>();
        if (tracker.State != Tracker.Phase.Tracking) parts.Add(tracker.Status);
        if (tracker.GameVersion.Length > 0) parts.Add("game " + tracker.GameVersion);
        if (tracker.DaysLogged > 0) parts.Add(tracker.DaysLogged + (tracker.DaysLogged == 1 ? " day" : " days") + " logged");
        if (tracker.Reloads > 0) parts.Add(tracker.Reloads + (tracker.Reloads == 1 ? " reload" : " reloads"));
        if (tracker.AnalyzerNote.Length > 0) parts.Add(tracker.AnalyzerNote);
        info.Text = string.Join("   ·   ", parts);
        saveInfo.Text = tracker.SaveNote.Length > 0 ? tracker.SaveNote : "Factory, manpower and division stats come from the next autosave";
        file.Text = tracker.LogFile != null ? "Log: " + tracker.LogFile + "\n(click to show in Explorer)" : "Logs go to " + tracker.OutDir;
        if (tracker.LastHours != lastShown) { lastShown = tracker.LastHours; bars.Invalidate(); }
    }

    static Color TagColor(string tag)
    {
        var known = new Dictionary<string, Color>
        {
            ["GER"] = Color.FromArgb(110, 110, 110), ["SOV"] = Color.FromArgb(200, 40, 40), ["USA"] = Color.FromArgb(60, 110, 200),
            ["ENG"] = Color.FromArgb(200, 90, 90), ["JAP"] = Color.FromArgb(230, 200, 150), ["ITA"] = Color.FromArgb(70, 160, 90),
            ["FRA"] = Color.FromArgb(70, 90, 200), ["CHI"] = Color.FromArgb(200, 180, 60), ["PRC"] = Color.FromArgb(170, 40, 60),
        };
        if (known.TryGetValue(tag, out var c)) return c;
        int h = (tag[0] * 31 + tag[1] * 17 + tag[2] * 7) % 360;
        return FromHsv(h, 0.55, 0.78);
    }

    static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
        return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
    }

    void PaintBars(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var s = tracker.Last;
        if (s == null)
        {
            TextRenderer.DrawText(g, "Start HOI4 and load a campaign.\nThe tracker reads the game from outside, nothing is injected.", Font,
                new Rectangle(0, 40, bars.Width, 60), Muted, TextFormatFlags.HorizontalCenter);
            return;
        }
        int mi = metric.SelectedIndex;
        Func<CountrySample, double> val = mi switch
        {
            0 => c => c.Mil + c.Nav + c.Civ,
            1 => c => c.Mil,
            2 => c => c.Nav,
            3 => c => c.Civ,
            _ => c => c.Stats[mi - 4],
        };
        var top = s.Countries.Where(c => c.Mil + c.Nav + c.Civ > 0).OrderByDescending(val).Take(Math.Max(1, (bars.Height - 20) / 30)).ToList();
        double max = top.Count > 0 ? Math.Max(1e-9, top.Max(val)) : 1;
        int y = 8, left = 64, right = bars.Width - 90;
        using var tagFont = new Font("Segoe UI Semibold", 10f);
        foreach (var c in top)
        {
            double v = val(c);
            TextRenderer.DrawText(g, c.Tag, tagFont, new Rectangle(14, y, 44, 24), Fg, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            var track = new Rectangle(left, y + 3, right - left, 18);
            using (var tb = new SolidBrush(Panel)) Rounded(g, tb, track, 5);
            int w = Math.Max(3, (int)((right - left) * Math.Max(0, v) / max));
            using (var bb = new LinearGradientBrush(new Rectangle(left, y, w + 1, 24), TagColor(c.Tag), ControlPaint.Light(TagColor(c.Tag), 0.25f), 0f))
                Rounded(g, bb, new Rectangle(left, y + 3, w, 18), 5);
            string txt = mi >= 4 && Math.Abs(v) < 10 ? v.ToString("0.###") : v.ToString("#,0");
            TextRenderer.DrawText(g, txt, Font, new Rectangle(right + 6, y, 84, 24), Fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            y += 30;
        }
    }

    static void Rounded(Graphics g, Brush b, Rectangle r, int rad)
    {
        if (r.Width < 2 * rad) { g.FillRectangle(b, r); return; }
        using var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, 2 * rad, 2 * rad, 180, 90);
        p.AddArc(r.Right - 2 * rad, r.Y, 2 * rad, 2 * rad, 270, 90);
        p.AddArc(r.Right - 2 * rad, r.Bottom - 2 * rad, 2 * rad, 2 * rad, 0, 90);
        p.AddArc(r.X, r.Bottom - 2 * rad, 2 * rad, 2 * rad, 90, 90);
        p.CloseFigure();
        g.FillPath(b, p);
    }

    sealed class BarPanel : Panel
    {
        public BarPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }
}
