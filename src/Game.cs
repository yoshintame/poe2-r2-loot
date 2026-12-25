using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Media;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VmLootApp
{
    public sealed class CaterpillarWorld
    {
        public const int Columns = 18, Rows = 12;

        private readonly Random _random;
        private readonly Queue<Point> _turns = new Queue<Point>();

        public List<Point> Body = new List<Point>();
        public List<Point> Before = new List<Point>();
        public Point Direction = new Point(1, 0);
        public Point Apple;
        public int Score;
        public bool Dead;

        public CaterpillarWorld(int seed)
        {
            _random = new Random(seed);
            for (int i = 0; i < 4; i++) { Body.Add(new Point(6 - i, Rows / 2)); }
            Before = new List<Point>(Body);
            PlaceApple();
        }

        public int StepMs { get { return Math.Max(95, 190 - Score * 5); } }

        private void PlaceApple()
        {
            List<Point> free = new List<Point>();
            for (int x = 0; x < Columns; x++)
            {
                for (int y = 0; y < Rows; y++) { if (!Body.Contains(new Point(x, y))) { free.Add(new Point(x, y)); } }
            }
            if (free.Count > 0) { Apple = free[_random.Next(free.Count)]; }
        }

        public void Turn(int x, int y)
        {
            Point last = _turns.Count > 0 ? _turns.Last() : Direction;
            bool same = last.X == x && last.Y == y, back = last.X == -x && last.Y == -y;
            if (!same && !back && _turns.Count < 2) { _turns.Enqueue(new Point(x, y)); }
        }

        public bool Step()
        {
            if (Dead) { return false; }
            if (_turns.Count > 0) { Direction = _turns.Dequeue(); }
            Point head = new Point(Body[0].X + Direction.X, Body[0].Y + Direction.Y);
            bool eats = head == Apple;
            int solid = eats ? Body.Count : Body.Count - 1;
            if (head.X < 0 || head.Y < 0 || head.X >= Columns || head.Y >= Rows || Body.Take(solid).Contains(head))
            {
                Dead = true;
                Before = new List<Point>(Body);
                return false;
            }
            List<Point> before = new List<Point>(Body);
            Body.Insert(0, head);
            if (eats)
            {
                Score++;
                before.Add(before[before.Count - 1]);
                PlaceApple();
            }
            else { Body.RemoveAt(Body.Count - 1); }
            Before = before;
            return eats;
        }
    }

    public sealed class GameView : Control
    {
        private sealed class Heart { public float X, Y, Age, Drift; }

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<Heart> _hearts = new List<Heart>();
        private readonly Random _random = new Random();
        private Bitmap _meadow;

        public CaterpillarWorld World;
        public float Progress;
        public string Title, Hint, Status = "";

        public GameView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
        }

        private float Cell { get { return Math.Min(Width / (CaterpillarWorld.Columns + 1f), Height / (CaterpillarWorld.Rows + 2.6f)); } }
        private float Left0 { get { return (Width - Cell * CaterpillarWorld.Columns) / 2; } }
        private float Top0 { get { return Cell * 2.1f; } }

        private PointF At(float x, float y) { return new PointF(Left0 + (x + 0.5f) * Cell, Top0 + (y + 0.5f) * Cell); }

        public void Celebrate(Point where)
        {
            for (int i = 0; i < 5; i++) { _hearts.Add(new Heart { X = where.X + (float)_random.NextDouble() - 0.5f, Y = where.Y, Drift = (float)_random.NextDouble() - 0.5f }); }
        }

        public void Advance(float seconds)
        {
            foreach (Heart h in _hearts) { h.Age += seconds; h.Y -= seconds * 1.6f; h.X += h.Drift * seconds; }
            _hearts.RemoveAll(delegate(Heart h) { return h.Age > 1; });
        }

        private static void Ball(Graphics g, Color c, float x, float y, float r)
        {
            using (SolidBrush b = new SolidBrush(c)) { g.FillEllipse(b, x - r, y - r, r * 2, r * 2); }
        }

        private static void HeartShape(Graphics g, float x, float y, float r, Color c)
        {
            using (GraphicsPath p = new GraphicsPath())
            using (SolidBrush b = new SolidBrush(c))
            {
                p.AddBezier(x, y + r, x - r * 1.9f, y - r * 0.2f, x - r * 0.7f, y - r * 1.4f, x, y - r * 0.35f);
                p.AddBezier(x, y - r * 0.35f, x + r * 0.7f, y - r * 1.4f, x + r * 1.9f, y - r * 0.2f, x, y + r);
                g.FillPath(b, p);
            }
        }

        private void DrawMeadow()
        {
            _meadow = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
            float c = Cell;
            Random random = new Random(7);
            using (Graphics g = Graphics.FromImage(_meadow))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (LinearGradientBrush sky = new LinearGradientBrush(new RectangleF(0, -1, Width, Top0 + 2), Color.FromArgb(150, 214, 255), Color.FromArgb(226, 246, 255), 90f)) { g.FillRectangle(sky, 0, 0, Width, Top0); }
                Ball(g, Color.FromArgb(90, 255, 240, 150), Width - c * 1.6f, c * 0.9f, c * 1.05f);
                Ball(g, Color.FromArgb(255, 222, 100), Width - c * 1.6f, c * 0.9f, c * 0.7f);
                for (int i = 0; i < 3; i++)
                {
                    float x = Width * (0.42f + i * 0.15f), y = c * (0.55f + i % 2 * 0.35f);
                    foreach (float d in new float[] { -0.5f, 0, 0.5f }) { Ball(g, Color.FromArgb(235, 255, 255, 255), x + d * c, y + Math.Abs(d) * c * 0.25f, c * (0.42f - Math.Abs(d) * 0.2f)); }
                }
                using (SolidBrush grass = new SolidBrush(Color.FromArgb(150, 214, 130))) { g.FillRectangle(grass, 0, Top0 - c * 0.45f, Width, Height); }
                for (int x = 0; x < CaterpillarWorld.Columns; x++)
                {
                    for (int y = 0; y < CaterpillarWorld.Rows; y++)
                    {
                        using (SolidBrush b = new SolidBrush((x + y) % 2 == 0 ? Color.FromArgb(204, 243, 184) : Color.FromArgb(192, 236, 170))) { g.FillRectangle(b, Left0 + x * c, Top0 + y * c, c + 1, c + 1); }
                    }
                }
                Color[] petals = { Color.FromArgb(255, 176, 208), Color.White, Color.FromArgb(196, 184, 255), Color.FromArgb(255, 226, 140) };
                for (int i = 0; i < 26; i++)
                {
                    PointF p = At(random.Next(CaterpillarWorld.Columns) + (float)random.NextDouble() * 0.5f - 0.25f, random.Next(CaterpillarWorld.Rows));
                    for (int k = 0; k < 5; k++) { Ball(g, Color.FromArgb(190, petals[i % 4]), p.X + (float)Math.Cos(k * 1.257) * c * 0.1f, p.Y + (float)Math.Sin(k * 1.257) * c * 0.1f, c * 0.075f); }
                    Ball(g, Color.FromArgb(255, 200, 80), p.X, p.Y, c * 0.055f);
                }
                using (Pen fence = new Pen(Color.FromArgb(255, 250, 240), c * 0.14f) { LineJoin = LineJoin.Round })
                using (Pen shade = new Pen(Color.FromArgb(120, 110, 160, 100), c * 0.2f) { LineJoin = LineJoin.Round })
                {
                    RectangleF r = new RectangleF(Left0 - c * 0.1f, Top0 - c * 0.1f, c * CaterpillarWorld.Columns + c * 0.2f, c * CaterpillarWorld.Rows + c * 0.2f);
                    g.DrawRectangle(shade, r.X, r.Y + c * 0.06f, r.Width, r.Height);
                    g.DrawRectangle(fence, r.X, r.Y, r.Width, r.Height);
                }
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_meadow != null) { _meadow.Dispose(); _meadow = null; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 50 || Height < 50) { return; }
            if (_meadow == null) { DrawMeadow(); }
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(_meadow, 0, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float c = Cell, time = (float)_clock.Elapsed.TotalSeconds;
            if (World != null)
            {
                DrawApple(g, At(World.Apple.X, World.Apple.Y), c, time);
                DrawCaterpillar(g, c, time);
            }
            foreach (Heart h in _hearts)
            {
                PointF p = At(h.X, h.Y);
                HeartShape(g, p.X, p.Y, c * 0.22f, Color.FromArgb((int)(230 * (1 - h.Age)), 255, 110, 160));
            }
            using (Font f = new Font("Comic Sans MS", c * 0.72f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(92, 84, 130))) { g.DrawString(Status, f, ink, Left0, c * 0.45f); }
            if (Title != null) { DrawCard(g, c); }
        }

        private void DrawCard(Graphics g, float c)
        {
            RectangleF r = new RectangleF(Width / 2f - c * 6.6f, Height / 2f - c * 1.6f, c * 13.2f, c * 4.4f);
            using (GraphicsPath p = Skin.Round(r, c * 0.6f))
            using (SolidBrush paper = new SolidBrush(Color.FromArgb(240, 255, 252, 244)))
            using (Pen edge = new Pen(Color.FromArgb(255, 160, 200), c * 0.12f))
            {
                g.FillPath(paper, p);
                g.DrawPath(edge, p);
            }
            using (Font big = new Font("Comic Sans MS", c * 0.78f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font small = new Font("Comic Sans MS", c * 0.52f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush pink = new SolidBrush(Color.FromArgb(232, 92, 150)))
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(92, 84, 130)))
            using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(Title, big, pink, new RectangleF(r.X, r.Y + c * 0.2f, r.Width, c * 1.5f), centre);
                g.DrawString(Hint, small, ink, new RectangleF(r.X + c * 0.4f, r.Y + c * 1.7f, r.Width - c * 0.8f, c * 2.4f), centre);
            }
        }

        private static void DrawApple(Graphics g, PointF p, float c, float time)
        {
            Ball(g, Color.FromArgb(50, 40, 90, 40), p.X, p.Y + c * 0.36f, c * 0.24f);
            float y = p.Y + (float)Math.Sin(time * 4) * c * 0.06f;
            Ball(g, Color.FromArgb(240, 78, 88), p.X - c * 0.12f, y, c * 0.27f);
            Ball(g, Color.FromArgb(240, 78, 88), p.X + c * 0.12f, y, c * 0.27f);
            Ball(g, Color.FromArgb(190, 255, 255, 255), p.X - c * 0.17f, y - c * 0.1f, c * 0.07f);
            using (Pen stem = new Pen(Color.FromArgb(130, 90, 60), c * 0.07f)) { g.DrawLine(stem, p.X, y - c * 0.18f, p.X + c * 0.04f, y - c * 0.38f); }
            using (SolidBrush leaf = new SolidBrush(Color.FromArgb(104, 190, 90))) { g.FillEllipse(leaf, p.X + c * 0.05f, y - c * 0.44f, c * 0.26f, c * 0.15f); }
        }

        private void DrawCaterpillar(Graphics g, float c, float time)
        {
            List<PointF> points = new List<PointF>();
            for (int i = 0; i < World.Body.Count; i++)
            {
                Point a = World.Before[i], b = World.Body[i];
                points.Add(At(a.X + (b.X - a.X) * Progress, a.Y + (b.Y - a.Y) * Progress));
            }
            foreach (PointF p in points) { Ball(g, Color.FromArgb(38, 40, 90, 40), p.X, p.Y + c * 0.2f, c * 0.46f); }
            for (int i = points.Count - 1; i > 0; i--)
            {
                PointF p = points[i];
                float r = c * (0.43f + 0.025f * (float)Math.Sin(time * 7 + i)) * (i == points.Count - 1 ? 0.8f : 1f);
                float kick = (float)Math.Sin(time * 14 + i * 1.7f) * c * 0.06f;
                Ball(g, Color.FromArgb(150, 112, 170), p.X - r * 0.55f + kick, p.Y + r * 0.9f, c * 0.1f);
                Ball(g, Color.FromArgb(150, 112, 170), p.X + r * 0.55f - kick, p.Y + r * 0.9f, c * 0.1f);
                Ball(g, i % 2 == 0 ? Color.FromArgb(255, 222, 104) : Color.FromArgb(186, 164, 226), p.X, p.Y, r);
                Ball(g, Color.FromArgb(110, 255, 255, 255), p.X - r * 0.35f, p.Y - r * 0.4f, r * 0.28f);
            }
            PointF h = points[0];
            float s = c * 0.62f, sway = (float)Math.Sin(time * 6) * c * 0.07f;
            using (Pen horn = new Pen(Color.FromArgb(150, 112, 170), c * 0.08f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(horn, h.X - s * 0.35f, h.Y - s * 0.8f, h.X - s * 0.55f + sway, h.Y - s * 1.45f);
                g.DrawLine(horn, h.X + s * 0.35f, h.Y - s * 0.8f, h.X + s * 0.55f + sway, h.Y - s * 1.45f);
            }
            Ball(g, Color.FromArgb(255, 130, 176), h.X - s * 0.55f + sway, h.Y - s * 1.5f, c * 0.13f);
            Ball(g, Color.FromArgb(255, 130, 176), h.X + s * 0.55f + sway, h.Y - s * 1.5f, c * 0.13f);
            Ball(g, Color.FromArgb(255, 222, 104), h.X, h.Y, s);
            Ball(g, Color.FromArgb(120, 255, 255, 255), h.X - s * 0.45f, h.Y - s * 0.55f, s * 0.2f);
            PointF apple = At(World.Apple.X, World.Apple.Y);
            float ax = apple.X - h.X, ay = apple.Y - h.Y, far = Math.Max(1, (float)Math.Sqrt(ax * ax + ay * ay));
            bool blink = time % 3.2f < 0.13f;
            foreach (int side in new int[] { -1, 1 })
            {
                float x = h.X + side * s * 0.4f, y = h.Y - s * 0.12f;
                if (blink)
                {
                    using (Pen lid = new Pen(Color.FromArgb(70, 56, 96), c * 0.07f)) { g.DrawLine(lid, x - s * 0.22f, y, x + s * 0.22f, y); }
                }
                else
                {
                    Ball(g, Color.White, x, y, s * 0.34f);
                    Ball(g, Color.FromArgb(70, 56, 96), x + ax / far * s * 0.12f, y + ay / far * s * 0.12f, s * 0.2f);
                    Ball(g, Color.White, x + ax / far * s * 0.12f - s * 0.06f, y + ay / far * s * 0.12f - s * 0.08f, s * 0.07f);
                }
                Ball(g, Color.FromArgb(150, 255, 140, 160), h.X + side * s * 0.68f, h.Y + s * 0.3f, s * 0.15f);
            }
            if (far < c * 2.2f)
            {
                Ball(g, Color.FromArgb(200, 80, 110), h.X, h.Y + s * 0.46f, s * 0.2f);
            }
            else
            {
                using (Pen smile = new Pen(Color.FromArgb(120, 70, 100), c * 0.06f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawArc(smile, h.X - s * 0.26f, h.Y + s * 0.16f, s * 0.52f, s * 0.4f, 15, 150); }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _meadow != null) { _meadow.Dispose(); }
            base.Dispose(disposing);
        }
    }

    public sealed class GameForm : Form
    {
        public const int Goal = 15;

        private readonly GameView _view = new GameView();
        private readonly Timer _timer = new Timer();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly SoundPlayer _yum = new SoundPlayer(new MemoryStream(Yum()));
        private readonly Task<Scream> _scream;
        private readonly bool _toWin, _music;
        private bool _running;
        private double _last, _waited;

        public int Best { get; private set; }

        public GameForm(bool toWin, bool music, int best)
        {
            _toWin = toWin;
            _music = music;
            Best = best;
            Rectangle[] screens = Screen.AllScreens.Select(delegate(Screen s) { return s.Bounds; }).ToArray();
            _scream = Task.Run(delegate { return new Scream(screens); });
            Text = "Гусеничка";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 584);
            KeyPreview = true;
            Controls.Add(_view);
            _view.World = new CaterpillarWorld(Environment.TickCount);
            _view.Title = "Привет! Я гусеничка";
            _view.Hint = (toWin ? "Накорми меня: " + Goal + " яблочек, и дверь откроется." : "Накорми меня яблочками!")
                + "\nСтрелки или WASD. Не задевай забор и хвостик.\nПробел: начать";
            ShowStatus();
            _timer.Interval = 15;
            _timer.Tick += delegate { OnTick(); };
            Shown += delegate { PlayMusic(); _timer.Start(); };
            Deactivate += delegate { Pause(); };
            FormClosed += delegate { _timer.Stop(); Music.Stop(); };
        }

        private void PlayMusic() { if (_music) { Music.Play(Music.HappyPath); } }

        private void ShowStatus()
        {
            _view.Status = "Яблочки: " + _view.World.Score + (_toWin ? " из " + Goal : "    Рекорд: " + Best);
        }

        private void Pause()
        {
            if (!_running) { return; }
            _running = false;
            _view.Title = "Передышка";
            _view.Hint = "Пробел: продолжить";
        }

        private void Begin()
        {
            if (_running) { return; }
            if (_view.World.Dead) { _view.World = new CaterpillarWorld(Environment.TickCount); ShowStatus(); }
            _view.Title = null;
            _view.Progress = 0;
            _waited = 0;
            _running = true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up: case Keys.W: _view.World.Turn(0, -1); return true;
                case Keys.Down: case Keys.S: _view.World.Turn(0, 1); return true;
                case Keys.Left: case Keys.A: _view.World.Turn(-1, 0); return true;
                case Keys.Right: case Keys.D: _view.World.Turn(1, 0); return true;
                case Keys.Space: case Keys.Enter: Begin(); return true;
                case Keys.Escape: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void OnTick()
        {
            double now = _clock.Elapsed.TotalMilliseconds, passed = Math.Min(100, now - _last);
            _last = now;
            _view.Advance((float)passed / 1000);
            if (_running)
            {
                _waited += passed;
                int step = _view.World.StepMs;
                if (_waited >= step)
                {
                    _waited -= step;
                    Point target = _view.World.Apple;
                    bool ate = _view.World.Step();
                    if (ate) { Ate(target); }
                    if (_view.World.Dead) { Lose(); return; }
                    if (!_running) { return; }
                }
                _view.Progress = (float)Math.Min(1, _waited / step);
            }
            _view.Invalidate();
        }

        private void Ate(Point where)
        {
            _view.Celebrate(where);
            Best = Math.Max(Best, _view.World.Score);
            ShowStatus();
            try { _yum.Play(); }
            catch (Exception) { }
            if (_toWin && _view.World.Score >= Goal)
            {
                _running = false;
                _timer.Stop();
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        private void Lose()
        {
            _running = false;
            _timer.Stop();
            Music.Stop();
            _scream.Result.Play(this);
            _view.Title = "Ой! Яблочек: " + _view.World.Score;
            _view.Hint = "Это была не я, честно.\nПробел: ещё раз    Esc: выйти";
            _last = _clock.Elapsed.TotalMilliseconds;
            PlayMusic();
            _timer.Start();
        }

        public static byte[] Yum()
        {
            const int rate = 44100;
            int count = rate * 16 / 100;
            using (MemoryStream m = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(m))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + count * 2);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(count * 2);
                double phase = 0;
                for (int i = 0; i < count; i++)
                {
                    double t = (double)i / count;
                    phase += 2 * Math.PI * (t < 0.45 ? 784 : 1175) / rate;
                    w.Write((short)(Math.Sin(phase) * Math.Exp(-(t < 0.45 ? t : t - 0.45) * 5) * Math.Min(1, (1 - t) * 8) * 0.35 * short.MaxValue));
                }
                w.Flush();
                return m.ToArray();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); _yum.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
