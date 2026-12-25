using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using TelefonApp;

public static class SketchTests
{
    private static int _failed;
    private static readonly Random Rnd = new Random(5);

    private static Sketch Make(params string[] strokes)
    {
        return Sketch.Parse(string.Join("|", strokes));
    }

    private static Sketch Redraw(Sketch s, double wobble, double scale, double shift, double tilt)
    {
        Sketch r = new Sketch();
        double px = Rnd.NextDouble() * 6, py = Rnd.NextDouble() * 6;
        foreach (List<PointF> stroke in s.Strokes)
        {
            List<PointF> n = new List<PointF>();
            for (int i = 0; i < stroke.Count; i++)
            {
                PointF a = stroke[Math.Max(0, i - 1)], b = stroke[i];
                for (int k = 1; k <= 10; k++)
                {
                    double x = a.X + (b.X - a.X) * k / 10, y = a.Y + (b.Y - a.Y) * k / 10;
                    double wx = x + wobble * Math.Sin(px + y / 35), wy = y + wobble * Math.Cos(py + x / 40);
                    n.Add(new PointF((float)((wx * Math.Cos(tilt) - wy * Math.Sin(tilt)) * scale + shift), (float)((wx * Math.Sin(tilt) + wy * Math.Cos(tilt)) * scale + shift)));
                }
            }
            r.Strokes.Add(n);
        }
        return r;
    }

    private static Sketch Oval(double cx, double cy, double rx, double ry, double from, double to)
    {
        Sketch s = new Sketch();
        List<PointF> n = new List<PointF>();
        for (int i = 0; i <= 24; i++)
        {
            double t = from + (to - from) * i / 24;
            n.Add(new PointF((float)(cx + rx * Math.Cos(t)), (float)(cy + ry * Math.Sin(t))));
        }
        s.Strokes.Add(n);
        return s;
    }

    private static Sketch Join(params Sketch[] parts)
    {
        Sketch s = new Sketch();
        foreach (Sketch p in parts) { s.Strokes.AddRange(p.Strokes); }
        return s;
    }

    private static Sketch Careless(Sketch s, double level)
    {
        Sketch r = new Sketch();
        foreach (List<PointF> stroke in s.Strokes)
        {
            Sketch one = new Sketch();
            one.Strokes.Add(stroke);
            double x = (Rnd.NextDouble() - 0.5) * 20 * level, y = (Rnd.NextDouble() - 0.5) * 20 * level, k = 1 + (Rnd.NextDouble() - 0.5) * 0.12 * level;
            List<PointF> n = new List<PointF>();
            foreach (PointF p in Redraw(one, 6 * level, 1, 0, 0).Strokes[0]) { n.Add(new PointF((float)(p.X * k + x), (float)(p.Y * k + y))); }
            r.Strokes.Add(n);
        }
        double stretch = 1 + (Rnd.NextDouble() - 0.5) * 0.3 * level;
        foreach (List<PointF> stroke in r.Strokes) { for (int i = 0; i < stroke.Count; i++) { stroke[i] = new PointF((float)(stroke[i].X * stretch), stroke[i].Y); } }
        return Redraw(r, 0, 1, 0, (Rnd.NextDouble() - 0.5) * 0.3 * level);
    }

    private static void Sloppy(Sketch house, Sketch star, Sketch box)
    {
        Sketch face = Join(Oval(100, 100, 100, 100, 0, 6.28), Oval(65, 75, 10, 14, 0, 6.28), Oval(135, 75, 10, 14, 0, 6.28), Oval(100, 110, 50, 45, 0.3, 2.84));
        Sketch heart = Join(Make("100,220 5,90 0,50 25,10 60,5 100,45 140,5 175,10 200,50 195,90 100,220"));
        Sketch cat = Join(Oval(100, 130, 90, 75, 0, 6.28), Make("25,90 20,10 75,62", "125,62 180,10 175,90", "0,140 60,145", "140,145 200,140"));
        Sketch marks = Make("0,0 220,8 225,130 3,125 0,0", "20,20 80,24 78,60 18,58 20,20", "130,24 195,26 192,64 128,62 130,24");
        Sketch[] all = { house, star, box, face, heart, cat, marks };
        string[] names = { "house", "star", "box", "face", "heart", "cat", "marks" };
        int passed = 0, screamed = 0, total = 0, wrong = 0, wrongTotal = 0;
        double worst = 0, lowest = 1;
        string pair = "";
        for (int a = 0; a < all.Length; a++)
        {
            for (int n = 0; n < 40; n++)
            {
                double score = Sketch.Similarity(all[a], Careless(all[a], 1));
                total++;
                lowest = Math.Min(lowest, score);
                if (score >= Sketch.PassScore) { passed++; } else if (score < Sketch.NearScore) { screamed++; }
            }
            for (int b = 0; b < all.Length; b++)
            {
                if (a == b) { continue; }
                for (int n = 0; n < 6; n++)
                {
                    double score = Sketch.Similarity(all[a], Careless(all[b], 1));
                    wrongTotal++;
                    if (score >= Sketch.PassScore) { wrong++; }
                    if (score > worst) { worst = score; pair = names[b] + " as " + names[a]; }
                }
            }
        }
        Console.WriteLine("careless: passed " + passed + "/" + total + " (lowest " + (lowest * 100).ToString("N0") + "%), scared the owner " + screamed + ", wrong drawings passed " + wrong + "/" + wrongTotal + ", worst " + pair + " " + (worst * 100).ToString("N0") + "%");
        Check("careless drawings are accepted", passed >= total * 0.95 ? 1 : 0, true);
        Check("the owner is not scared", screamed == 0 ? 1 : 0, true);
        Check("other drawings are rejected", wrong == 0 ? 1 : 0, true);
    }

    private static bool Reach(CaterpillarWorld w)
    {
        Point[] ways = { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) };
        Dictionary<Point, Point> from = new Dictionary<Point, Point>();
        Queue<Point> queue = new Queue<Point>();
        queue.Enqueue(w.Body[0]);
        from[w.Body[0]] = w.Body[0];
        while (queue.Count > 0)
        {
            Point p = queue.Dequeue();
            if (p == w.Apple) { while (from[p] != w.Body[0]) { p = from[p]; } w.Turn(p.X - w.Body[0].X, p.Y - w.Body[0].Y); return true; }
            foreach (Point d in ways)
            {
                Point n = new Point(p.X + d.X, p.Y + d.Y);
                if (n.X < 0 || n.Y < 0 || n.X >= CaterpillarWorld.Columns || n.Y >= CaterpillarWorld.Rows || from.ContainsKey(n) || w.Body.Contains(n)) { continue; }
                from[n] = p;
                queue.Enqueue(n);
            }
        }
        return false;
    }

    private static void Alarms()
    {
        Check("alarm at 20, 10, 5 and 0", Alarm.Crossed(20.1, 20) && Alarm.Crossed(10.2, 9.9) && Alarm.Crossed(5.01, 4.99) && Alarm.Crossed(0.1, 0) ? 1 : 0, true);
        Check("no alarm in between", Alarm.Crossed(100, 20.1) || Alarm.Crossed(20, 10.1) || Alarm.Crossed(0, 0) || Alarm.Crossed(4, 24) ? 0 : 1, true);
        double charge = 100;
        int rang = 0;
        while (charge > 0) { double next = Power.Drain(charge, 1); if (Alarm.Crossed(charge, next)) { rang++; } charge = next; }
        Check("a full charge lasts eight hours", Power.Drain(100, 8 * 3600) < 0.001 && Math.Abs(Power.Drain(100, 4 * 3600) - 50) < 0.001 ? 1 : 0, true);
        PinCode();
        Check("four alarms per discharge", rang == 4 ? 1 : 0, true);
        string folder = Path.Combine(Path.GetTempPath(), "alarm-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        string mp3 = Path.Combine(folder, "my.MP3"), wav = Path.Combine(folder, "my.wav"), text = Path.Combine(folder, "my.txt");
        foreach (string f in new string[] { mp3, wav, text }) { File.WriteAllText(f, f); }
        Check("siren by default", Alarm.Custom(folder) == null ? 1 : 0, true);
        Alarm.Choose(mp3, folder);
        Alarm.Choose(wav, folder);
        Check("the last chosen sound replaces the old one", Alarm.Custom(folder) == Path.Combine(folder, "alarm.wav") && !File.Exists(Path.Combine(folder, "alarm.mp3")) ? 1 : 0, true);
        bool refused = false;
        try { Alarm.Choose(text, folder); } catch (InvalidOperationException) { refused = true; }
        Check("other files are refused and the sound stays", refused && Alarm.Custom(folder) != null ? 1 : 0, true);
        Alarm.Reset(folder);
        Check("back to the siren", Alarm.Custom(folder) == null ? 1 : 0, true);
        Directory.Delete(folder, true);
    }

    private static bool Refused(string link)
    {
        try { Remote.Normalize(link); return false; } catch (FormatException) { return true; }
    }

    private static void RemoteFiles()
    {
        Check("link is normalised", Remote.Normalize(" https://a.b/x ") == "https://a.b/x/" && Remote.Normalize("https://a.b/x//") == "https://a.b/x/" && Remote.Normalize(null) == "" ? 1 : 0, true);
        Check("bad links are refused", Refused("http://a.b/x") && Refused("file:///c:/x") && Refused("a.b/x") && Refused("https://a.b/x?y=1") ? 1 : 0, true);
        string folder = Path.Combine(Path.GetTempPath(), "remote-" + Guid.NewGuid()), asked = "";
        string alarm = Remote.Local(folder, Remote.AlarmSound), music = Remote.Local(folder, Remote.Background);
        DateTime stamp = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        string body = "one";
        bool there = true;
        System.Net.HttpListener server = new System.Net.HttpListener();
        server.Prefixes.Add("http://127.0.0.1:18777/");
        server.Start();
        System.Threading.Thread thread = new System.Threading.Thread(delegate()
        {
            try
            {
                while (true)
                {
                    System.Net.HttpListenerContext c = server.GetContext();
                    string path = c.Request.Url.AbsolutePath, since = c.Request.Headers["If-Modified-Since"];
                    asked += path + " ";
                    c.Response.ContentType = path.Contains("game") ? "text/html" : "audio/mpeg";
                    c.Response.AddHeader("Last-Modified", stamp.ToString("R"));
                    if (path == "/k/audio/lock-music.mp3" || (path == "/k/audio/kesha.mp3" && !there)) { c.Response.StatusCode = 404; }
                    else if (since != null && DateTime.Parse(since).ToUniversalTime() >= stamp) { c.Response.StatusCode = 304; }
                    else { byte[] b = Encoding(body); c.Response.OutputStream.Write(b, 0, b.Length); }
                    c.Response.Close();
                }
            }
            catch (Exception) { }
        });
        thread.IsBackground = true;
        thread.Start();
        string url = Remote.Normalize("http://127.0.0.1:18777/k");
        Remote.Result r = Remote.Check(url, folder);
        Remote.Apply(r, folder);
        Check("fixed paths are asked", Remote.Files.All(delegate(string f) { return asked.Contains("/k/" + f + " "); }) ? 1 : 0, true);
        Check("found sounds are saved, a web page is not", File.ReadAllText(alarm) == "one" && File.Exists(music) && !File.Exists(Remote.Local(folder, Remote.GameMusic)) && r.Problem != null && r.Found.Count == 2 ? 1 : 0, true);
        r = Remote.Check(url, folder);
        Check("nothing is downloaded twice", r.Changes.Count == 0 && r.Found.Count == 2 ? 1 : 0, true);
        body = "two"; stamp = stamp.AddHours(1);
        Remote.Apply(Remote.Check(url, folder), folder);
        Check("a new version replaces the old one", File.ReadAllText(alarm) == "two" ? 1 : 0, true);
        there = false;
        Remote.Apply(Remote.Check(url, folder), folder);
        Check("a removed sound goes away, the rest stays", !File.Exists(alarm) && File.Exists(music) ? 1 : 0, true);
        server.Stop();
        r = Remote.Check(url, folder);
        Remote.Apply(r, folder);
        Check("sounds stay when the server is down", File.Exists(music) && r.Problem != null ? 1 : 0, true);
        Remote.Apply(Remote.Check("", folder), folder);
        Check("no link brings built-in sounds back", !File.Exists(music) ? 1 : 0, true);
        Directory.Delete(folder, true);
    }

    private static byte[] Encoding(string text) { return System.Text.Encoding.UTF8.GetBytes(text); }

    private static bool Typed(Pin pin, string keys)
    {
        bool open = false;
        foreach (char c in keys) { open = pin.Type(c); }
        return open;
    }

    private static void PinCode()
    {
        byte[] salt = { 1, 2, 3, 4, 5, 6, 7, 8 };
        string text = Convert.ToBase64String(salt), hash = Pin.Hash("314159", salt);
        Check("the right pin opens", Typed(new Pin(text, hash), "314159") && Typed(new Pin(text, hash), "00314159") ? 1 : 0, true);
        Check("a wrong or broken pin does not", Typed(new Pin(text, hash), "314158") || Typed(new Pin(text, hash), "31415") || Typed(new Pin(text, hash), "314a159") ? 0 : 1, true);
        Check("the test pin is not the real one", Typed(new Pin(), "314159") || Typed(new Pin(), "123456") || Typed(new Pin(), "000000") ? 0 : 1, true);
    }

    private static void Caterpillar()
    {
        CaterpillarWorld w = new CaterpillarWorld(1);
        w.Turn(-1, 0);
        w.Step();
        Check("cannot turn back", !w.Dead && w.Body[0] == new Point(7, 6) && w.Body.Count == 4 ? 1 : 0, true);
        w.Apple = new Point(8, 6);
        Check("eats and grows", w.Step() && w.Score == 1 && w.Body.Count == 5 && w.Before.Count == 5 && !w.Body.Contains(w.Apple) ? 1 : 0, true);
        w.Apple = new Point(0, 0);
        w.Turn(0, 1); w.Step(); w.Turn(-1, 0); w.Step(); w.Turn(0, -1); w.Step();
        Check("bites itself", w.Dead ? 1 : 0, true);
        w = new CaterpillarWorld(2);
        w.Apple = new Point(0, 0);
        for (int i = 0; i < 11; i++) { w.Step(); }
        Check("reaches the fence alive", !w.Dead && w.Body[0].X == CaterpillarWorld.Columns - 1 ? 1 : 0, true);
        w.Step();
        Check("the fence stops it", w.Dead ? 1 : 0, true);
        w = new CaterpillarWorld(3);
        w.Apple = new Point(0, 0);
        w.Turn(0, 1); w.Step(); w.Turn(-1, 0); w.Step(); w.Turn(0, -1); w.Step();
        Check("follows its own tail", !w.Dead ? 1 : 0, true);
        int won = 0;
        double seconds = 0;
        for (int seed = 0; seed < 50; seed++)
        {
            CaterpillarWorld g = new CaterpillarWorld(seed);
            double ms = 0;
            for (int i = 0; i < 3000 && !g.Dead && g.Score < GameForm.Goal; i++) { Reach(g); ms += g.StepMs; g.Step(); }
            if (g.Score >= GameForm.Goal) { won++; seconds += ms / 1000; }
        }
        Console.WriteLine("caterpillar: a simple bot won " + won + "/50, " + (seconds / Math.Max(1, won)).ToString("N0") + " s on average");
        Check("the goal can be reached", won >= 45 ? 1 : 0, true);
    }

    private static void Check(string name, double score, bool pass)
    {
        bool ok = score >= Sketch.PassScore == pass;
        if (!ok) { _failed++; }
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + " " + (score * 100).ToString("N0") + "%");
    }

    public static int Main(string[] args)
    {
        Sketch house = Make("0,100 0,250 200,250 200,100 0,100", "0,100 100,0 200,100", "80,250 80,180 120,180 120,250");
        Sketch star = Make("100,0 160,190 0,70 200,70 40,190 100,0");
        Sketch box = Make("0,0 200,0 200,250 0,250 0,0");
        Sketch zigzag = new Sketch();
        zigzag.Strokes.Add(new List<PointF>());
        for (int i = 0; i <= 60; i++) { zigzag.Strokes[0].Add(new PointF(i % 2 * 200, i * 4)); }
        foreach (Sketch s in new Sketch[] { house, star })
        {
            string n = s == house ? "house" : "star";
            Check(n + " same", Sketch.Similarity(s, s), true);
            for (int i = 0; i < 5; i++) { Check(n + " redrawn by hand", Sketch.Similarity(s, Redraw(s, 6, 0.6 + i * 0.3, i * 40, (i - 2) * 0.02)), true); }
            Check(n + " vs box", Sketch.Similarity(s, box), false);
            Check(n + " vs filled scribble", Sketch.Similarity(s, zigzag), false);
        }
        Check("house vs star", Sketch.Similarity(house, star), false);
        Check("house upside down", Sketch.Similarity(house, Redraw(house, 0, 1, 0, Math.PI)), false);
        Sloppy(house, star, box);
        Check("dot", Sketch.Similarity(house, Make("5,5")), false);
        Check("empty", Sketch.Similarity(house, new Sketch()), false);
        Check("line is too simple", Make("0,0 100,0").IsTooSimple ? 1 : 0, true);
        Check("house is fine", house.IsTooSimple ? 0 : 1, true);
        string path = Path.Combine(Path.GetTempPath(), "sketch-" + Guid.NewGuid() + ".bin");
        SketchKey.Save(path, new Sketch[] { house, star });
        Check("saved key", SketchKey.Match(SketchKey.Load(path), star), true);
        Check("key is not readable text", File.ReadAllText(path).Contains("100,250") ? 0 : 1, true);
        File.Delete(path);
        string code = SketchKey.ToCode(new Sketch[] { Redraw(house, 6, 1.3, 40, 0.02), Redraw(star, 6, 0.8, 10, 0) });
        System.Collections.Generic.List<Sketch> shared = SketchKey.FromCode(code);
        Check("shared code, house", SketchKey.Match(shared, Redraw(house, 5, 0.9, 5, -0.02)), true);
        Check("shared code, star", SketchKey.Match(shared, star), true);
        Check("shared code, box", SketchKey.Match(shared, box), false);
        Check("shared code is short, " + code.Length, code.Length < 3000 ? 1 : 0, true);
        Check("no embedded drawing by default", SketchKey.Embedded() == null ? 1 : 0, true);
        if (args.Length > 0) { File.WriteAllBytes(args[0], Scream.Wave()); }
        Caterpillar();
        Alarms();
        RemoteFiles();
        Console.WriteLine("sketch: " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
