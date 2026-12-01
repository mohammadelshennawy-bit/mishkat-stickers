using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MishkatStickers
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    // نافذة البرنامج: الواجهة (ui/index.html) تعرض الحزم من موقع مشكاة، وترسل أوامر بسيطة نصية:
    //   copy|<file>            ينزّل الملصق (إن لم يكن محفوظًا) وينسخه للحافظة: ملفًّا ومسارًا نصيًّا
    //   save|<pack>|<f1,f2..>  يحفظ ملفات حزمة في «الصور\ملصقات مشكاة\<الحزمة>» ثم يفتح المجلد
    //   whatsapp               يفتح واتساب للكمبيوتر (أو واتساب ويب إن لم يكن مثبتًا)
    //   url|<https link>       يفتح رابطًا في المتصفح
    public class MainForm : Form
    {
        const string SITE = "https://mishkatapps.github.io/img/stickers/";
        static readonly HttpClient Http = new HttpClient();
        static readonly Regex SafeFile = new Regex(@"^[A-Za-z0-9_\-]+\.(webp|png)$");
        readonly WebView2 web = new WebView2();
        readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MishkatStickers");
        string Cache { get { return Path.Combine(root, "cache"); } }

        public MainForm()
        {
            Text = "ملصقات مشكاة — لواتساب على الكمبيوتر";
            Width = 1120; Height = 800; MinimumSize = new Size(560, 480);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(11, 29, 63);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            web.Dock = DockStyle.Fill;
            web.DefaultBackgroundColor = Color.FromArgb(11, 29, 63);
            Controls.Add(web);
            Load += async (s, e) => await InitAsync();
        }

        async Task InitAsync()
        {
            try
            {
                Directory.CreateDirectory(Cache);
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(root, "webview"));
                await web.EnsureCoreWebView2Async(env);
                var ui = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui");
                web.CoreWebView2.SetVirtualHostNameToFolderMapping("app.mishkat", ui, CoreWebView2HostResourceAccessKind.Allow);
                web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                web.CoreWebView2.WebMessageReceived += OnMessage;
                web.CoreWebView2.NewWindowRequested += (s, e) => { e.Handled = true; OpenUrl(e.Uri); };
                web.CoreWebView2.Navigate("https://app.mishkat/index.html");
            }
            catch (Exception ex)
            {
                var r = MessageBox.Show("يحتاج البرنامج إلى «Microsoft Edge WebView2 Runtime» (موجود عادةً في ويندوز 10 و11).\nهل تريد فتح صفحة تنزيله الآن؟\n\n" + ex.Message,
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                if (r == DialogResult.Yes) OpenUrl("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
                Close();
            }
        }

        async void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string msg;
            try { msg = e.TryGetWebMessageAsString(); } catch { return; }
            if (string.IsNullOrEmpty(msg)) return;
            var parts = msg.Split('|');
            try
            {
                switch (parts[0])
                {
                    case "copy":
                        {
                            var p = await Fetch(parts[1]);
                            var data = new DataObject();
                            var list = new StringCollection(); list.Add(p);
                            data.SetFileDropList(list);
                            data.SetText(p);
                            Clipboard.SetDataObject(data, true, 5, 100);
                            Reply("copied|" + parts[1]);
                            break;
                        }
                    case "save":
                        {
                            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ملصقات مشكاة", CleanName(parts[1]));
                            Directory.CreateDirectory(folder);
                            var files = parts[2].Split(',');
                            int n = 0;
                            foreach (var f in files)
                            {
                                if (!SafeFile.IsMatch(f)) continue;
                                var p = await Fetch(f);
                                File.Copy(p, Path.Combine(folder, f), true);
                                n++;
                                Reply("progress|" + n + "|" + files.Length);
                            }
                            Reply("saved|" + n);
                            Process.Start("explorer.exe", "\"" + folder + "\"");
                            break;
                        }
                    case "whatsapp":
                        try { Process.Start(new ProcessStartInfo("whatsapp:") { UseShellExecute = true }); }
                        catch { OpenUrl("https://web.whatsapp.com/"); }
                        break;
                    case "url":
                        if (parts.Length > 1 && parts[1].StartsWith("https://")) OpenUrl(parts[1]);
                        break;
                }
            }
            catch (Exception ex)
            {
                Reply("error|" + ex.Message.Replace("|", " "));
            }
        }

        async Task<string> Fetch(string file)
        {
            if (!SafeFile.IsMatch(file)) throw new ArgumentException("اسم ملف غير صالح");
            var p = Path.Combine(Cache, file);
            if (!File.Exists(p) || new FileInfo(p).Length == 0)
            {
                var bytes = await Http.GetByteArrayAsync(SITE + file);
                File.WriteAllBytes(p, bytes);
            }
            return p;
        }

        static string CleanName(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, ' ');
            s = s.Trim();
            return s.Length == 0 ? "حزمة" : s;
        }

        void Reply(string s)
        {
            try { web.CoreWebView2.PostWebMessageAsString(s); } catch { }
        }

        static void OpenUrl(string u)
        {
            try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { }
        }
    }
}
