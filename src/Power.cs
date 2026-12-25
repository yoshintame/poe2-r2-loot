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
        public const double SecondsPerCharge = 3000;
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
        private sealed class Bit { public float X, Y, Z, Dx, Dy, Dz, Age; }

        private const float Up = 2.5f, Low = 1.62f;
        private static readonly Color Wool = Color.FromArgb(246, 240, 250), Skin1 = Color.FromArgb(232, 186, 176), Slime = Color.FromArgb(122, 220, 104);
        private static readonly Color Wood = Color.FromArgb(200, 142, 92), Stone = Color.FromArgb(132, 122, 158), Plank = Color.FromArgb(222, 172, 112);
        private static readonly PointF[] Path = MakePath();

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<Bit> _bits = new List<Bit>();
        private readonly Random _random = new Random();
        private Bitmap _island;
        private float _arm, _pulse = -1;

        public bool Down;
        public double Value;

        public PlantView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
        }

        private float S { get { return Math.Min(Width / 760f, Height / 520f) * 58; } }

        private PointF P(float x, float y, float z)
        {
            float s = S;
            return new PointF(Width / 2f + (x - y - 1.1f) * 0.866f * s, Height * 0.335f + (x + y) * 0.5f * s - z * s);
        }

        public RectangleF Lever
        {
            get
            {
                PointF p = P(6.3f, 4.1f, 0.6f);
                float s = S;
                return new RectangleF(p.X - s, p.Y - s * 1.1f, s * 2, s * 2);
            }
        }

        private static PointF[] MakePath()
        {
            List<PointF> p = new List<PointF>();
            for (float x = 0.3f; x < 5.9f; x += 0.2f) { p.Add(new PointF(x, 4.55f)); }
            for (float y = 3.5f; y > 1.5f; y -= 0.2f) { p.Add(new PointF(6.25f, y)); }
            return p.ToArray();
        }

        public void Advance(float seconds)
        {
            float goal = Down ? 1 : 0, step = seconds / 0.14f;
            _arm = goal > _arm ? Math.Min(goal, _arm + step) : Math.Max(goal, _arm - step);
            if (_pulse >= 0) { _pulse += seconds * 1.7f; if (_pulse > 1.3f) { _pulse = -1; } }
            foreach (Bit b in _bits) { b.Age += seconds; b.X += b.Dx * seconds; b.Y += b.Dy * seconds; b.Z += b.Dz * seconds; b.Dz -= 5 * seconds; }
            _bits.RemoveAll(delegate(Bit b) { return b.Age > 0.8f; });
        }

        public void Rub()
        {
            for (int i = 0; i < 14; i++)
            {
                _bits.Add(new Bit { X = 1.9f + (float)_random.NextDouble() * 1.6f, Y = 3.0f, Z = 1.6f, Dx = (float)_random.NextDouble() * 2 - 1, Dy = (float)_random.NextDouble() * 1.6f, Dz = 1.2f + (float)_random.NextDouble() * 1.6f });
            }
        }

        public void Send() { _pulse = 0; }

        private static Color Shade(Color c, float k)
        {
            return Color.FromArgb(c.A, (int)Math.Max(0, Math.Min(255, c.R * k)), (int)Math.Max(0, Math.Min(255, c.G * k)), (int)Math.Max(0, Math.Min(255, c.B * k)));
        }

        private static float Grain(int a, int b, int c)
        {
            uint h = (uint)(a * 374761393 + b * 668265263 + c * 2147483629);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 255) / 255f;
        }

        private void Quad(Graphics g, Color c, PointF a, PointF b, PointF d, PointF e)
        {
            using (SolidBrush brush = new SolidBrush(c)) { g.FillPolygon(brush, new PointF[] { a, b, d, e }); }
        }

        private void Box(Graphics g, float x, float y, float z, float dx, float dy, float dz, Color color, float grain, float texel, int seed)
        {
            float x1 = x + dx, y1 = y + dy, z1 = z + dz;
            Quad(g, Shade(color, 1.06f), P(x, y, z1), P(x1, y, z1), P(x1, y1, z1), P(x, y1, z1));
            Quad(g, Shade(color, 0.72f), P(x1, y, z1), P(x1, y1, z1), P(x1, y1, z), P(x1, y, z));
            Quad(g, Shade(color, 0.88f), P(x, y1, z1), P(x1, y1, z1), P(x1, y1, z), P(x, y1, z));
            if (grain <= 0) { return; }
            int nx = Math.Max(1, (int)Math.Round(dx / texel)), ny = Math.Max(1, (int)Math.Round(dy / texel)), nz = Math.Max(1, (int)Math.Round(dz / texel));
            for (int i = 0; i < nx; i++)
            {
                float a = x + dx * i / nx, b = x + dx * (i + 1) / nx;
                for (int j = 0; j < ny; j++)
                {
                    float r = Grain(i, j, seed);
                    if (r < 0.45f) { continue; }
                    float c = y + dy * j / ny, d = y + dy * (j + 1) / ny;
                    Quad(g, Shade(color, 1.06f + (r - 0.72f) * grain), P(a, c, z1), P(b, c, z1), P(b, d, z1), P(a, d, z1));
                }
                for (int k = 0; k < nz; k++)
                {
                    float r = Grain(i, k, seed + 1);
                    if (r < 0.45f) { continue; }
                    float c = z + dz * k / nz, d = z + dz * (k + 1) / nz;
                    Quad(g, Shade(color, 0.88f + (r - 0.72f) * grain), P(a, y1, d), P(b, y1, d), P(b, y1, c), P(a, y1, c));
                }
            }
            for (int j = 0; j < ny; j++)
            {
                float a = y + dy * j / ny, b = y + dy * (j + 1) / ny;
                for (int k = 0; k < nz; k++)
                {
                    float r = Grain(j, k, seed + 2);
                    if (r < 0.45f) { continue; }
                    float c = z + dz * k / nz, d = z + dz * (k + 1) / nz;
                    Quad(g, Shade(color, 0.72f + (r - 0.72f) * grain), P(x1, a, d), P(x1, b, d), P(x1, b, c), P(x1, a, c));
                }
            }
        }

        private void FrontPixel(Graphics g, float x, float y, float z, float dy, float dz, Color c)
        {
            Quad(g, c, P(x, y, z + dz), P(x, y + dy, z + dz), P(x, y + dy, z), P(x, y, z));
        }

        private void DrawIsland()
        {
            _island = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
            using (Graphics g = Graphics.FromImage(_island))
            {
                float s = S;
                int bands = 13;
                for (int i = 0; i < bands; i++)
                {
                    float t = i / (bands - 1f);
                    Color c = t < 0.6f ? Mix(Color.FromArgb(88, 62, 168), Color.FromArgb(240, 128, 196), t / 0.6f) : Mix(Color.FromArgb(240, 128, 196), Color.FromArgb(255, 206, 168), (t - 0.6f) / 0.4f);
                    using (SolidBrush b = new SolidBrush(c)) { g.FillRectangle(b, 0, Height * i / bands, Width, Height / bands + 2); }
                }
                using (SolidBrush sun = new SolidBrush(Color.FromArgb(255, 236, 160)))
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, 255, 236, 160)))
                using (SolidBrush cloud = new SolidBrush(Color.FromArgb(150, 255, 240, 250)))
                {
                    g.FillRectangle(glow, s * 0.7f, s * 0.9f, s * 1.7f, s * 1.7f);
                    g.FillRectangle(sun, s * 0.95f, s * 1.15f, s * 1.2f, s * 1.2f);
                    g.FillRectangle(cloud, Width * 0.7f, s * 1.3f, s * 2.4f, s * 0.36f);
                    g.FillRectangle(cloud, Width * 0.74f, s * 1.0f, s * 1.3f, s * 0.36f);
                    g.FillRectangle(cloud, s * 0.2f, s * 4.3f, s * 1.7f, s * 0.3f);
                }
                for (int x = 0; x < 7; x++)
                {
                    for (int y = 0; y < 5; y++)
                    {
                        bool water = x >= 1 && x < 5 && y >= 1 && y < 4;
                        if (x == 6 || y == 4) { Box(g, x, y, -1, 1, 1, 0.72f, Color.FromArgb(142, 98, 128), 0.5f, 0.125f, x * 7 + y); }
                        if (water) { Box(g, x, y, -0.28f, 1, 1, 0.1f, Color.FromArgb(96, 150, 232), 0.22f, 0.125f, x * 5 + y * 3); }
                        else { Box(g, x, y, -0.28f, 1, 1, 0.28f, Color.FromArgb(104, 196, 148), 0.42f, 0.125f, x * 11 + y * 17); }
                    }
                }
                float[,] flowers = { { 0.4f, 1.4f }, { 0.5f, 3.2f }, { 5.4f, 0.5f }, { 5.5f, 2.6f }, { 3.6f, 0.4f } };
                for (int i = 0; i < flowers.GetLength(0); i++)
                {
                    Box(g, flowers[i, 0], flowers[i, 1], 0, 0.07f, 0.07f, 0.2f, Color.FromArgb(70, 150, 100), 0, 1, 0);
                    Box(g, flowers[i, 0] - 0.06f, flowers[i, 1] - 0.06f, 0.2f, 0.19f, 0.19f, 0.15f, i % 2 == 0 ? Color.FromArgb(255, 132, 190) : Color.FromArgb(255, 222, 120), 0, 1, 0);
                }
                Box(g, 2.25f, 0.05f, 0, 0.8f, 0.8f, 3.5f, Stone, 0.4f, 0.1f, 40);
            }
        }

        private static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_island != null) { _island.Dispose(); _island = null; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 50 || Height < 50) { return; }
            if (_island == null) { DrawIsland(); }
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(_island, 0, 0);
            float time = (float)_clock.Elapsed.TotalSeconds, bob = (float)Math.Round(Math.Sin(time * 2) * 2) * 0.02f;

            for (int i = 0; i < Path.Length; i++)
            {
                float near = _pulse < 0 ? 0 : Math.Max(0, 1 - Math.Abs(_pulse * Path.Length - i) / 5);
                Color c = Mix(Color.FromArgb(118, 40, 84), Color.FromArgb(255, 238, 130), Math.Max(near, Down ? 0.35f : 0));
                Box(g, Path[i].X, Path[i].Y, 0, 0.16f, 0.16f, 0.03f + near * 0.05f, c, 0, 1, 0);
            }

            DrawBattery(g);
            DrawBoatAndSheep(g, bob, time);
            DrawPiston(g, bob);
            foreach (Bit b in _bits) { Box(g, b.X, b.Y, b.Z, 0.09f, 0.09f, 0.09f, Wool, 0, 1, 0); }
            DrawLever(g);

            using (Font font = new Font("Consolas", S * 0.36f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                string text = Value >= Power.Full ? "ПОЛНЫЙ ЗАРЯД! ОВЦА МОЛОДЕЦ" : Down ? "НАЖМИ РЫЧАГ ЕЩЁ РАЗ" : "НАЖМИ РЫЧАГ";
                Rectangle r = new Rectangle(0, (int)(S * 0.25f), Width, (int)(S * 0.6f));
                TextRenderer.DrawText(g, text, font, new Rectangle(r.X + 2, r.Y + 2, r.Width, r.Height), Color.FromArgb(60, 30, 90), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, text, font, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                PointF p = P(6.2f, 0.9f, 3.25f);
                string percent = Math.Ceiling(Value) + "%";
                Rectangle q = new Rectangle((int)(p.X - S), (int)(p.Y - S * 0.35f), (int)(S * 2), (int)(S * 0.6f));
                TextRenderer.DrawText(g, percent, font, new Rectangle(q.X + 2, q.Y + 2, q.Width, q.Height), Color.FromArgb(60, 30, 90), TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, percent, font, q, Color.White, TextFormatFlags.HorizontalCenter);
            }
        }

        private void DrawBattery(Graphics g)
        {
            Box(g, 5.75f, 0.4f, 0, 0.95f, 0.95f, 0.22f, Stone, 0.4f, 0.12f, 60);
            for (int i = 0; i < 10; i++)
            {
                bool full = Value >= (i + 1) * 10 - 0.01, part = !full && Value > i * 10;
                Color c = full ? Power.ColorOf(Value) : part ? Mix(Color.FromArgb(56, 42, 88), Power.ColorOf(Value), 0.5f) : Color.FromArgb(56, 42, 88);
                Box(g, 5.82f, 0.47f, 0.22f + i * 0.23f, 0.81f, 0.81f, 0.21f, c, full ? 0.25f : 0.15f, 0.2f, 70 + i);
            }
            Box(g, 5.75f, 0.4f, 2.52f, 0.95f, 0.95f, 0.16f, Stone, 0.4f, 0.12f, 61);
            Box(g, 6.05f, 0.7f, 2.68f, 0.35f, 0.35f, 0.16f, Color.FromArgb(232, 226, 240), 0, 1, 0);
        }

        private void DrawBoatAndSheep(Graphics g, float bob, float time)
        {
            float z = -0.12f + bob - _arm * 0.05f, squash = _arm * 0.22f;
            Box(g, 1.35f, 1.55f, z, 3.4f, 1.9f, 0.14f, Shade(Wood, 0.85f), 0.3f, 0.14f, 80);
            Box(g, 1.2f, 1.4f, z, 3.7f, 0.16f, 0.62f, Wood, 0.35f, 0.14f, 81);
            Box(g, 1.2f, 1.4f, z, 0.16f, 2.2f, 0.62f, Wood, 0.35f, 0.14f, 82);

            float b = z + 0.42f, top = 1.0f - squash, wide = squash * 0.35f;
            foreach (float lx in new float[] { 2.0f, 3.1f }) { foreach (float ly in new float[] { 2.08f, 2.68f }) { Box(g, lx, ly, z + 0.14f, 0.24f, 0.24f, 0.3f, Skin1, 0.15f, 0.12f, 90); } }
            Box(g, 1.78f - wide / 2, 1.95f - wide / 2, b, 1.75f + wide, 1.08f + wide, top, Wool, 0.2f, 0.135f, 91);

            float hz = b + 0.48f - squash * 0.5f, hx = 3.42f, face = hx + 0.72f;
            Box(g, hx, 2.12f, hz, 0.72f, 0.74f, 0.7f, Skin1, 0.12f, 0.12f, 92);
            Box(g, hx - 0.05f, 2.06f, hz + 0.5f, 0.6f, 0.86f, 0.34f, Wool, 0.2f, 0.135f, 93);
            bool shut = _arm > 0.4f || time % 3.3f < 0.12f;
            Color dark = Color.FromArgb(52, 36, 74);
            foreach (float ey in new float[] { 2.16f, 2.62f })
            {
                if (shut) { FrontPixel(g, face, ey, hz + 0.33f, 0.2f, 0.05f, dark); }
                else
                {
                    FrontPixel(g, face, ey, hz + 0.29f, 0.2f, 0.16f, Color.White);
                    FrontPixel(g, face, ey + (ey < 2.4f ? 0.1f : 0), hz + 0.29f, 0.1f, 0.16f, dark);
                }
                FrontPixel(g, face, ey, hz + 0.16f, 0.16f, 0.08f, Color.FromArgb(240, 130, 160));
            }
            FrontPixel(g, face, 2.4f, hz + 0.16f, 0.18f, 0.1f, Color.FromArgb(214, 116, 134));
            if (_arm > 0.4f) { FrontPixel(g, face, 2.42f, hz + 0.02f, 0.14f, 0.12f, Color.FromArgb(255, 120, 150)); }

            Box(g, 1.2f, 3.44f, z, 3.7f, 0.16f, 0.62f, Wood, 0.35f, 0.14f, 83);
            Box(g, 4.74f, 1.4f, z, 0.16f, 2.2f, 0.62f, Wood, 0.35f, 0.14f, 84);
            for (int i = 0; i < 7; i++) { Box(g, 2.9f - i * 0.09f, 3.62f + i * 0.09f, z + 0.72f - i * 0.12f, 0.12f, 0.12f, 0.16f, Plank, 0, 1, 0); }
        }

        private void DrawPiston(Graphics g, float bob)
        {
            float tip = Up - (Up - Low) * _arm + bob * _arm;
            Box(g, 2.25f, 0.85f, 2.95f, 0.8f, 1.2f, 0.55f, Stone, 0.4f, 0.1f, 41);
            if (_arm > 0.02f && !Down)
            {
                for (int i = 0; i < 4; i++) { Box(g, 2.35f + i * 0.2f, 2.75f - i % 2 * 0.3f, Low - 0.05f, 0.07f, 0.07f, tip - Low + 0.1f, Color.FromArgb(200, Slime), 0, 1, 0); }
            }
            Box(g, 2.17f, 1.97f, tip, 0.98f, 1.01f, 0.32f, Slime, 0.4f, 0.115f, 42);
            Box(g, 2.38f, 2.98f, tip - 0.12f, 0.12f, 0.02f, 0.14f, Slime, 0, 1, 0);
            Box(g, 2.84f, 2.98f, tip - 0.2f, 0.12f, 0.02f, 0.22f, Slime, 0, 1, 0);
            Box(g, 2.2f, 2.0f, tip + 0.32f, 0.92f, 0.95f, 0.14f, Plank, 0.3f, 0.115f, 43);
            Box(g, 2.55f, 2.36f, tip + 0.46f, 0.22f, 0.22f, Math.Max(0.02f, 2.95f - tip - 0.46f), Plank, 0.25f, 0.11f, 44);
            Box(g, 2.15f, 1.95f, 2.95f, 1.02f, 1.05f, 0.85f, Stone, 0.45f, 0.115f, 45);
        }

        private void DrawLever(Graphics g)
        {
            Box(g, 5.95f, 3.8f, 0, 0.72f, 0.72f, 0.22f, Stone, 0.5f, 0.12f, 50);
            float angle = (-42 + 84 * _arm) * (float)Math.PI / 180, sx = (float)Math.Sin(angle), sz = (float)Math.Cos(angle);
            for (int i = 0; i < 9; i++)
            {
                Box(g, 6.24f + sx * i * 0.1f, 4.08f, 0.18f + sz * i * 0.1f, 0.15f, 0.15f, 0.15f, i > 6 ? Color.FromArgb(244, 92, 140) : Color.FromArgb(172, 116, 78), 0, 1, 0);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _island != null) { _island.Dispose(); }
            base.Dispose(disposing);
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
            _timer.Interval = 25;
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
