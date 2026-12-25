using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Media;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TelefonApp
{
    public sealed class Sketch
    {
        public const double PassScore = 0.85;
        public const double NearScore = 0.72;
        private const double Tolerance = 0.07;
        private static readonly double[] Turns = { 0, -0.14, 0.14 }, Scales = { 1, 0.87, 1.15 }, Shifts = { 0, -0.06, 0.06 };
        private const double Step = 0.01;
        private const double MinLength = 2.0;

        public readonly List<List<PointF>> Strokes = new List<List<PointF>>();

        public bool IsEmpty { get { return Strokes.Count == 0; } }

        public bool IsTooSimple { get { return Normalized().Count * Step < MinLength; } }

        public List<PointF> Normalized()
        {
            List<PointF> result = new List<PointF>();
            List<PointF> all = Strokes.SelectMany(delegate(List<PointF> s) { return s; }).ToList();
            if (all.Count == 0) { return result; }
            float left = all.Min(delegate(PointF p) { return p.X; }), right = all.Max(delegate(PointF p) { return p.X; });
            float top = all.Min(delegate(PointF p) { return p.Y; }), bottom = all.Max(delegate(PointF p) { return p.Y; });
            float size = Math.Max(Math.Max(right - left, bottom - top), 1f);
            float cx = (left + right) / 2, cy = (top + bottom) / 2;
            foreach (List<PointF> stroke in Strokes)
            {
                List<PointF> n = stroke.Select(delegate(PointF p) { return new PointF((p.X - cx) / size, (p.Y - cy) / size); }).ToList();
                result.Add(n[0]);
                double untilNext = Step;
                for (int i = 1; i < n.Count; i++)
                {
                    double dx = n[i].X - n[i - 1].X, dy = n[i].Y - n[i - 1].Y;
                    double length = Math.Sqrt(dx * dx + dy * dy), at = untilNext;
                    for (; at <= length; at += Step)
                    {
                        result.Add(new PointF((float)(n[i - 1].X + dx * at / length), (float)(n[i - 1].Y + dy * at / length)));
                    }
                    untilNext = at - length;
                }
            }
            return result;
        }

        public static double Similarity(Sketch a, Sketch b)
        {
            List<PointF> x = Thin(a.Normalized()), y = Thin(b.Normalized());
            if (x.Count == 0 || y.Count == 0) { return 0; }
            double best = 0;
            foreach (double turn in Turns)
            foreach (double sx in Scales)
            foreach (double sy in Scales)
            foreach (double dx in Shifts)
            foreach (double dy in Shifts)
            {
                double cos = Math.Cos(turn), sin = Math.Sin(turn);
                List<PointF> moved = new List<PointF>(y.Count);
                foreach (PointF p in y)
                {
                    moved.Add(new PointF((float)((p.X * cos - p.Y * sin) * sx + dx), (float)((p.X * sin + p.Y * cos) * sy + dy)));
                }
                double there = Covered(x, moved);
                if (there > best) { best = Math.Max(best, Math.Min(there, Covered(moved, x))); }
            }
            return best;
        }

        private static List<PointF> Thin(List<PointF> points)
        {
            int step = Math.Max(1, points.Count / 130);
            return points.Where(delegate(PointF p, int i) { return i % step == 0; }).ToList();
        }

        private static double Covered(List<PointF> points, List<PointF> by)
        {
            int near = 0;
            foreach (PointF p in points)
            {
                foreach (PointF q in by)
                {
                    float dx = p.X - q.X, dy = p.Y - q.Y;
                    if (dx * dx + dy * dy <= Tolerance * Tolerance) { near++; break; }
                }
            }
            return (double)near / points.Count;
        }

        public Sketch Compact()
        {
            List<PointF> all = Strokes.SelectMany(delegate(List<PointF> s) { return s; }).ToList();
            float left = all.Min(delegate(PointF p) { return p.X; }), top = all.Min(delegate(PointF p) { return p.Y; });
            float size = Math.Max(Math.Max(all.Max(delegate(PointF p) { return p.X; }) - left, all.Max(delegate(PointF p) { return p.Y; }) - top), 1f);
            Sketch result = new Sketch();
            foreach (List<PointF> stroke in Strokes)
            {
                List<PointF> kept = new List<PointF>();
                for (int i = 0; i < stroke.Count; i++)
                {
                    PointF p = new PointF((float)Math.Round((stroke[i].X - left) / size * 250), (float)Math.Round((stroke[i].Y - top) / size * 250));
                    if (kept.Count > 0 && i < stroke.Count - 1)
                    {
                        PointF last = kept[kept.Count - 1];
                        if (Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) < 6) { continue; }
                    }
                    kept.Add(p);
                }
                result.Strokes.Add(kept);
            }
            return result;
        }

        public string Serialize()
        {
            return string.Join("|", Strokes.Select(delegate(List<PointF> s)
            {
                return string.Join(" ", s.Select(delegate(PointF p)
                {
                    return p.X.ToString(CultureInfo.InvariantCulture) + "," + p.Y.ToString(CultureInfo.InvariantCulture);
                }));
            }));
        }

        public static Sketch Parse(string text)
        {
            Sketch sketch = new Sketch();
            foreach (string stroke in text.Split('|'))
            {
                sketch.Strokes.Add(stroke.Split(' ').Select(delegate(string p)
                {
                    string[] xy = p.Split(',');
                    return new PointF(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture));
                }).ToList());
            }
            return sketch;
        }
    }

    public static class SketchKey
    {
        public static string DefaultPath { get { return Path.Combine(Path.GetDirectoryName(AppConfig.DefaultPath), "key.bin"); } }

        public static void Save(string path, IEnumerable<Sketch> samples)
        {
            string text = ToText(samples);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));
        }

        public static List<Sketch> Load(string path)
        {
            return FromText(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)));
        }

        private static string ToText(IEnumerable<Sketch> samples)
        {
            return string.Join("\n", samples.Select(delegate(Sketch s) { return s.Serialize(); }));
        }

        private static List<Sketch> FromText(string text)
        {
            return text.Split('\n').Select(delegate(string s) { return Sketch.Parse(s); }).ToList();
        }

        public static string ToCode(IEnumerable<Sketch> samples)
        {
            byte[] text = Encoding.UTF8.GetBytes(ToText(samples.Select(delegate(Sketch s) { return s.Compact(); })));
            using (MemoryStream m = new MemoryStream())
            {
                using (DeflateStream d = new DeflateStream(m, CompressionMode.Compress)) { d.Write(text, 0, text.Length); }
                return Convert.ToBase64String(m.ToArray());
            }
        }

        public static List<Sketch> FromCode(string code)
        {
            using (DeflateStream d = new DeflateStream(new MemoryStream(Convert.FromBase64String(code)), CompressionMode.Decompress))
            using (StreamReader r = new StreamReader(d, Encoding.UTF8)) { return FromText(r.ReadToEnd()); }
        }

        public static List<Sketch> Embedded()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("shared.key"))
            {
                if (s == null) { return null; }
                using (StreamReader r = new StreamReader(s)) { return FromCode(r.ReadToEnd().Trim()); }
            }
        }

        public const string FriendCommand = "irm https://raw.githubusercontent.com/yoshintame/telefon/main/friend.ps1 | iex";

        public static double Match(List<Sketch> samples, Sketch drawn)
        {
            return samples.Max(delegate(Sketch s) { return Sketch.Similarity(s, drawn); });
        }
    }

    public sealed class SketchCanvas : Control
    {
        private List<PointF> _current;

        public Sketch Sketch { get; private set; }

        public SketchCanvas()
        {
            Sketch = new Sketch();
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.White;
            Cursor = Cursors.Cross;
        }

        public void Clear()
        {
            Sketch = new Sketch();
            _current = null;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) { return; }
            _current = new List<PointF> { e.Location };
            Sketch.Strokes.Add(_current);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_current == null) { return; }
            PointF p = new PointF(Math.Max(0, Math.Min(Width, e.X)), Math.Max(0, Math.Min(Height, e.Y)));
            if (_current[_current.Count - 1] == p) { return; }
            _current.Add(p);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) { _current = null; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(Color.Black, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                foreach (List<PointF> s in Sketch.Strokes)
                {
                    if (s.Count > 1) { e.Graphics.DrawLines(pen, s.ToArray()); }
                    else { e.Graphics.FillEllipse(Brushes.Black, s[0].X - 2, s[0].Y - 2, 4, 4); }
                }
            }
            e.Graphics.DrawRectangle(Pens.Gray, 0, 0, Width - 1, Height - 1);
        }
    }

    public sealed class LockForm : SkinForm
    {
        private readonly string _keyPath;
        private readonly SketchCanvas _canvas = new SketchCanvas();
        private readonly Label _text = new Label();
        private readonly Button _clear = new SkinButton(), _restart = new SkinButton(), _done = new SkinButton(), _play = new SkinButton();
        private readonly List<Sketch> _samples;
        private readonly Task<Scream> _scream;
        private readonly Pin _pin = new Pin();
        private Sketch _first;

        public bool Plain { get; private set; }

        public LockForm(string keyPath, List<Sketch> samples)
        {
            _keyPath = keyPath;
            _samples = samples;
            System.Drawing.Rectangle[] screens = Screen.AllScreens.Select(delegate(Screen s) { return s.Bounds; }).ToArray();
            _scream = samples == null ? null : Task.Run(delegate { return new Scream(screens); });

            Text = "telefon";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            ClientSize = new Size(560, 520);
            _text.SetBounds(12, 10, 536, 48);
            _canvas.SetBounds(12, 62, 536, 402);
            _clear.SetBounds(12, 474, 110, 34);
            _restart.SetBounds(130, 474, 150, 34);
            _done.SetBounds(438, 474, 110, 34);
            _clear.Text = "Стереть";
            _restart.Text = "Начать заново";
            _done.Text = "Готово";
            _clear.Click += delegate { _canvas.Clear(); };
            _restart.Click += delegate { _first = null; _canvas.Clear(); ShowStep(null); };
            _done.Click += delegate { Done(); };
            _play.SetBounds(160, 474, 240, 34);
            _play.Text = "Или накормить гусеничку";
            _play.Visible = samples != null;
            _play.Click += delegate { PlayGame(); };
            Controls.AddRange(new Control[] { _text, _canvas, _clear, _restart, _done, _play });
            Skin.Apply(this);
            AcceptButton = _done;
            if (samples != null)
            {
                KeyPreview = true;
                KeyPress += delegate(object sender, KeyPressEventArgs e) { if (_pin.Type(e.KeyChar)) { Plain = true; Finish(); } };
                Shown += delegate { Music.Play(Music.TensionPath); };
                FormClosed += delegate { Music.Stop(); };
            }
            ShowStep(null);
        }

        private void ShowStep(string note)
        {
            _restart.Visible = _first != null;
            _text.Text = note ?? (_samples != null ? "Нарисуйте секретный рисунок и нажмите «Готово». Не знаете его? Накормите гусеничку: " + GameForm.Goal + " яблочек, и дверь откроется."
                : _first == null ? "Придумайте рисунок для друзей. Программа будет спрашивать его у них при каждом запуске. Важна только форма."
                : "Теперь повторите тот же рисунок, чтобы проверить, что он получается.");
        }

        private void Done()
        {
            Sketch drawn = _canvas.Sketch;
            if (drawn.IsEmpty) { return; }
            if (_samples != null)
            {
                double match = SketchKey.Match(_samples, drawn);
                if (match >= Sketch.PassScore) { Finish(); return; }
                _canvas.Clear();
                if (match >= Sketch.NearScore) { ShowStep("Почти похоже. Попробуйте ещё раз, чуть аккуратнее."); return; }
                ShowStep(null);
                Music.Stop();
                _scream.Result.Play(this);
                Music.Play(Music.TensionPath);
                return;
            }
            if (_first == null)
            {
                if (drawn.IsTooSimple) { ShowStep("Слишком просто, такое легко угадать. Добавьте линий и попробуйте ещё раз."); return; }
                _first = drawn;
                _canvas.Clear();
                ShowStep(null);
                return;
            }
            double score = Sketch.Similarity(_first, drawn);
            if (score < Sketch.PassScore)
            {
                _canvas.Clear();
                ShowStep("Совпало на " + Math.Floor(score * 100) + "%, нужно " + Math.Round(Sketch.PassScore * 100) + "%. Повторите ещё раз или начните заново с рисунком попроще.");
                return;
            }
            try { SketchKey.Save(_keyPath, new Sketch[] { _first, drawn }); }
            catch (Exception ex) { ShowStep("Не удалось сохранить рисунок: " + ex.Message); return; }
            Finish();
        }

        private void PlayGame()
        {
            Music.Stop();
            using (GameForm game = new GameForm(true, true, 0))
            {
                if (game.ShowDialog(this) == DialogResult.OK) { Finish(); return; }
            }
            Music.Play(Music.TensionPath);
        }

        private void Finish()
        {
            DialogResult = DialogResult.OK;
            Close();
        }

        public static bool Unlock()
        {
            List<Sketch> samples = SketchKey.Embedded();
            AppConfig config = AppConfig.Load(AppConfig.DefaultPath);
            if (samples == null || config.Plain) { return true; }
            using (LockForm f = new LockForm(null, samples))
            {
                if (f.ShowDialog() != DialogResult.OK) { return false; }
                if (f.Plain)
                {
                    config.Plain = true;
                    config.Save(AppConfig.DefaultPath);
                }
                return true;
            }
        }

        public static bool Change(IWin32Window owner, string keyPath)
        {
            using (LockForm f = new LockForm(keyPath, null)) { return f.ShowDialog(owner) == DialogResult.OK; }
        }
    }

    public sealed class Scream
    {
        private const double Seconds = 2.6;
        private const int Margin = 40;
        private readonly Rectangle[] _screens;
        private readonly Bitmap[] _pictures;
        private readonly byte[] _wave = Wave();

        public Scream(Rectangle[] screens)
        {
            _screens = screens;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("scream.png"))
            using (Bitmap source = new Bitmap(s))
            {
                _pictures = screens.Select(delegate(Rectangle r) { return Fill(source, r.Width + 2 * Margin, r.Height + 2 * Margin); }).ToArray();
            }
        }

        private static Bitmap Fill(Bitmap source, int width, int height)
        {
            double scale = Math.Max((double)width / source.Width, (double)height / source.Height);
            float w = (float)(source.Width * scale), h = (float)(source.Height * scale);
            Bitmap result = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(source, (width - w) / 2, (height - h) * 0.35f, w, h);
            }
            return result;
        }

        public void Play(Form owner)
        {
            using (SoundPlayer player = new SoundPlayer(new MemoryStream(_wave)))
            {
                List<Form> forms = new List<Form>();
                for (int i = 0; i < _screens.Length; i++) { forms.Add(new ScreamForm(_screens[i], _pictures[i], Margin)); }
                try { player.Play(); }
                catch (Exception) { }
                for (int i = 1; i < forms.Count; i++) { forms[i].Show(); }
                using (Timer timer = new Timer { Interval = (int)(Seconds * 1000) })
                {
                    timer.Tick += delegate { timer.Stop(); forms[0].Close(); };
                    timer.Start();
                    forms[0].ShowDialog(owner);
                }
                foreach (Form f in forms) { f.Dispose(); }
                player.Stop();
            }
            owner.Activate();
        }

        public static byte[] Wave()
        {
            const int rate = 44100;
            int count = (int)(rate * Seconds);
            Random random = new Random(13);
            double[] tones = { 1, 1.06, 1.41, 0.51 };
            double[] phase = new double[tones.Length];
            using (MemoryStream m = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(m))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + count * 2);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(count * 2);
                for (int i = 0; i < count; i++)
                {
                    double t = (double)i / rate;
                    double pitch = 820 + 520 * Math.Exp(-t * 1.6) + 90 * Math.Sin(2 * Math.PI * 23 * t) + 140 * Math.Sin(2 * Math.PI * 3.1 * t);
                    double v = 0.45 * (random.NextDouble() * 2 - 1);
                    for (int k = 0; k < tones.Length; k++)
                    {
                        phase[k] = (phase[k] + pitch * tones[k] / rate) % 1.0;
                        v += 0.5 * (2 * phase[k] - 1);
                    }
                    double envelope = Math.Min(1, t / 0.004) * Math.Min(1, (Seconds - t) / 0.35);
                    w.Write((short)(Math.Tanh(2.2 * v) * envelope * 0.92 * short.MaxValue));
                }
                w.Flush();
                return m.ToArray();
            }
        }
    }

    public sealed class ScreamForm : Form
    {
        private readonly Bitmap _picture;
        private readonly int _margin;
        private readonly Random _random = new Random();
        private readonly Timer _timer = new Timer();
        private int _dx, _dy;

        public ScreamForm(Rectangle bounds, Bitmap picture, int margin)
        {
            _picture = picture;
            _margin = margin;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = bounds;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Color.Black;
            _timer.Interval = 33;
            _timer.Tick += delegate
            {
                _dx = _random.Next(-_margin, _margin + 1) / 2;
                _dy = _random.Next(-_margin, _margin + 1) / 2;
                Invalidate();
            };
            Shown += delegate { _timer.Start(); };
        }

        protected override void OnPaint(PaintEventArgs e) { e.Graphics.DrawImageUnscaled(_picture, _dx - _margin, _dy - _margin); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
