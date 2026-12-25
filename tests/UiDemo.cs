using System;
using System.IO;
using System.Windows.Forms;
using FakeHyperV;
using TelefonApp;

public static class UiDemo
{
    private static Vm Add(string id, string name, ushort state)
    {
        Vm vm = HostState.Add(id);
        vm.Name = name;
        vm.State = state;
        return vm;
    }

    [STAThread]
    public static void Main(string[] args)
    {
        Vm[] all =
        {
            Add("11111111-1111-1111-1111-111111111111", "vm-one", 2),
            Add("22222222-2222-2222-2222-222222222222", "vm-two", 2),
            Add("33333333-3333-3333-3333-333333333333", "vm-three", 2),
            Add("44444444-4444-4444-4444-444444444444", "vm-off", 3)
        };
        Application.EnableVisualStyles();
        if (args.Length > 2)
        {
            if (!LockForm.Change(null, args[2])) { return; }
            Console.WriteLine("SAVED");
            using (LockForm f = new LockForm(null, SketchKey.Load(args[2])))
            {
                if (f.ShowDialog() == DialogResult.OK) { Console.WriteLine("UNLOCKED"); }
            }
            return;
        }
        Application.Run(new MainForm(args[0]));
        using (StreamWriter w = new StreamWriter(args[1]))
        {
            foreach (Vm vm in all) { w.WriteLine(vm.Name + " presses=" + vm.Presses + " down=" + vm.Down); }
        }
    }
}
