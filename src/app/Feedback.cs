// A report for the developer (Settings > Program): what the user writes, this computer (DirectX diagnostics, Windows, memory, screens),
// how the videos played (playback.log, the player's own records, dropped frames) and what each mode offers.
// It goes to the Worker in feedback\ (Cloudflare), which keeps it in a private GitHub repository; nothing needs an account.
// The name of the user and of the computer are replaced. When it cannot be sent, it is saved on the desktop.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace SimpleTube
{
    public partial class MainWindow
    {
        const string FeedbackUrl = "https://simpletube.rehn.workers.dev/report";
        static readonly string[] ModeNames = { "Unrestricted", "Young", "Kids", "Senior" };
        bool feedbackBusy;

        void InitFeedback()
        {
            Element<Button>("BtnFeedbackSend").Click += (s, e) => SendFeedback(false);
            Element<Button>("BtnFeedbackShow").Click += (s, e) => SendFeedback(true);
        }

        // show = only save the report and open it in Notepad
        void SendFeedback(bool show)
        {
            if (feedbackBusy) return;
            feedbackBusy = true;
            var status = Element<TextBlock>("TxtFeedbackStatus");
            string message = Element<TextBox>("FeedbackText").Text.Trim();
            status.Text = T("feedback-collecting");
            string modes = OfferedInModes();        // here: it changes the mode for a moment
            string mode = ModeNames[Math.Max(0, Math.Min(3, Settings.Current.kids))], language = Language.Code, version = Paths.Shown(Paths.MyVersion);
            ThreadPool.QueueUserWorkItem(x =>
            {
                string report = "", result; bool sent = false;
                try { report = Report(modes); } catch (Exception e) { report += "\n\nThe report failed: " + e; }
                if (show)
                {
                    string f = Path.Combine(Paths.TempDir, "report.txt");
                    try
                    {
                        Directory.CreateDirectory(Paths.TempDir);
                        File.WriteAllText(f, "Message:\n" + message + "\n\n" + report, Files.Utf8);
                        Process.Start("notepad.exe", "\"" + f + "\"");
                        result = "";
                    }
                    catch (Exception e) { result = e.Message; }
                }
                else
                {
                    var body = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, string> {
                        { "app", "SimpleTube" }, { "version", version }, { "language", language }, { "mode", mode }, { "message", message }, { "report", report } });
                    try
                    {
                        Dictionary<string, object> a = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Post(body));
                        result = Language.T("feedback-sent", a.ContainsKey("number") ? Convert.ToString(a["number"]) : "?");
                        Files.Log("feedback.log", "Sent, number " + (a.ContainsKey("number") ? a["number"] : "?")); sent = true;
                    }
                    catch (Exception e)
                    {
                        Files.Error("feedback: " + e.Message);
                        string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SimpleTube-report-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt");
                        try { File.WriteAllText(f, "Message:\n" + message + "\n\n" + report, Files.Utf8); } catch { }
                        result = Language.T("feedback-failed", f);
                    }
                }
                Win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    feedbackBusy = false; status.Text = result;
                    if (sent) Element<TextBox>("FeedbackText").Text = "";
                }));
            });
        }

        static string Post(string json)
        {
#if TEST
            return TestNet.Post(Environment.GetEnvironmentVariable("SIMPLETUBE_FEEDBACK_URL") ?? FeedbackUrl, json);
#else
            var q = (HttpWebRequest)WebRequest.Create(FeedbackUrl);
            q.Method = "POST"; q.ContentType = "application/json"; q.Timeout = q.ReadWriteTimeout = 60000; q.UserAgent = "SimpleTube";
            var b = Files.Utf8.GetBytes(json);
            using (var s = q.GetRequestStream()) s.Write(b, 0, b.Length);
            using (var o = q.GetResponse()) using (var r = new StreamReader(o.GetResponseStream(), Files.Utf8)) return r.ReadToEnd();
#endif
        }

        // What each mode offers first (as on the page New), from its catalog in this language.
        // The mode is changed for a moment; while the catalog is being refreshed (another thread reads the mode) only the chosen one.
        string OfferedInModes()
        {
            var sb = new StringBuilder();
            int kept = Settings.Current.kids;
            try
            {
                foreach (int m in refresh == null ? new[] { 0, 1, 2, 3 } : new[] { kept })
                {
                    Settings.Current.kids = m;
                    var k = Database.ReadCatalog(Settings.CatalogFile);
                    sb.AppendLine("== " + ModeNames[m] + (m == kept ? " (chosen)" : "") + ": " + k.Count + " videos in the catalog");
                    if (k.Count == 0) continue;
                    sb.AppendLine("   audience: " + string.Join(", ", k.Values.GroupBy(v => string.IsNullOrEmpty(v.audience) ? "?" : v.audience).Select(g => g.Key + " " + g.Count())));
                    sb.AppendLine("   source: " + string.Join(", ", k.Values.GroupBy(v => v.source ?? "?").Select(g => g.Key + " " + g.Count())));
                    var offered = Picker.Order(k, history, new List<string>()).Select(id => k[id])
                        .Where(v => !history.ContainsKey(v.id) && hidden.Allows(v.id, v.channelId) && Audience.Suitable(v.audience, v.title, v.channel, v.channelId, v.duration)).ToList();
                    sb.AppendLine("   offered: " + offered.Count + ", the first 60:");
                    foreach (var v in offered.Take(60))
                        sb.AppendLine(string.Format("   {0} {1,-7} {2,-8} {3,4} min | {4} | {5}", v.id, v.audience ?? "?", v.source ?? "?", v.duration / 60, v.channel, v.title));
                }
            }
            catch (Exception e) { sb.AppendLine("failed: " + e.Message); }
            finally { Settings.Current.kids = kept; }
            return sb.ToString();
        }

        // Collected on a background thread (DirectX diagnostics take up to a minute)
        static string Report(string modes)
        {
            var sb = new StringBuilder();
            sb.AppendLine("SimpleTube " + Paths.Shown(Paths.MyVersion) + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            sb.AppendLine("Windows: " + WindowsName() + (Environment.Is64BitOperatingSystem ? ", 64-bit" : ", 32-bit") + ", language " + CultureInfo.CurrentUICulture.Name);
            sb.AppendLine("Processor: " + Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "?") + ", " + Environment.ProcessorCount + " logical cores, " + Hardware.Current.PhysicalCores + " physical, " + Hardware.Current.Mhz + " MHz");
            sb.AppendLine("Memory: " + MemoryText());
            try { sb.AppendLine("Screens: " + string.Join(", ", Hardware.Screens().Select(x => x.Key + " " + x.Value))); } catch { }
            var h = Hardware.Current;
            sb.AppendLine("Graphics: " + h + (h.Driver == "" ? "" : ", " + h.Driver) + "; chosen " + h.Codec + " " + h.Resolution + "p " + h.Fps + " fps, hwdec " + Settings.Current.Hwdec()
                + (h.Tested ? "; test result " + Settings.Current.benchResolution + "p " + Settings.Current.benchFps + " fps " + Settings.Current.benchCodec + " decoded by the " + Settings.Current.benchDecoding : "; no valid test result"));
            // the test of this computer (Benchmark.cs): when, from where (installer, settings, new card), each step is in hardware.log below
            sb.AppendLine("Test of this computer: " + (Settings.Current.benchDate == "" ? "never" : Settings.Current.benchDate + " from the " + Settings.Current.benchFrom));
            sb.AppendLine("Programs: mpv " + Paths.Versions("mpv").FirstOrDefault() + ", yt-dlp " + Paths.Versions("yt-dlp").FirstOrDefault() + ", deno " + Paths.Versions("deno").FirstOrDefault());
            // only whether there is a sign-in, never the account or its cookies
            sb.AppendLine("YouTube sign-in: " + (SignIn.SignedIn ? "yes" : "no") + ", WebView2 " + (SignIn.RuntimeInstalled ? "installed" : "missing"));
            sb.AppendLine();
            Section(sb, "settings.json", Read("settings.json", 50));
            Section(sb, "playback.log (each video: how long, how it ended, dropped frames; the player's end code)", Read("playback.log", 300));
            Section(sb, "errors.log", Read("errors.log", 150));
            Section(sb, "hardware.log", Read("hardware.log", 100));
            Section(sb, "mpv.log (the last playback)", MpvExtract("mpv.log"));
            Section(sb, "mpv-previous.log (the playback before)", MpvExtract("mpv-previous.log"));
            Section(sb, "updates.log", Read("updates.log", 40));
            Section(sb, "refresh.log", Read("refresh.log", 150));
            Section(sb, "What the modes offer", modes);
            Section(sb, "DirectX diagnostics (dxdiag /t)", DxDiag());
            return Anonymous(sb.ToString());
        }

        static void Section(StringBuilder sb, string title, string text)
        {
            sb.AppendLine("========== " + title + " ==========");
            sb.AppendLine(string.IsNullOrEmpty(text) ? "(nothing)" : text.TrimEnd());
            sb.AppendLine();
        }

        // the last lines of a file in data\
        static string Read(string name, int lines)
        {
            try
            {
                string f = Paths.InData(name);
                if (!File.Exists(f)) return "";
                var a = File.ReadAllLines(f, Files.Utf8);
                return string.Join("\n", a.Skip(Math.Max(0, a.Length - lines)));
            }
            catch (Exception e) { return "cannot be read: " + e.Message; }
        }

        // the player's record: the start (versions, graphics, chosen format), every warning and error, the end.
        // No debug lines ([d]: shaders, texture formats) and no long lines (yt-dlp's whole answer about the video has hundreds of kilobytes).
        static string MpvExtract(string name)
        {
            try
            {
                string f = Paths.InData(name);
                if (!File.Exists(f)) return "";
                string[] a;
                using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(s, Files.Utf8)) a = r.ReadToEnd().Split('\n');
                var keep = new SortedSet<int>();
                for (int i = 0; i < a.Length; i++)
                {
                    string l = a[i].ToLowerInvariant();
                    if (l.Contains("][d][") && !l.Contains("hwdec")) continue;
                    if (i < 150 || i >= a.Length - 100 || l.Contains("error") || l.Contains("fail") || l.Contains("warn") || l.Contains("crash") || l.Contains("[vo/gpu") || l.Contains("hwdec") || l.Contains("hardware decoding") || l.Contains("software decoding")) keep.Add(i);
                }
                var sb = new StringBuilder(); int last = -1;
                foreach (int i in keep.Take(1500))
                {
                    if (i != last + 1) sb.AppendLine("…");
                    string line = a[i].TrimEnd('\r');
                    sb.AppendLine(line.Length > 300 ? line.Substring(0, 300) + " … (" + line.Length + " characters)" : line);
                    last = i;
                }
                return sb.ToString();
            }
            catch (Exception e) { return "cannot be read: " + e.Message; }
        }

        static string DxDiag()
        {
            string f = Path.Combine(Path.GetTempPath(), "simpletube-dxdiag.txt");
            try
            {
                if (File.Exists(f)) File.Delete(f);
                var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "dxdiag.exe"), "/t \"" + f + "\"")
                    { UseShellExecute = false, CreateNoWindow = true });
                var sw = Stopwatch.StartNew();
                // dxdiag may hand the work to another process: wait for the file
                p.WaitForExit(90000);
                while (!File.Exists(f) && sw.Elapsed.TotalSeconds < 90) Thread.Sleep(500);
                Thread.Sleep(1000);
                if (!File.Exists(f)) return "dxdiag did not finish in time";
                // only Windows, processor and memory (System Information) and the graphics (Display Devices): sound, USB, PCI and filters are long and not needed.
                // dxdiag writes in the code page of Windows. No names or numbers that tell who the computer is.
                var lines = File.ReadAllLines(f, Encoding.Default); var keep = new List<string>(); bool wanted = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i + 2 < lines.Length && lines[i].StartsWith("---") && lines[i + 2].StartsWith("---")) wanted = lines[i + 1].Trim() == "System Information" || lines[i + 1].Trim() == "Display Devices";
                    string t = lines[i].TrimStart();
                    if (wanted && !t.StartsWith("Machine name", StringComparison.OrdinalIgnoreCase) && !t.StartsWith("Machine Id", StringComparison.OrdinalIgnoreCase)) keep.Add(lines[i]);
                }
                return string.Join("\n", keep);
            }
            catch (Exception e) { return "dxdiag failed: " + e.Message; }
            finally { try { File.Delete(f); } catch { } }
        }

        static string Anonymous(string t)
        {
            foreach (var n in new[] { Environment.UserName, Environment.MachineName }.Where(n => !string.IsNullOrEmpty(n) && n.Length > 2).Distinct())
                t = System.Text.RegularExpressions.Regex.Replace(t, System.Text.RegularExpressions.Regex.Escape(n), n == Environment.UserName ? "<user>" : "<computer>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return t;
        }

        static string WindowsName()
        {
            const string k = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            object build = Registry.GetValue(k, "CurrentBuild", "?");
            int b; int.TryParse(Convert.ToString(build), out b);
            string name = Convert.ToString(Registry.GetValue(k, "ProductName", "Windows"));
            if (b >= 22000) name = name.Replace("Windows 10", "Windows 11");       // Windows 11 still calls itself 10 there
            return name + " " + Registry.GetValue(k, "DisplayVersion", "") + " (build " + build + "." + Registry.GetValue(k, "UBR", "") + ")";
        }

        [StructLayout(LayoutKind.Sequential)]
        class MemoryStatus { public uint dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatus)); public uint dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus m);
        static string MemoryText()
        {
            var m = new MemoryStatus();
            if (!GlobalMemoryStatusEx(m)) return "?";
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB, {1:0.0} GB free", m.ullTotalPhys / 1073741824.0, m.ullAvailPhys / 1073741824.0);
        }
    }
}
