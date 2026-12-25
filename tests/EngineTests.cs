using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using TelefonV1;

public sealed class FakeVm
{
    public readonly object Sync = new object();
    public readonly List<double> Starts = new List<double>();
    public readonly List<FakePort> Ports = new List<FakePort>();
    public Action<int> OnPress = delegate { Thread.Sleep(2); };
    public Action<int> OnRelease = delegate { Thread.Sleep(2); };
    public Func<int, uint> ReleaseCode = delegate { return 0; };
    public bool Down;
    public double UpAt;
    public int PressWhileDown, PressWhilePressing, ConcurrentCalls;
    public int Pressing;

    public FakePort Open()
    {
        lock (Sync)
        {
            FakePort port = new FakePort(this, Ports.Count);
            Ports.Add(port);
            return port;
        }
    }

    public bool IsDown { get { lock (Sync) { return Down; } } }
    public int Count { get { lock (Sync) { return Starts.Count; } } }
}

public sealed class FakePort : IKeyPort
{
    private readonly FakeVm _vm;
    private readonly int _index;
    private int _calls;
    public volatile bool Disposed;

    public FakePort(FakeVm vm, int index) { _vm = vm; _index = index; }

    private void Enter() { if (Interlocked.Increment(ref _calls) > 1) { lock (_vm.Sync) { _vm.ConcurrentCalls++; } } }
    private void Leave() { Interlocked.Decrement(ref _calls); }

    public uint Press()
    {
        double now = Tests.Now;
        Enter();
        try
        {
            lock (_vm.Sync)
            {
                _vm.Starts.Add(now);
                if (_vm.Down) { _vm.PressWhileDown++; }
                if (_vm.Pressing++ > 0) { _vm.PressWhilePressing++; }
            }
            try { _vm.OnPress(_index); }
            finally { lock (_vm.Sync) { _vm.Pressing--; } }
            lock (_vm.Sync) { _vm.Down = true; }
            return 0;
        }
        finally { Leave(); }
    }

    public uint Release()
    {
        Enter();
        try
        {
            if (Disposed) { throw new ObjectDisposedException("FakePort"); }
            _vm.OnRelease(_index);
            uint code = _vm.ReleaseCode(_index);
            if (code == 0) { lock (_vm.Sync) { if (_vm.Down) { _vm.UpAt = Tests.Now; } _vm.Down = false; } }
            return code;
        }
        finally { Leave(); }
    }

    public bool IsPressed() { return _vm.IsDown; }
    public void Dispose() { Disposed = true; }
}

public sealed class LateContext : SynchronizationContext
{
    private readonly Random _rnd = new Random(Guid.NewGuid().GetHashCode());
    public static int Delayed;

    public LateContext() { SetWaitNotificationRequired(); }

    public override int Wait(IntPtr[] handles, bool all, int timeout)
    {
        int result = WaitHelper(handles, all, timeout);
        Interlocked.Increment(ref Delayed);
        Thread.Sleep(_rnd.Next(0, 40));
        return result;
    }
}

public static class Tests
{
    private const double JitterMs = 1.0;
    private const double StopLimitMs = 4500;
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static double Now { get { return Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency; } }

    private static void Check(bool condition, string text) { if (!condition) { throw new Exception(text); } }

    private static FakeVm[] Vms(int count) { return Enumerable.Range(0, count).Select(delegate(int i) { return new FakeVm(); }).ToArray(); }

    private static Engine Create(FakeVm[] vms, Settings settings)
    {
        string[] names = Enumerable.Range(1, vms.Length).Select(delegate(int i) { return "VM" + i; }).ToArray();
        return new Engine(names, delegate(int i) { return vms[i].Open(); }, settings);
    }

    private static Engine Launch(FakeVm[] vms, Settings settings)
    {
        Engine engine = Create(vms, settings);
        engine.Start();
        return engine;
    }

    private static bool Until(Func<bool> condition, double ms)
    {
        double end = Now + ms;
        while (Now < end) { if (condition()) { return true; } Thread.Sleep(1); }
        return condition();
    }

    private static double MinGap(FakeVm[] vms)
    {
        double[] starts = vms.SelectMany(delegate(FakeVm v) { lock (v.Sync) { return v.Starts.ToArray(); } }).OrderBy(delegate(double x) { return x; }).ToArray();
        double min = double.MaxValue;
        for (int i = 1; i < starts.Length; i++) { min = Math.Min(min, starts[i] - starts[i - 1]); }
        return min;
    }

    private static void CheckNoOverlap(FakeVm[] vms)
    {
        foreach (FakeVm vm in vms)
        {
            lock (vm.Sync)
            {
                Check(vm.PressWhileDown == 0, "press while the key was still down: " + vm.PressWhileDown);
                Check(vm.PressWhilePressing == 0, "overlapping PressKey calls: " + vm.PressWhilePressing);
                Check(vm.ConcurrentCalls == 0, "concurrent calls on one port: " + vm.ConcurrentCalls);
            }
        }
    }

    private static object AdmissionLock(Engine engine)
    {
        object gate = typeof(Engine).GetField("Gate", Any).GetValue(engine);
        FieldInfo own = gate.GetType().GetField("_sync", Any);
        return own != null ? own.GetValue(gate) : typeof(Engine).GetField("_sync", Any).GetValue(engine);
    }

    private static List<string> Logs(Engine engine)
    {
        List<string> lines = new List<string>();
        for (string s = engine.NextLog(); s != null; s = engine.NextLog()) { lines.Add(s); }
        return lines;
    }

    public static void Stagger_NormalWorkers()
    {
        FakeVm[] vms = Vms(3);
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Thread.Sleep(4000);
        Check(engine.Stop().Length == 0, "stuck");
        double min = MinGap(vms);
        Console.WriteLine("      starts " + vms.Sum(delegate(FakeVm v) { return v.Count; }) + ", min gap " + min.ToString("F2") + " ms");
        Check(min >= 25 - JitterMs, "gap " + min + " ms");
        CheckNoOverlap(vms);
    }

    public static void Stagger_LateWorkers()
    {
        FakeVm[] vms = Vms(6);
        LateContext.Delayed = 0;
        foreach (FakeVm vm in vms)
        {
            vm.OnPress = delegate
            {
                if (SynchronizationContext.Current == null) { SynchronizationContext.SetSynchronizationContext(new LateContext()); }
                Thread.Sleep(2);
            };
        }
        Engine engine = Launch(vms, new Settings { HoldMin = 10, HoldMax = 20, GapMin = 5, GapMax = 10 });
        engine.SetActive(true);
        Thread.Sleep(6000);
        Check(engine.Stop().Length == 0, "stuck");
        Check(LateContext.Delayed > 50, "delays were not injected");
        double min = MinGap(vms);
        Console.WriteLine("      delayed waits " + LateContext.Delayed + ", min gap " + min.ToString("F2") + " ms");
        Check(min >= 25 - JitterMs, "gap " + min + " ms");
    }

    private static void NoStartInWindow(Action<Engine> deactivate)
    {
        FakeVm[] vms = Vms(1);
        Settings settings = new Settings { HoldMin = 10, HoldMax = 10, GapMin = 5, GapMax = 5, StaggerMin = 300, StaggerMax = 300 };
        Engine engine = Launch(vms, settings);
        object sync = AdmissionLock(engine);
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].Count == 1; }, 1000), "no first press");
        Thread.Sleep(150);
        lock (sync)
        {
            Thread.Sleep(300);
            Check(vms[0].Count == 1, "worker was not held at the admission lock");
            deactivate(engine);
        }
        Thread.Sleep(100);
        int count = vms[0].Count;
        engine.Stop();
        Check(count == 1, "press started after deactivation");
    }

    public static void NoStart_WorkerPausedBeforeDispatch_SetActive() { NoStartInWindow(delegate(Engine e) { e.SetActive(false); }); }
    public static void NoStart_WorkerPausedBeforeDispatch_SignalStop() { NoStartInWindow(delegate(Engine e) { e.SignalStop(); }); }

    public static void NoStart_ManyFastToggles()
    {
        FakeVm[] vms = Vms(3);
        Engine engine = Launch(vms, new Settings());
        Random rnd = new Random(1);
        List<double[]> idle = new List<double[]>();
        for (int i = 0; i < 150; i++)
        {
            engine.SetActive(true);
            Thread.Sleep(rnd.Next(1, 45));
            if (i == 149) { engine.SignalStop(); } else { engine.SetActive(false); }
            double off = Now;
            Thread.Sleep(rnd.Next(1, 30));
            idle.Add(new double[] { off, Now });
        }
        idle[149][1] = double.MaxValue;
        Check(engine.Stop().Length == 0, "stuck");
        double[] starts = vms.SelectMany(delegate(FakeVm v) { return v.Starts; }).ToArray();
        int late = starts.Count(delegate(double s) { return idle.Any(delegate(double[] p) { return s > p[0] + JitterMs && s < p[1]; }); });
        Console.WriteLine("      starts " + starts.Length + ", late " + late);
        Check(starts.Length > 30, "too few presses to judge");
        Check(late == 0, "presses after release: " + late);
        Check(MinGap(vms) >= 25 - JitterMs, "gap " + MinGap(vms));
        CheckNoOverlap(vms);
    }

    public static void KeyState_ReleaseFailsThenRecovers()
    {
        FakeVm[] vms = Vms(1);
        int left = 14;
        vms[0].ReleaseCode = delegate { return Interlocked.Decrement(ref left) >= 0 ? 5u : 0u; };
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].Count >= 3; }, 8000), "VM did not recover, presses " + vms[0].Count);
        Check(engine.Stop().Length == 0, "stuck");
        CheckNoOverlap(vms);
    }

    public static void KeyState_ReleaseNeverConfirmed()
    {
        FakeVm[] vms = Vms(2);
        vms[0].ReleaseCode = delegate { return 5; };
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return engine.Workers[0].Failed; }, 9000), "VM was not disabled");
        int other = vms[1].Count;
        string log = string.Join("\n", Logs(engine).ToArray());
        double t = Now;
        string[] stuck = engine.Stop();
        double took = Now - t;
        Check(vms[0].Count == 1, "presses with unconfirmed release: " + vms[0].Count);
        CheckNoOverlap(vms);
        Check(log.Contains("VM1: клавиша может оставаться нажатой"), "log does not name the VM: " + log);
        Check(stuck.Length == 1 && stuck[0] == "VM1", "stuck: " + string.Join(",", stuck));
        Check(other >= 10, "other VM slowed down: " + other);
        Check(took < StopLimitMs, "Stop took " + took);
    }

    public static void KeyState_RescuePortRecovers()
    {
        FakeVm[] vms = Vms(1);
        vms[0].ReleaseCode = delegate(int port) { return port == 1 ? 0u : 5u; };
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].Count == 1 && vms[0].IsDown; }, 1000), "no press");
        engine.SetActive(false);
        Check(Until(delegate { return !vms[0].IsDown; }, 600), "rescue port was not used while running");
        Check(engine.Stop().Length == 0, "stuck");
        CheckNoOverlap(vms);
    }

    public static void KeyState_RecoversWhileR2Released()
    {
        FakeVm[] vms = Vms(1);
        int broken = 1;
        vms[0].ReleaseCode = delegate { return Thread.VolatileRead(ref broken) == 1 ? 5u : 0u; };
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].IsDown; }, 1000), "no press");
        engine.SetActive(false);
        Thread.Sleep(900);
        Thread.VolatileWrite(ref broken, 0);
        bool up = Until(delegate { return !vms[0].IsDown; }, 2500);
        engine.Stop();
        Check(up, "key stayed down while R2 was released");
        CheckNoOverlap(vms);
    }

    public static void Stop_Normal_IsFast()
    {
        for (int i = 0; i < 10; i++)
        {
            FakeVm[] vms = Vms(3);
            Engine engine = Launch(vms, new Settings());
            engine.SetActive(true);
            Thread.Sleep(150 + i * 13);
            double t = Now;
            string[] stuck = engine.Stop();
            double took = Now - t;
            Check(stuck.Length == 0, "stuck");
            Check(vms.All(delegate(FakeVm v) { return !v.IsDown; }), "key down after Stop");
            Check(took < 100, "Stop took " + took);
            Check(Until(delegate { return vms.All(delegate(FakeVm v) { return v.Ports.All(delegate(FakePort p) { return p.Disposed; }); }); }, 500), "ports not disposed");
        }
    }

    private static void LatePress(int hangMs, bool expectStuck)
    {
        FakeVm[] vms = Vms(1);
        vms[0].OnPress = delegate { Thread.Sleep(hangMs); };
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].Count == 1; }, 1000), "no press");
        Thread.Sleep(50);
        double t = Now;
        string[] stuck = engine.Stop();
        double took = Now - t;
        bool pending;
        lock (vms[0].Sync) { pending = vms[0].Pressing > 0 || vms[0].Down; }
        Console.WriteLine("      Stop " + took.ToString("F0") + " ms, stuck " + stuck.Length);
        Check(took < StopLimitMs, "Stop took " + took);
        Check(!pending || stuck.Length == 1, "false success: press still in flight or key down");
        Check((stuck.Length == 1) == expectStuck, "stuck count " + stuck.Length);
        Thread.Sleep(Math.Max(0, (int)(hangMs - took)) + 300);
        Check(!vms[0].IsDown, "key stayed down after the late press");
        CheckNoOverlap(vms);
    }

    public static void Stop_PressLandsAfterRescue() { LatePress(2500, false); }
    public static void Stop_PressLandsAfterDeadline() { LatePress(5500, true); }

    public static void Stop_HungVmDoesNotDelayOthers()
    {
        FakeVm[] vms = Vms(3);
        vms[0].OnPress = delegate { Thread.Sleep(7000); };
        vms[0].OnRelease = delegate { Thread.Sleep(7000); };
        for (int i = 1; i < 3; i++) { vms[i].OnRelease = delegate(int port) { Thread.Sleep(port == 1 ? 2 : 7000); }; }
        Engine engine = Launch(vms, new Settings { HoldMin = 400, HoldMax = 400 });
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].Count == 1 && vms[1].IsDown && vms[2].IsDown; }, 1000), "no presses");
        double t = Now;
        string[] stuck = engine.Stop();
        double took = Now - t;
        double up1 = vms[1].UpAt - t, up2 = vms[2].UpAt - t;
        Console.WriteLine("      Stop " + took.ToString("F0") + " ms, others up after " + up1.ToString("F0") + " and " + up2.ToString("F0") + " ms");
        Check(stuck.Length == 1 && stuck[0] == "VM1", "stuck: " + string.Join(",", stuck));
        Check(!vms[1].IsDown && !vms[2].IsDown, "other VMs still down");
        Check(up1 < 1000 && up2 < 1000, "others were delayed");
        Check(took < StopLimitMs, "Stop took " + took);
        CheckNoOverlap(vms);
    }

    public static void Stop_AllHung_StaysInDeadline()
    {
        FakeVm[] vms = Vms(3);
        foreach (FakeVm vm in vms)
        {
            vm.OnPress = delegate { Thread.Sleep(9000); };
            vm.OnRelease = delegate { Thread.Sleep(9000); };
        }
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return vms.All(delegate(FakeVm v) { return v.Count == 1; }); }, 1000), "no presses");
        double t = Now;
        string[] stuck = engine.Stop();
        double took = Now - t;
        Check(stuck.Length == 3, "stuck count " + stuck.Length);
        Check(took < StopLimitMs, "Stop took " + took);
    }

    public static void Stop_SecondCallerSeesTheTruth()
    {
        FakeVm[] vms = Vms(1);
        vms[0].OnPress = delegate { Thread.Sleep(5500); };
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].Count == 1; }, 1000), "no press");
        string[] first = null;
        Thread other = new Thread(delegate() { first = engine.Stop(); });
        double t = Now;
        other.Start();
        Thread.Sleep(200);
        string[] second = engine.Stop();
        double took = Now - t;
        other.Join();
        string[] third = engine.Stop();
        Check(first.Length == 1, "first stuck " + first.Length);
        Check(second.Length == 1, "second caller reported success");
        Check(third.Length == 1, "later caller reported success");
        Check(took < StopLimitMs, "second Stop took " + took);
    }

    public static void Ctor_FailureDisposesPorts()
    {
        for (int fail = 1; fail < 6; fail++)
        {
            List<FakePort> opened = new List<FakePort>();
            FakeVm vm = new FakeVm();
            bool thrown = false;
            try
            {
                new Engine(new string[] { "A", "B", "C" }, delegate
                {
                    if (opened.Count == fail) { throw new InvalidOperationException("boom"); }
                    FakePort p = vm.Open();
                    opened.Add(p);
                    return p;
                }, new Settings());
            }
            catch (InvalidOperationException ex) { thrown = ex.Message == "boom"; }
            Check(thrown, "startup failure was hidden");
            Check(opened.Count == fail && opened.All(delegate(FakePort p) { return p.Disposed; }), "left open ports at failure " + fail);
        }
    }

    public static void Independence_SlowAndFailingVms()
    {
        FakeVm[] vms = Vms(3);
        vms[1].OnPress = delegate { Thread.Sleep(400); };
        vms[1].OnRelease = delegate { Thread.Sleep(400); };
        vms[2].OnPress = delegate { throw new InvalidOperationException("broken"); };
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Thread.Sleep(6000);
        int good = vms[0].Count, slow = vms[1].Count;
        bool failed = engine.Workers[2].Failed;
        Check(engine.Stop().Length == 0, "stuck");
        Console.WriteLine("      normal " + good + ", slow " + slow + ", failing " + vms[2].Count);
        Check(good >= 22, "normal VM slowed down: " + good);
        Check(slow >= 5, "slow VM starved: " + slow);
        Check(failed && vms[2].Count == 5, "failing VM presses " + vms[2].Count);
        CheckNoOverlap(vms);
    }

    private static void Fair(int count, Settings settings, int ms, int least, double ratio)
    {
        FakeVm[] vms = Vms(count);
        Engine engine = Launch(vms, settings);
        engine.SetActive(true);
        Thread.Sleep(ms);
        Check(engine.Stop().Length == 0, "stuck");
        int[] counts = vms.Select(delegate(FakeVm v) { return v.Count; }).ToArray();
        Console.WriteLine("      presses " + string.Join(", ", counts.Select(delegate(int c) { return c.ToString(); }).ToArray()));
        Check(counts.Min() >= least, "too few presses");
        Check(counts.Min() >= counts.Max() * ratio, "uneven");
        CheckNoOverlap(vms);
    }

    public static void Fairness_ThreeVms() { Fair(3, new Settings(), 6000, 22, 0.75); }
    public static void Fairness_EightVmsUnderContention()
    {
        Fair(8, new Settings { HoldMin = 10, HoldMax = 10, GapMin = 5, GapMax = 5 }, 6000, 15, 0.85);
    }

    private static object Guard(FakePort port)
    {
        Type type = typeof(Engine).Assembly.GetType("TelefonV1.GuardedKeyPort");
        Check(type != null, "GuardedKeyPort is missing");
        return Activator.CreateInstance(type, port);
    }

    private static void ConsoleClose(object target, uint signal)
    {
        MethodInfo protect = typeof(CloseGuard).GetMethod("Protect", new Type[] { target.GetType() });
        try { protect.Invoke(null, new object[] { target }); }
        catch (TargetInvocationException) { }
        Delegate handler = (Delegate)typeof(CloseGuard).GetField("_handler", Any).GetValue(null);
        handler.DynamicInvoke(signal);
    }

    public static void CloseGuard_ReleasesTestKey()
    {
        FakeVm vm = new FakeVm();
        IKeyPort port = (IKeyPort)Guard(vm.Open());
        port.Press();
        ConsoleClose(port, 0);
        Check(vm.IsDown, "Ctrl+C must not be handled here");
        double t = Now;
        ConsoleClose(port, 2);
        Check(!vm.IsDown, "key stayed down");
        Check(Now - t < 100, "slow release");
        bool refused = false;
        try { port.Press(); } catch (InvalidOperationException) { refused = true; }
        Check(refused && vm.Count == 1, "press accepted after close");
    }

    public static void CloseGuard_WaitsForTestPressInFlight()
    {
        FakeVm vm = new FakeVm();
        vm.OnPress = delegate { Thread.Sleep(700); };
        IKeyPort port = (IKeyPort)Guard(vm.Open());
        Thread press = new Thread(delegate() { port.Press(); });
        press.Start();
        Check(Until(delegate { return vm.Count == 1; }, 500), "no press");
        ConsoleClose(port, 2);
        press.Join();
        Check(!vm.IsDown, "late press left the key down");
    }

    public static void CloseGuard_DisposeWaitsForRunningClose()
    {
        FakeVm vm = new FakeVm();
        int calls = 0;
        bool disposedUnderClose = false;
        vm.OnRelease = delegate
        {
            Interlocked.Increment(ref calls);
            Thread.Sleep(30);
            if (vm.Ports[0].Disposed) { disposedUnderClose = true; }
        };
        vm.ReleaseCode = delegate { return calls < 6 ? 32775u : 0u; };
        IKeyPort port = (IKeyPort)Guard(vm.Open());
        port.Press();
        Thread close = new Thread(delegate() { ConsoleClose(port, 2); });
        close.Start();
        Check(Until(delegate { return Thread.VolatileRead(ref calls) > 0; }, 500), "close did not start");
        port.Dispose();
        close.Join();
        Check(!vm.IsDown, "key stayed down");
        Check(!disposedUnderClose, "port was disposed under the close handler");
        Check(vm.Ports[0].Disposed, "port was not disposed after the close");
    }

    public static void CloseGuard_ReleasesHeldKeyAfterDispose()
    {
        FakeVm vm = new FakeVm();
        IKeyPort port = (IKeyPort)Guard(vm.Open());
        port.Press();
        port.Dispose();
        ConsoleClose(port, 2);
        Check(!vm.IsDown, "key stayed down");
    }

    public static void CloseGuard_StuckTestKeyStaysInDeadline()
    {
        FakeVm vm = new FakeVm();
        vm.ReleaseCode = delegate { return 32775; };
        IKeyPort port = (IKeyPort)Guard(vm.Open());
        port.Press();
        double t = Now;
        Thread close = new Thread(delegate() { ConsoleClose(port, 2); });
        close.Start();
        Thread.Sleep(100);
        bool refused = false;
        try { port.Press(); } catch (InvalidOperationException) { refused = true; }
        port.Dispose();
        close.Join();
        Check(Now - t < StopLimitMs, "took " + (Now - t) + " ms");
        Check(refused && vm.Count == 1, "press accepted during close");
    }

    public static void CloseGuard_StopsEngine()
    {
        FakeVm[] vms = Vms(2);
        Engine engine = Launch(vms, new Settings());
        engine.SetActive(true);
        Check(Until(delegate { return vms[0].IsDown || vms[1].IsDown; }, 1000), "no press");
        ConsoleClose(engine, 2);
        Check(engine.Stopping && !vms[0].IsDown && !vms[1].IsDown, "engine was not stopped");
    }

    private static string StateError(Action<FakeHyperV.Vm> setup)
    {
        string id = Guid.NewGuid().ToString("D");
        FakeHyperV.Vm vm = FakeHyperV.HostState.Add(id);
        setup(vm);
        using (CimKeyPort port = new CimKeyPort(id, 0x39))
        {
            try { return "value " + port.IsPressed(); }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
    }

    public static void IsPressed_RejectsUnknownState()
    {
        Check(StateError(delegate { }) == "value False", "up");
        Check(StateError(delegate(FakeHyperV.Vm v) { v.Down = true; }) == "value True", "down");
        string code = StateError(delegate(FakeHyperV.Vm v) { v.StateCode = 32775; });
        Check(code.Contains("32775"), "nonzero code: " + code);
        string missing = StateError(delegate(FakeHyperV.Vm v) { v.NoKeyState = true; });
        Check(missing.Contains("keyState"), "missing state: " + missing);
    }

    private static readonly Dictionary<string, int> Masks = new Dictionary<string, int>
    {
        { "DPadUp", 0x0001 }, { "DPadDown", 0x0002 }, { "DPadLeft", 0x0004 }, { "DPadRight", 0x0008 },
        { "Start", 0x0010 }, { "Back", 0x0020 }, { "LS", 0x0040 }, { "RS", 0x0080 }, { "LB", 0x0100 }, { "RB", 0x0200 },
        { "A", 0x1000 }, { "B", 0x2000 }, { "X", 0x4000 }, { "Y", 0x8000 }
    };

    public static void Button_XInputMaskMapping()
    {
        Check(Enum.GetNames(typeof(PadButton)).Length == Masks.Count + 1, "a button is not covered");
        foreach (KeyValuePair<string, int> m in Masks)
        {
            PadButton button = (PadButton)Enum.Parse(typeof(PadButton), m.Key);
            Check(XInputPad.Decode(button, (ushort)m.Value, 0) == 255, m.Key + " is not seen");
            Check(XInputPad.Decode(button, 0xFFFF, 255) == 255, m.Key + " is not seen among others");
            Check(XInputPad.Decode(button, 0, 0) == 0, m.Key + " at rest");
            Check(XInputPad.Decode(button, (ushort)(0xFFFF & ~m.Value), 255) == 0, m.Key + " reacts to another button or trigger");
        }
    }

    public static void Button_R2UsesOnlyTheTrigger()
    {
        foreach (byte v in new List<byte> { 0, 1, 89, 255 })
        {
            Check(XInputPad.Decode(PadButton.R2, 0, v) == v, "trigger " + v);
            Check(XInputPad.Decode(PadButton.R2, 0xFFFF, v) == v, "buttons change the trigger " + v);
        }
    }

    public static void Button_PovMapping()
    {
        List<uint> angles = new List<uint> { 0, 4500, 9000, 13500, 18000, 22500, 27000, 31500, 0xFFFF, 0xFFFFFFFF, 36000 };
        Dictionary<PadButton, List<uint>> held = new Dictionary<PadButton, List<uint>>
        {
            { PadButton.DPadUp, new List<uint> { 31500, 0, 4500 } },
            { PadButton.DPadRight, new List<uint> { 4500, 9000, 13500 } },
            { PadButton.DPadDown, new List<uint> { 13500, 18000, 22500 } },
            { PadButton.DPadLeft, new List<uint> { 22500, 27000, 31500 } }
        };
        foreach (PadButton button in Enum.GetValues(typeof(PadButton)))
        {
            Check(PovPad.Supports(button) == held.ContainsKey(button), button + " support");
            foreach (uint pov in angles)
            {
                int expected = held.ContainsKey(button) && held[button].Contains(pov) ? 255 : 0;
                Check(PovPad.Decode(button, pov) == expected, button + " at " + pov);
            }
        }
    }

    public static void Button_JoyInfoIs52Bytes()
    {
        Type info = typeof(PovPad).GetNestedType("JoyInfo", Any);
        Check(System.Runtime.InteropServices.Marshal.SizeOf(info) == 52, "size");
        Check(System.Runtime.InteropServices.Marshal.OffsetOf(info, "Pov").ToInt32() == 40, "POV offset");
    }

    public static void Button_SourcesForEachButton()
    {
        foreach (PadButton button in Enum.GetValues(typeof(PadButton)))
        {
            if (button == PadButton.R2) { continue; }
            PadSource[] all = Pads.FindAll(button);
            Check(all.Count(delegate(PadSource p) { return p is XInputPad && !p.IsFallback; }) == 4, button + ": XInput slots");
            int pov = all.Count(delegate(PadSource p) { return p is PovPad && p.IsFallback; });
            Check(pov == (button.ToString().StartsWith("DPad") ? 16 : 0), button + ": winmm devices " + pov);
            Check(all.Length == 4 + pov, button + ": extra sources");
        }
        string library = "";
        try { Pads.FindAll(PadButton.R2); }
        catch (DllNotFoundException ex) { library = ex.Message; }
        Check(library.Contains("hid"), "R2 does not look for Sony pads: " + library);
    }

    private sealed class StubPad : PadSource
    {
        public int Value;
        public StubPad(int value) { Value = value; }
        public override int Read() { return Value; }
    }

    public static void Button_AnyPadPicksTheOneThatIsPressed()
    {
        StubPad absent = new StubPad(-1), stuck = new StubPad(255), idle = new StubPad(0), real = new StubPad(0);
        AnyPad any = new AnyPad(new PadSource[] { absent, stuck, idle, real });
        Check(any.Read() == 0 && any.Found == null, "a source stuck down from the start counts as pressed");
        real.Value = 255;
        Check(any.Read() == 255 && any.Found == real, "the pressed pad is not picked");
        real.Value = 0;
        Check(any.Read() == 0, "release is not seen");
        real.Value = -1;
        Check(any.Read() == -1 && any.Found == null, "a lost pad is kept");
        idle.Value = 255;
        Check(any.Read() == 255 && any.Found == idle, "another pad is not picked after the loss");
        Check(new AnyPad(new PadSource[] { absent }).Read() == -1, "no pads");
    }

    public static int Main(string[] args)
    {
        int passed = 0, failed = 0;
        foreach (MethodInfo m in typeof(Tests).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            if (m.ReturnType != typeof(void) || m.GetParameters().Length != 0) { continue; }
            if (args.Length > 0 && m.Name.IndexOf(args[0], StringComparison.OrdinalIgnoreCase) < 0) { continue; }
            try
            {
                m.Invoke(null, null);
                passed++;
                Console.WriteLine("PASS  " + m.Name);
            }
            catch (TargetInvocationException ex)
            {
                failed++;
                Console.WriteLine("FAIL  " + m.Name + ": " + ex.InnerException.Message);
            }
        }
        Console.WriteLine("engine: " + passed + " passed, " + failed + " failed");
        return failed == 0 && passed > 0 ? 0 : 1;
    }
}
