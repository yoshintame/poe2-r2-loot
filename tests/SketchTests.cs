using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using VmLootApp;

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
        Check("house without a door", Sketch.Similarity(house, Make("0,100 0,250 200,250 200,100 0,100", "0,100 100,0 200,100")), false);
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
        Console.WriteLine("sketch: " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
