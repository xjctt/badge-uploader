// Badge Uploader: sends the boss kills and Gear Scores Badge recorded to the Badge receiver.
// Reads Badge.lua in the game's saved files; never writes to the game's folder.
// Sends nothing until the person has said yes. No character names are sent: a Gear Score
// goes under the number the addon's gear list uses (made from name and class), and
// character IDs are turned into codes by the receiver before anything is stored.
// Built with the C# compiler that comes with Windows (see build.cmd). C# 5 only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Badge Uploader")]
[assembly: AssemblyProduct("Badge Uploader")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyCompany("Heidel Highlights")]

static class Lua
{
    // The table a saved file assigns to a name. Throws FormatException when the file isn't whole.
    public static Dictionary<string, object> Read(string text, string name)
    {
        var p = new Reader(text);
        Dictionary<string, object> found = null;
        while (p.More())
        {
            string word = p.Word();
            p.Expect('=');
            object v = p.Value(0);
            if (word == name) found = v as Dictionary<string, object>;
        }
        if (found == null) throw new FormatException("no " + name + " in it");
        return found;
    }

    class Reader
    {
        readonly string s; int i;
        public Reader(string text) { s = text; }

        void Skip()
        {
            for (; ; )
            {
                while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == '\uFEFF')) i++;
                if (i + 1 < s.Length && s[i] == '-' && s[i + 1] == '-') { while (i < s.Length && s[i] != '\n') i++; }
                else return;
            }
        }
        public bool More() { Skip(); return i < s.Length; }
        char Peek() { Skip(); if (i >= s.Length) throw new FormatException("cut short"); return s[i]; }
        public void Expect(char c) { if (Peek() != c) throw new FormatException("expected " + c); i++; }

        public string Word()
        {
            Skip();
            int a = i;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
            if (i == a) throw new FormatException("expected a name");
            return s.Substring(a, i - a);
        }

        string Quoted()
        {
            var b = new StringBuilder();
            i++;
            for (; ; i++)
            {
                if (i >= s.Length) throw new FormatException("cut short");
                char c = s[i];
                if (c == '"') { i++; return b.ToString(); }
                if (c == '\\')
                {
                    i++;
                    if (i >= s.Length) throw new FormatException("cut short");
                    c = s[i];
                    if (c == 'n') c = '\n'; else if (c == 'r') c = '\r'; else if (c == 't') c = '\t';
                }
                b.Append(c);
            }
        }

        public object Value(int depth)
        {
            if (depth > 60) throw new FormatException("too deep");
            char c = Peek();
            if (c == '"') return Quoted();
            if (c == '{')
            {
                i++;
                var t = new Dictionary<string, object>();
                int n = 1;
                while (Peek() != '}')
                {
                    if (Peek() == '[')
                    {
                        i++;
                        object k = Value(depth + 1);
                        Expect(']');
                        Expect('=');
                        t[Convert.ToString(k, CultureInfo.InvariantCulture)] = Value(depth + 1);
                    }
                    else t[(n++).ToString(CultureInfo.InvariantCulture)] = Value(depth + 1);
                    if (Peek() == ',' || Peek() == ';') i++;
                }
                i++;
                return t;
            }
            if (c == '-' || char.IsDigit(c))
            {
                int a = i++;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || ((s[i] == '-' || s[i] == '+') && (s[i - 1] == 'e' || s[i - 1] == 'E')))) i++;
                double d;
                if (!double.TryParse(s.Substring(a, i - a), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw new FormatException("a broken number");
                return d;
            }
            string w = Word();
            if (w == "true") return true;
            if (w == "false") return false;
            if (w == "nil") return null;
            throw new FormatException("unexpected " + w);
        }
    }
}

static class Kills
{
    static readonly string[] KillNumbers = { "e", "map", "d", "sz", "lv", "du", "t" };
    static readonly string[] KillTexts = { "en", "k", "i", "src" };
    static readonly string[] PlayerNumbers = { "sp", "dps", "hps", "ab", "dt", "ad", "de", "it", "di", "fd", "g" };
    static readonly string[] PlayerTexts = { "c", "r" };

    internal static object Get(Dictionary<string, object> t, string key) { object v; return t != null && t.TryGetValue(key, out v) ? v : null; }

    internal static void Quote(StringBuilder b, string s)
    {
        b.Append('"');
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') b.Append('\\').Append(c);
            else if (c < ' ') b.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
            else b.Append(c);
        }
        b.Append('"');
    }

    static void Fields(StringBuilder b, Dictionary<string, object> from, string[] numbers, string[] texts)
    {
        bool first = true;
        foreach (string f in numbers)
        {
            object v = Get(from, f);
            if (!(v is double)) continue;
            if (!first) b.Append(',');
            first = false;
            b.Append('"').Append(f).Append("\":").Append(Math.Round((double)v, 1).ToString("0.#", CultureInfo.InvariantCulture));
        }
        foreach (string f in texts)
        {
            string v = Get(from, f) as string;
            if (v == null) continue;
            if (!first) b.Append(',');
            first = false;
            b.Append('"').Append(f).Append("\":");
            Quote(b, v);
        }
    }

    public class Kill { public string Key, Json; }

    // The kills this copy of Badge recorded itself, with numbers, no older than that. Newest last.
    public static List<Kill> From(Dictionary<string, object> db, double oldest)
    {
        var list = new List<KeyValuePair<double, Kill>>();
        var kills = Get(db, "kills") as Dictionary<string, object>;
        if (kills == null) return new List<Kill>();
        foreach (object o in kills.Values)
        {
            var k = o as Dictionary<string, object>;
            if (k == null || Get(k, "rx") != null) continue;
            object m = Get(k, "m"), t = Get(k, "t"), e = Get(k, "e");
            var p = Get(k, "p") as Dictionary<string, object>;
            if (!(m is double) || (double)m != 1 || !(t is double) || (double)t < oldest || !(e is double) || p == null || p.Count < 2) continue;
            var ids = new List<string>(p.Keys);
            ids.Sort(StringComparer.Ordinal);
            var b = new StringBuilder("{");
            Fields(b, k, KillNumbers, KillTexts);
            b.Append(",\"p\":{");
            bool first = true;
            foreach (string id in ids)
            {
                var row = p[id] as Dictionary<string, object>;
                if (row == null) continue;
                if (!first) b.Append(',');
                first = false;
                Quote(b, id);
                b.Append(":{");
                Fields(b, row, PlayerNumbers, PlayerTexts);
                b.Append('}');
            }
            b.Append("}}");
            string json = b.ToString(), key;
            using (var sha = SHA256.Create()) key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(json))).Replace("-", "").Substring(0, 20);
            list.Add(new KeyValuePair<double, Kill>((double)t, new Kill { Key = key, Json = json }));
        }
        list.Sort((a, b) => a.Key.CompareTo(b.Key));
        return list.ConvertAll(x => x.Value);
    }
}

static class Gear
{
    public class Reading { public string Guid; public uint Key; public long Score, Time; public double Level = -1; }

    // The number the addon looks a player up by (NS.ListKey): FNV-1a, 32 bits, of
    // "first surname:CLASS", the name in lower case in plain ASCII only, as Lua's lower() does.
    public static uint ListKey(string name, string cls)
    {
        var b = new List<byte>(Encoding.UTF8.GetBytes(name.Replace("-", " ")));
        for (int i = 0; i < b.Count; i++) if (b[i] >= (byte)'A' && b[i] <= (byte)'Z') b[i] = (byte)(b[i] + 32);
        b.Add((byte)':');
        b.AddRange(Encoding.UTF8.GetBytes(cls));
        uint h = 2166136261;
        foreach (byte x in b) h = unchecked((h ^ x) * 16777619u);
        return h;
    }

    static bool Whole(object v, double low, double high)
    {
        if (!(v is double)) return false;
        double d = (double)v;
        return d == Math.Floor(d) && d >= low && d <= high;
    }

    // The level 60 players this copy of Badge read itself, whole (not scores other users passed
    // to it, nor a half reading, gh, since 0.8.2), read after that time. One reading a player: the last.
    public static List<Reading> From(Dictionary<string, object> db, double after)
    {
        var list = new List<Reading>();
        var players = Kills.Get(db, "players") as Dictionary<string, object>;
        if (players == null) return list;
        foreach (var kv in players)
        {
            var p = kv.Value as Dictionary<string, object>;
            if (p == null || Kills.Get(p, "gf") != null || Kills.Get(p, "gh") != null) continue;
            object gs = Kills.Get(p, "gs"), gt = Kills.Get(p, "gt"), il = Kills.Get(p, "il");
            string name = Kills.Get(p, "n") as string, cls = Kills.Get(p, "c") as string;
            if (!Whole(Kills.Get(p, "lv"), 60, 60) || !Whole(gs, 1, 1199) || !Whole(gt, 1, 1e10) || (double)gt <= after) continue;
            if (name == null || name.Trim().Length == 0 || string.IsNullOrEmpty(cls)) continue;
            bool letters = true;
            foreach (char c in cls) if (!char.IsLetter(c)) letters = false;
            if (!letters) continue;
            var r = new Reading { Guid = kv.Key, Key = ListKey(name, cls), Score = (long)(double)gs, Time = (long)(double)gt };
            if (il is double && (double)il >= 0 && (double)il <= 300) r.Level = Math.Round((double)il, 1);
            list.Add(r);
        }
        return list;
    }

    public static string Json(Reading r)
    {
        var b = new StringBuilder("{\"g\":");
        Kills.Quote(b, r.Guid);
        b.Append(",\"k\":").Append(r.Key.ToString(CultureInfo.InvariantCulture));
        b.Append(",\"gs\":").Append(r.Score.ToString(CultureInfo.InvariantCulture));
        b.Append(",\"t\":").Append(r.Time.ToString(CultureInfo.InvariantCulture));
        if (r.Level >= 0) b.Append(",\"il\":").Append(r.Level.ToString("0.#", CultureInfo.InvariantCulture));
        return b.Append('}').ToString();
    }
}

class Store
{
    public readonly string Dir;
    readonly Dictionary<string, string> set = new Dictionary<string, string>();
    readonly HashSet<string> sent = new HashSet<string>();

    public Store(string dir)
    {
        Dir = dir;
        Directory.CreateDirectory(dir);
        if (File.Exists(P("settings.txt")))
            foreach (string line in File.ReadAllLines(P("settings.txt")))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) set[line.Substring(0, eq)] = line.Substring(eq + 1);
            }
        if (File.Exists(P("sent.txt"))) foreach (string line in File.ReadAllLines(P("sent.txt"))) sent.Add(line);
    }
    string P(string name) { return Path.Combine(Dir, name); }
    public string Get(string key) { string v; return set.TryGetValue(key, out v) ? v : ""; }
    public void Set(string key, string value)
    {
        set[key] = value;
        var lines = new List<string>();
        foreach (var kv in set) lines.Add(kv.Key + "=" + kv.Value);
        File.WriteAllLines(P("settings.new"), lines.ToArray());
        if (File.Exists(P("settings.txt"))) File.Replace(P("settings.new"), P("settings.txt"), null); else File.Move(P("settings.new"), P("settings.txt"));
    }
    public bool WasSent(string key) { return sent.Contains(key); }
    public void MarkSent(IEnumerable<string> keys)
    {
        var fresh = new List<string>();
        foreach (string k in keys) if (sent.Add(k)) fresh.Add(k);
        File.AppendAllLines(P("sent.txt"), fresh);
    }
    public int Count { get { return sent.Count; } }
    public string Id
    {
        get
        {
            string id = Get("id");
            if (id.Length != 32) { id = Guid.NewGuid().ToString("N"); Set("id", id); }
            return id;
        }
    }
    public void Log(string text)
    {
        try
        {
            var f = new FileInfo(P("log.txt"));
            if (f.Exists && f.Length > 200000) File.Copy(f.FullName, P("log.old.txt"), true);
            if (f.Exists && f.Length > 200000) File.WriteAllText(f.FullName, "");
            File.AppendAllText(P("log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + text + "\r\n");
        }
        catch (IOException) { }
    }
}

class Sender
{
    const int Batch = 10, Days = 20, GearBatch = 200, GearDays = 30;
    readonly Store store; readonly string address;
    public string Status = "Nothing sent yet.";
    public Sender(Store s, string a) { store = s; address = a.TrimEnd('/'); }

    public static List<string> Saves(string game)
    {
        var found = new List<string>();
        string accounts = Path.Combine(game, "WTF", "Account");
        if (!Directory.Exists(accounts)) return found;
        foreach (string d in Directory.GetDirectories(accounts))
        {
            string f = Path.Combine(d, "SavedVariables", "Badge.lua");
            if (File.Exists(f)) found.Add(f);
        }
        return found;
    }

    bool Failed(int code, string why)
    {
        if (code == 200 || code == 400 || code == 413) return false;
        Status = code == 429 ? "The daily limit is reached. It goes on tomorrow." : "Couldn't reach the receiver. It tries again later.";
        store.Log("not sent: " + (code > 0 ? code.ToString(CultureInfo.InvariantCulture) : why));
        return true;
    }

    // Sends what hasn't been sent. Returns how many kills and Gear Scores went, or -1 when it couldn't.
    public int Run(string game)
    {
        var waiting = new List<Kills.Kill>();
        var seen = new HashSet<string>();
        var gear = new Dictionary<string, Gear.Reading>();
        double now = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds, oldest = now - Days * 86400.0, upTo;
        // Gear Scores go once each reading: the ones read since the last that went.
        if (!double.TryParse(store.Get("gear"), NumberStyles.Float, CultureInfo.InvariantCulture, out upTo)) upTo = 0;
        upTo = Math.Max(upTo, now - GearDays * 86400.0);
        foreach (string f in Saves(game))
        {
            try
            {
                string text;
                using (var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8)) text = r.ReadToEnd();
                var db = Lua.Read(text, "BadgeDB");
                foreach (var k in Kills.From(db, oldest)) if (!store.WasSent(k.Key) && seen.Add(k.Key)) waiting.Add(k);
                foreach (var g in Gear.From(db, upTo))
                {
                    Gear.Reading had;
                    if (!gear.TryGetValue(g.Guid, out had) || had.Time < g.Time) gear[g.Guid] = g;
                }
            }
            catch (FormatException e) { store.Log("save not read (" + e.Message + ")"); }
            catch (IOException e) { store.Log("save not read (" + e.Message + ")"); }
        }
        int n = 0, scores = 0;
        string why;
        for (int at = 0; at < waiting.Count; at += Batch)
        {
            var part = waiting.GetRange(at, Math.Min(Batch, waiting.Count - at));
            string body = "{\"v\":1,\"id\":\"" + store.Id + "\",\"kills\":[" + string.Join(",", part.ConvertAll(k => k.Json).ToArray()) + "]}";
            int code = Post("/kills", body, out why);
            if (Failed(code, why)) return -1;
            store.MarkSent(part.ConvertAll(k => k.Key));
            if (code == 200) n += part.Count; else store.Log("the receiver didn't want " + part.Count + " kills (" + code + ")");
        }
        var list = new List<Gear.Reading>(gear.Values);
        list.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : string.CompareOrdinal(a.Guid, b.Guid));
        for (int at = 0; at < list.Count; at += GearBatch)
        {
            var part = list.GetRange(at, Math.Min(GearBatch, list.Count - at));
            string body = "{\"v\":1,\"id\":\"" + store.Id + "\",\"gear\":[" + string.Join(",", part.ConvertAll(Gear.Json).ToArray()) + "]}";
            int code = Post("/gear", body, out why);
            if (Failed(code, why)) return -1;
            store.Set("gear", part[part.Count - 1].Time.ToString(CultureInfo.InvariantCulture));
            if (code == 200) scores += part.Count; else store.Log("the receiver didn't want " + part.Count + " Gear Scores (" + code + ")");
        }
        if (n + scores > 0)
        {
            var said = new List<string>();
            if (n > 0) said.Add(n + " boss kill" + (n == 1 ? "" : "s"));
            if (scores > 0) said.Add(scores + " Gear Score" + (scores == 1 ? "" : "s"));
            Status = "Sent " + string.Join(" and ", said.ToArray()) + " at " + DateTime.Now.ToString("h:mm tt", CultureInfo.InvariantCulture) + ".";
            store.Log(Status);
        }
        return n + scores;
    }

    int Post(string path, string body, out string why)
    {
        why = "";
        try
        {
            var r = (HttpWebRequest)WebRequest.Create(address + path);
            r.Method = "POST"; r.ContentType = "application/json"; r.Timeout = 30000; r.UserAgent = "Badge Uploader"; r.AllowAutoRedirect = false;
            byte[] data = Encoding.UTF8.GetBytes(body);
            using (var s = r.GetRequestStream()) s.Write(data, 0, data.Length);
            using (var a = (HttpWebResponse)r.GetResponse()) return (int)a.StatusCode;
        }
        catch (WebException e)
        {
            why = e.Status.ToString();
            var a = e.Response as HttpWebResponse;
            if (a == null) return 0;
            using (a) return (int)a.StatusCode;
        }
    }
}

static class Game
{
    // The Forever folder, or "". A folder the person picked wins.
    public static string Find(string picked)
    {
        if (Good(picked)) return picked;
        var tries = new List<string>();
        foreach (string key in new[] { @"SOFTWARE\WOW6432Node\Blizzard Entertainment\World of Warcraft", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\World of Warcraft" })
            using (var k = Registry.LocalMachine.OpenSubKey(key))
                if (k != null) foreach (string v in new[] { "InstallPath", "InstallLocation" }) { var s = k.GetValue(v) as string; if (s != null) { tries.Add(s); tries.Add(Path.Combine(s, "..")); } }
        foreach (var d in DriveInfo.GetDrives())
            if (d.DriveType == DriveType.Fixed && d.IsReady)
                foreach (string at in new[] { @"Program Files (x86)\World of Warcraft", @"Program Files\World of Warcraft", @"World of Warcraft", @"Games\World of Warcraft", @"Battle.net\World of Warcraft", @"Blizzard\World of Warcraft" })
                    tries.Add(Path.Combine(d.RootDirectory.FullName, at));
        foreach (string t in tries)
            foreach (string f in new[] { t, Path.Combine(t, "_forever_") })
                if (Good(f)) return Path.GetFullPath(f);
        return "";
    }
    public static bool Good(string f) { return !string.IsNullOrEmpty(f) && Path.GetFileName(f.TrimEnd('\\')).Equals("_forever_", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(f, "WTF", "Account")); }
}

class Tray : ApplicationContext
{
    const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", RunName = "Badge Uploader";
    readonly Store store; readonly Sender sender;
    readonly NotifyIcon icon = new NotifyIcon();
    readonly MenuItem status, start, pause;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Dictionary<string, DateTime> read = new Dictionary<string, DateTime>();
    readonly SynchronizationContext screen;
    string game; DateTime next = DateTime.MinValue; bool busy;

    public Tray(Store s, Sender up, string folder)
    {
        store = s; sender = up; game = folder;
        screen = new WindowsFormsSynchronizationContext();
        status = new MenuItem(up.Status) { Enabled = false };
        start = new MenuItem("Start with Windows", delegate { Startup(!start.Checked); });
        pause = new MenuItem("Pause sending", delegate { pause.Checked = !pause.Checked; store.Set("paused", pause.Checked ? "1" : "0"); next = DateTime.MinValue; read.Clear(); });
        pause.Checked = store.Get("paused") == "1";
        icon.ContextMenu = new ContextMenu(new[] {
            status, new MenuItem("-"),
            new MenuItem("Send now", delegate { read.Clear(); next = DateTime.MinValue; Tick(null, null); }),
            new MenuItem("What is sent", delegate { MessageBox.Show(Program.What, "Badge Uploader"); }),
            new MenuItem("Open the log", delegate { store.Log("log opened"); Process.Start("notepad.exe", "\"" + Path.Combine(store.Dir, "log.txt") + "\""); }),
            start, pause, new MenuItem("-"),
            new MenuItem("Quit", delegate { icon.Visible = false; ExitThread(); }) });
        icon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        icon.Text = "Badge Uploader";
        icon.Visible = true;
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) start.Checked = k != null && k.GetValue(RunName) != null;
        timer.Interval = 15000;
        timer.Tick += Tick;
        timer.Start();
        Tick(null, null);
    }

    public void Startup(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\""); else k.DeleteValue(RunName, false);
        start.Checked = on;
    }

    void Tick(object o, EventArgs e)
    {
        if (busy || pause.Checked || DateTime.Now < next) return;
        bool changed = false;
        foreach (string f in Sender.Saves(game))
        {
            DateTime t = File.GetLastWriteTimeUtc(f), last;
            if (DateTime.UtcNow - t < TimeSpan.FromSeconds(5)) return; // the game may still be writing
            if (!read.TryGetValue(f, out last) || last != t) { changed = true; read[f] = t; }
        }
        if (!changed) return;
        busy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            int n = -1;
            try { n = sender.Run(game); } catch (Exception x) { store.Log("stopped: " + x.GetType().Name + " " + x.Message); }
            int got = n;
            screen.Post(delegate
            {
                if (got < 0) { read.Clear(); next = DateTime.Now.AddMinutes(30); }
                status.Text = sender.Status;
                busy = false;
            }, null);
        });
    }
}

static class Program
{
    public const string Address = "@ADDRESS@";
    public const string What =
        "After you log out or reload, this sends what Badge recorded:\r\n\r\n" +
        "  -  boss kills: the boss, the place, the time and the length of the fight, and for each player in the group: class, role, spec, gear score, damage, healing and the fight's other totals\r\n" +
        "  -  the Gear Scores Badge read on level 60 players: the score, the item level and when, under a number made from the player's name and class\r\n\r\n" +
        "No character names are sent. Character IDs are turned into codes before anything is stored.\r\n" +
        "The receiver also keeps a code made from your internet address, so one person can't count as two.\r\n" +
        "The numbers are used to work out the percentiles and the gear list that ship with Badge. " +
        "A Gear Score goes into the list only when two people's Badge read the same one.\r\n\r\n" +
        "You can pause or quit from its icon beside the clock.";

    [STAThread]
    static int Main(string[] args)
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
        ServicePointManager.Expect100Continue = false;
        // For tests:  /once <Forever folder> <settings folder> <address>
        if (args.Length == 4 && args[0] == "/once")
        {
            var t = new Sender(new Store(args[2]), args[3]);
            int n = t.Run(args[1]);
            return n < 0 ? 255 : Math.Min(n, 250);
        }
        bool first;
        using (var only = new Mutex(true, "BadgeUploader", out first))
        {
            if (!first) return 0;
            Application.EnableVisualStyles();
            var store = new Store(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Badge", "uploader"));
            if (store.Get("agreed") != "1")
            {
                if (MessageBox.Show(What + "\r\n\r\nStart sending?", "Badge Uploader", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 0;
                store.Set("agreed", "1");
            }
            string game = Game.Find(store.Get("game"));
            while (game == "")
            {
                using (var d = new FolderBrowserDialog { Description = "Pick the _forever_ folder inside your World of Warcraft folder.", ShowNewFolderButton = false })
                {
                    if (d.ShowDialog() != DialogResult.OK) return 0;
                    if (Game.Good(d.SelectedPath)) { game = d.SelectedPath; store.Set("game", game); }
                    else if (Game.Good(Path.Combine(d.SelectedPath, "_forever_"))) { game = Path.Combine(d.SelectedPath, "_forever_"); store.Set("game", game); }
                }
            }
            Application.Run(new Tray(store, new Sender(store, Address), game));
            GC.KeepAlive(only);
        }
        return 0;
    }
}