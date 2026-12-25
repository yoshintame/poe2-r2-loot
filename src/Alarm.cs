using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Text;

namespace TelefonApp
{
    public static class Alarm
    {
        private static readonly string[] Types = { ".mp3", ".wav" };
        private static readonly double[] Levels = { 20, 10, 5, 0 };
        private static SoundPlayer _siren;

        public static string Folder { get { return Path.GetDirectoryName(AppConfig.DefaultPath); } }

        public static bool Crossed(double before, double after)
        {
            return Levels.Any(delegate(double level) { return before > level && after <= level; });
        }

        public static string Custom(string folder)
        {
            return Types.Select(delegate(string t) { return Path.Combine(folder, "alarm" + t); }).FirstOrDefault(File.Exists);
        }

        public static void Choose(string source, string folder)
        {
            string type = Path.GetExtension(source).ToLowerInvariant();
            if (!Types.Contains(type)) { throw new InvalidOperationException("подойдёт только mp3 или wav"); }
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, "alarm.new");
            File.Copy(source, temp, true);
            Reset(folder);
            File.Move(temp, Path.Combine(folder, "alarm" + type));
        }

        public static void Reset(string folder)
        {
            Stop();
            foreach (string t in Types) { File.Delete(Path.Combine(folder, "alarm" + t)); }
        }

        public static void Stop()
        {
            Music.StopAlarm();
            if (_siren != null) { _siren.Stop(); }
        }

        public static string Play(string folder, bool loop)
        {
            Stop();
            string file = Custom(folder) ?? Remote.Pick(Remote.AlarmSound, null), problem = null;
            if (file != null)
            {
                problem = Music.PlayAlarm(file, loop);
                if (problem == null) { return null; }
            }
            if (_siren == null) { _siren = new SoundPlayer(new MemoryStream(Siren())); }
            try { if (loop) { _siren.PlayLooping(); } else { _siren.Play(); } }
            catch (Exception ex) { return ex.Message; }
            return problem;
        }

        public static byte[] Siren()
        {
            const int rate = 44100, count = rate * 18 / 10;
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
                    double t = (double)i / rate, part = t / 0.3;
                    phase += 2 * Math.PI * ((int)part % 2 == 0 ? 988 : 740) / rate;
                    double edge = Math.Min(1, Math.Min(part % 1, 1 - part % 1) * 25);
                    w.Write((short)((Math.Sin(phase) + 0.35 * Math.Sin(phase * 3)) / 1.35 * edge * 0.6 * short.MaxValue));
                }
                w.Flush();
                return m.ToArray();
            }
        }
    }
}
