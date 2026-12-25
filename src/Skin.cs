using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace VmLootApp
{
    public static class Skin
    {
        public static readonly Color Ink = Color.FromArgb(24, 12, 44);
        public static readonly Color Deep = Color.FromArgb(34, 18, 60);
        public static readonly Color Pink = Color.FromArgb(255, 122, 214);
        public static readonly Color Cyan = Color.FromArgb(120, 240, 255);
        public static readonly Color Money = Color.FromArgb(150, 255, 170);
        public static readonly Color Soft = Color.FromArgb(214, 196, 240);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Bitmap Backdrop(int width, int height)
        {
            Bitmap b = new Bitmap(Math.Max(1, width), Math.Max(1, height));
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle all = new Rectangle(0, 0, b.Width, b.Height);
                using (LinearGradientBrush sky = new LinearGradientBrush(all, Color.Black, Color.Black, 70f))
                {
                    ColorBlend blend = new ColorBlend();
                    blend.Colors = new Color[] { Color.FromArgb(58, 24, 104), Color.FromArgb(126, 48, 150), Color.FromArgb(196, 82, 168), Color.FromArgb(70, 92, 176) };
                    blend.Positions = new float[] { 0f, 0.4f, 0.7f, 1f };
                    sky.InterpolationColors = blend;
                    g.FillRectangle(sky, all);
                }
                Random random = new Random(2002);
                for (int i = 0; i < b.Width * b.Height / 9000; i++)
                {
                    Dollar(g, random.Next(b.Width), random.Next(b.Height), 16 + random.Next(26), random.Next(-35, 36), Color.FromArgb(26, 255, 255, 255));
                }
                for (int i = 0; i < b.Width * b.Height / 22000; i++)
                {
                    Sparkle(g, random.Next(b.Width), random.Next(b.Height), 3 + random.Next(7), Color.FromArgb(150, 255, 255, 255));
                }
            }
            return b;
        }

        public static void Dollar(Graphics g, float x, float y, float size, float angle, Color color)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform(angle);
            using (Font f = new Font("Georgia", size, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString("$", f, brush, 0, 0, centre);
            }
            g.Restore(state);
        }

        public static void Bill(Graphics g, float x, float y, float width, float angle)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform(angle);
            float h = width * 0.46f;
            RectangleF r = new RectangleF(-width / 2, -h / 2, width, h);
            using (SolidBrush paper = new SolidBrush(Color.FromArgb(176, 236, 176))) { g.FillRectangle(paper, r); }
            using (Pen edge = new Pen(Color.FromArgb(40, 110, 70), 1.4f))
            {
                g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
                g.DrawEllipse(edge, -h * 0.34f, -h * 0.34f, h * 0.68f, h * 0.68f);
            }
            Dollar(g, 0, 0, h * 0.72f, 0, Color.FromArgb(30, 100, 60));
            g.Restore(state);
        }

        public static void Sparkle(Graphics g, float x, float y, float r, Color color)
        {
            float s = r * 0.16f;
            PointF[] star =
            {
                new PointF(x, y - r), new PointF(x + s, y - s), new PointF(x + r, y), new PointF(x + s, y + s),
                new PointF(x, y + r), new PointF(x - s, y + s), new PointF(x - r, y), new PointF(x - s, y - s)
            };
            using (SolidBrush b = new SolidBrush(color)) { g.FillPolygon(b, star); }
        }

        public static void Chrome(Graphics g, string text, string family, float size, RectangleF area)
        {
            using (GraphicsPath path = new GraphicsPath())
            using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (FontFamily f = Family(family))
            {
                path.AddString(text, f, (int)(FontStyle.Bold | FontStyle.Italic), size, area, centre);
                RectangleF box = path.GetBounds();
                if (box.Width < 1 || box.Height < 1) { return; }
                using (Pen glow = new Pen(Color.FromArgb(90, 255, 90, 220), 12) { LineJoin = LineJoin.Round }) { g.DrawPath(glow, path); }
                using (Pen dark = new Pen(Ink, 6) { LineJoin = LineJoin.Round }) { g.DrawPath(dark, path); }
                box.Inflate(1, 1);
                using (LinearGradientBrush metal = new LinearGradientBrush(box, Color.White, Color.Black, 90f))
                {
                    ColorBlend blend = new ColorBlend();
                    blend.Colors = new Color[] { Color.White, Color.FromArgb(170, 210, 255), Color.FromArgb(60, 50, 120), Color.FromArgb(255, 190, 240), Color.White };
                    blend.Positions = new float[] { 0f, 0.44f, 0.52f, 0.72f, 1f };
                    metal.InterpolationColors = blend;
                    g.FillPath(metal, path);
                }
                using (Pen shine = new Pen(Color.FromArgb(220, 255, 255, 255), 1.2f)) { g.DrawPath(shine, path); }
            }
        }

        private static FontFamily Family(string name)
        {
            try { return new FontFamily(name); }
            catch (ArgumentException) { return new FontFamily(GenericFontFamilies.SansSerif); }
        }

        public static void Apply(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Label || c is Panel) { c.BackColor = Color.Transparent; }
                if (c is Label && c.ForeColor == Control.DefaultForeColor) { c.ForeColor = Color.White; }
                NumericUpDown n = c as NumericUpDown;
                if (n != null) { n.BackColor = Deep; n.ForeColor = Money; n.BorderStyle = BorderStyle.FixedSingle; continue; }
                Apply(c);
            }
        }
    }

    public class SkinForm : Form
    {
        private Bitmap _backdrop;

        public SkinForm()
        {
            DoubleBuffered = true;
            BackColor = Skin.Deep;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (ClientSize.Width < 1 || ClientSize.Height < 1) { return; }
            if (_backdrop == null || _backdrop.Size != ClientSize)
            {
                if (_backdrop != null) { _backdrop.Dispose(); }
                _backdrop = Skin.Backdrop(ClientSize.Width, ClientSize.Height);
            }
            e.Graphics.DrawImage(_backdrop, new Rectangle(Point.Empty, ClientSize));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _backdrop != null) { _backdrop.Dispose(); }
            base.Dispose(disposing);
        }
    }

    public sealed class SkinBox : Panel
    {
        private readonly string _title;

        public SkinBox(string title)
        {
            _title = title;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
            Padding = new Padding(12, 28, 12, 8);
            Margin = new Padding(3, 3, 3, 5);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (GraphicsPath p = Skin.Round(r, 10))
            using (SolidBrush glass = new SolidBrush(Color.FromArgb(150, Skin.Ink)))
            using (LinearGradientBrush edge = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), Skin.Pink, Skin.Cyan, 20f))
            using (Pen pen = new Pen(edge, 1.8f))
            {
                e.Graphics.FillPath(glass, p);
                e.Graphics.DrawPath(pen, p);
            }
            Skin.Sparkle(e.Graphics, 17, 15, 7, Color.White);
            using (Font f = new Font(Font, FontStyle.Bold | FontStyle.Italic))
            {
                TextRenderer.DrawText(e.Graphics, _title, f, new Point(27, 6), Skin.Pink);
            }
        }
    }

    public class SkinButton : Button
    {
        protected bool Hover, Pressed;

        public SkinButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { Hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Pressed = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { Pressed = true; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; base.OnMouseUp(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            ButtonRenderer.DrawParentBackground(e.Graphics, ClientRectangle, this);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Draw(e.Graphics);
        }

        protected virtual void Draw(Graphics g)
        {
            Rectangle all = new Rectangle(0, 0, Width, Height);
            Color top = !Enabled ? Color.FromArgb(120, 110, 150) : Hover ? Color.White : Color.FromArgb(246, 236, 255);
            Color bottom = !Enabled ? Color.FromArgb(92, 80, 124) : Pressed ? Skin.Cyan : Color.FromArgb(206, 160, 232);
            using (GraphicsPath p = Skin.Round(new RectangleF(1, 1, Width - 3, Height - 3), 7))
            using (LinearGradientBrush fill = new LinearGradientBrush(all, top, bottom, 90f))
            using (Pen edge = new Pen(Focused && Enabled ? Skin.Cyan : Skin.Ink, 1.6f))
            {
                g.FillPath(fill, p);
                g.DrawPath(edge, p);
            }
            TextRenderer.DrawText(g, Text, Font, all, Enabled ? Skin.Ink : Color.FromArgb(180, 170, 205),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public sealed class MarkButton : SkinButton
    {
        private readonly Color _color;

        public MarkButton(Color color)
        {
            _color = color;
            Text = "S";
            Size = new Size(104, 76);
        }

        protected override void Draw(Graphics g)
        {
            float w = Width, h = Height, o = Pressed ? 2 : 0;
            PointF[] box = { new PointF(4 + o, 5 + o), new PointF(w - 6 + o, 8 + o), new PointF(w - 5 + o, h - 5 + o), new PointF(6 + o, h - 6 + o) };
            using (SolidBrush fill = new SolidBrush(Hover ? ControlPaint.Light(_color, 0.35f) : _color)) { g.FillPolygon(fill, box); }
            using (Pen ink = new Pen(Color.Black, 3.2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawPolygon(ink, box);
                float cx = w / 2 + o, cy = h / 2 + o, k = h / 76f;
                g.DrawBezier(ink, cx + 15 * k, cy - 20 * k, cx - 14 * k, cy - 26 * k, cx - 22 * k, cy - 8 * k, cx, cy + 1 * k);
                g.DrawBezier(ink, cx, cy + 1 * k, cx + 22 * k, cy + 12 * k, cx + 6 * k, cy + 30 * k, cx - 17 * k, cy + 17 * k);
            }
        }
    }

    public sealed class SkinHeader : Control
    {
        private sealed class Falling { public float X, Y, Speed, Size, Angle, Spin; public bool Bill; }

        private readonly Random _random = new Random();
        private readonly List<Falling> _money = new List<Falling>();
        private readonly Timer _timer = new Timer();
        private float _phase;

        public SkinHeader()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
            for (int i = 0; i < 26; i++) { _money.Add(Drop(new Falling(), true)); }
            _timer.Interval = 40;
            _timer.Tick += delegate { Advance(); };
        }

        public bool Moving { get { return _timer.Enabled; } set { _timer.Enabled = value; } }

        private Falling Drop(Falling f, bool anywhere)
        {
            f.X = (float)_random.NextDouble();
            f.Y = anywhere ? (float)_random.NextDouble() * 1.3f - 0.2f : -0.25f;
            f.Speed = 0.006f + (float)_random.NextDouble() * 0.014f;
            f.Size = 15 + _random.Next(16);
            f.Angle = _random.Next(360);
            f.Spin = _random.Next(-5, 6);
            f.Bill = _random.Next(3) > 0;
            return f;
        }

        private void Advance()
        {
            _phase = (_phase + 0.03f) % 1f;
            foreach (Falling f in _money)
            {
                f.Y += f.Speed;
                f.Angle += f.Spin;
                if (f.Y > 1.25f) { Drop(f, false); }
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = Width, h = Height;
            if (w < 2 || h < 2) { return; }
            float horizon = h * 0.62f;
            using (LinearGradientBrush sky = new LinearGradientBrush(new RectangleF(0, -1, w, horizon + 2), Color.FromArgb(40, 20, 96), Color.FromArgb(255, 132, 200), 90f)) { g.FillRectangle(sky, 0, 0, w, horizon); }
            float sun = h * 0.86f;
            RectangleF disc = new RectangleF(w / 2f - sun / 2, horizon - sun * 0.8f, sun, sun);
            using (LinearGradientBrush glow = new LinearGradientBrush(disc, Color.FromArgb(255, 244, 170), Color.FromArgb(255, 90, 170), 90f)) { g.FillEllipse(glow, disc); }
            using (LinearGradientBrush ground = new LinearGradientBrush(new RectangleF(0, horizon - 1, w, h - horizon + 2), Color.FromArgb(70, 24, 120), Color.FromArgb(20, 8, 46), 90f)) { g.FillRectangle(ground, 0, horizon, w, h - horizon); }
            using (Pen grid = new Pen(Color.FromArgb(170, Skin.Cyan), 1f))
            {
                for (int i = 0; i < 7; i++)
                {
                    float y = horizon + (h - horizon) * (float)Math.Pow((i + _phase) / 7, 2);
                    g.DrawLine(grid, 0, y, w, y);
                }
                for (int i = -14; i <= 14; i++) { g.DrawLine(grid, w / 2f + i * w * 0.035f, horizon, w / 2f + i * w * 0.16f, h); }
            }
            foreach (Falling f in _money)
            {
                if (f.Bill) { Skin.Bill(g, f.X * w, f.Y * h, f.Size * 1.5f, f.Angle); }
                else { Skin.Dollar(g, f.X * w, f.Y * h, f.Size * 1.4f, f.Angle, Skin.Money); }
            }
            SadGuy(g, 12, h * 0.08f, h * 0.92f);
            Cup(g, w - h * 0.72f, h * 0.2f, h * 0.72f);
            Skin.Chrome(g, "$ LOOT $", "Arial Black", h * 0.46f, new RectangleF(0, 0, w, h * 0.72f));
            using (Font small = new Font("Yu Gothic UI", h * 0.115f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush white = new SolidBrush(Color.White))
            using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString("悲しい    2002    お金", small, white, new RectangleF(0, h * 0.76f, w, h * 0.2f), centre);
            }
            Skin.Sparkle(g, w * 0.29f, h * 0.2f, h * 0.13f, Color.White);
            Skin.Sparkle(g, w * 0.72f, h * 0.55f, h * 0.1f, Color.White);
            using (Pen edge = new Pen(Skin.Pink, 2)) { g.DrawRectangle(edge, 1, 1, w - 2, h - 2); }
        }

        private static void SadGuy(Graphics g, float x, float y, float s)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(s / 100, s / 100);
            using (Pen ink = new Pen(Skin.Ink, 3) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (SolidBrush skin = new SolidBrush(Color.FromArgb(255, 222, 206)))
            using (SolidBrush hat = new SolidBrush(Color.FromArgb(120, 214, 240)))
            using (SolidBrush brim = new SolidBrush(Color.FromArgb(86, 176, 214)))
            using (SolidBrush shirt = new SolidBrush(Color.FromArgb(250, 250, 255)))
            using (SolidBrush tear = new SolidBrush(Color.FromArgb(110, 200, 255)))
            {
                g.FillPie(shirt, 8, 78, 84, 60, 180, 180);
                g.DrawArc(ink, 8, 78, 84, 60, 180, 180);
                g.FillEllipse(skin, 24, 28, 52, 58);
                g.DrawEllipse(ink, 24, 28, 52, 58);
                PointF[] crown = { new PointF(28, 32), new PointF(34, 6), new PointF(66, 6), new PointF(72, 32) };
                g.FillPolygon(hat, crown);
                g.DrawPolygon(ink, crown);
                PointF[] edge = { new PointF(28, 30), new PointF(72, 30), new PointF(90, 47), new PointF(10, 47) };
                g.FillPolygon(brim, edge);
                g.DrawPolygon(ink, edge);
                Skin.Dollar(g, 50, 20, 20, 0, Color.White);
                g.DrawArc(ink, 34, 52, 11, 7, 20, 140);
                g.DrawArc(ink, 55, 52, 11, 7, 20, 140);
                g.DrawArc(ink, 42, 72, 16, 9, 200, 140);
                g.FillEllipse(tear, 36, 60, 6, 11);
                g.FillEllipse(tear, 59, 62, 6, 11);
            }
            g.Restore(state);
        }

        private static void Cup(Graphics g, float x, float y, float s)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(s / 100, s / 100);
            using (Pen ink = new Pen(Skin.Ink, 3) { LineJoin = LineJoin.Round })
            using (SolidBrush foam = new SolidBrush(Color.White))
            using (SolidBrush drink = new SolidBrush(Color.FromArgb(150, 60, 220)))
            using (Pen drip = new Pen(Color.FromArgb(150, 60, 220), 6) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                PointF[] outer = { new PointF(16, 22), new PointF(84, 22), new PointF(73, 98), new PointF(27, 98) };
                g.FillPolygon(foam, outer);
                g.DrawPolygon(ink, outer);
                g.FillEllipse(drink, 16, 14, 68, 17);
                g.DrawEllipse(ink, 16, 14, 68, 17);
                g.DrawLine(drip, 28, 28, 30, 50);
                g.DrawLine(drip, 41, 30, 42, 42);
                g.DrawLine(drip, 70, 28, 67, 58);
                g.DrawLine(ink, 23, 66, 78, 66);
                Skin.Dollar(g, 50, 82, 30, 0, Color.FromArgb(150, 60, 220));
            }
            g.Restore(state);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
