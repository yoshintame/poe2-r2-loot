#Requires -Version 5.1
<#
.SYNOPSIS
    Пока удерживается выбранная кнопка на геймпаде основного ПК (по умолчанию стрелка вверх на крестовине),
    повторно нажимает клавишу 9 в выбранных ВМ Hyper-V.

.DESCRIPTION
    Ввод идёт через WMI/CIM: root\virtualization\v2, класс Msvm_Keyboard, методы PressKey и ReleaseKey.
    У каждой ВМ свой поток и своя постоянная CIM-сессия. Геймпад только читается, его ввод не перехватывается.
    Скрипт не меняет настройки ВМ, сети и безопасности.

    ВНИМАНИЕ: трансляция ввода на несколько клиентов и автоповтор нажатий могут нарушать
    правила Path of Exile 2 и привести к блокировке аккаунтов. Решение и риск на вас.

.PARAMETER VMName
    Имена ВМ через запятую. Без параметра скрипт покажет список и спросит.
.PARAMETER Button
    Кнопка геймпада, которую надо удерживать: DPadUp (по умолчанию, стрелка вверх), DPadDown, DPadLeft, DPadRight,
    A, B, X, Y, LB, RB, LS, RS, Back, Start или R2. На основном ПК кнопка сохраняет свою обычную функцию.
    Крестовина читается в режимах геймпада XInput и DInput, остальные кнопки только в XInput.
    R2 читается также напрямую с DualShock 4 и DualSense.
.PARAMETER Test
    Проверка на одной ВМ: 5 нажатий через API, затем работа от кнопки геймпада только с этой ВМ.
.PARAMETER PadTest
    Проверка геймпада: 30 секунд показывает, что видит скрипт и какое окно активно. ВМ не нужны, нажатий нет.
.PARAMETER ListVM
    Показать ВМ и выйти.
.PARAMETER ReleaseOnly
    Только отпустить клавишу в выбранных ВМ и выйти (если процесс был убит через Диспетчер задач).
.PARAMETER CutHoldOnRelease
    При отпускании кнопки геймпада сразу отпускать и уже нажатую клавишу. По умолчанию она додерживается (не дольше HoldMaxMs).

.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\telefon.ps1 -Test
.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\telefon.ps1 -VMName "VM1,VM2,VM3"
.EXAMPLE
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\telefon.ps1 -VMName "VM1,VM2,VM3" -Button R2
#>
[CmdletBinding()]
param(
    [string[]]$VMName,
    [ValidateSet('DPadUp', 'DPadDown', 'DPadLeft', 'DPadRight', 'A', 'B', 'X', 'Y', 'LB', 'RB', 'LS', 'RS', 'Back', 'Start', 'R2')]
    [string]$Button = 'DPadUp',
    [switch]$Test,
    [switch]$PadTest,
    [switch]$ListVM,
    [switch]$ReleaseOnly,
    [switch]$CutHoldOnRelease,

    # Длительность удержания клавиши, мс
    [ValidateRange(10, 2000)][int]$HoldMinMs = 100,
    [ValidateRange(10, 2000)][int]$HoldMaxMs = 200,
    # Интервал между отправками на разные ВМ, мс
    [ValidateRange(0, 1000)][int]$StaggerMinMs = 25,
    [ValidateRange(0, 1000)][int]$StaggerMaxMs = 40,
    # Пауза между отпусканием и следующим нажатием внутри одной ВМ, мс
    [ValidateRange(5, 5000)][int]$GapMinMs = 40,
    [ValidateRange(5, 5000)][int]$GapMaxMs = 80,
    # Виртуальный код клавиши: 0x39 = "9" верхнего ряда
    [ValidateRange(1, 254)][int]$KeyCode = 0x39
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Desktop') {
    Write-Host 'Нужен Windows PowerShell 5.1. Запускайте через powershell.exe, а не pwsh.exe.' -ForegroundColor Red
    exit 1
}
if ($HoldMinMs -gt $HoldMaxMs -or $StaggerMinMs -gt $StaggerMaxMs -or $GapMinMs -gt $GapMaxMs) {
    Write-Host 'Минимальное значение интервала больше максимального. Проверьте параметры.' -ForegroundColor Red
    exit 1
}

$source = @'
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Management.Infrastructure;
using Microsoft.Management.Infrastructure.Options;
using Microsoft.Win32.SafeHandles;

namespace TelefonV1
{
    // ---------------------------------------------------------------- клавиатура ВМ

    public interface IKeyPort : IDisposable
    {
        uint Press();
        uint Release();
        bool IsPressed();
    }

    // Одна постоянная CIM-сессия и один объект Msvm_Keyboard на всё время работы.
    public sealed class CimKeyPort : IKeyPort
    {
        private const string Ns = @"root\virtualization\v2";
        private readonly CimSession _session;
        private readonly CimInstance _keyboard;
        private readonly CimOperationOptions _options;
        private readonly CimMethodParametersCollection _args;

        public CimKeyPort(string vmId, uint keyCode)
        {
            string id = Guid.Parse(vmId).ToString("D").ToUpperInvariant();
            _options = new CimOperationOptions();
            _options.Timeout = TimeSpan.FromSeconds(3);
            _session = CimSession.Create((string)null); // локально, без WinRM и сети
            try
            {
                string q = "SELECT * FROM Msvm_Keyboard WHERE SystemName = '" + id + "'";
                foreach (CimInstance i in _session.QueryInstances(Ns, "WQL", q, _options))
                {
                    if (_keyboard == null) { _keyboard = i; } else { i.Dispose(); }
                }
                if (_keyboard == null)
                {
                    throw new InvalidOperationException("Msvm_Keyboard не найдена. ВМ запущена?");
                }
                _args = new CimMethodParametersCollection();
                _args.Add(CimMethodParameter.Create("keyCode", keyCode, CimType.UInt32, CimFlags.In));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private uint Call(string method)
        {
            using (CimMethodResult r = _session.InvokeMethod(Ns, _keyboard, method, _args, _options))
            {
                return Convert.ToUInt32(r.ReturnValue.Value);
            }
        }

        public uint Press() { return Call("PressKey"); }
        public uint Release() { return Call("ReleaseKey"); }

        public bool IsPressed()
        {
            using (CimMethodResult r = _session.InvokeMethod(Ns, _keyboard, "IsKeyPressed", _args, _options))
            {
                uint rc = Convert.ToUInt32(r.ReturnValue.Value);
                if (rc != 0) { throw new InvalidOperationException("IsKeyPressed вернул код " + rc); }
                CimMethodParameter p = r.OutParameters["keyState"];
                if (p == null || p.Value == null) { throw new InvalidOperationException("IsKeyPressed не вернул keyState, состояние клавиши неизвестно"); }
                return Convert.ToBoolean(p.Value);
            }
        }

        public void Dispose()
        {
            if (_args != null) { _args.Dispose(); }
            if (_keyboard != null) { _keyboard.Dispose(); }
            if (_session != null) { _session.Dispose(); }
            if (_options != null) { _options.Dispose(); }
        }
    }

    // ---------------------------------------------------------------- расписание

    public sealed class Settings
    {
        public int HoldMin = 100, HoldMax = 200;
        public int StaggerMin = 25, StaggerMax = 40;
        public int GapMin = 40, GapMax = 80;
        public bool CutHoldOnRelease = false;
    }

    internal static class Clock
    {
        public static long Now { get { return Stopwatch.GetTimestamp(); } }
        public static long FromMs(double ms) { return (long)(ms * Stopwatch.Frequency / 1000.0); }
        public static double ToMs(long ticks) { return ticks * 1000.0 / Stopwatch.Frequency; }
    }

    // Разрешает старт в момент отправки, чтобы старты на разных ВМ отстояли на 25-40 мс.
    // Блокировка держится только на время расчёта, поэтому медленная ВМ не тормозит остальные.
    internal sealed class StaggerGate
    {
        private const double TurnMs = 5;
        private readonly Random _rnd = new Random(Guid.NewGuid().GetHashCode());
        private readonly int _min, _max;
        private readonly List<VmWorker> _waiting = new List<VmWorker>();
        private long _next;

        public StaggerGate(int min, int max) { _min = min; _max = max; }

        public long TryTake(VmWorker worker)
        {
            if (!_waiting.Contains(worker)) { _waiting.Add(worker); }
            long now = Clock.Now;
            if (now < _next) { return _next - now; }
            if (now < _next + Clock.FromMs(TurnMs * _waiting.IndexOf(worker))) { return 1; }
            _waiting.Remove(worker);
            _next = now + Clock.FromMs(_min + _rnd.NextDouble() * (_max - _min));
            return 0;
        }

        public void Leave(VmWorker worker) { _waiting.Remove(worker); }
    }

    internal sealed class KeyState
    {
        private volatile bool _down, _pressing;

        public bool Down { get { return _down; } }

        public void Begin()
        {
            _pressing = true;
            _down = true; // до вызова: при исключении клавиша всё равно будет отпущена
        }

        public uint Press(IKeyPort port)
        {
            try { return port.Press(); }
            finally { _pressing = false; }
        }

        public uint Release(IKeyPort port)
        {
            bool pressing = _pressing;
            uint rc = port.Release();
            if (rc == 0 && !pressing) { _down = false; }
            return rc;
        }
    }

    public sealed class GuardedKeyPort : IKeyPort
    {
        private readonly IKeyPort _port;
        private readonly KeyState _key = new KeyState();
        private readonly object _sync = new object();
        private bool _closing;

        public GuardedKeyPort(IKeyPort port) { _port = port; }

        public uint Press()
        {
            lock (_sync)
            {
                if (_closing) { throw new InvalidOperationException("Окно консоли закрывается."); }
                _key.Begin();
            }
            return _key.Press(_port);
        }

        public uint Release() { return _key.Release(_port); }
        public bool IsPressed() { return _port.IsPressed(); }

        public void Dispose()
        {
            lock (_sync) { if (_key.Down) { return; } }
            _port.Dispose();
        }

        internal void Close()
        {
            long deadline = Clock.Now + Clock.FromMs(Engine.StopTimeoutMs);
            lock (_sync)
            {
                _closing = true;
                while (_key.Down && Clock.Now < deadline)
                {
                    try { Release(); }
                    catch (Exception) { }
                    if (_key.Down) { Thread.Sleep(20); }
                }
            }
        }
    }

    // ---------------------------------------------------------------- поток одной ВМ

    public sealed class VmWorker
    {
        private const int MaxFailures = 5;
        private readonly Engine _engine;
        private readonly Func<IKeyPort> _factory;
        private readonly Random _rnd = new Random(Guid.NewGuid().GetHashCode());
        private readonly Thread _thread;
        private readonly WaitHandle[] _stopOrActive, _stopOrIdle, _stopOnly;
        private IKeyPort _port, _rescue;
        private readonly KeyState _key = new KeyState();
        private readonly object _rescueSync = new object();
        private double _releaseLatencyMs;
        private double _latencySum;

        public string Name { get; private set; }
        public int Presses { get; private set; }
        public double MinHoldMs { get; private set; }
        public double MaxHoldMs { get; private set; }
        public bool Failed { get; private set; }
        public bool KeyMayBeDown { get { return _key.Down; } }
        public double AvgPressLatencyMs { get { return Presses == 0 ? 0 : _latencySum / Presses; } }

        internal VmWorker(Engine engine, string name, Func<IKeyPort> factory)
        {
            _engine = engine;
            _factory = factory;
            Name = name;
            _stopOrActive = new WaitHandle[] { engine.StopEvent, engine.ActiveEvent };
            _stopOrIdle = new WaitHandle[] { engine.StopEvent, engine.IdleEvent };
            _stopOnly = new WaitHandle[] { engine.StopEvent };
            _port = factory();
            try { _rescue = factory(); }
            catch { _port.Dispose(); throw; }
            _thread = new Thread(Run);
            _thread.IsBackground = true;
            _thread.Name = "VM " + name;
        }

        internal void Start() { _thread.Start(); }
        internal void BeginPress() { _key.Begin(); }
        internal bool Join(int ms) { return !_thread.IsAlive || _thread.Join(ms); }

        private void Run()
        {
            int failures = 0;
            try
            {
                while (WaitHandle.WaitAny(_stopOrActive, _key.Down ? 0 : Timeout.Infinite) != 0)
                {
                    try
                    {
                        if (_key.Down) { throw new InvalidOperationException("клавиша не отпущена, новое нажатие отложено"); }
                        long generation = _engine.Generation;
                        if (!WaitForStart(generation)) { continue; }
                        PressOnce();
                        failures = 0;
                        if (WaitHandle.WaitAny(_stopOnly, _rnd.Next(_engine.Config.GapMin, _engine.Config.GapMax + 1)) == 0) { break; }
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        _engine.Log(Name + ": ошибка " + failures + "/" + MaxFailures + ": " + ex.Message);
                        TryRelease();
                        if (failures >= MaxFailures)
                        {
                            Failed = true;
                            _engine.Log(Name + ": ВМ отключена от рассылки, остальные продолжают работать.");
                            if (_key.Down) { _engine.Log(Name + ": клавиша может оставаться нажатой. Запустите скрипт с -ReleaseOnly."); }
                            break;
                        }
                        if (WaitHandle.WaitAny(_stopOnly, 1000) == 0) { break; }
                        if (failures >= 2) { Reconnect(); }
                    }
                }
            }
            finally
            {
                TryRelease();
            }
        }

        // false: кнопка геймпада отпущена или остановка, это нажатие отменяется, а не откладывается.
        private bool WaitForStart(long generation)
        {
            while (true)
            {
                long ticks = _engine.TryStart(this, generation);
                if (ticks <= 0) { return ticks == 0; }
                double left = Clock.ToMs(ticks);
                if (left > 2.5) { WaitHandle.WaitAny(_stopOrIdle, (int)(left - 1.5)); }
                else { Thread.SpinWait(50); }
            }
        }

        private void WaitForHoldEnd(long due)
        {
            WaitHandle[] handles = _engine.Config.CutHoldOnRelease ? _stopOrIdle : _stopOnly;
            while (true)
            {
                double left = Clock.ToMs(due - Clock.Now);
                if (left <= 0) { return; }
                int wait = left > 2.5 ? (int)(left - 1.5) : 0;
                if (WaitHandle.WaitAny(handles, wait) != WaitHandle.WaitTimeout) { return; }
                if (wait == 0) { Thread.SpinWait(50); }
            }
        }

        private void PressOnce()
        {
            int hold = _rnd.Next(_engine.Config.HoldMin, _engine.Config.HoldMax + 1);
            long t0 = Clock.Now;
            uint rc = _key.Press(_port);
            long t1 = Clock.Now;
            if (rc != 0) { throw new InvalidOperationException("PressKey вернул код " + rc); }

            // Удержание считается внутри ВМ: задержка самих вызовов WMI вычитается.
            long pressedAt = t0 + (t1 - t0) / 2;
            WaitForHoldEnd(pressedAt + Clock.FromMs(hold - _releaseLatencyMs / 2));

            long t2 = Clock.Now;
            rc = _key.Release(_port);
            long t3 = Clock.Now;
            if (rc != 0) { throw new InvalidOperationException("ReleaseKey вернул код " + rc); }

            double latency = Clock.ToMs(t3 - t2);
            _releaseLatencyMs = _releaseLatencyMs == 0 ? latency : _releaseLatencyMs * 0.8 + latency * 0.2;
            double real = Clock.ToMs(t2 + (t3 - t2) / 2 - pressedAt);
            MinHoldMs = Presses == 0 ? real : Math.Min(MinHoldMs, real);
            MaxHoldMs = Math.Max(MaxHoldMs, real);
            _latencySum += Clock.ToMs(t1 - t0);
            Presses++;
        }

        private void TryRelease()
        {
            for (int i = 0; i < 3 && _key.Down; i++)
            {
                try { _key.Release(_port); }
                catch (Exception) { }
                if (_key.Down) { RescueRelease(); }
                if (_key.Down) { Thread.Sleep(30); }
            }
        }

        private void Reconnect()
        {
            try
            {
                IKeyPort fresh = _factory();
                IKeyPort old = _port;
                _port = fresh;
                old.Dispose();
                TryRelease();
            }
            catch (Exception ex) { _engine.Log(Name + ": переподключение не удалось: " + ex.Message); }
        }

        // Контрольное отпускание через отдельную сессию, если рабочая зависла.
        private void RescueRelease()
        {
            if (!Monitor.TryEnter(_rescueSync, 200)) { return; }
            try { _key.Release(_rescue); }
            catch (Exception) { }
            finally { Monitor.Exit(_rescueSync); }
        }

        internal void CleanUp(long deadline)
        {
            Join(500);
            while (_key.Down && Clock.Now < deadline)
            {
                RescueRelease();
                if (_key.Down) { Thread.Sleep(50); }
            }
            Join(Timeout.Infinite);
            DisposePorts();
        }

        internal void DisposePorts()
        {
            try { _port.Dispose(); } catch (Exception) { }
            try { _rescue.Dispose(); } catch (Exception) { }
        }
    }

    // ---------------------------------------------------------------- управление

    public sealed class Engine
    {
        internal const int StopTimeoutMs = 4000;
        internal readonly ManualResetEvent StopEvent = new ManualResetEvent(false);
        internal readonly ManualResetEvent ActiveEvent = new ManualResetEvent(false);
        internal readonly ManualResetEvent IdleEvent = new ManualResetEvent(true);
        internal readonly StaggerGate Gate;
        internal readonly Settings Config;
        private readonly object _sync = new object();
        private readonly ConcurrentQueue<string> _log = new ConcurrentQueue<string>();
        private readonly List<VmWorker> _workers = new List<VmWorker>();
        private long _generation;
        private volatile bool _active, _stopping;
        private string[] _stuck;

        public Engine(string[] names, Func<int, IKeyPort> factory, Settings config)
        {
            Config = config;
            Gate = new StaggerGate(config.StaggerMin, config.StaggerMax);
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                try { _workers.Add(new VmWorker(this, names[i], delegate { return factory(index); })); }
                catch
                {
                    foreach (VmWorker w in _workers) { w.DisposePorts(); }
                    throw;
                }
            }
        }

        public static Engine ForHyperV(string[] names, string[] ids, uint keyCode, Settings config)
        {
            return new Engine(names, delegate(int i) { return new CimKeyPort(ids[i], keyCode); }, config);
        }

        public VmWorker[] Workers { get { return _workers.ToArray(); } }
        public bool Active { get { return _active; } }
        public bool Stopping { get { return _stopping; } }
        internal long Generation { get { return Interlocked.Read(ref _generation); } }
        private bool IsLive(long generation) { return _active && !_stopping && Generation == generation; }

        internal long TryStart(VmWorker worker, long generation)
        {
            lock (_sync)
            {
                if (!IsLive(generation)) { Gate.Leave(worker); return -1; }
                long left = Gate.TryTake(worker);
                if (left == 0) { worker.BeginPress(); }
                return left;
            }
        }

        public bool AllFailed
        {
            get
            {
                foreach (VmWorker w in _workers) { if (!w.Failed) { return false; } }
                return true;
            }
        }

        public void Log(string text) { _log.Enqueue(text); }
        public string NextLog() { string s; return _log.TryDequeue(out s) ? s : null; }

        public void Start() { foreach (VmWorker w in _workers) { w.Start(); } }

        public void SetActive(bool on)
        {
            lock (_sync)
            {
                if (on == _active || (on && _stopping)) { return; }
                if (on)
                {
                    Interlocked.Increment(ref _generation);
                    _active = true;
                    IdleEvent.Reset();
                    ActiveEvent.Set();
                }
                else
                {
                    _active = false;
                    ActiveEvent.Reset();
                    IdleEvent.Set();
                }
            }
        }

        // Мгновенный сигнал: потоки сами отпускают клавиши. Вызывается из потока горячей клавиши.
        public void SignalStop()
        {
            lock (_sync)
            {
                _stopping = true;
                SetActive(false);
            }
            StopEvent.Set();
        }

        // Полная остановка. Возвращает имена ВМ, где отпускание не подтвердилось.
        public string[] Stop()
        {
            SignalStop();
            lock (_workers)
            {
                if (_stuck != null) { return _stuck; }
                long deadline = Clock.Now + Clock.FromMs(StopTimeoutMs);
                foreach (VmWorker w in _workers)
                {
                    VmWorker worker = w;
                    Thread cleaner = new Thread(delegate() { worker.CleanUp(deadline); });
                    cleaner.IsBackground = true;
                    cleaner.Start();
                }
                while (Clock.Now < deadline && _workers.Exists(delegate(VmWorker x) { return x.KeyMayBeDown; })) { Thread.Sleep(2); }
                List<string> stuck = new List<string>();
                foreach (VmWorker w in _workers)
                {
                    if (w.KeyMayBeDown) { stuck.Add(w.Name); } else { w.Join(20); }
                }
                _stuck = stuck.ToArray();
                return _stuck;
            }
        }
    }

    // ---------------------------------------------------------------- геймпады (только чтение)

    public enum PadButton
    {
        R2 = 0,
        DPadUp = 0x0001, DPadDown = 0x0002, DPadLeft = 0x0004, DPadRight = 0x0008,
        Start = 0x0010, Back = 0x0020, LS = 0x0040, RS = 0x0080, LB = 0x0100, RB = 0x0200,
        A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000
    }

    public abstract class PadSource : IDisposable
    {
        public string Name { get; protected set; }
        public bool IsPhysicalSony { get; protected set; }
        public bool IsFallback { get; protected set; }
        public abstract int Read(); // 0..255, -1 = нет связи
        public virtual string Raw() { return null; }
        public virtual void Dispose() { }
    }

    public sealed class XInputPad : PadSource
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct State
        {
            public uint Packet;
            public ushort Buttons;
            public byte LeftTrigger, RightTrigger;
            public short LX, LY, RX, RY;
        }

        [DllImport("xinput1_4.dll")]
        private static extern uint XInputGetState(uint index, out State state);

        private readonly uint _index;
        private readonly PadButton _button;
        private long _retryAt;

        public XInputPad(uint index, PadButton button)
        {
            _index = index;
            _button = button;
            Name = "Xbox/XInput, слот " + (index + 1);
        }

        public static int Decode(PadButton button, ushort buttons, byte rightTrigger)
        {
            if (button == PadButton.R2) { return rightTrigger; }
            return (buttons & (int)button) != 0 ? 255 : 0;
        }

        public override int Read()
        {
            // Опрос пустого слота дорогой, поэтому не чаще двух раз в секунду.
            if (_retryAt != 0 && Clock.Now < _retryAt) { return -1; }
            State s;
            if (XInputGetState(_index, out s) == 0) { _retryAt = 0; return Decode(_button, s.Buttons, s.RightTrigger); }
            _retryAt = Clock.Now + Clock.FromMs(500);
            return -1;
        }

        public override string Raw()
        {
            State s;
            if (XInputGetState(_index, out s) != 0) { return null; }
            return "кнопки 0x" + s.Buttons.ToString("X4") + ", RT " + s.RightTrigger;
        }
    }

    public sealed class PovPad : PadSource
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct JoyInfo
        {
            public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
        }

        [DllImport("winmm.dll")]
        private static extern uint joyGetPosEx(uint id, ref JoyInfo info);

        private readonly uint _id;
        private readonly PadButton _button;
        private long _retryAt;

        public PovPad(uint id, PadButton button)
        {
            _id = id;
            _button = button;
            IsFallback = true;
            Name = "DInput/winmm, устройство " + (id + 1);
        }

        private static int Angle(PadButton button)
        {
            switch (button)
            {
                case PadButton.DPadUp: return 0;
                case PadButton.DPadRight: return 9000;
                case PadButton.DPadDown: return 18000;
                case PadButton.DPadLeft: return 27000;
                default: return -1;
            }
        }

        public static bool Supports(PadButton button) { return Angle(button) >= 0; }

        public static int Decode(PadButton button, uint pov)
        {
            if (!Supports(button) || pov >= 36000) { return 0; }
            int distance = Math.Abs((int)pov - Angle(button));
            return Math.Min(distance, 36000 - distance) <= 4500 ? 255 : 0;
        }

        public override int Read()
        {
            if (_retryAt != 0 && Clock.Now < _retryAt) { return -1; }
            JoyInfo info;
            if (TryGet(out info)) { _retryAt = 0; return Decode(_button, info.Pov); }
            _retryAt = Clock.Now + Clock.FromMs(500);
            return -1;
        }

        public override string Raw()
        {
            JoyInfo info;
            return TryGet(out info) ? "крестовина " + info.Pov + ", кнопки 0x" + info.Buttons.ToString("X") : null;
        }

        private bool TryGet(out JoyInfo info)
        {
            info = new JoyInfo();
            info.Size = (uint)Marshal.SizeOf(typeof(JoyInfo));
            info.Flags = 0xFF;
            return joyGetPosEx(_id, ref info) == 0;
        }
    }

    public sealed class AnyPad : PadSource
    {
        private readonly PadSource[] _pads;
        private readonly bool[] _idle;
        private volatile PadSource _found;

        public PadSource Found { get { return _found; } }

        public AnyPad(PadSource[] pads)
        {
            _pads = pads;
            _idle = new bool[pads.Length];
            Name = "любой геймпад";
        }

        public override int Read()
        {
            PadSource found = _found;
            if (found != null)
            {
                int value = found.Read();
                if (value < 0) { _found = null; }
                return value;
            }
            int best = -1;
            for (int i = 0; i < _pads.Length; i++)
            {
                int v = _pads[i].Read();
                if (v >= 128 && _idle[i]) { _found = _pads[i]; return v; }
                if (v >= 0 && v < 128) { _idle[i] = true; }
                if (v >= 0) { best = 0; }
            }
            return best;
        }
    }

    public sealed class SonyPad : PadSource
    {
        private readonly string _path;
        private readonly ushort _pid;
        private readonly Thread _thread;
        private readonly object _sync = new object();
        private SafeFileHandle _handle;
        private volatile int _value = -1;
        private volatile bool _continuous, _closing;
        private long _lastReport;

        private SonyPad(string path, ushort pid)
        {
            _path = path;
            _pid = pid;
            IsPhysicalSony = true;
            Name = (IsDualSense(pid) ? "DualSense" : "DualShock 4") + " (HID)";
            _thread = new Thread(ReadLoop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        private static bool IsDualSense(ushort pid) { return pid == 0x0CE6 || pid == 0x0DF2; }
        private static bool IsKnown(ushort pid)
        {
            return IsDualSense(pid) || pid == 0x05C4 || pid == 0x09CC || pid == 0x0BA0;
        }

        // Положение R2 в отчёте зависит от модели и режима. -1: отчёт не распознан.
        public static int ParseR2(byte[] b, int length, int reportLength, ushort pid)
        {
            int offset;
            switch (b[0])
            {
                case 0x01: offset = (IsDualSense(pid) && reportLength == 64) ? 6 : 9; break; // USB или простой Bluetooth
                case 0x11: offset = 11; break; // DualShock 4, полный Bluetooth
                case 0x31: offset = 7; break;  // DualSense, полный Bluetooth
                default: return -1;
            }
            return offset < length ? b[offset] : -1;
        }

        public override int Read()
        {
            // Полные отчёты идут непрерывно. Если они пропали, считаем R2 отпущенной.
            if (_continuous && Clock.ToMs(Clock.Now - Interlocked.Read(ref _lastReport)) > 500) { return -1; }
            return _value;
        }

        private void ReadLoop()
        {
            while (!_closing)
            {
                SafeFileHandle h = Native.CreateFile(_path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                ushort pid, usagePage, usage; int length;
                if (!h.IsInvalid && Native.Describe(h, out pid, out usagePage, out usage, out length) && length > 0)
                {
                    lock (_sync) { _handle = h; }
                    byte[] buffer = new byte[length];
                    uint got;
                    while (!_closing && Native.ReadFile(h, buffer, (uint)length, out got, IntPtr.Zero))
                    {
                        int v = got > 0 ? ParseR2(buffer, (int)got, length, _pid) : -1;
                        if (v < 0) { continue; }
                        _value = v;
                        Interlocked.Exchange(ref _lastReport, Clock.Now);
                        _continuous = buffer[0] != 0x01 || length == 64;
                    }
                    lock (_sync) { _handle = null; }
                }
                _value = -1;
                h.Dispose();
                if (!_closing) { Thread.Sleep(1000); }
            }
        }

        public override void Dispose()
        {
            _closing = true;
            lock (_sync) { if (_handle != null) { Native.CancelIoEx(_handle, IntPtr.Zero); } }
        }

        public static List<PadSource> Find()
        {
            List<PadSource> found = new List<PadSource>();
            foreach (string path in Native.HidPaths())
            {
                using (SafeFileHandle h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    ushort pid, usagePage, usage; int length;
                    if (h.IsInvalid || !Native.Describe(h, out pid, out usagePage, out usage, out length)) { continue; }
                    if (usagePage == 1 && (usage == 4 || usage == 5) && IsKnown(pid)) { found.Add(new SonyPad(path, pid)); }
                }
            }
            return found;
        }
    }

    public static class Pads
    {
        public static PadSource[] FindAll(PadButton button)
        {
            List<PadSource> all = new List<PadSource>();
            for (uint i = 0; i < 4; i++) { all.Add(new XInputPad(i, button)); }
            if (button == PadButton.R2) { all.AddRange(SonyPad.Find()); }
            if (PovPad.Supports(button)) { for (uint i = 0; i < 16; i++) { all.Add(new PovPad(i, button)); } }
            return all.ToArray();
        }
    }

    // ---------------------------------------------------------------- опрос кнопки геймпада и горячая клавиша

    public sealed class InputMonitor
    {
        private readonly Thread _thread;
        private volatile bool _quit, _emergency;
        private volatile PadSource _pad;
        private volatile Engine _engine;
        private int _on, _off;

        public bool Emergency { get { return _emergency; } }
        public bool HotkeyRegistered { get; private set; }
        public bool PadLost { get; private set; }

        public InputMonitor()
        {
            _thread = new Thread(Run);
            _thread.IsBackground = true;
            _thread.Priority = ThreadPriority.AboveNormal;
            _thread.Name = "Input";
        }

        public void Start() { _thread.Start(); }
        public void Attach(Engine engine) { _engine = engine; if (_emergency) { engine.SignalStop(); } }
        public void Watch(PadSource pad, int on, int off) { _on = on; _off = off; _pad = pad; }
        public void Quit() { _quit = true; _thread.Join(500); }

        private void Run()
        {
            Native.PrepareTimers();
            HotkeyRegistered = Native.RegisterHotKey(IntPtr.Zero, 1, 0x4006, 0x7A); // Ctrl+Shift+F11, без автоповтора
            bool held = false, armed = false;
            try
            {
                while (!_quit)
                {
                    if (!_emergency && Native.EmergencyPressed())
                    {
                        _emergency = true;
                        Engine e = _engine;
                        if (e != null) { e.SignalStop(); }
                    }
                    PadSource pad = _pad;
                    Engine engine = _engine;
                    if (pad != null && engine != null)
                    {
                        int v = pad.Read();
                        PadLost = v < 0;
                        if (v >= 0 && v <= _off) { armed = true; } // сначала кнопка должна быть отпущена
                        bool want = armed && v >= 0 && (held ? v > _off : v >= _on);
                        if (want != held) { held = want; engine.SetActive(want); }
                    }
                    Thread.Sleep(1);
                }
            }
            catch (Exception ex)
            {
                Engine e = _engine;
                if (e != null) { e.Log("Сбой чтения ввода: " + ex.Message); e.SignalStop(); }
                _emergency = true;
            }
            finally
            {
                if (HotkeyRegistered) { Native.UnregisterHotKey(IntPtr.Zero, 1); }
                Native.RestoreTimers();
            }
        }
    }

    // Закрытие окна консоли крестиком, выход из системы и выключение тоже отпускают клавиши.
    public static class CloseGuard
    {
        private static Native.CtrlHandler _handler; // ссылка нужна, чтобы делегат не собрал GC
        private static volatile Action _cleanUp;

        public static void Protect(Engine engine) { Protect(delegate { engine.Stop(); }); }
        public static void Protect(GuardedKeyPort port) { Protect(port.Close); }

        private static void Protect(Action cleanUp)
        {
            _cleanUp = cleanUp;
            if (_handler != null) { return; }
            _handler = delegate(uint type)
            {
                Action action = _cleanUp;
                if (type >= 2 && action != null) { action(); }
                return false;
            };
            Native.SetConsoleCtrlHandler(_handler, true);
        }

        public static void Clear() { _cleanUp = null; }
    }

    public static class Native
    {
        internal delegate bool CtrlHandler(uint type);

        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        private struct HidAttributes { public int Size; public ushort Vid, Pid, Version; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; public uint Private; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Throttling { public uint Version, ControlMask, StateMask; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool ReadFile(SafeFileHandle file, [Out] byte[] buffer, uint size, out uint read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);
        [DllImport("kernel32.dll")]
        internal static extern bool SetConsoleCtrlHandler(CtrlHandler handler, bool add);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessInformation(IntPtr process, int cls, ref Throttling info, int size);
        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint ms);
        [DllImport("user32.dll")]
        internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")]
        private static extern bool PeekMessage(out Msg msg, IntPtr hwnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")]
        private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HidAttributes attributes);
        [DllImport("hid.dll")]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
        [DllImport("hid.dll")]
        private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr data, IntPtr caps);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid cls, IntPtr enumerator, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid cls, int index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int required, IntPtr info);
        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        // Точность таймера 1 мс и запрет энергосбережения только для этого процесса.
        internal static void PrepareTimers()
        {
            timeBeginPeriod(1);
            try
            {
                Throttling t = new Throttling();
                t.Version = 1; t.ControlMask = 1 | 4; t.StateMask = 0;
                SetProcessInformation(GetCurrentProcess(), 4, ref t, Marshal.SizeOf(typeof(Throttling)));
            }
            catch (EntryPointNotFoundException) { }
        }

        internal static void RestoreTimers() { timeEndPeriod(1); }

        internal static bool EmergencyPressed()
        {
            bool hit = false;
            Msg m;
            while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1)) { if (m.Message == 0x0312) { hit = true; } }
            return hit || (GetAsyncKeyState(0x7A) < 0 && GetAsyncKeyState(0x11) < 0 && GetAsyncKeyState(0x10) < 0);
        }

        public static string ForegroundProcess()
        {
            uint pid;
            GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            try { using (Process p = Process.GetProcessById((int)pid)) { return p.ProcessName; } }
            catch (Exception) { return ""; }
        }

        internal static bool Describe(SafeFileHandle h, out ushort pid, out ushort usagePage, out ushort usage, out int inputLength)
        {
            pid = 0; usagePage = 0; usage = 0; inputLength = 0;
            HidAttributes a = new HidAttributes();
            a.Size = Marshal.SizeOf(typeof(HidAttributes));
            if (!HidD_GetAttributes(h, ref a) || a.Vid != 0x054C) { return false; }
            IntPtr data;
            if (!HidD_GetPreparsedData(h, out data)) { return false; }
            IntPtr caps = Marshal.AllocHGlobal(256);
            try
            {
                if (HidP_GetCaps(data, caps) != 0x00110000) { return false; }
                usage = (ushort)Marshal.ReadInt16(caps, 0);
                usagePage = (ushort)Marshal.ReadInt16(caps, 2);
                inputLength = (ushort)Marshal.ReadInt16(caps, 4);
                pid = a.Pid;
                return true;
            }
            finally { Marshal.FreeHGlobal(caps); HidD_FreePreparsedData(data); }
        }

        internal static List<string> HidPaths()
        {
            List<string> paths = new List<string>();
            Guid cls;
            HidD_GetHidGuid(out cls);
            IntPtr set = SetupDiGetClassDevs(ref cls, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) { return paths; }
            try
            {
                InterfaceData d = new InterfaceData();
                d.Size = Marshal.SizeOf(typeof(InterfaceData));
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref cls, i, ref d); i++)
                {
                    int need;
                    SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out need, IntPtr.Zero);
                    if (need <= 0) { continue; }
                    IntPtr detail = Marshal.AllocHGlobal(need);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref d, detail, need, out need, IntPtr.Zero))
                        {
                            paths.Add(Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4)));
                        }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }
    }
}
'@

# ------------------------------------------------------------------ функции

function Write-Step([string]$Text) { Write-Host ''; Write-Host $Text -ForegroundColor Cyan }

function Get-HyperVMachine {
    # Имя хоста в этом классе не является GUID, поэтому отбор не зависит от языка Windows.
    $guid = [guid]::Empty
    Get-CimInstance -Namespace 'root\virtualization\v2' -ClassName 'Msvm_ComputerSystem' |
        Where-Object { [guid]::TryParse($_.Name, [ref]$guid) } |
        Sort-Object ElementName |
        ForEach-Object {
            [pscustomobject]@{ Name = $_.ElementName; Id = $_.Name; Running = ([int]$_.EnabledState -eq 2) }
        }
}

function Split-MachineName([string[]]$Names) {
    # powershell.exe -File передаёт "VM1,VM2" одной строкой
    $Names | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Select-Object -Unique
}

function Get-UniqueMachine($Machines) {
    $seen = @{}
    foreach ($m in $Machines) {
        if (-not $seen.ContainsKey($m.Id)) { $seen[$m.Id] = $true; $m }
    }
}

function Select-Machine($Machines, [string[]]$Names, [bool]$Single) {
    if ($Names) {
        $picked = @(foreach ($n in @(Split-MachineName $Names)) {
            $m = @($Machines | Where-Object { $_.Name -eq $n })
            if ($m.Count -eq 0) { throw "ВМ '$n' не найдена. Список: -ListVM" }
            if ($m.Count -gt 1) { throw "Имя '$n' носят несколько ВМ. Выберите из списка без -VMName." }
            if (-not $m[0].Running) { throw "ВМ '$n' не запущена." }
            $m[0]
        })
        $picked = @(Get-UniqueMachine $picked)
        if ($Single -and $picked.Count -ne 1) { throw 'Для -Test укажите ровно одну ВМ.' }
        return $picked
    }

    $running = @($Machines | Where-Object { $_.Running })
    if ($running.Count -eq 0) { throw 'Нет запущенных ВМ.' }
    Write-Step 'Запущенные ВМ:'
    for ($i = 0; $i -lt $running.Count; $i++) { Write-Host ('  {0}. {1}' -f ($i + 1), $running[$i].Name) }
    if ($Single) { $prompt = 'Номер одной ВМ для теста' } else { $prompt = 'Номера через запятую (например 1,2,3)' }
    while ($true) {
        $numbers = @((Read-Host $prompt) -split '[,\s]+' | Where-Object { $_ })
        $bad = @($numbers | Where-Object { $_ -notmatch '^\d{1,3}$' -or [int]$_ -lt 1 -or [int]$_ -gt $running.Count })
        if ($numbers.Count -gt 0 -and $bad.Count -eq 0) {
            $picked = @(Get-UniqueMachine @($numbers | ForEach-Object { $running[[int]$_ - 1] }))
            if (-not $Single -or $picked.Count -eq 1) { return $picked }
        }
        Write-Host 'Не понял ввод, попробуйте ещё раз.' -ForegroundColor Yellow
    }
}

function Invoke-ReleaseOnly($Machines, [string[]]$Names) {
    $missing = @()
    $failed = @()
    if ($Names) {
        $targets = @()
        foreach ($n in @(Split-MachineName $Names)) {
            $found = @($Machines | Where-Object { $_.Name -eq $n })
            if ($found.Count -eq 0) { $missing += $n }
            $targets += $found
        }
        $targets = @(Get-UniqueMachine $targets)
    }
    else { $targets = @(Select-Machine $Machines $null $false) }

    foreach ($m in $targets) {
        if (-not $m.Running) { Write-Host "$($m.Name): ВМ не запущена, пропущена." -ForegroundColor Yellow; continue }
        $port = $null
        try {
            $port = New-Object TelefonV1.CimKeyPort($m.Id, [uint32]$KeyCode)
            $code = $port.Release()
            if ($code -ne 0) { throw "ReleaseKey вернул код $code" }
            Write-Host "$($m.Name): клавиша отпущена." -ForegroundColor Green
        }
        catch {
            $failed += $m.Name
            Write-Host "$($m.Name): $($_.Exception.Message)" -ForegroundColor Red
        }
        finally {
            if ($port) { try { $port.Dispose() } catch { Write-Host "$($m.Name): $($_.Exception.Message)" -ForegroundColor Yellow } }
        }
    }
    if ($missing.Count -gt 0) { Write-Host ('ВМ не найдены: ' + ($missing -join ', ') + '. Список: -ListVM') -ForegroundColor Red }
    if ($failed.Count -gt 0) { Write-Host ('Не подтверждено отпускание клавиши: ' + ($failed -join ', ') + '.') -ForegroundColor Red }
    return ($targets.Count -gt 0 -and $missing.Count -eq 0 -and $failed.Count -eq 0)
}

function Get-KeyUpFailure($Port) {
    for ($i = 0; $i -lt 3; $i++) {
        if ($i -gt 0) { Start-Sleep -Milliseconds 50 }
        try {
            $code = $Port.Release()
            if ($code -ne 0) { $reason = "ReleaseKey вернул код $code" }
            elseif ($Port.IsPressed()) { $reason = 'IsKeyPressed сообщает, что она нажата' }
            else { return }
        }
        catch { $reason = $_.Exception.GetBaseException().Message }
    }
    return $reason
}

function Test-KeyboardApi($Machine, $Monitor) {
    Write-Step "Проверка ввода в ВМ '$($Machine.Name)' без активного окна VMConnect"
    Write-Host '  1. В ВМ откройте Блокнот и щёлкните в поле текста.'
    Write-Host '  2. Сверните или закройте окно VMConnect (ВМ продолжит работать).'
    Write-Host '  3. Вернитесь в это окно и нажмите Enter.'
    [void](Read-Host)

    $foreground = [TelefonV1.Native]::ForegroundProcess()
    if ($foreground -eq 'vmconnect') { throw 'Активно окно VMConnect. Сверните его и повторите тест.' }
    $windows = @(Get-Process -Name vmconnect -ErrorAction SilentlyContinue).Count
    Write-Host "  Активный процесс: $foreground. Открытых окон VMConnect: $windows."

    $port = New-Object TelefonV1.GuardedKeyPort((New-Object TelefonV1.CimKeyPort($Machine.Id, [uint32]$KeyCode)))
    $ok = 0
    $failure = $null
    $interrupted = $true
    try {
        [TelefonV1.CloseGuard]::Protect($port)
        for ($i = 1; $i -le 5; $i++) {
            if ($Monitor.Emergency) { throw 'Аварийная остановка.' }
            $hold = Get-Random -Minimum $HoldMinMs -Maximum ($HoldMaxMs + 1)
            $sw = [Diagnostics.Stopwatch]::StartNew()
            $press = $port.Press()
            $latency = $sw.Elapsed.TotalMilliseconds
            $down = $port.IsPressed()
            while (-not $Monitor.Emergency -and ($rest = [int]($hold - $sw.Elapsed.TotalMilliseconds)) -gt 0) {
                Start-Sleep -Milliseconds ([Math]::Min(10, $rest))
            }
            $release = $port.Release()
            if ($Monitor.Emergency) { throw 'Аварийная остановка.' }
            $up = -not $port.IsPressed()
            $good = ($press -eq 0 -and $release -eq 0 -and $down -and $up)
            if ($good) { $ok++; $color = 'Green' } else { $color = 'Red' }
            Write-Host ('  {0}/5: PressKey={1}, ReleaseKey={2}, нажата={3}, отпущена={4}, вызов {5:N1} мс' -f $i, $press, $release, $down, $up, $latency) -ForegroundColor $color
            if ($release -ne 0 -or -not $up) { throw 'Отпускание клавиши не подтвердилось, тест остановлен.' }
            Start-Sleep -Milliseconds 150
        }
        $interrupted = $false
    }
    catch {
        $failure = $_.Exception.Message
        $interrupted = $false
    }
    finally {
        $stuck = Get-KeyUpFailure $port
        if ($stuck) {
            $stuck = "ВМ '$($Machine.Name)': клавиша может оставаться нажатой ($stuck). Запустите скрипт с -ReleaseOnly."
            if ($interrupted) { Write-Host "  $stuck" -ForegroundColor Red }
        }
        [TelefonV1.CloseGuard]::Clear()
        $port.Dispose()
    }
    if ($failure -or $stuck) { throw "$failure $stuck".Trim() }
    if ($ok -ne 5) { throw "API подтвердил только $ok нажатий из 5." }

    Write-Host '  API подтвердил все нажатия. Откройте ВМ и посмотрите в Блокнот.'
    $answer = Read-Host '  Там появилось 99999? (д/н)'
    if ($answer -notmatch '^\s*[дДyYlL]') {
        throw ('Hyper-V принял нажатия, но в сеанс они не попали. Проверьте: ВМ открыта в базовом сеансе ' +
               '(не расширенный и не RDP), рабочий стол не заблокирован, Блокнот был в фокусе.')
    }
    Write-Host '  Ввод работает без активного VMConnect.' -ForegroundColor Green
}

function Get-PadPeak($Pads, [int]$Milliseconds) {
    $max = New-Object 'int[]' $Pads.Count
    for ($i = 0; $i -lt $max.Count; $i++) { $max[$i] = -1 }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $Milliseconds) {
        for ($i = 0; $i -lt $Pads.Count; $i++) { $max[$i] = [Math]::Max($max[$i], $Pads[$i].Read()) }
        Start-Sleep -Milliseconds 10
    }
    return , $max
}

function Get-ButtonText([string]$Button) {
    $names = @{
        DPadUp = 'стрелка вверх'; DPadDown = 'стрелка вниз'; DPadLeft = 'стрелка влево'; DPadRight = 'стрелка вправо'
        A = 'кнопка A'; B = 'кнопка B'; X = 'кнопка X'; Y = 'кнопка Y'; LB = 'кнопка LB'; RB = 'кнопка RB'
        LS = 'кнопка LS (нажатие левого стика)'; RS = 'кнопка RS (нажатие правого стика)'
        Back = 'кнопка Back'; Start = 'кнопка Start'; R2 = 'R2'
    }
    $name = $names[$Button]
    [pscustomobject]@{
        Name   = $name
        Title  = $name.Substring(0, 1).ToUpper() + $name.Substring(1)
        Object = $name -replace '^стрелка', 'стрелку' -replace '^кнопка', 'кнопку'
    }
}

function Invoke-Calibration($Pads, $Monitor, [string]$Button) {
    $text = Get-ButtonText $Button
    if ($Button -eq 'R2') { $title = 'Калибровка R2 (RT)'; $hold = 'Нажмите R2 до упора и держите...' }
    else { $title = "Калибровка: $($text.Name)"; $hold = "Нажмите $($text.Object) и держите..." }
    Write-Step $title
    [void](Read-Host "  Отпустите $($text.Object) и нажмите Enter")
    $rest = Get-PadPeak $Pads 1000
    if (@($rest | Where-Object { $_ -ge 0 }).Count -eq 0) {
        Write-Host '  Геймпад пока молчит. Если он подключён, просто продолжайте.' -ForegroundColor Yellow
    }

    Write-Host "  $hold" -ForegroundColor Yellow
    $pick = -1
    $first = -1
    $window = $null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($pick -lt 0) {
        if ($Monitor.Emergency) { throw 'Аварийная остановка.' }
        if ($first -lt 0 -and $sw.Elapsed.TotalSeconds -gt 30) {
            throw "$($text.Title) не обнаружена за 30 секунд. Проверьте подключение и режим геймпада (XInput или DInput); HidHide может скрывать геймпад от PowerShell."
        }
        $expired = $first -ge 0 -and $window.ElapsedMilliseconds -ge 150
        # Физический DualShock/DualSense важнее виртуального Xbox-геймпада от Steam или DS4Windows
        $order = @(0..($Pads.Count - 1) | Sort-Object { -not $Pads[$_].IsPhysicalSony }, { $Pads[$_].IsFallback }, { $_ })
        foreach ($i in $order) {
            $base = [Math]::Max(0, $rest[$i])
            if ($base -lt 100 -and $Pads[$i].Read() -ge $base + 80) {
                if ($Pads[$i].IsPhysicalSony) { $pick = $i; break }
                if ($first -lt 0) { $first = $i; $window = [Diagnostics.Stopwatch]::StartNew() }
                elseif ($Pads[$first].IsFallback -and -not $Pads[$i].IsFallback) { $first = $i }
            }
        }
        if ($pick -lt 0 -and $expired) { $pick = $first }
        Start-Sleep -Milliseconds 10
    }
    Start-Sleep -Milliseconds 300
    $peak = (Get-PadPeak $Pads 700)[$pick]
    $base = [Math]::Max(0, $rest[$pick])
    $range = $peak - $base
    if ($range -lt 60) { throw "$($text.Title) отпущена слишком рано. Запустите скрипт ещё раз и держите до сообщения." }
    $on = $base + [int]($range * 0.35)
    $off = $base + [int]($range * 0.20)

    Write-Host "  Отпустите $($text.Object)..." -ForegroundColor Yellow
    $sw.Restart()
    while ($true) {
        $value = $Pads[$pick].Read()
        if ($value -ge 0 -and $value -le $off) { break }
        if ($Monitor.Emergency) { throw 'Аварийная остановка.' }
        if ($sw.Elapsed.TotalSeconds -gt 15) { throw "$($text.Title) не вернулась в исходное положение. Повторите калибровку." }
        Start-Sleep -Milliseconds 10
    }
    Write-Host ("  {0}: покой {1}, максимум {2}, включение от {3}, выключение до {4}." -f $Pads[$pick].Name, $base, $peak, $on, $off) -ForegroundColor Green
    return [pscustomobject]@{ Pad = $Pads[$pick]; On = $on; Off = $off }
}

function Invoke-PadTest {
    Write-Step 'Проверка геймпада'
    $devices = @(Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue |
        Where-Object { $_.InstanceId -match 'IG_|VID_(04B4|37D7|045E|054C|28DE)' -or $_.FriendlyName -match 'xbox|gamepad|controller for|game controller|flydigi|vader|vigem|игров' })
    foreach ($d in $devices) { Write-Host "  Устройство: $($d.FriendlyName) [$($d.InstanceId)]" }
    $apps = @(Get-Process | Where-Object { $_.ProcessName -match '^steam$|rewasd|ds4windows|flydigi|spacestation|followapp|hidhide|joytokey|x360ce' } |
        Select-Object -ExpandProperty ProcessName -Unique)
    Write-Host ('  Программы для геймпада: ' + $(if ($apps.Count) { $apps -join ', ' } else { 'не найдены' }))

    $sources = [TelefonV1.Pads]::FindAll('DPadUp')
    $last = @{}
    foreach ($s in $sources) {
        $last[$s.Name] = $s.Raw()
        if ($null -ne $last[$s.Name]) { Write-Host "  Вижу: $($s.Name): $($last[$s.Name])" -ForegroundColor Green }
    }
    Write-Host '  1. Прямо сейчас несколько раз нажмите стрелку вверх на геймпаде.' -ForegroundColor Yellow
    Write-Host '  2. Щёлкните мышью в окно игры и нажмите стрелку вверх ещё несколько раз. Всего 30 секунд.' -ForegroundColor Yellow
    $lines = 0
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt 30 -and $lines -lt 60) {
        foreach ($s in $sources) {
            if ($null -eq $last[$s.Name]) { continue }
            $raw = $s.Raw()
            if ($raw -ne $last[$s.Name]) {
                $last[$s.Name] = "$raw"
                $lines++
                Write-Host ('  {0,5:N1} с, окно {1}: {2}: {3}' -f $sw.Elapsed.TotalSeconds, [TelefonV1.Native]::ForegroundProcess(), $s.Name, $raw)
            }
        }
        Start-Sleep -Milliseconds 5
    }
    Write-Host "  Готово. Изменений: $lines." -ForegroundColor Green
}

# ------------------------------------------------------------------ запуск

$engine = $null
$monitor = $null
$pads = @()
$exitCode = 0
$oldTitle = $null

try {
    $identity = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Запустите PowerShell от имени администратора: без этого Hyper-V не даёт доступ к клавиатуре ВМ.'
    }

    if (-not ('TelefonV1.Engine' -as [type])) {
        $cimAssembly = [Microsoft.Management.Infrastructure.CimSession].Assembly.Location
        Add-Type -TypeDefinition $source -Language CSharp -ReferencedAssemblies $cimAssembly
    }

    if ($PadTest) { Invoke-PadTest; return }

    $machines = @(Get-HyperVMachine)
    if ($machines.Count -eq 0) { throw 'ВМ Hyper-V не найдены.' }
    if ($ListVM) {
        $machines | Format-Table @{ n = 'ВМ'; e = { $_.Name } }, @{ n = 'Запущена'; e = { $_.Running } } -AutoSize | Out-Host
        return
    }

    Write-Host ''
    Write-Host 'ВНИМАНИЕ: трансляция ввода на несколько клиентов и автоповтор нажатий могут нарушать' -ForegroundColor Yellow
    Write-Host 'правила Path of Exile 2 и привести к блокировке всех участвующих аккаунтов.' -ForegroundColor Yellow

    if ($ReleaseOnly) {
        if (-not (Invoke-ReleaseOnly $machines $VMName)) { exit 1 }
        return
    }

    $selected = @(Select-Machine $machines $VMName ([bool]$Test))
    $names = [string[]]@($selected | ForEach-Object { $_.Name })
    $ids = [string[]]@($selected | ForEach-Object { $_.Id })

    $monitor = New-Object TelefonV1.InputMonitor
    $monitor.Start()

    if ($Test) { Test-KeyboardApi $selected[0] $monitor }

    $pads = [TelefonV1.Pads]::FindAll($Button)
    $anyPad = $null
    if ($Button -eq 'R2') { $calibration = Invoke-Calibration $pads $monitor $Button }
    else {
        $visible = @($pads | Where-Object { $_.Read() -ge 0 } | ForEach-Object { $_.Name })
        if ($visible.Count) { Write-Host ('  Геймпады: ' + ($visible -join '; ')) }
        else { Write-Host '  Геймпад пока не виден. Подключите его или запустите проверку: -PadTest' -ForegroundColor Yellow }
        $anyPad = [TelefonV1.AnyPad]::new($pads)
        $calibration = [pscustomobject]@{ Pad = $anyPad; On = 128; Off = 127 }
    }
    $buttonText = Get-ButtonText $Button

    $settings = New-Object TelefonV1.Settings
    $settings.HoldMin = $HoldMinMs; $settings.HoldMax = $HoldMaxMs
    $settings.StaggerMin = $StaggerMinMs; $settings.StaggerMax = $StaggerMaxMs
    $settings.GapMin = $GapMinMs; $settings.GapMax = $GapMaxMs
    $settings.CutHoldOnRelease = [bool]$CutHoldOnRelease

    $engine = [TelefonV1.Engine]::ForHyperV($names, $ids, [uint32]$KeyCode, $settings)
    [TelefonV1.CloseGuard]::Protect($engine)
    $engine.Start()
    $monitor.Attach($engine)
    $monitor.Watch($calibration.Pad, $calibration.On, $calibration.Off)

    Write-Step ('Готово. ВМ: ' + ($names -join ', '))
    Write-Host "  Удерживайте $($buttonText.Object): идут нажатия. Отпустите: новые нажатия прекращаются."
    if ($anyPad) { Write-Host '  Сначала щёлкните в окно игры или ВМ: пока активен терминал, геймпад может не читаться.' -ForegroundColor Yellow }
    Write-Host '  Ctrl+Shift+F11: аварийная остановка. Ctrl+C: обычный выход.'
    if (-not $monitor.HotkeyRegistered) {
        Write-Host '  Ctrl+Shift+F11 занята другой программой, поэтому отслеживается прямым опросом. Проверьте её до игры.' -ForegroundColor Yellow
    }

    $oldTitle = $Host.UI.RawUI.WindowTitle
    $lost = $false
    while (-not $engine.Stopping) {
        while ($null -ne ($line = $engine.NextLog())) { Write-Host "  $line" -ForegroundColor Yellow }
        if ($engine.AllFailed) { throw 'Все ВМ отключены из-за ошибок.' }
        if ($monitor.PadLost -ne $lost) {
            $lost = $monitor.PadLost
            if ($lost) { Write-Host '  Нет связи с геймпадом, нажатия остановлены.' -ForegroundColor Yellow }
            else { Write-Host '  Геймпад снова на связи.' -ForegroundColor Green }
        }
        if ($anyPad -and $anyPad.Found) {
            Write-Host "  Кнопка сработала: $($anyPad.Found.Name)" -ForegroundColor Green
            $anyPad = $null
        }
        if ($engine.Active) { $state = "$($buttonText.Title): ЛУТ" } else { $state = "$($buttonText.Title): ожидание" }
        $counts = @($engine.Workers | ForEach-Object { '{0}={1}' -f $_.Name, $_.Presses }) -join '  '
        $Host.UI.RawUI.WindowTitle = "$state | $counts"
        Start-Sleep -Milliseconds 100
    }
    if ($monitor.Emergency) { Write-Host ''; Write-Host 'АВАРИЙНАЯ ОСТАНОВКА' -ForegroundColor Red }
}
catch {
    Write-Host ''
    Write-Host "Ошибка: $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
}
finally {
    # Выполняется и при Ctrl+C
    if ($engine) {
        $stuck = @($engine.Stop())
        [TelefonV1.CloseGuard]::Clear()
        while ($null -ne ($line = $engine.NextLog())) { Write-Host "  $line" -ForegroundColor Yellow }
        if ($stuck.Count -gt 0) {
            Write-Host ('Не подтверждено отпускание клавиши: ' + ($stuck -join ', ') + '. Запустите скрипт с -ReleaseOnly.') -ForegroundColor Red
            $exitCode = 1
        }
        else { Write-Host 'Все клавиши отпущены.' -ForegroundColor Green }
        foreach ($w in $engine.Workers) {
            if ($w.Presses -gt 0) {
                Write-Host ('  {0}: нажатий {1}, удержание по оценке хоста {2:N0}-{3:N0} мс, вызов PressKey в среднем {4:N1} мс' -f $w.Name, $w.Presses, $w.MinHoldMs, $w.MaxHoldMs, $w.AvgPressLatencyMs)
            }
        }
    }
    if ($monitor) { $monitor.Quit() }
    foreach ($p in $pads) { $p.Dispose() }
    if ($null -ne $oldTitle) { $Host.UI.RawUI.WindowTitle = $oldTitle }
}
exit $exitCode
