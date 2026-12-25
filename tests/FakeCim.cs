using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FakeHyperV
{
    public sealed class Vm
    {
        public string Id, Name = "vm";
        public ushort State = 2;
        public uint PressCode, ReleaseCode, StateCode;
        public bool NoKeyboard, NoKeyState, ReleaseThrows, StateThrows;
        public bool Down;
        public int Presses, Releases;
        public int ReleaseFailures, ReleaseIgnored, PressIgnored;
    }

    public static class HostState
    {
        public static readonly Dictionary<string, Vm> Vms = new Dictionary<string, Vm>(StringComparer.OrdinalIgnoreCase);

        public static Vm Add(string id)
        {
            Vm vm = new Vm { Id = id };
            Vms[id] = vm;
            return vm;
        }
    }
}

namespace Microsoft.Management.Infrastructure
{
    using FakeHyperV;
    using Microsoft.Management.Infrastructure.Options;

    public enum CimType { Boolean, UInt32 }
    [Flags]
    public enum CimFlags : long { None = 0, In = 1 }

    public sealed class CimInstance : IDisposable
    {
        internal Vm Vm;
        public Dictionary<string, CimProperty> CimInstanceProperties
        {
            get
            {
                return new Dictionary<string, CimProperty>
                {
                    { "Name", new CimProperty { Value = Vm.Id } },
                    { "ElementName", new CimProperty { Value = Vm.Name } },
                    { "EnabledState", new CimProperty { Value = Vm.State } }
                };
            }
        }
        public void Dispose() { }
    }

    public sealed class CimProperty { public object Value { get; internal set; } }

    public sealed class CimMethodParameter
    {
        public string Name { get; private set; }
        public object Value { get; private set; }

        public static CimMethodParameter Create(string name, object value, CimType type, CimFlags flags)
        {
            return new CimMethodParameter { Name = name, Value = value };
        }
    }

    public sealed class CimMethodParametersCollection : IDisposable
    {
        private readonly Dictionary<string, CimMethodParameter> _items = new Dictionary<string, CimMethodParameter>();
        public void Add(CimMethodParameter p) { _items.Add(p.Name, p); }
        public CimMethodParameter this[string name]
        {
            get { CimMethodParameter p; return _items.TryGetValue(name, out p) ? p : null; }
        }
        public void Dispose() { }
    }

    public sealed class CimMethodResult : IDisposable
    {
        public CimMethodParameter ReturnValue { get; internal set; }
        public CimMethodParametersCollection OutParameters { get; internal set; }
        public void Dispose() { }
    }

    public sealed class CimSession : IDisposable
    {
        public static CimSession Create(string computer) { return new CimSession(); }

        public IEnumerable<CimInstance> QueryInstances(string ns, string dialect, string query)
        {
            yield return new CimInstance { Vm = new Vm { Id = "HOST", Name = "host" } };
            foreach (Vm vm in HostState.Vms.Values) { yield return new CimInstance { Vm = vm }; }
        }

        public IEnumerable<CimInstance> QueryInstances(string ns, string dialect, string query, CimOperationOptions options)
        {
            Vm vm;
            string id = Regex.Match(query, "SystemName = '([^']+)'").Groups[1].Value;
            if (HostState.Vms.TryGetValue(id, out vm) && !vm.NoKeyboard) { yield return new CimInstance { Vm = vm }; }
        }

        public CimMethodResult InvokeMethod(string ns, CimInstance instance, string method, CimMethodParametersCollection args, CimOperationOptions options)
        {
            Vm vm = instance.Vm;
            uint code;
            CimMethodParametersCollection output = new CimMethodParametersCollection();
            switch (method)
            {
                case "PressKey":
                    vm.Presses++;
                    code = vm.PressCode;
                    if (code == 0 && vm.PressIgnored > 0) { vm.PressIgnored--; break; }
                    if (code == 0) { vm.Down = true; }
                    break;
                case "ReleaseKey":
                    vm.Releases++;
                    if (vm.ReleaseThrows) { throw new InvalidOperationException("fake release failure"); }
                    code = vm.ReleaseCode;
                    if (vm.ReleaseFailures > 0) { vm.ReleaseFailures--; code = 32775; }
                    if (code == 0 && vm.ReleaseIgnored > 0) { vm.ReleaseIgnored--; break; }
                    if (code == 0) { vm.Down = false; }
                    break;
                case "IsKeyPressed":
                    if (vm.StateThrows) { throw new InvalidOperationException("fake state failure"); }
                    code = vm.StateCode;
                    if (!vm.NoKeyState) { output.Add(CimMethodParameter.Create("keyState", vm.Down, CimType.Boolean, CimFlags.None)); }
                    break;
                default:
                    throw new ArgumentException(method);
            }
            return new CimMethodResult
            {
                ReturnValue = CimMethodParameter.Create("ReturnValue", code, CimType.UInt32, CimFlags.None),
                OutParameters = output
            };
        }

        public void Dispose() { }
    }
}

namespace Microsoft.Management.Infrastructure.Options
{
    public sealed class CimOperationOptions : IDisposable
    {
        public TimeSpan Timeout { get; set; }
        public void Dispose() { }
    }
}
