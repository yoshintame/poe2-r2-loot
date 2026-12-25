using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Text;
using System.Windows.Forms;

namespace VmLootApp
{
    public static class Power
    {
        public const double Full = 100;
        public const double SecondsPerCharge = 300;
        public const double PerCycle = 4;

        public static double Clamp(double value) { return double.IsNaN(value) ? Full : Math.Max(0, Math.Min(Full, value)); }

        public static double Drain(double value, double heldSeconds) { return Clamp(value - heldSeconds * Full / SecondsPerCharge); }

        public static Color ColorOf(double value)
        {
            return value > 50 ? Color.FromArgb(110, 226, 140) : value > 20 ? Color.FromArgb(255, 206, 92) : Color.FromArgb(255, 98, 104);
        }

        public static void Bolt(Graphics g, float x, float y, float s, Color color)
        {
            PointF[] p =
            {
                new PointF(x + s * 0.12f, y - s * 0.5f), new PointF(x - s * 0.3f, y + s * 0.08f), new PointF(x - s * 0.03f, y + s * 0.08f),
                new PointF(x - s * 0.12f, y + s * 0.5f), new PointF(x + s * 0.3f, y - s * 0.1f), new PointF(x + s * 0.03f, y - s * 0.1f)
            };
            using (SolidBrush b = new SolidBrush(color)) { g.FillPolygon(b, p); }
        }

        public static void Battery(Graphics g, RectangleF r, double value, Color shell)
        {
            float cap = r.Height * 0.08f, gap = Math.Max(3, r.Width * 0.08f);
            RectangleF body = new RectangleF(r.X, r.Y + cap, r.Width, r.Height - cap);
            using (SolidBrush b = new SolidBrush(shell)) { g.FillRectangle(b, r.X + r.Width * 0.32f, r.Y, r.Width * 0.36f, cap + 2); }
            using (GraphicsPath p = Skin.Round(body, r.Width * 0.14f))
            using (SolidBrush inside = new SolidBrush(Color.FromArgb(210, 24, 12, 44)))
            using (Pen edge = new Pen(shell, Math.Max(2, r.Width * 0.045f)))
            {
                g.FillPath(inside, p);
                g.DrawPath(edge, p);
            }
            float full = body.Height - gap * 2, height = (float)(full * Clamp(value) / Full);
            if (height > 1)
            {
                using (SolidBrush b = new SolidBrush(ColorOf(value))) { g.FillRectangle(b, body.X + gap, body.Bottom - gap - height, body.Width - gap * 2, height); }
            }
        }
    }

    public sealed class BatteryView : Control
    {
        private double _value;

        public BatteryView()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Size = new Size(54, 76);
        }

        public double Value
        {
            get { return _value; }
            set
            {
                bool changed = Math.Ceiling(value) != Math.Ceiling(_value);
                _value = value;
                if (changed) { Invalidate(); }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Power.Battery(g, new RectangleF(3, 2, Width - 7, Height - 5), _value, Color.White);
            Power.Bolt(g, Width / 2f, Height * 0.42f, Height * 0.4f, Color.FromArgb(235, 255, 255, 255));
            using (Font f = new Font("Segoe UI", Height * 0.17f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, Math.Ceiling(_value) + "%", f, new Rectangle(0, (int)(Height * 0.68f), Width, (int)(Height * 0.26f)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    public sealed class PlantView : Control
    {
        private sealed class Spark { public float At, Speed; }
        private sealed class Fluff { public float X, Y, Dx, Dy, Age; }

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<Spark> _sparks = new List<Spark>();
        private readonly List<Fluff> _fluff = new List<Fluff>();
        private readonly Random _random = new Random();
        private float _arm, _static;

        public bool Down;
        public double Value;

        public PlantView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
        }

        private float U { get { return Math.Min(Width / 760f, Height / 520f); } }

        public RectangleF Lever { get { float u = U; return new RectangleF(330 * u, 372 * u, 120 * u, 140 * u); } }

        public void Advance(float seconds)
        {
            float goal = Down ? 1 : 0, step = seconds / 0.13f;
            _arm = goal > _arm ? Math.Min(goal, _arm + step) : Math.Max(goal, _arm - step);
            _static = Math.Max(0, _static - seconds * 0.5f);
            foreach (Spark s in _sparks) { s.At += seconds * s.Speed; }
            _sparks.RemoveAll(delegate(Spark s) { return s.At > 1; });
            foreach (Fluff f in _fluff) { f.Age += seconds; f.X += f.Dx * seconds; f.Y += f.Dy * seconds; f.Dy += 60 * seconds; }
            _fluff.RemoveAll(delegate(Fluff f) { return f.Age > 0.9f; });
        }

        public void Rub()
        {
            _static = 1;
            for (int i = 0; i < 9; i++) { _fluff.Add(new Fluff { X = 235 + _random.Next(-50, 51), Y = 205, Dx = _random.Next(-90, 91), Dy = -_random.Next(30, 100) }); }
        }

        public void Send()
        {
            for (int i = 0; i < 6; i++) { _sparks.Add(new Spark { At = -i * 0.07f, Speed = 1.5f }); }
        }

        private static void Ball(Graphics g, Color c, float x, float y, float r)
        {
            using (SolidBrush b = new SolidBrush(c)) { g.FillEllipse(b, x - r, y - r, r * 2, r * 2); }
        }

        private static void Oval(Graphics g, Color c, float x, float y, float rx, float ry)
        {
            using (SolidBrush b = new SolidBrush(c)) { g.FillEllipse(b, x - rx, y - ry, rx * 2, ry * 2); }
        }

        private static PointF Wire(float t)
        {
            PointF a = new PointF(120, 330), b = new PointF(150, 470), c = new PointF(560, 500), d = new PointF(640, 392);
            float k = 1 - t;
            return new PointF(k * k * k * a.X + 3 * k * k * t * b.X + 3 * k * t * t * c.X + t * t * t * d.X, k * k * k * a.Y + 3 * k * k * t * b.Y + 3 * k * t * t * c.Y + t * t * t * d.Y);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 50 || Height < 50) { return; }
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float time = (float)_clock.Elapsed.TotalSeconds;
            using (LinearGradientBrush sky = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(158, 200, 255), Color.FromArgb(255, 222, 236), 90f)) { g.FillRectangle(sky, ClientRectangle); }
            using (SolidBrush under = new SolidBrush(Color.FromArgb(150, 214, 130))) { g.FillRectangle(under, 0, 300 * U, Width, Height); }
            g.ScaleTransform(U, U);

            Ball(g, Color.FromArgb(120, 255, 244, 190), 80, 66, 46);
            Ball(g, Color.FromArgb(255, 232, 140), 80, 66, 32);
            Oval(g, Color.FromArgb(174, 224, 156), 170, 330, 260, 74);
            Oval(g, Color.FromArgb(162, 218, 144), 590, 336, 280, 84);
            Oval(g, Color.FromArgb(120, 200, 236), 246, 346, 184, 44);
            Oval(g, Color.FromArgb(156, 220, 246), 246, 340, 168, 34);

            using (Pen wire = new Pen(Color.FromArgb(96, 84, 128), 7) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawBezier(wire, 120, 330, 150, 470, 560, 500, 640, 392); }
            foreach (Spark s in _sparks)
            {
                if (s.At < 0) { continue; }
                PointF p = Wire(s.At);
                Ball(g, Color.FromArgb(110, 255, 240, 120), p.X, p.Y, 15);
                Power.Bolt(g, p.X, p.Y, 26, Color.FromArgb(255, 250, 190));
            }

            float bob = (float)Math.Sin(time * 2) * 4, squash = _arm * 12;
            DrawSheep(g, 236, 262 + bob, squash, time);
            DrawBoat(g, 246, 318 + bob);
            DrawMachine(g, bob);
            foreach (Fluff f in _fluff) { Ball(g, Color.FromArgb((int)(230 * (1 - f.Age / 0.9f)), 255, 255, 255), f.X, f.Y, 7); }

            Power.Battery(g, new RectangleF(582, 150, 116, 246), Value, Color.FromArgb(255, 252, 244));
            Power.Bolt(g, 640, 262, 92, Color.FromArgb(230, 255, 255, 255));
            DrawLever(g);
            using (Font big = new Font("Comic Sans MS", 30, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font small = new Font("Comic Sans MS", 19, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(92, 84, 130)))
            using (SolidBrush white = new SolidBrush(Color.White))
            using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString(Math.Ceiling(Value) + "%", big, white, new RectangleF(570, 342, 140, 44), centre);
                string text = Value >= Power.Full ? "Полный заряд! Овечка молодец." : Down ? "Теперь подними рычаг!" : "Опусти рычаг: овечку почешут, побежит ток.";
                g.DrawString(text, small, ink, new RectangleF(120, 22, 560, 60), centre);
            }
        }

        private void DrawSheep(Graphics g, float x, float y, float squash, float time)
        {
            float puff = 1 + _static * 0.1f;
            Color wool = Color.FromArgb(255, 253, 248), shade = Color.FromArgb(232, 226, 240);
            float[] dx = { -62, -34, 0, 34, 62, -50, -16, 20, 50 }, dy = { 6, -22, -30, -24, 4, 26, 30, 30, 26 };
            for (int i = 0; i < dx.Length; i++) { Ball(g, shade, x + dx[i] * puff, y + dy[i] * puff + squash + 5, 33 * puff); }
            Oval(g, wool, x, y + squash, 74, 44);
            for (int i = 0; i < dx.Length; i++) { Ball(g, wool, x + dx[i] * puff, y + dy[i] * puff + squash * (dy[i] < 0 ? 1.4f : 0.6f), 31 * puff); }
            if (_static > 0.05f)
            {
                using (Pen hair = new Pen(Color.FromArgb((int)(255 * _static), 255, 224, 110), 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    for (int i = 0; i < 9; i++)
                    {
                        double a = Math.PI * (1.05 + i * 0.1125), wave = Math.Sin(time * 40 + i * 2) * 5;
                        g.DrawLine(hair, x + (float)Math.Cos(a) * 88, y + squash + (float)Math.Sin(a) * 58, x + (float)Math.Cos(a) * 108 + (float)wave, y + squash + (float)Math.Sin(a) * 78);
                    }
                }
            }
            float hx = x + 86, hy = y - 10 + squash * 0.7f;
            Color face = Color.FromArgb(120, 104, 142), dark = Color.FromArgb(62, 50, 86);
            Oval(g, face, hx - 32, hy - 6, 15, 8);
            Oval(g, face, hx + 32, hy - 6, 15, 8);
            Oval(g, face, hx, hy + 4, 27, 33);
            Ball(g, wool, hx - 13, hy - 26, 14);
            Ball(g, wool, hx + 13, hy - 26, 14);
            Ball(g, wool, hx, hy - 32, 16);
            bool happy = _arm > 0.4f || time % 3.4f < 0.12f;
            foreach (int side in new int[] { -1, 1 })
            {
                if (happy)
                {
                    using (Pen lid = new Pen(Color.White, 3.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawArc(lid, hx + side * 11 - 7, hy - 5, 14, 12, 200, 140); }
                }
                else
                {
                    Ball(g, Color.White, hx + side * 11, hy, 8);
                    Ball(g, dark, hx + side * 11 + 1.5f, hy + 1, 4.5f);
                    Ball(g, Color.White, hx + side * 11, hy - 1.5f, 1.8f);
                }
                Ball(g, Color.FromArgb(170, 255, 150, 180), hx + side * 18, hy + 13, 5);
            }
            using (Pen mouth = new Pen(Color.White, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawArc(mouth, hx - 7, hy + 12, 14, 10, 15, 150); }
        }

        private static void DrawBoat(Graphics g, float x, float y)
        {
            using (GraphicsPath hull = new GraphicsPath())
            using (SolidBrush wood = new SolidBrush(Color.FromArgb(214, 158, 104)))
            using (Pen edge = new Pen(Color.FromArgb(150, 100, 66), 4) { LineJoin = LineJoin.Round })
            using (Pen plank = new Pen(Color.FromArgb(184, 128, 82), 3))
            using (Pen oar = new Pen(Color.FromArgb(236, 190, 134), 9) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                hull.AddBezier(x - 138, y - 26, x - 60, y - 6, x + 60, y - 6, x + 146, y - 32);
                hull.AddBezier(x + 146, y - 32, x + 122, y + 26, x + 84, y + 34, x + 60, y + 34);
                hull.AddLine(x + 60, y + 34, x - 66, y + 34);
                hull.AddBezier(x - 66, y + 34, x - 104, y + 32, x - 126, y + 10, x - 138, y - 26);
                hull.CloseFigure();
                g.FillPath(wood, hull);
                g.DrawBezier(plank, x - 122, y + 2, x - 50, y + 14, x + 50, y + 14, x + 126, y - 2);
                g.DrawPath(edge, hull);
                g.DrawLine(oar, x - 44, y - 22, x - 84, y + 44);
                using (SolidBrush blade = new SolidBrush(Color.FromArgb(236, 190, 134))) { g.FillEllipse(blade, x - 103, y + 32, 28, 34); }
            }
        }

        private void DrawMachine(Graphics g, float bob)
        {
            Color metal = Color.FromArgb(196, 176, 236), dark = Color.FromArgb(146, 124, 196);
            using (Pen post = new Pen(dark, 20) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) { g.DrawLines(post, new PointF[] { new PointF(100, 336), new PointF(100, 118), new PointF(236, 118) }); }
            using (Pen shine = new Pen(metal, 9) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) { g.DrawLines(shine, new PointF[] { new PointF(97, 330), new PointF(97, 115), new PointF(232, 115) }); }
            float tip = 168 + _arm * (34 + bob);
            using (Pen rod = new Pen(Color.FromArgb(236, 232, 246), 13)) { g.DrawLine(rod, 236, 126, 236, tip); }
            using (GraphicsPath box = Skin.Round(new RectangleF(204, 92, 64, 56), 12))
            using (SolidBrush b = new SolidBrush(metal))
            using (Pen edge = new Pen(dark, 4))
            {
                g.FillPath(b, box);
                g.DrawPath(edge, box);
            }
            Power.Bolt(g, 236, 120, 34, Color.FromArgb(255, 244, 170));
            for (int i = -4; i <= 4; i++) { Ball(g, i % 2 == 0 ? Color.FromArgb(255, 156, 200) : Color.FromArgb(255, 184, 216), 236 + i * 11, tip + 8 + Math.Abs(i) * 1.2f, 12); }
            using (GraphicsPath bar = Skin.Round(new RectangleF(186, tip - 10, 100, 14), 6))
            using (SolidBrush b = new SolidBrush(dark)) { g.FillPath(b, bar); }
        }

        private void DrawLever(Graphics g)
        {
            Oval(g, Color.FromArgb(50, 40, 60, 40), 390, 492, 62, 12);
            float angle = (-38 + 76 * _arm) * (float)Math.PI / 180, x = 390 + (float)Math.Sin(angle) * 88, y = 470 - (float)Math.Cos(angle) * 88;
            using (Pen stick = new Pen(Color.FromArgb(176, 122, 80), 15) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(stick, 390, 470, x, y); }
            Ball(g, Color.FromArgb(224, 66, 92), x, y, 19);
            Ball(g, Color.FromArgb(170, 255, 255, 255), x - 6, y - 7, 5);
            using (GraphicsPath p = Skin.Round(new RectangleF(340, 462, 100, 34), 12))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(164, 152, 184)))
            using (Pen edge = new Pen(Color.FromArgb(118, 104, 142), 4))
            {
                g.FillPath(b, p);
                g.DrawPath(edge, p);
            }
        }
    }

    public sealed class PlantForm : Form
    {
        private readonly PlantView _view = new PlantView();
        private readonly Timer _timer = new Timer();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly SoundPlayer _bleat = new SoundPlayer(new MemoryStream(Bleat()));
        private readonly SoundPlayer _zap = new SoundPlayer(new MemoryStream(Zap()));
        private double _last;

        public double Value { get { return _view.Value; } }

        public PlantForm(double value)
        {
            _view.Value = value;
            Text = "Электростанция";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 520);
            KeyPreview = true;
            Controls.Add(_view);
            _view.MouseDown += delegate(object sender, MouseEventArgs e) { if (_view.Lever.Contains(e.Location)) { Pull(); } };
            _view.MouseMove += delegate(object sender, MouseEventArgs e) { _view.Cursor = _view.Lever.Contains(e.Location) ? Cursors.Hand : Cursors.Default; };
            _timer.Interval = 15;
            _timer.Tick += delegate
            {
                double now = _clock.Elapsed.TotalSeconds;
                _view.Advance((float)Math.Min(0.1, now - _last));
                _last = now;
                _view.Invalidate();
            };
            Shown += delegate { _timer.Start(); };
            FormClosed += delegate { _timer.Stop(); };
        }

        private static void Play(SoundPlayer player)
        {
            try { player.Play(); }
            catch (Exception) { }
        }

        private void Pull()
        {
            _view.Down = !_view.Down;
            if (_view.Down) { _view.Rub(); Play(_bleat); return; }
            _view.Value = Power.Clamp(_view.Value + Power.PerCycle);
            _view.Send();
            Play(_zap);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space && !_held) { _held = true; Pull(); }
            if (e.KeyCode == Keys.Escape) { Close(); }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Space) { _held = false; }
        }

        private bool _held;

        private static byte[] Sound(double seconds, Func<double, double> wave)
        {
            const int rate = 44100;
            int count = (int)(rate * seconds);
            using (MemoryStream m = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(m))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + count * 2);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(count * 2);
                for (int i = 0; i < count; i++) { w.Write((short)(Math.Max(-1, Math.Min(1, wave((double)i / rate))) * 0.4 * short.MaxValue)); }
                w.Flush();
                return m.ToArray();
            }
        }

        public static byte[] Bleat()
        {
            const double length = 0.55;
            return Sound(length, delegate(double t)
            {
                double phase = 2 * Math.PI * (350 * t - 60 * t * t) + 0.9 * Math.Sin(2 * Math.PI * 8.5 * t), v = 0;
                double[] parts = { 0.5, 0.8, 1, 0.75, 0.35, 0.2 };
                for (int k = 0; k < parts.Length; k++) { v += parts[k] * Math.Sin(phase * (k + 1)); }
                return v / 2.6 * (0.62 + 0.38 * Math.Sin(2 * Math.PI * 8.5 * t)) * Math.Min(1, t / 0.03) * Math.Min(1, (length - t) / 0.12);
            });
        }

        public static byte[] Zap()
        {
            const double length = 0.32;
            Random random = new Random(3);
            return Sound(length, delegate(double t)
            {
                double tone = Math.Sin(2 * Math.PI * (300 * t + 2200 * t * t)), crackle = random.NextDouble() < 0.18 ? random.NextDouble() * 2 - 1 : 0;
                return (tone * 0.6 + crackle * 0.6) * Math.Min(1, t / 0.01) * Math.Pow(1 - t / length, 0.7);
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); _bleat.Dispose(); _zap.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
