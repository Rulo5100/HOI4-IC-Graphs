// HOI4 IC Tracker. Made by Rulo.
using System.Net;
using System.Text;

namespace HOI4Tracker;

/// Serves the chart page and the logs on http://localhost, so the page can load the log being written by itself
/// and keep following it. Only this computer can connect (the listener is bound to localhost).
///   /                    bar_charts.html
///   /api/status          JSON: current log name, size, in-game date, tracker state
///   /api/logs            JSON: logs in the log folder and the analyzer's logs in the game folder
///   /api/log?name=N&from=B   bytes of log N from offset B (name omitted: the log being written)
sealed class LiveServer
{
    readonly Tracker tracker;
    readonly string pageFile;
    HttpListener listener;
    public int Port;
    public string Url => Port == 0 ? null : "http://localhost:" + Port + "/";

    public LiveServer(Tracker t, string page) { tracker = t; pageFile = page; }

    public void Start()
    {
        for (int port = 43230; port < 43240; port++)
        {
            try
            {
                var l = new HttpListener();
                l.Prefixes.Add("http://localhost:" + port + "/");
                l.Start();
                listener = l; Port = port;
                break;
            }
            catch { }
        }
        if (listener == null) return;
        new Thread(Loop) { IsBackground = true, Name = "live-server" }.Start();
    }

    void Loop()
    {
        while (listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = listener.GetContext(); } catch { return; }
            ThreadPool.QueueUserWorkItem(_ => { try { Handle(ctx); } catch { } finally { try { ctx.Response.Close(); } catch { } } });
        }
    }

    static string Json(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    void Send(HttpListenerContext ctx, byte[] body, string type)
    {
        ctx.Response.ContentType = type;
        ctx.Response.Headers["Cache-Control"] = "no-store";
        ctx.Response.ContentLength64 = body.Length;
        ctx.Response.OutputStream.Write(body);
    }

    // log folders the page may read from, by short id
    IEnumerable<(string id, string dir)> Folders()
    {
        yield return ("logs", tracker.OutDir);
        if (tracker.GameDir != null) yield return ("game", tracker.GameDir);
    }

    // "logs/name.txt" -> full path; only a bare .txt file name inside one of the known folders
    string Resolve(string name)
    {
        int slash = name.IndexOf('/');
        if (slash <= 0) return null;
        string id = name[..slash], fn = name[(slash + 1)..];
        var dir = Folders().FirstOrDefault(x => x.id == id).dir;
        if (dir == null || fn.Length == 0 || fn != Path.GetFileName(fn) || !fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.Combine(dir, fn);
    }

    void Handle(HttpListenerContext ctx)
    {
        var path = ctx.Request.Url.AbsolutePath;
        if (path == "/" || path == "/bar_charts.html")
        {
            if (!File.Exists(pageFile)) { ctx.Response.StatusCode = 404; Send(ctx, Encoding.UTF8.GetBytes("bar_charts.html not found next to the tracker"), "text/plain"); return; }
            Send(ctx, File.ReadAllBytes(pageFile), "text/html; charset=utf-8");
        }
        else if (path == "/api/status")
        {
            var log = tracker.LogFile;
            long size = log != null && File.Exists(log) ? new FileInfo(log).Length : 0;
            var json = "{\"log\":" + Json(log == null ? null : Path.GetFileName(log)) + ",\"size\":" + size +
                ",\"date\":" + Json(tracker.LastHours > 0 ? Game.Pretty(tracker.LastHours) : "") +
                ",\"state\":" + Json(tracker.State.ToString()) + ",\"status\":" + Json(tracker.Status) +
                ",\"folder\":" + Json(tracker.OutDir) + "}";
            Send(ctx, Encoding.UTF8.GetBytes(json), "application/json");
        }
        else if (path == "/api/logs")
        {
            var items = new List<string>();
            foreach (var (id, dir) in Folders())
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in new DirectoryInfo(dir).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTime))
                {
                    if (id == "game" && !f.Name.StartsWith("output_")) continue;   // only the analyzer's logs from the game folder
                    items.Add("{\"name\":" + Json(id + "/" + f.Name) + ",\"size\":" + f.Length + ",\"modified\":" + Json(f.LastWriteTime.ToString("yyyy-MM-dd HH:mm")) + "}");
                }
            }
            Send(ctx, Encoding.UTF8.GetBytes("[" + string.Join(",", items) + "]"), "application/json");
        }
        else if (path == "/api/merge" && ctx.Request.HttpMethod == "POST")
        {
            // the custom header makes a browser ask first for requests from other sites, which this server never allows
            if (ctx.Request.Headers["X-Tracker"] != "1") { ctx.Response.StatusCode = 403; Send(ctx, Array.Empty<byte>(), "text/plain"); return; }
            // body: one log name per line ("logs/a.txt"); the merged log is written to the log folder
            string body; using (var r = new StreamReader(ctx.Request.InputStream)) body = r.ReadToEnd();
            var files = body.Split('\n').Select(s => Resolve(s.Trim())).Where(f => f != null && File.Exists(f)).ToList();
            string json;
            try
            {
                var res = Merge.Run(files, tracker.OutDir);
                json = "{\"name\":" + Json("logs/" + Path.GetFileName(res.File)) + ",\"summary\":" + Json(res.ToString()) + "}";
            }
            catch (Exception e) { json = "{\"error\":" + Json(e.Message) + "}"; }
            Send(ctx, Encoding.UTF8.GetBytes(json), "application/json");
        }
        else if (path == "/api/log")
        {
            string name = ctx.Request.QueryString["name"];
            string file = string.IsNullOrEmpty(name) ? tracker.LogFile : Resolve(name);
            if (file == null || !File.Exists(file)) { ctx.Response.StatusCode = 404; Send(ctx, Array.Empty<byte>(), "text/plain"); return; }
            long.TryParse(ctx.Request.QueryString["from"], out long from);
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (from < 0 || from > fs.Length) from = 0;
            // only whole lines, so the page never parses half a row
            long len = fs.Length - from;
            var buf = new byte[len];
            fs.Position = from;
            int got = 0; while (got < len) { int n = fs.Read(buf, got, (int)(len - got)); if (n <= 0) break; got += n; }
            int end = got; while (end > 0 && buf[end - 1] != '\n') end--;
            ctx.Response.Headers["X-Log-Name"] = Path.GetFileName(file);
            ctx.Response.Headers["X-Next-From"] = (from + end).ToString();
            Send(ctx, end == buf.Length ? buf : buf[..end], "text/plain; charset=us-ascii");
        }
        else { ctx.Response.StatusCode = 404; Send(ctx, Array.Empty<byte>(), "text/plain"); }
    }
}
