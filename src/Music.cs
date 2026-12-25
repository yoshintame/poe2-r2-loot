using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TelefonApp
{
    public static class Music
    {
        public const string Credit = "Музыка: Kevin MacLeod (incompetech.com), CC BY 4.0";

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int mciSendString(string command, string result, int length, System.IntPtr window);

        public static string DefaultPath { get { return Remote.Pick(Remote.Background, Beside("music.mp3")); } }
        public static string TensionPath { get { return Remote.Pick(Remote.LockMusic, Beside("tension.mp3")); } }

        public static string HappyPath { get { return Remote.Pick(Remote.GameMusic, Beside("happy.mp3")); } }

        private static string Beside(string name) { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), name); }

        private static int Send(string command) { return mciSendString(command, null, 0, System.IntPtr.Zero); }

        public static string Play(string path)
        {
            if (!File.Exists(path)) { return "нет файла " + Path.GetFileName(path); }
            Stop();
            int code = Send("open \"" + path + "\" type mpegvideo alias telefon");
            if (code == 0)
            {
                Send("setaudio telefon volume to 500");
                code = Send("play telefon repeat");
            }
            return code == 0 ? null : "ошибка Windows " + code;
        }

        public static void Stop() { Send("close telefon"); }

        public static string PlayAlarm(string path, bool loop)
        {
            StopAlarm();
            int code = Send("open \"" + path + "\" type mpegvideo alias alarm");
            if (code == 0) { code = Send(loop ? "play alarm repeat" : "play alarm"); }
            return code == 0 ? null : "ошибка Windows " + code;
        }

        public static void StopAlarm() { Send("close alarm"); }
    }
}
