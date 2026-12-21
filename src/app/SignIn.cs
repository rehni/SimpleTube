// The YouTube sign-in, for the videos YouTube gives only to a signed-in user: when it asks the computer to confirm it is not
// a robot, or for a video for adults (only in Unrestricted and Senior). The user signs in to Google in a small window of
// Microsoft Edge WebView2 (part of Windows; the installer adds it when missing), its YouTube cookies are kept in
// data\youtube-signin.txt (the cookie file format of yt-dlp). player.lua tries such a video once more with them
// (yt-dlp --cookies); other videos never use them. Signing out deletes the file and the data of the window.
// When the clicked video needs it and there is no sign-in, the player closes and the window explains it and offers the sign-in
// (AskSignIn in MainWindow.cs). The page YouTube account shows the name of the account (data\youtube-account.txt).
// The libraries are in lib\webview2 (Microsoft.Web.WebView2 from NuGet).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace SimpleTube
{
    public static class SignIn
    {
        const string SignInPage = "https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fwww.youtube.com%2F";
        // the small installer of the WebView2 runtime from Microsoft; without administrator rights it installs for the current user
        public const string RuntimeInstaller = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
        public static string CookiesFile { get { return Paths.InData("youtube-signin.txt"); } }
        internal static string WindowData { get { return Path.Combine(Paths.Data, "cache", "webview"); } }

        public static bool SignedIn
        {
            get { try { return File.Exists(CookiesFile) && File.ReadAllText(CookiesFile).Contains("\tLOGIN_INFO\t"); } catch { return false; } }
        }

        // the WebView2 runtime: its version in the registry of the computer or of the user (Microsoft's documented way to find it)
        public static bool RuntimeInstalled
        {
            get
            {
                const string key = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
                foreach (var k in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\" + key, @"HKEY_LOCAL_MACHINE\SOFTWARE\" + key, @"HKEY_CURRENT_USER\Software\" + key })
                {
                    var v = Registry.GetValue(k, "pv", null) as string;
                    if (!string.IsNullOrEmpty(v) && v != "0.0.0.0") return true;
                }
                return false;
            }
        }

        // After an installation or an update without WebView2 (Windows 10 without Edge): installed in the background a few minutes
        // after the start, at most once a day, so the sign-in window is ready when YouTube asks for it
        public static void InstallRuntimeLater()
        {
            if (RuntimeInstalled) return;
            string mark = Path.Combine(Paths.UpdatesDir, "webview2-tried.txt");
            try { if (File.Exists(mark) && DateTime.Now - File.GetLastWriteTime(mark) < TimeSpan.FromDays(1)) return; } catch { }
            new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(TimeSpan.FromMinutes(3));
                if (RuntimeInstalled) return;
                try { Directory.CreateDirectory(Paths.UpdatesDir); File.WriteAllText(mark, DateTime.Now.ToString("o")); } catch { }
                Files.Log("hardware.log", "WebView2 is missing, installing it");
                InstallRuntime();
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.Lowest, Name = "webview2" }.Start();
        }

        // Downloads Microsoft's installer and runs it hidden; true when the runtime is there afterwards
        public static bool InstallRuntime()
        {
            string f = Path.Combine(Path.GetTempPath(), "MicrosoftEdgeWebview2Setup.exe");
            try
            {
#if TEST
                TestNet.Download(RuntimeInstaller, f);
#else
                using (var wc = new WebClient()) wc.DownloadFile(RuntimeInstaller, f);
#endif
                using (var p = Process.Start(new ProcessStartInfo(f, "/silent /install") { UseShellExecute = false, CreateNoWindow = true }))
                    if (!p.WaitForExit(15 * 60 * 1000)) Files.Error("WebView2 installation did not end in 15 minutes");
                Files.Log("hardware.log", "WebView2 installed: " + RuntimeInstalled);
            }
            catch (Exception e) { Files.Error("installing WebView2: " + e.Message); }
            finally { try { File.Delete(f); } catch { } }
            return RuntimeInstalled;
        }

        // The name of the account, its handle and when it was signed in on this computer (lines of data\youtube-account.txt)
        static string AccountFile { get { return Paths.InData("youtube-account.txt"); } }
        public static string[] Account()
        {
            try { if (File.Exists(AccountFile)) return File.ReadAllLines(AccountFile); } catch { }
            return new string[0];
        }

        // The window of Google: to sign in (address null; closes once YouTube has the sign-in) or the settings of the account.
        // Each time it is on a page, the cookies of YouTube are saved again, so the file never keeps older ones than the window.
        // done(true) when a sign-in is saved.
        public static void Show(Window owner, string title, string address, Action<bool> done)
        {
            bool signingIn = address == null;
            var w = new Window { Title = title, Width = 520, Height = 720, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            var web = new WebView2();
            w.Content = web;
            bool saved = false, named = false;
            w.Loaded += async (s, e) =>
            {
                try
                {
                    var env = await CoreWebView2Environment.CreateAsync(null, WindowData);
                    await web.EnsureCoreWebView2Async(env);
                    var name = new TaskCompletionSource<string>();
                    web.CoreWebView2.WebMessageReceived += (a, b) => { try { name.TrySetResult(b.TryGetWebMessageAsString()); } catch { name.TrySetResult(""); } };
                    web.CoreWebView2.NavigationCompleted += async (a, b) =>
                    {
                        try
                        {
                            if (!await SaveCookies(web.CoreWebView2)) return;
                            saved = true;
                            Uri u;
                            if (named || !Uri.TryCreate(web.CoreWebView2.Source, UriKind.Absolute, out u) || u.Host != "www.youtube.com") return;
                            named = true;
                            // the name of the account, from the same answer YouTube gives its own account menu
                            await web.CoreWebView2.ExecuteScriptAsync(NameScript);
                            await Task.WhenAny(name.Task, Task.Delay(8000));
                            SaveAccount(name.Task.IsCompleted ? name.Task.Result : "");
                            if (signingIn) w.Close();
                        }
                        catch (Exception x) { Files.Error("sign-in window: " + x.Message); }
                    };
                    web.CoreWebView2.Navigate(address ?? SignInPage);
                }
                catch (Exception x) { Files.Error("sign-in window: " + x.Message); w.Close(); }
            };
            w.Closed += (s, e) => { web.Dispose(); done(saved); };
            w.Show();
        }

        // the YouTube cookies of the window in the cookie file format of yt-dlp, only when they hold a sign-in
        static async Task<bool> SaveCookies(CoreWebView2 core)
        {
            var cookies = await core.CookieManager.GetCookiesAsync("https://www.youtube.com");
            if (!cookies.Any(c => c.Name == "LOGIN_INFO")) return false;
            var sb = new StringBuilder("# Netscape HTTP Cookie File\n");
            foreach (var c in cookies)
            {
                long exp = c.IsSession ? 0 : (long)(c.Expires.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalSeconds;
                sb.Append(string.Join("\t", c.Domain, c.Domain.StartsWith(".") ? "TRUE" : "FALSE", c.Path, c.IsSecure ? "TRUE" : "FALSE", exp, c.Name, c.Value)).Append('\n');
            }
            bool first = !SignedIn;
            File.WriteAllText(CookiesFile, sb.ToString());
            if (first) Files.Log("hardware.log", "Signed in to YouTube");
            return true;
        }

        static void SaveAccount(string answer)
        {
            var old = Account();
            string name = Text(answer, "accountName"), handle = Text(answer, "channelHandle");
            if (name == "" && old.Length > 0) name = old[0];
            if (handle == "" && old.Length > 1) handle = old[1];
            string since = old.Length > 2 && old[2] != "" ? old[2] : DateTime.Now.ToString("o");
            try { File.WriteAllLines(AccountFile, new[] { name, handle, since }); } catch (Exception e) { Files.Error("saving the account name: " + e.Message); }
        }
        static string Text(string json, string key)
        {
            var m = System.Text.RegularExpressions.Regex.Match(json ?? "", "\"" + key + "\":\\{\"simpleText\":\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            try { return System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value); } catch { return m.Groups[1].Value; }
        }
        // signed like the page itself signs such a request (SAPISIDHASH); the answer comes back as a web message
        const string NameScript = @"(async () => {
  try {
    const sid = (document.cookie.match(/(?:^|; )SAPISID=([^;]+)/) || [])[1], t = Math.floor(Date.now() / 1000), o = 'https://www.youtube.com';
    const d = new Uint8Array(await crypto.subtle.digest('SHA-1', new TextEncoder().encode(t + ' ' + sid + ' ' + o)));
    const h = Array.from(d, b => b.toString(16).padStart(2, '0')).join('');
    const r = await fetch('/youtubei/v1/account/account_menu?prettyPrint=false', { method: 'POST', credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'Authorization': 'SAPISIDHASH ' + t + '_' + h, 'X-Origin': o, 'X-Goog-AuthUser': '0' },
      body: JSON.stringify({ context: ytcfg.get('INNERTUBE_CONTEXT') }) });
    chrome.webview.postMessage(await r.text());
  } catch (e) { chrome.webview.postMessage(''); }
})();";

        public static void SignOut()
        {
            try { File.Delete(CookiesFile); File.Delete(AccountFile); } catch (Exception e) { Files.Error("signing out: " + e.Message); }
            try { if (Directory.Exists(WindowData)) Directory.Delete(WindowData, true); } catch { }      // the window keeps its own sign-in
            Files.Log("hardware.log", "Signed out of YouTube");
        }
    }
}
