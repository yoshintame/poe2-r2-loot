using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows.Forms;

namespace TelefonApp
{
    public static class Remote
    {
        public const string AlarmSound = "audio/kesha.mp3";
        public const string Background = "audio/background-music.mp3";
        public const string LockMusic = "audio/lock-music.mp3";
        public const string GameMusic = "audio/game-music.mp3";
        public static readonly string[] Files = { AlarmSound, Background, LockMusic, GameMusic };

        private const int LongestBytes = 20 * 1024 * 1024;
        private const int TimeoutMs = 15000;

        public sealed class Change { public string Name, Temp; }

        public sealed class Result
        {
            public List<Change> Changes = new List<Change>();
            public List<string> Found = new List<string>();
            public string Problem;
        }

        public static string DefaultFolder { get { return Path.Combine(Path.GetDirectoryName(AppConfig.DefaultPath), "remote"); } }

        public static string Local(string folder, string name) { return Path.Combine(folder, Path.GetFileName(name)); }

        public static string Pick(string name, string builtIn)
        {
            string local = Local(DefaultFolder, name);
            return File.Exists(local) ? local : builtIn;
        }

        public static string Normalize(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) { return ""; }
            Uri uri;
            if (!Uri.TryCreate(text, UriKind.Absolute, out uri) || !Allowed(uri) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            {
                throw new FormatException("нужна ссылка вида https://сайт/папка/");
            }
            return uri.AbsoluteUri.TrimEnd('/') + "/";
        }

        private static bool Allowed(Uri uri) { return uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback; }

        public static Result Check(string baseUrl, string folder)
        {
            Result result = new Result();
            Directory.CreateDirectory(folder);
            foreach (string name in Files)
            {
                string local = Local(folder, name);
                try
                {
                    string temp = baseUrl.Length == 0 ? null : Download(new Uri(new Uri(baseUrl), name), local);
                    if (temp == "") { result.Found.Add(name); continue; }
                    if (temp != null) { result.Found.Add(name); result.Changes.Add(new Change { Name = name, Temp = temp }); }
                    else if (File.Exists(local)) { result.Changes.Add(new Change { Name = name }); }
                }
                catch (Exception ex) { result.Problem = name + ": " + ex.Message; }
            }
            return result;
        }

        private static string Download(Uri address, string local)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
            request.Timeout = request.ReadWriteTimeout = TimeoutMs;
            request.UserAgent = "telefon";
            if (File.Exists(local)) { request.IfModifiedSince = File.GetLastWriteTime(local); }
            try
            {
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    if (!Allowed(response.ResponseUri)) { throw new InvalidOperationException("сервер отправил на незащищённый адрес"); }
                    if (!(response.ContentType ?? "").StartsWith("audio/")) { throw new InvalidOperationException("это не звук"); }
                    string temp = local + ".new";
                    using (Stream from = response.GetResponseStream())
                    using (FileStream to = File.Create(temp))
                    {
                        byte[] buffer = new byte[65536];
                        long total = 0;
                        int n;
                        while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            total += n;
                            if (total > LongestBytes) { throw new InvalidOperationException("файл больше 20 МБ"); }
                            to.Write(buffer, 0, n);
                        }
                    }
                    File.SetLastWriteTime(temp, response.LastModified);
                    return temp;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response != null && response.StatusCode == HttpStatusCode.NotModified) { return ""; }
                if (response != null && response.StatusCode == HttpStatusCode.NotFound) { return null; }
                throw;
            }
        }

        public static void Apply(Result result, string folder)
        {
            foreach (Change c in result.Changes)
            {
                string local = Local(folder, c.Name);
                File.Delete(local);
                if (c.Temp != null) { File.Move(c.Temp, local); }
            }
        }
    }

    public sealed class LinkForm : SkinForm
    {
        private readonly TextBox _box = new TextBox();
        private readonly Label _note = new Label();

        public string Link { get; private set; }

        public LinkForm(string link)
        {
            Text = "Ссылка на файлы";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ClientSize = new Size(560, 176);
            Label text = new Label { Text = "Папка, откуда программа берёт свои звуки. Внутри: " + string.Join(", ", Remote.Files) + ". Чего нет, играет встроенное. Пусто: только встроенные." };
            text.SetBounds(12, 10, 536, 56);
            _box.SetBounds(12, 72, 536, 26);
            _box.Text = link;
            _note.SetBounds(12, 102, 536, 22);
            SkinButton ok = new SkinButton { Text = "Сохранить" }, cancel = new SkinButton { Text = "Отмена", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(306, 130, 116, 34);
            ok.SetBounds(432, 130, 116, 34);
            ok.Click += delegate
            {
                try { Link = Remote.Normalize(_box.Text); DialogResult = DialogResult.OK; }
                catch (FormatException ex) { _note.Text = "Не подходит: " + ex.Message; }
            };
            Controls.AddRange(new Control[] { text, _box, _note, cancel, ok });
            Skin.Apply(this);
            _note.ForeColor = Color.Gold;
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }
}
