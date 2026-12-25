using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;
using Microsoft.Management.Infrastructure;
using TelefonV1;

namespace TelefonApp
{
    public sealed class AppConfig
    {
        public List<string> Machines = new List<string>();
        public PadButton Button = PadButton.DPadUp;
        public int KeyCode = 0x39;
        public int HoldMin = 100, HoldMax = 200;
        public int StaggerMin = 25, StaggerMax = 40;
        public int GapMin = 40, GapMax = 80;
        public bool Music = true;
        public int GameBest;
        public double Charge = Power.Full;
        public string FilesUrl = "";
        public bool Plain;

        public static string DefaultPath
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(Path.Combine(root, "telefon"), "settings.xml");
            }
        }

        public static AppConfig Load(string path)
        {
            try
            {
                using (FileStream f = File.OpenRead(path))
                {
                    AppConfig c = (AppConfig)new XmlSerializer(typeof(AppConfig)).Deserialize(f);
                    if (c.KeyCode < 1 || c.KeyCode > 254) { c.KeyCode = 0x39; }
                    c.Charge = Power.Clamp(c.Charge);
                    try { c.FilesUrl = Remote.Normalize(c.FilesUrl); } catch (FormatException) { c.FilesUrl = ""; }
                    return c;
                }
            }
            catch (Exception) { return new AppConfig(); }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (FileStream f = File.Create(temp)) { new XmlSerializer(typeof(AppConfig)).Serialize(f, this); }
            File.Copy(temp, path, true);
            File.Delete(temp);
        }

        public string Validate()
        {
            if (HoldMin > HoldMax) { return "Удержание: первое число больше второго."; }
            if (StaggerMin > StaggerMax) { return "Интервал между ВМ: первое число больше второго."; }
            if (GapMin > GapMax) { return "Пауза в одной ВМ: первое число больше второго."; }
            return null;
        }

        public Settings ToSettings()
        {
            return new Settings
            {
                HoldMin = HoldMin, HoldMax = HoldMax,
                StaggerMin = StaggerMin, StaggerMax = StaggerMax,
                GapMin = GapMin, GapMax = GapMax
            };
        }
    }

    public sealed class Machine
    {
        public string Id, Name;
        public bool Running;

        public static List<Machine> LoadAll()
        {
            List<Machine> all = new List<Machine>();
            using (CimSession session = CimSession.Create((string)null))
            {
                foreach (CimInstance i in session.QueryInstances(@"root\virtualization\v2", "WQL", "SELECT * FROM Msvm_ComputerSystem"))
                {
                    using (i)
                    {
                        Guid id;
                        string name = Convert.ToString(i.CimInstanceProperties["Name"].Value);
                        if (!Guid.TryParse(name, out id)) { continue; }
                        all.Add(new Machine
                        {
                            Id = name,
                            Name = Convert.ToString(i.CimInstanceProperties["ElementName"].Value),
                            Running = Convert.ToInt32(i.CimInstanceProperties["EnabledState"].Value) == 2
                        });
                    }
                }
            }
            return all.OrderBy(delegate(Machine m) { return m.Name; }, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    public static class Names
    {
        public static string Of(PadButton b)
        {
            switch (b)
            {
                case PadButton.DPadUp: return "Стрелка вверх";
                case PadButton.DPadDown: return "Стрелка вниз";
                case PadButton.DPadLeft: return "Стрелка влево";
                case PadButton.DPadRight: return "Стрелка вправо";
                case PadButton.LS: return "LS (левый стик)";
                case PadButton.RS: return "RS (правый стик)";
                case PadButton.R2: return "R2 / RT";
                default: return b.ToString();
            }
        }

        public static string OfKey(int code)
        {
            if (code >= 0x30 && code <= 0x39) { return ((char)code).ToString(); }
            if (code >= 0x60 && code <= 0x69) { return "Num " + (code - 0x60); }
            return ((Keys)code).ToString();
        }
    }

    public static class ButtonCapture
    {
        public static PadButton? Wait(TimeSpan limit, Func<bool> cancelled)
        {
            List<PadSource> sources = new List<PadSource>();
            Dictionary<PadButton, AnyPad> pads = new Dictionary<PadButton, AnyPad>();
            try
            {
                foreach (PadButton b in Enum.GetValues(typeof(PadButton)))
                {
                    PadSource[] found = Pads.FindAll(b);
                    sources.AddRange(found);
                    pads[b] = new AnyPad(found);
                }
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.Elapsed < limit && !cancelled())
                {
                    foreach (KeyValuePair<PadButton, AnyPad> p in pads)
                    {
                        if (p.Value.Read() >= 128 && p.Value.Found != null) { return p.Key; }
                    }
                    Thread.Sleep(10);
                }
                return null;
            }
            finally { foreach (PadSource s in sources) { s.Dispose(); } }
        }
    }

    public static class InputCheck
    {
        private const int Count = 5;

        public static string Run(string id, uint key, Func<bool> cancelled)
        {
            int ok = 0;
            double slowest = 0;
            string problem = null;
            using (GuardedKeyPort port = new GuardedKeyPort(new CimKeyPort(id, key)))
            {
                try
                {
                    for (int i = 0; i < Count && !cancelled(); i++)
                    {
                        Stopwatch sw = Stopwatch.StartNew();
                        uint code = port.Press();
                        slowest = Math.Max(slowest, sw.Elapsed.TotalMilliseconds);
                        if (code != 0) { problem = "PressKey вернул код " + code; break; }
                        bool down = port.IsPressed();
                        while (sw.ElapsedMilliseconds < 150 && !cancelled()) { Thread.Sleep(10); }
                        problem = KeyUpProblem(port);
                        if (problem != null) { break; }
                        if (down) { ok++; }
                        Thread.Sleep(120);
                    }
                }
                catch (Exception ex) { problem = ex.Message; }
                if (problem != null)
                {
                    string stuck = KeyUpProblem(port);
                    if (stuck != null) { return "клавиша может оставаться нажатой (" + stuck + "). Нажмите «Отпустить клавишу»."; }
                    return "ошибка: " + problem;
                }
            }
            if (cancelled()) { return "проверка прервана, клавиша отпущена."; }
            return ok + " из " + Count + ", самый долгий вызов " + slowest.ToString("N0") + " мс.";
        }

        private static string KeyUpProblem(IKeyPort port)
        {
            string reason = null;
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) { Thread.Sleep(50); }
                try
                {
                    uint code = port.Release();
                    if (code != 0) { reason = "ReleaseKey вернул код " + code; }
                    else if (port.IsPressed()) { reason = "Hyper-V сообщает, что она нажата"; }
                    else { return null; }
                }
                catch (Exception ex) { reason = ex.Message; }
            }
            return reason;
        }

        public static string Release(string id, uint key)
        {
            try
            {
                using (CimKeyPort port = new CimKeyPort(id, key))
                {
                    string problem = KeyUpProblem(port);
                    return problem == null ? "клавиша отпущена." : "не удалось отпустить клавишу: " + problem;
                }
            }
            catch (Exception ex) { return "не удалось отпустить клавишу: " + ex.Message; }
        }
    }

    public sealed class MainForm : SkinForm
    {
        private enum Mode { Idle, Busy, Running }

        private readonly string _configPath;
        private readonly AppConfig _config;
        private readonly ListView _list = new ListView();
        private readonly Button _refresh = new SkinButton(), _check = new SkinButton(), _release = new SkinButton();
        private readonly Button _bindPad = new SkinButton(), _bindKey = new SkinButton(), _changeKey = new SkinButton(), _share = new SkinButton(), _music = new SkinButton(), _alarm = new SkinButton();
        private readonly Button _start = new MarkButton(Color.FromArgb(84, 174, 92)), _stop = new MarkButton(Color.FromArgb(218, 56, 48));
        private readonly SkinHeader _header = new SkinHeader();
        private readonly BatteryView _battery = new BatteryView();
        private readonly Stopwatch _tick = Stopwatch.StartNew();
        private readonly Label _padName = new Label(), _keyName = new Label(), _status = new Label(), _padState = new Label();
        private readonly TextBox _log = new TextBox();
        private readonly NumericUpDown[] _numbers = new NumericUpDown[6];
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private readonly List<Control> _editable = new List<Control>();

        private TableLayoutPanel _root;
        private float _headerHeight;
        private readonly Pin _pin = new Pin();
        private bool _atPlant;
        private Mode _mode = Mode.Idle;
        private Engine _engine;
        private InputMonitor _monitor;
        private PadSource[] _sources = new PadSource[0];
        private AnyPad _pad;
        private string _padText;
        private bool _bindingKey, _loadingList, _closing, _closeNow;
        private volatile bool _cancelBind, _cancelCheck;

        public MainForm(string configPath)
        {
            _configPath = configPath;
            _config = AppConfig.Load(configPath);
            Build();
            ShowBindings();
            SetMode(Mode.Idle, "Остановлено", Skin.Soft);
            _timer.Interval = 100;
            _timer.Tick += delegate { OnTick(); };
            _timer.Start();
            Shown += delegate { if (_config.Music) { PlayMusic(); } RefreshMachines(); if (_config.FilesUrl != "") { UpdateFiles(false); } };
            FormClosed += delegate { Music.Stop(); Alarm.Stop(); };
            FormClosing += OnClosing;
        }

        private void Build()
        {
            object[] info = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
            string version = info.Length > 0 ? ((AssemblyInformationalVersionAttribute)info[0]).InformationalVersion : "dev";
            Text = "telefon (" + version + ")";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 850);

            TableLayoutPanel root = _root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(root);

            AddRow(root, _header, new RowStyle(SizeType.Absolute, 124));
            AddRow(root, MachinesBox(), new RowStyle(SizeType.Percent, 78));
            AddRow(root, BindingsBox(), new RowStyle(SizeType.Absolute, 116));
            AddRow(root, TimingsBox(), new RowStyle(SizeType.Absolute, 148));
            AddRow(root, RunPanel(), new RowStyle(SizeType.Absolute, 90));
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BackColor = Skin.Ink;
            _log.ForeColor = Skin.Money;
            _log.BorderStyle = BorderStyle.FixedSingle;
            _log.Font = new Font("Consolas", 9f);
            _log.Dock = DockStyle.Fill;
            AddRow(root, _log, new RowStyle(SizeType.Percent, 22));
            Setup(_changeKey, "Сменить рисунок", delegate { ChangeDrawing(); });
            Setup(_share, "Команда для друга", delegate { Share(); });
            _changeKey.Visible = _share.Visible = SketchKey.Embedded() == null;
            _editable.Add(_changeKey);
            _editable.Add(_share);
            Setup(_music, "", delegate { ToggleMusic(); });
            ShowMusic();
            FlowLayoutPanel bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            Label warning = new Label
            {
                AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Skin.Soft, Margin = new Padding(8, 10, 0, 0),
                Text = "Риск бана."
            };
            bottom.Controls.Add(_changeKey);
            bottom.Controls.Add(_share);
            bottom.Controls.Add(_music);
            Setup(_alarm, "Звуки", delegate { AlarmMenu(); });
            bottom.Controls.Add(_alarm);
            bottom.Controls.Add(warning);
            AddRow(root, bottom, new RowStyle(SizeType.Absolute, 44));
            KeyPreview = true;
            Skin.Apply(this);
            _header.Moving = true;
            _header.Cursor = Cursors.Hand;
            _header.Click += delegate { PlayGame(); };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _headerHeight = _root.RowStyles[0].Height;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
            FitHeader();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_headerHeight > 0 && WindowState != FormWindowState.Minimized) { FitHeader(); }
        }

        private void FitHeader()
        {
            float height = ClientSize.Height >= _headerHeight / 124 * 770 ? _headerHeight : 0;
            if (_root.RowStyles[0].Height == height) { return; }
            _root.RowStyles[0].Height = height;
            _header.Visible = height > 0;
        }

        private static void AddRow(TableLayoutPanel panel, Control control, RowStyle style)
        {
            panel.RowStyles.Add(style);
            panel.RowCount = panel.RowStyles.Count;
            panel.Controls.Add(control, 0, panel.RowCount - 1);
        }

        private static SkinBox Box(string title, Control content)
        {
            SkinBox box = new SkinBox(title);
            content.Dock = DockStyle.Fill;
            box.Controls.Add(content);
            return box;
        }

        private static void Setup(Button b, string text, EventHandler click)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Padding = new Padding(6, 2, 6, 2);
            b.Click += click;
        }

        private Control MachinesBox()
        {
            _list.View = View.Details;
            _list.CheckBoxes = true;
            _list.FullRowSelect = true;
            _list.HideSelection = true;
            _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _list.Dock = DockStyle.Fill;
            _list.BackColor = Skin.Deep;
            _list.ForeColor = Color.White;
            _list.BorderStyle = BorderStyle.None;
            _list.OwnerDraw = true;
            _list.DrawItem += delegate(object sender, DrawListViewItemEventArgs e) { e.DrawDefault = true; };
            _list.DrawSubItem += delegate(object sender, DrawListViewSubItemEventArgs e) { e.DrawDefault = true; };
            _list.DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(Skin.Ink)) { e.Graphics.FillRectangle(b, e.Bounds); }
                TextRenderer.DrawText(e.Graphics, e.Header.Text, _list.Font, e.Bounds, Skin.Cyan, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            };
            _list.Columns.Add("ВМ", 250);
            _list.Columns.Add("Состояние", 150);
            _list.Columns.Add("Нажатий", 170);
            _list.Resize += delegate
            {
                _list.Columns[2].Width = Math.Max(90, _list.ClientSize.Width - _list.Columns[0].Width - _list.Columns[1].Width);
            };
            _list.ItemCheck += delegate(object sender, ItemCheckEventArgs e)
            {
                if (!_loadingList && _mode != Mode.Idle) { e.NewValue = e.CurrentValue; }
            };
            _list.ItemChecked += delegate { if (!_loadingList) { SaveChecked(); } };

            Setup(_refresh, "Обновить", delegate { RefreshMachines(); });
            Setup(_check, "Проверить ввод", delegate { CheckInput(); });
            Setup(_release, "Отпустить клавишу", delegate { ReleaseKeys(); });
            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 4, 0, 0) };
            buttons.Controls.AddRange(new Control[] { _refresh, _check, _release });
            Panel panel = new Panel();
            panel.Controls.Add(_list);
            panel.Controls.Add(buttons);
            _editable.AddRange(new Control[] { _refresh, _check, _release });
            return Box("Виртуальные машины", panel);
        }

        private Control BindingsBox()
        {
            Setup(_bindPad, "Назначить", delegate { BindPad(); });
            Setup(_bindKey, "Назначить", delegate { BindKey(); });
            TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 3, RowCount = 3 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int i = 0; i < 2; i++) { t.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); }
            AddBinding(t, 0, "Удерживать на геймпаде", _padName, _bindPad);
            AddBinding(t, 1, "Клавиша, которая жмётся в ВМ", _keyName, _bindKey);
            return Box("Управление", t);
        }

        private void AddBinding(TableLayoutPanel t, int row, string title, Label value, Button button)
        {
            t.Controls.Add(Caption(title), 0, row);
            value.AutoSize = true;
            value.Anchor = AnchorStyles.Left;
            value.Font = new Font(Font, FontStyle.Bold);
            t.Controls.Add(value, 1, row);
            t.Controls.Add(button, 2, row);
            _editable.Add(button);
        }

        private static Label Caption(string text) { return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left }; }

        private Control TimingsBox()
        {
            TableLayoutPanel t = new TableLayoutPanel { ColumnCount = 5, RowCount = 4 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
            for (int i = 0; i < 4; i++) { t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); }
            for (int i = 0; i < 3; i++) { t.RowStyles.Add(new RowStyle(SizeType.Absolute, 36)); }
            AddTiming(t, 0, "Удержание клавиши", 10, 2000, _config.HoldMin, _config.HoldMax);
            AddTiming(t, 1, "Интервал между ВМ", 0, 1000, _config.StaggerMin, _config.StaggerMax);
            AddTiming(t, 2, "Пауза в одной ВМ", 5, 5000, _config.GapMin, _config.GapMax);
            Button reset = new SkinButton();
            Setup(reset, "Сбросить", delegate { SetNumbers(new AppConfig()); });
            t.Controls.Add(reset, 4, 1);
            _editable.Add(reset);
            return Box("Тайминги, мс", t);
        }

        private void AddTiming(TableLayoutPanel t, int row, string title, int min, int max, int from, int to)
        {
            t.Controls.Add(Caption(title), 0, row);
            t.Controls.Add(Number(row * 2, min, max, from), 1, row);
            t.Controls.Add(Caption("до"), 2, row);
            t.Controls.Add(Number(row * 2 + 1, min, max, to), 3, row);
        }

        private NumericUpDown Number(int index, int min, int max, int value)
        {
            NumericUpDown n = new NumericUpDown { Minimum = min, Maximum = max, Width = 80 };
            n.Value = Math.Max(min, Math.Min(max, value));
            _numbers[index] = n;
            _editable.Add(n);
            return n;
        }

        private void SetNumbers(AppConfig c)
        {
            int[] v = { c.HoldMin, c.HoldMax, c.StaggerMin, c.StaggerMax, c.GapMin, c.GapMax };
            for (int i = 0; i < v.Length; i++) { _numbers[i].Value = v[i]; }
        }

        private Control RunPanel()
        {
            _start.Click += delegate { StartRun(); };
            _stop.Click += delegate { StopRun("Остановлено"); };
            _status.AutoSize = true;
            _status.Font = new Font(Font.FontFamily, 13f, FontStyle.Bold);
            _padState.AutoSize = true;
            _padState.ForeColor = Skin.Soft;
            FlowLayoutPanel texts = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(10, 14, 0, 0) };
            texts.Controls.Add(_status);
            texts.Controls.Add(_padState);
            FlowLayoutPanel panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Padding = new Padding(0, 2, 0, 2) };
            panel.Controls.Add(_start);
            panel.Controls.Add(_stop);
            _battery.Value = _config.Charge;
            _battery.Margin = new Padding(8, 3, 3, 3);
            _battery.Click += delegate { OpenPlant(); };
            _battery.Visible = !_config.Plain;
            panel.Controls.Add(_battery);
            panel.Controls.Add(texts);
            return panel;
        }

        private void SetMode(Mode mode, string status, Color color)
        {
            _mode = mode;
            foreach (Control c in _editable) { c.Enabled = mode == Mode.Idle; }
            _header.Moving = mode != Mode.Running;
            SetStatus(status, color);
            _padState.Text = mode == Mode.Running
                ? "Ctrl+Shift+F11: аварийная остановка"
                : "Настройки сохраняются сами";
        }

        private void SetStatus(string text, Color color)
        {
            if (_status.Text != text) { _status.Text = text; }
            _status.ForeColor = color;
        }

        private void Say(string text)
        {
            if (IsDisposed) { return; }
            _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
        }

        private void ShowBindings()
        {
            _padName.Text = Names.Of(_config.Button);
            _keyName.Text = Names.OfKey(_config.KeyCode);
        }

        private void ReadNumbers()
        {
            _config.HoldMin = (int)_numbers[0].Value; _config.HoldMax = (int)_numbers[1].Value;
            _config.StaggerMin = (int)_numbers[2].Value; _config.StaggerMax = (int)_numbers[3].Value;
            _config.GapMin = (int)_numbers[4].Value; _config.GapMax = (int)_numbers[5].Value;
        }

        private void SaveConfig()
        {
            ReadNumbers();
            try { _config.Save(_configPath); }
            catch (Exception ex) { Say("Не удалось сохранить настройки: " + ex.Message); }
        }

        private void SaveChecked()
        {
            HashSet<string> shown = new HashSet<string>(_list.Items.Cast<ListViewItem>().Select(delegate(ListViewItem i) { return ((Machine)i.Tag).Id; }));
            _config.Machines.RemoveAll(shown.Contains);
            _config.Machines.AddRange(_list.CheckedItems.Cast<ListViewItem>().Select(delegate(ListViewItem i) { return ((Machine)i.Tag).Id; }));
            SaveConfig();
        }

        private async void RefreshMachines()
        {
            if (_mode != Mode.Idle) { return; }
            SetMode(Mode.Busy, "Ищу ВМ...", Skin.Soft);
            List<Machine> all = null;
            string error = null;
            try { all = await Task.Run(delegate { return Machine.LoadAll(); }); }
            catch (Exception ex) { error = ex.Message; }
            if (all != null) { ShowMachines(all); }
            SetMode(Mode.Idle, "Остановлено", Skin.Soft);
            if (error != null) { Say("Не удалось получить список ВМ: " + error); }
            else if (all.Count == 0) { Say("ВМ Hyper-V не найдены."); }
            FinishClosing();
        }

        private void ShowMachines(List<Machine> all)
        {
            _loadingList = true;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (Machine m in all)
            {
                ListViewItem item = new ListViewItem(new string[] { m.Name, m.Running ? "запущена" : "выключена", "" }) { Tag = m };
                if (!m.Running) { item.ForeColor = Color.FromArgb(140, 124, 176); }
                item.Checked = _config.Machines.Contains(m.Id);
                _list.Items.Add(item);
            }
            _list.EndUpdate();
            _loadingList = false;
        }

        private List<Machine> Selected()
        {
            List<Machine> all = _list.CheckedItems.Cast<ListViewItem>().Select(delegate(ListViewItem i) { return (Machine)i.Tag; }).ToList();
            foreach (Machine m in all.Where(delegate(Machine x) { return !x.Running; })) { Say(m.Name + ": выключена, пропускаю. Включили? Нажмите «Обновить»."); }
            all.RemoveAll(delegate(Machine x) { return !x.Running; });
            if (all.Count == 0) { Say("Отметьте галочкой хотя бы одну запущенную ВМ."); }
            return all;
        }

        private async void BindPad()
        {
            SetMode(Mode.Busy, "Нажмите кнопку на геймпаде", Color.Gold);
            _padState.Text = "Жду 10 секунд. Esc: отмена";
            _cancelBind = false;
            PadButton? found = null;
            string error = null;
            try { found = await Task.Run(delegate { return ButtonCapture.Wait(TimeSpan.FromSeconds(10), delegate { return _cancelBind; }); }); }
            catch (Exception ex) { error = ex.Message; }
            if (found.HasValue)
            {
                _config.Button = found.Value;
                ShowBindings();
                SaveConfig();
                Say("Кнопка геймпада: " + Names.Of(found.Value));
            }
            else if (error != null) { Say("Не удалось прочитать геймпад: " + error); }
            else if (!_cancelBind) { Say("Геймпад не ответил. Проверьте подключение и режим XInput."); }
            SetMode(Mode.Idle, "Остановлено", Skin.Soft);
            FinishClosing();
        }

        private void ShowMusic() { _music.Text = _config.Music ? "Музыка: вкл" : "Музыка: выкл"; }

        private void PlayMusic()
        {
            string problem = Music.Play(Music.DefaultPath);
            Say(problem == null ? Music.Credit : "Музыка не включилась: " + problem);
        }

        private void ToggleMusic()
        {
            _config.Music = !_config.Music;
            ShowMusic();
            SaveConfig();
            if (_config.Music) { PlayMusic(); } else { Music.Stop(); }
        }

        private void Spend(double seconds)
        {
            double before = _config.Charge;
            _config.Charge = _battery.Value = Power.Drain(before, seconds);
            if (!Alarm.Crossed(before, _config.Charge)) { return; }
            Say(_config.Charge > 0 ? "Мало заряда: " + Math.Ceiling(_config.Charge) + "%." : "Заряд кончился.");
            SaveConfig();
            PlayAlarm(true);
        }

        private void PlayAlarm(bool loop)
        {
            string problem = Alarm.Play(Alarm.Folder, loop);
            if (problem != null) { Say("Звук тревоги не сыграл: " + problem); }
        }

        private void AlarmMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Послушать тревогу", null, delegate { PlayAlarm(false); });
            menu.Items.Add("Замолчать", null, delegate { Alarm.Stop(); });
            menu.Items.Add("Выбрать файл для тревоги...", null, delegate { ChooseAlarm(); });
            menu.Items.Add("Убрать мой файл", null, delegate
            {
                try { Alarm.Reset(Alarm.Folder); Say("Свой файл тревоги убран."); }
                catch (Exception ex) { Say("Не удалось убрать звук: " + ex.Message); }
            }).Enabled = Alarm.Custom(Alarm.Folder) != null;
            menu.Items.Add("Ссылка на файлы...", null, delegate { ChooseLink(); });
            menu.Show(_alarm, new Point(0, -menu.PreferredSize.Height));
        }

        private void ChooseLink()
        {
            using (LinkForm form = new LinkForm(_config.FilesUrl))
            {
                if (form.ShowDialog(this) != DialogResult.OK) { return; }
                _config.FilesUrl = form.Link;
            }
            SaveConfig();
            UpdateFiles(true);
        }

        private async void UpdateFiles(bool talk)
        {
            string url = _config.FilesUrl, folder = Remote.DefaultFolder;
            if (talk) { Say(url == "" ? "Возвращаю встроенные звуки." : "Скачиваю звуки..."); }
            Remote.Result result = null;
            string error = null;
            try { result = await Task.Run(delegate { return Remote.Check(url, folder); }); }
            catch (Exception ex) { error = ex.Message; }
            if (IsDisposed || _closing || url != _config.FilesUrl) { return; }
            if (error == null && result.Changes.Count > 0)
            {
                bool playing = _config.Music && Application.OpenForms.Count == 1;
                Music.Stop();
                Alarm.Stop();
                try { Remote.Apply(result, folder); }
                catch (Exception ex) { error = ex.Message; }
                if (playing) { Music.Play(Music.DefaultPath); }
            }
            if (error == null) { error = result.Problem; }
            if (error != null) { Say("Звуки по ссылке: " + error); }
            if (talk && url != "" && result != null) { Say(result.Found.Count == 0 ? "По ссылке звуков не нашлось." : "По ссылке: " + string.Join(", ", result.Found) + "."); }
        }

        private void ChooseAlarm()
        {
            using (OpenFileDialog dialog = new OpenFileDialog { Filter = "Звук (*.mp3, *.wav)|*.mp3;*.wav", Title = "Звук тревоги" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
                try { Alarm.Choose(dialog.FileName, Alarm.Folder); }
                catch (Exception ex) { Say("Не удалось взять звук: " + ex.Message); return; }
            }
            Say("Свой звук тревоги выбран.");
            PlayAlarm(false);
        }

        private void OpenPlant()
        {
            if (_mode != Mode.Idle) { return; }
            Alarm.Stop();
            _atPlant = true;
            using (PlantForm plant = new PlantForm(_config.Charge))
            {
                plant.ShowDialog(this);
                _config.Charge = _battery.Value = plant.Value;
            }
            _atPlant = false;
            if (_config.Charge > 0) { SetStatus("Остановлено", Skin.Soft); }
            SaveConfig();
        }

        private void PlayGame()
        {
            if (_mode != Mode.Idle) { return; }
            Music.Stop();
            using (GameForm game = new GameForm(false, _config.Music, _config.GameBest))
            {
                game.ShowDialog(this);
                _config.GameBest = game.Best;
            }
            SaveConfig();
            if (_config.Music) { Music.Play(Music.DefaultPath); }
        }

        private void Copy(string text, string done)
        {
            try { Clipboard.SetText(text); }
            catch (Exception ex) { Say("Не удалось скопировать: " + ex.Message); return; }
            Say(done);
        }

        private void Share() { Copy(SketchKey.FriendCommand, "Команда для друга скопирована. Рисунок покажите ему сами."); }

        private void ChangeDrawing()
        {
            if (!LockForm.Change(this, SketchKey.DefaultPath)) { return; }
            Copy(SketchKey.ToCode(SketchKey.Load(SketchKey.DefaultPath)), "Код рисунка скопирован. Он заработает у друзей, когда попадёт в файл friend.key в репозитории.");
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!_pin.Type(e.KeyChar)) { return; }
            _config.Plain = !_config.Plain;
            _battery.Visible = !_config.Plain;
            Alarm.Stop();
            SaveConfig();
            Say(_config.Plain ? "Обычный режим: без рисунка и зарядки." : "Режим с рисунком и зарядкой.");
        }

        private void BindKey()
        {
            SetMode(Mode.Busy, "Нажмите клавишу на клавиатуре", Color.Gold);
            _padState.Text = "Esc: отмена";
            _bindingKey = true;
            ActiveControl = null;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (_bindingKey)
            {
                if (key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu) { return true; }
                _bindingKey = false;
                if (key != Keys.Escape)
                {
                    _config.KeyCode = (int)key;
                    ShowBindings();
                    SaveConfig();
                    Say("Клавиша для ВМ: " + Names.OfKey(_config.KeyCode));
                }
                SetMode(Mode.Idle, "Остановлено", Skin.Soft);
                return true;
            }
            if (key == Keys.Escape && _mode == Mode.Busy) { _cancelBind = true; return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private async void CheckInput()
        {
            List<Machine> machines = Selected();
            if (machines.Count == 0) { return; }
            string text = "В каждой отмеченной ВМ откройте Блокнот и щёлкните в поле текста.\n\n"
                + "Программа нажмёт клавишу " + Names.OfKey(_config.KeyCode) + " пять раз. Если открыта игра, нажатия уйдут в неё.";
            if (MessageBox.Show(this, text, "Проверка ввода", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) { return; }
            SetMode(Mode.Busy, "Проверяю ввод...", Color.Gold);
            _cancelCheck = false;
            uint key = (uint)_config.KeyCode;
            InputMonitor monitor = new InputMonitor();
            monitor.Start();
            foreach (Machine m in machines)
            {
                if (_cancelCheck || monitor.Emergency) { break; }
                string id = m.Id, result;
                try { result = await Task.Run(delegate { return InputCheck.Run(id, key, delegate { return _cancelCheck || monitor.Emergency; }); }); }
                catch (Exception ex) { result = "ошибка: " + ex.Message; }
                Say(m.Name + ": " + result);
            }
            await Task.Run(delegate { monitor.Quit(); });
            SetMode(Mode.Idle, "Остановлено", Skin.Soft);
            FinishClosing();
        }

        private async void ReleaseKeys()
        {
            List<Machine> machines = Selected();
            if (machines.Count == 0) { return; }
            SetMode(Mode.Busy, "Отпускаю клавишу...", Color.Gold);
            uint key = (uint)_config.KeyCode;
            foreach (Machine m in machines)
            {
                string id = m.Id;
                Say(m.Name + ": " + await Task.Run(delegate { return InputCheck.Release(id, key); }));
            }
            SetMode(Mode.Idle, "Остановлено", Skin.Soft);
            FinishClosing();
        }

        private async void StartRun()
        {
            if (_mode != Mode.Idle) { return; }
            if (!_config.Plain && _config.Charge <= 0) { Say("Нет электричества. Зарядите батарейку."); OpenPlant(); return; }
            SaveConfig();
            string invalid = _config.Validate();
            if (invalid != null) { Say(invalid); return; }
            List<Machine> machines = Selected();
            if (machines.Count == 0) { return; }

            SetMode(Mode.Busy, "Подключаюсь к ВМ...", Color.Gold);
            string[] names = machines.Select(delegate(Machine m) { return m.Name; }).ToArray();
            string[] ids = machines.Select(delegate(Machine m) { return m.Id; }).ToArray();
            uint key = (uint)_config.KeyCode;
            Settings settings = _config.ToSettings();
            PadButton button = _config.Button;
            Engine engine = null;
            PadSource[] sources = null;
            try
            {
                engine = await Task.Run(delegate { return Engine.ForHyperV(names, ids, key, settings); });
                sources = await Task.Run(delegate { return Pads.FindAll(button); });
            }
            catch (Exception ex) { Say("Не удалось запустить: " + ex.Message); }
            if (engine == null || sources == null || _closing)
            {
                if (engine != null) { Engine unused = engine; await Task.Run(delegate { foreach (VmWorker w in unused.Workers) { w.DisposePorts(); } }); }
                if (sources != null) { foreach (PadSource s in sources) { s.Dispose(); } }
                SetMode(Mode.Idle, "Остановлено", Skin.Soft);
                FinishClosing();
                return;
            }

            _engine = engine;
            _sources = sources;
            _pad = new AnyPad(sources);
            _padText = null;
            foreach (ListViewItem i in _list.Items) { i.SubItems[2].Text = ""; }
            _engine.Start();
            _monitor = new InputMonitor();
            _monitor.Start();
            _monitor.Attach(_engine);
            if (button == PadButton.R2) { _monitor.Watch(_pad, 89, 51); } else { _monitor.Watch(_pad, 128, 127); }
            SetMode(Mode.Running, "Жду кнопку", Skin.Cyan);
            Say("Запущено: " + string.Join(", ", names) + ". Удерживайте: " + Names.Of(button) + ".");
            Say("Аварийная остановка: Ctrl+Shift+F11.");
        }

        private async void StopRun(string reason)
        {
            if (_mode != Mode.Running) { return; }
            SetMode(Mode.Busy, "Останавливаю...", Color.Gold);
            Engine engine = _engine;
            InputMonitor monitor = _monitor;
            string[] stuck = await Task.Run(delegate { string[] s = engine.Stop(); monitor.Quit(); return s; });
            UpdateRun();
            SaveConfig();
            foreach (PadSource s in _sources) { s.Dispose(); }
            _engine = null;
            _monitor = null;
            _pad = null;
            _sources = new PadSource[0];
            foreach (ListViewItem i in _list.Items) { i.SubItems[1].Text = ((Machine)i.Tag).Running ? "запущена" : "выключена"; }
            SetMode(Mode.Idle, reason, Skin.Soft);
            Say(stuck.Length == 0
                ? reason + ". Все клавиши отпущены."
                : reason + ". Клавиша может оставаться нажатой: " + string.Join(", ", stuck) + ". Нажмите «Отпустить клавишу».");
            FinishClosing();
        }

        private void OnTick()
        {
            double passed = Math.Min(1, _tick.Elapsed.TotalSeconds);
            _tick.Restart();
            if (!_atPlant && !_config.Plain) { Spend(passed); }
            if (_mode != Mode.Running) { return; }
            UpdateRun();
            if (!_config.Plain && _config.Charge <= 0) { StopRun("Кончилось электричество"); return; }
            if (_monitor.Emergency) { StopRun("Аварийная остановка"); return; }
            if (_engine.AllFailed) { StopRun("Все ВМ отключены из-за ошибок"); return; }
            string pad = _monitor.PadLost ? "Геймпад не найден"
                : _pad.Found != null ? "Геймпад: " + _pad.Found.Name
                : "Геймпад на связи, жду нажатия";
            if (pad != _padText) { _padText = pad; _padState.Text = pad; }
            if (_engine.Active) { SetStatus("Идут нажатия", Skin.Money); }
            else { SetStatus("Жду кнопку", Skin.Cyan); }
        }

        private void UpdateRun()
        {
            string line;
            while ((line = _engine.NextLog()) != null) { Say(line); }
            List<ListViewItem> items = _list.Items.Cast<ListViewItem>().Where(delegate(ListViewItem i) { return i.Checked && ((Machine)i.Tag).Running; }).ToList();
            VmWorker[] workers = _engine.Workers;
            for (int i = 0; i < workers.Length && i < items.Count; i++)
            {
                SetCell(items[i], 2, workers[i].Presses.ToString());
                SetCell(items[i], 1, workers[i].Failed ? "отключена: ошибки" : "работает");
            }
        }

        private static void SetCell(ListViewItem item, int column, string text)
        {
            if (item.SubItems[column].Text != text) { item.SubItems[column].Text = text; }
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (_closeNow) { return; }
            SaveConfig();
            _closing = true;
            _cancelBind = true;
            _cancelCheck = true;
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                if (_engine != null) { _engine.Stop(); }
                return;
            }
            if (_bindingKey || _mode == Mode.Idle) { return; }
            e.Cancel = true;
            StopRun("Остановлено");
        }

        private void FinishClosing()
        {
            if (!_closing || _mode != Mode.Idle) { return; }
            _closeNow = true;
            Close();
        }

        public void EmergencyRelease()
        {
            Engine engine = _engine;
            if (engine != null) { engine.Stop(); }
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (Mutex mutex = new Mutex(true, "telefon", out first))
            {
                if (!first) { MessageBox.Show("Программа уже запущена.", "telefon"); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!LockForm.Unlock()) { return; }
                MainForm form = new MainForm(AppConfig.DefaultPath);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    form.EmergencyRelease();
                    MessageBox.Show(e.Exception.ToString(), "Ошибка, нажатия остановлены");
                };
                AppDomain.CurrentDomain.UnhandledException += delegate { form.EmergencyRelease(); };
                Application.Run(form);
            }
        }
    }
}
