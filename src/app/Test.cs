// Only in the test build (build.ps1 -Test): goes through the application off the screen and writes the results to data\test.txt.
#if TEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SimpleTube
{
    public partial class MainWindow
    {
        static void L(string t) { File.AppendAllText(Paths.InData("test.txt"), DateTime.Now.ToString("HH:mm:ss ") + t + "\r\n", Files.Utf8); }
        static void Check(string co, bool ok, string detail) { L((ok ? "OK    " : "ERROR ") + co + ": " + detail); }

        // Started with --tray --autostart: how the window shows itself (also when hidden, so without ContentRendered)
        public void TestAutostart()
        {
            if (Environment.GetEnvironmentVariable("SIMPLETUBE_TEST") != "autostart") return;
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                string state = Win.IsVisible ? Win.WindowState.ToString() : trayIcon != null ? "tray" : "hidden";
                string expected = Settings.Current.startup == "maximized" ? "Normal" : Settings.Current.startup == "minimized" ? "Minimized" : "tray";      // the test window is never maximized
                Check("autostart " + Settings.Current.startup, state == expected, state);
                Exit();
            };
            t.Start();
        }
        public void Test()
        {
            Win.WindowState = WindowState.Normal; Win.WindowStartupLocation = WindowStartupLocation.Manual;
            Win.Left = -4000; Win.Top = 0; Win.Width = 1366; Win.Height = 768; Win.ShowActivated = false; Win.ShowInTaskbar = false;
            string co = Environment.GetEnvironmentVariable("SIMPLETUBE_TEST") ?? "";
            if (Environment.GetEnvironmentVariable("SIMPLETUBE_FAIL") == Paths.MyVersion) { File.WriteAllText(Paths.InData("volume.txt"), "spoiled"); throw new Exception("intentional error"); }
            Win.ContentRendered += async (s, e) =>
            {
                File.WriteAllText(Paths.InData("window.txt"), DateTime.Now.Ticks + " " + MemoryMb());
                L("version " + Paths.MyVersion + ", window " + (int)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds + " ms after start");
                try
                {
                    if (co == "update") { await Task.Delay(300); Show("settingsPage"); L(txtVersion.Text.Replace("\n", " ")); }
                    else if (co == "empty") await TestEmpty();
                    else if (co == "updatecheck")
                    {
                        // the button at the end of the settings: the launcher checks at once and the answer appears next to it
                        Show("settingsPage"); ShowSettingsTab("Program"); await Task.Delay(500);
                        Element<Button>("BtnCheckUpdates").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var t = Element<TextBlock>("TxtUpdateCheck"); var sw = Stopwatch.StartNew();
                        while (checkTimer.IsEnabled && sw.Elapsed.TotalSeconds < 90) await Task.Delay(200);
                        Check("manual update check", t.Text != T("update-failed") && t.Text != T("update-checking"), t.Text + " after " + (int)sw.Elapsed.TotalSeconds + " s");
                        settingsPage.ScrollToEnd(); Screenshot("window-update-check");
                        // a downloaded newer version: its number in the settings, the status line and the countdown
                        string fake = Path.Combine(Paths.DirOf("app"), "9.9.0"), newest = Path.Combine(Paths.UpdatesDir, "newest-version.txt");
                        string before = File.Exists(newest) ? File.ReadAllText(newest) : null;
                        Directory.CreateDirectory(fake); File.WriteAllText(Path.Combine(fake, "component.json"), "{}"); File.WriteAllText(newest, "9.9.0");
                        try
                        {
                            ShowSettings(); Win.UpdateLayout();
                            Check("new version in the settings", txtVersion.Text.Contains("9.9.0"), txtVersion.Text.Replace("\n", " | "));
                            Check("new version in the status and the countdown", ReadyText().Contains("9.9") && RestartText().Contains("9.9") && !RestartText().Contains("{"), ReadyText() + " | " + RestartText());
                            var w = CreateDialog(RestartText(), RestartButton(30), T("update-later")); w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -4000; w.Top = 0;
                            w.Show(); w.UpdateLayout(); await Task.Delay(300); Screenshot(w, (int)w.ActualWidth, (int)w.ActualHeight, "window-update-countdown-version"); w.Close();
                        }
                        finally { Directory.Delete(fake, true); if (before != null) File.WriteAllText(newest, before); else File.Delete(newest); }
                    }
                    else if (co == "restart")
                    {
                        // a downloaded update with the window open: the countdown, then the restart with the window
                        L("restart for the update, code " + Environment.GetEnvironmentVariable("SIMPLETUBE_RESTART"));
                        File.WriteAllText(Path.Combine(Paths.UpdatesDir, "status.txt"), "ready"); ShowUpdateStatus();
                    }
                    else if (co == "restartmin")
                    {
                        // a downloaded update with the window minimized: no question, a quiet restart after a minute, back minimized
                        L("window " + Win.WindowState + ", launcher text " + File.Exists(ShowAfterRestart));
                        Win.WindowState = WindowState.Minimized;
                        for (int i = 0; i < 90; i++) { File.WriteAllText(Path.Combine(Paths.UpdatesDir, "status.txt"), "ready"); ShowUpdateStatus(); await Task.Delay(1000); }
                    }
                    else if (co == "firststart")
                    {
                        // a mode chosen by the installer: the very first start shows Settings > Limits, once
                        await Task.Delay(1500); Win.UpdateLayout();
                        Check("first start shows the limits", page == "settingsPage" && Element<FrameworkElement>("TabLimits").IsVisible && Settings.Current.limitsShown, "page " + page + ", kids " + Settings.Current.kids);
                        Screenshot("window-first-start");
                    }
                    else if (co == "stalestatus")
                    {
                        // "ready" written before the start (tools\test-mode.ps1) is the update in use now: no question, no text
                        await Task.Delay(4000);
                        Check("old update status ignored", Win.OwnedWindows.Count == 0 && updateText == "", "status " + (File.Exists(Path.Combine(Paths.UpdatesDir, "status.txt")) ? "still there" : "deleted"));
                        updateAsked = true;     // only the text, no countdown
                        File.WriteAllText(Path.Combine(Paths.UpdatesDir, "status.txt"), "ready"); ShowUpdateStatus();
                        Check("new update status shown", updateText == ReadyText(), updateText);
                        File.Delete(Path.Combine(Paths.UpdatesDir, "status.txt")); ShowUpdateStatus();
                    }
                    else if (co == "settingslook")
                    {
                        // the settings with the gray shapes of the size, dark and light
                        Show("settingsPage"); ShowSettingsTab("Look"); await Task.Delay(500);
                        foreach (var t in new[] { "dark", "light" }) { Settings.Current.theme = t; Theme.Apply(); Win.UpdateLayout(); await Task.Delay(300); Screenshot("window-settings-" + t); }
                        // every accent color in both themes, scrolled to the circles
                        string accent = Settings.Current.accent;
                        foreach (var t in new[] { "dark", "light" })
                            foreach (var a in Theme.Accents)
                            {
                                Settings.Current.theme = t; Settings.Current.accent = a[0]; Theme.Apply(); ShowAccents();
                                Element<FrameworkElement>("OptAccent").BringIntoView(); Win.UpdateLayout(); await Task.Delay(300); Screenshot("window-accent-" + t + "-" + a[0]);
                            }
                        Settings.Current.accent = accent; settingsPage.ScrollToTop();
                        // the other tabs, dark
                        Settings.Current.theme = "dark"; Theme.Apply();
                        foreach (var tab in new[] { "Limits", "Playback", "Program" }) { ShowSettingsTab(tab); Win.UpdateLayout(); await Task.Delay(300); Screenshot("window-tab-" + tab.ToLower()); }
                        ShowSettingsTab("Playback"); settingsPage.ScrollToEnd(); Win.UpdateLayout(); await Task.Delay(300); Screenshot("window-tab-playback-end"); settingsPage.ScrollToTop();
                        // the page YouTube account: not signed in, then signed in (made-up files of the test data), and the question after the player
                        Element<RadioButton>("MenuAccount").IsChecked = true; Show("account"); Win.UpdateLayout(); await Task.Delay(300); Screenshot("window-account");
                        Check("account page not signed in", Element<TextBlock>("TxtAccount").Text == T("account-not-signed") && !Element<FrameworkElement>("BtnAccountManage").IsVisible, Element<TextBlock>("TxtAccount").Text);
                        File.WriteAllText(SignIn.CookiesFile, "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\ttest\n");
                        File.WriteAllLines(Paths.InData("youtube-account.txt"), new[] { "Test User", "@testuser", "2026-12-01T10:00:00" });
                        ShowAccount(); Win.UpdateLayout(); await Task.Delay(300); Screenshot("window-account-signed");
                        Check("account page signed in", Element<TextBlock>("TxtAccount").Text == Language.T("account-signed-as", "Test User") && Element<FrameworkElement>("BtnAccountManage").IsVisible, Element<TextBlock>("TxtAccount").Text);
                        File.Delete(SignIn.CookiesFile); File.Delete(Paths.InData("youtube-account.txt"));
                        var ask = CreateDialog(T("account-ask-bot"), T("account-open"), T("not-now")); ask.ShowActivated = false; ask.WindowStartupLocation = WindowStartupLocation.Manual; ask.Left = -4000; ask.Top = 0;
                        ask.Show(); ask.UpdateLayout(); Screenshot(ask, (int)ask.ActualWidth, (int)ask.ActualHeight, "window-account-ask"); ask.Close();
                        Element<RadioButton>("MenuSettings").IsChecked = true; Show("settingsPage");
                        ShowSettingsTab("Look");
                        // the menu with the most and with five pictures in a row, light
                        Settings.Current.theme = "light"; Theme.Apply();
                        foreach (int n in new[] { (int)-sizeSlider.Minimum, 5 })
                        {
                            sizeSlider.Value = -n; Element<RadioButton>("MenuNew").IsChecked = true; Show("new"); Win.UpdateLayout(); await Task.Delay(500);
                            Screenshot("window-menu-" + n); L(n + " in a row: menu " + (int)sideMenu.ActualWidth + " units, " + (int)(sideMenu.ActualWidth * frameScale.ScaleX) + " px");
                        }
                        Settings.Current.theme = "auto"; Theme.Apply();
                    }
                    else if (co == "header")
                    {
                        // the minimize button and the text about a downloaded update
                        File.WriteAllText(Path.Combine(Paths.UpdatesDir, "status.txt"), "downloading"); ShowUpdateStatus(); Screenshot("window-update-downloading");
                        File.WriteAllText(Path.Combine(Paths.UpdatesDir, "status.txt"), "ready"); ShowUpdateStatus(); Screenshot("window-update-ready");
                        File.Delete(Path.Combine(Paths.UpdatesDir, "status.txt"));
                        var b = Element<Button>("BtnMinimize"); b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(300);
                        Check("minimize button", b.IsVisible && Win.WindowState == WindowState.Minimized, Win.WindowState.ToString());
                    }
                    else if (co == "icon")
                    {
                        while (tiles.Count == 0) await Task.Delay(100);
                        Play(tiles[0]); var sw = Stopwatch.StartNew(); while (mpv != null && !playerIconSet && sw.Elapsed.TotalSeconds < 40) await Task.Delay(100);
                        IntPtr small = IntPtr.Zero, big = IntPtr.Zero; await Task.Delay(1000);
                        if (mpv != null) { mpv.Refresh(); SendMessageTimeout(mpv.MainWindowHandle, GetIcon, (IntPtr)0, IntPtr.Zero, 2, 2000, out small); SendMessageTimeout(mpv.MainWindowHandle, GetIcon, (IntPtr)1, IntPtr.Zero, 2, 2000, out big); L("title: " + mpv.MainWindowTitle); }
                        while (mpv != null && !File.Exists(PlaybackLog) && sw.Elapsed.TotalSeconds < 60) await Task.Delay(100);
                        Check("icon of the player", playerIconSet && small == smallIcon.Handle && big == bigIcon.Handle, ""); Check("playback started", File.Exists(PlaybackLog), "");
                        if (mpv != null) { mpv.Kill(); await Task.Delay(1500); }
                    }
                    else if (co == "early")
                    {
                        // closing long before the end of the refresh; the next start must have what was found
                        int atStart = videos.Count, shapes = skeletons.Count; var sw = Stopwatch.StartNew(); Screenshot("window-skeleton");
                        while (videos.Count < 40 && sw.Elapsed.TotalSeconds < 60) await Task.Delay(100);
                        await Task.Delay(500); Win.UpdateLayout();
                        L("at start " + atStart + " videos and " + shapes + " gray shapes, refresh " + (refresh != null ? "running" : "not running") + "; closing after " + (int)sw.Elapsed.TotalSeconds + " s with " + videos.Count + " videos and " + skeletons.Count + " shapes");
                    }
                    else if (co == "tray")
                    {
                        Win.ShowInTaskbar = false; await Task.Delay(500);
                        Check("window opened from the tray", Win.IsVisible && trayIcon != null, "");
                        Show("settingsPage"); ShowSettingsTab("Program"); await Task.Delay(300); Check("switch in settings", Element<FrameworkElement>("AutostartPanel").IsVisible && Autostart.Enabled, "");
                        Win.Close(); await Task.Delay(500); Check("closing only hides", !Win.IsVisible && trayIcon != null, "");
                        Exit(); return;
                    }
                    else if (co == "stutter")
                    {
                        // a playback with a quarter of the frames dropped lowers the automatic values one step, a smooth one does not
                        var h = Hardware.Current; string start = h.Codec + " " + h.Resolution + "p " + h.Fps;
                        Action<int> play = dropped => File.WriteAllText(PlaybackLog, "START\ttest1\nFRAMES\ttest1\t" + dropped + "\t" + (h.Fps > 30 ? "60.00" : "30.00") + "\t" + h.Resolution + "\tdxva2-copy\nEND\ttest1\t100\t100\t500\t100\tquit\n");
                        play(30); ImportPlayback(); Check("smooth video changes nothing", Settings.Current.autoMaxResolution == 0 && Settings.Current.autoMaxFps == 0 && notice == "", start);
                        for (int i = 1; i <= 3; i++)
                        {
                            play(h.Fps > 30 ? 1500 : 750); ImportPlayback();
                            L("stutter " + i + ": " + h.Codec + " " + h.Resolution + "p " + h.Fps + ", limits " + Settings.Current.autoMaxResolution + "p " + Settings.Current.autoMaxFps + "; " + txtStatus.Text);
                        }
                        Check("stutter lowers", h.Resolution < 1440 || h.Fps == 30, "");
                        Element<RadioButton>("MenuSettings").IsChecked = true; Show("settingsPage"); ShowSettingsTab("Playback"); Win.UpdateLayout(); settingsPage.ScrollToEnd(); Screenshot("window-stutter");
                        Element<Button>("BtnRecommended").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        string recommended = Element<TextBlock>("TxtRecommended").Text;
                        Check("recommended names the decoding", recommended.Contains("Direct3D 11") || recommended.Contains("DXVA2") || recommended.Contains(T("cpu")), recommended);
                        string log = File.ReadAllText(Paths.InData("playback.log"));
                        Check("playback log names the decoder", log.Contains("decoder dxva2-copy"), log.Length > 300 ? log.Substring(log.Length - 300) : log);
                        // DXVA2 played with copying the frames back: the button says so
                        ShowOptions(); var dx = Element<WrapPanel>("OptDecoding").Children.Cast<RadioButton>().Select(b => b.Content as string).ToList();
                        Check("DXVA2 copy named", dx.Contains("DXVA2 copy") && Settings.Current.dxva2Seen == "dxva2-copy", string.Join(" | ", dx));
                        Check("recommended removes the limits", Settings.Current.autoMaxResolution == 0 && Settings.Current.autoMaxFps == 0 && h.Codec + " " + h.Resolution + "p " + h.Fps == start, h.Codec + " " + h.Resolution + "p " + h.Fps);
                        history.Remove("test1"); Files.Write(Database.HistoryFile, history);
                        // the clicked video did not load (player.lua closes then): the user is told, a later one that failed says nothing
                        notice = ""; File.WriteAllText(PlaybackLog, "ERROR\thttps://www.youtube.com/watch?v=test1\tbot\nCLOSING\n"); ImportPlayback(); ShowStatus();
                        Check("clicked video not loaded is told why", notice == T("cannot-play") + ": " + T("why-bot") && txtStatus.Text == notice, txtStatus.Text);
                        Check("robot check offers the sign-in", askSignIn == "bot", askSignIn ?? "null");
                        askSignIn = null; File.WriteAllText(PlaybackLog, "ERROR\thttps://www.youtube.com/watch?v=test1\tprivate\nCLOSING\n"); ImportPlayback();
                        Check("private video does not offer the sign-in", askSignIn == null, askSignIn ?? "null");
                        // the robot check stops the queries in the background, a video played without the sign-in allows them again
                        Check("robot check pauses the refresh", YouTubePause.Active && !MayRefresh, ""); StartRefresh(); Check("no refresh in the pause", refresh == null, "");
                        play(30); File.WriteAllText(PlaybackLog, "SIGNIN\tall\tfirst\n" + File.ReadAllText(PlaybackLog)); ImportPlayback(); Check("a video with the sign-in keeps the pause", YouTubePause.Active, "");
                        play(30); ImportPlayback(); Check("a video without the sign-in ends the pause", !YouTubePause.Active && MayRefresh, "");
                        play(30); File.AppendAllText(PlaybackLog, "ERROR\thttps://www.youtube.com/watch?v=test2\tbot\n"); ImportPlayback();
                        Check("robot check later in the queue is told", notice.Contains(T("why-bot")) && YouTubePause.Active && askSignIn == null, notice); YouTubePause.Clear();
                        Check("robot check recognized", YouTubePause.Says("ERROR: Sign in to confirm you're not a bot.") && !YouTubePause.Says("ERROR: Private video"), "");
                        notice = ""; play(30); File.AppendAllText(PlaybackLog, "ERROR\thttps://www.youtube.com/watch?v=test2\n"); ImportPlayback();
                        Check("later video not loaded is not told", notice == "", notice);
                        // the queue for the screen of the next video: titles and pictures in the size the file says (large, small dimmed)
                        var some = Videos("new").Take(4).ToList();
                        string jpgTest = Path.Combine(Paths.Thumbnails, some[0].id + ".jpg");
                        if (!File.Exists(jpgTest))
                        {
                            var bmp = BitmapSource.Create(320, 180, 96, 96, PixelFormats.Bgr32, null, Enumerable.Repeat((byte)128, 320 * 180 * 4).ToArray(), 320 * 4);
                            var enc = new JpegBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); using (var f = File.Create(jpgTest)) enc.Save(f);
                        }
                        var rows = File.ReadAllLines(QueueForPlayer(some)).Select(x => x.Split('\t')).ToList();
                        bool sizes = rows.All(r => r.Length == 6 && (r[3] == "" || (new FileInfo(r[3]).Length == 4L * int.Parse(r[4]) * int.Parse(r[5])
                            && new FileInfo(r[3].Replace(".bgra", "-small.bgra")).Length == 4L * (int.Parse(r[4]) / 2) * (int.Parse(r[5]) / 2))));
                        Check("queue for the player", rows.Count == some.Count && rows[0][1] == some[0].title.Trim() && sizes,
                            rows.Count(r => r.Length > 3 && r[3] != "") + " of " + rows.Count + " with pictures, " + (rows.Count > 0 && rows[0].Length > 5 ? rows[0][4] + "x" + rows[0][5] : ""));
                        history.Remove("test1"); Files.Write(Database.HistoryFile, history);
                    }
                    else if (co == "autostart") await Task.Delay(10000);       // TestAutostart ends it
                    else if (co == "kidssearch") await TestKidsSearch();
                    else if (co == "search") await TestSearch();
                    else if (co == "allowchannel") await TestAllowChannel();
                    else if (co == "feedback") await TestFeedback();
                    else if (co == "signin")
                    {
                        // the sign-in window with a profile already signed in to Google (SIMPLETUBE_WEBVIEW_PROFILE): it goes on to YouTube by itself,
                        // saves the cookies and the name of the account and closes
                        string profile = Environment.GetEnvironmentVariable("SIMPLETUBE_WEBVIEW_PROFILE");
                        if (!string.IsNullOrEmpty(profile))
                            foreach (var f in Directory.GetFiles(profile, "*", SearchOption.AllDirectories))
                            {
                                string to = Path.Combine(SignIn.WindowData, f.Substring(profile.TrimEnd('\\').Length + 1));
                                Directory.CreateDirectory(Path.GetDirectoryName(to));
                                try { File.Copy(f, to, true); } catch { }
                            }
                        var done = new TaskCompletionSource<bool>();
                        SignIn.Show(Win, "test", null, x => done.TrySetResult(x));
                        await Task.WhenAny(done.Task, Task.Delay(90000));
                        Check("sign-in window saved the sign-in", done.Task.IsCompleted && done.Task.Result && SignIn.SignedIn, "");
                        var acc = SignIn.Account();
                        Check("account name found", acc.Length > 0 && acc[0] != "", acc.Length > 1 ? acc[1] : "");
                        Show("account"); Win.UpdateLayout(); await Task.Delay(300); Screenshot("window-account-real");
                    }
                    else if (co == "benchmark")
                    {
                        // the real test of this computer with YouTube (SIMPLETUBE_MPV can put the player into a small window that does not take the keyboard)
                        // the question on battery (this computer may run on mains), as a picture
                        var bat = CreateDialog(T("bench-battery"), T("bench-run"), T("not-now")); bat.ShowActivated = false; bat.WindowStartupLocation = WindowStartupLocation.Manual; bat.Left = -4000; bat.Top = 0;
                        bat.Show(); bat.UpdateLayout(); Screenshot(bat, (int)bat.ActualWidth, (int)bat.ActualHeight, "window-battery"); bat.Close();
                        var done = new TaskCompletionSource<string>(); Benchmark result = null;
                        benchmarkFinished = (b, text) => { result = b; done.TrySetResult(text); };
                        RunBenchmark(false, "test");
                        await Task.WhenAny(done.Task, Task.Delay(600000));
                        Check("test of the computer finished", done.Task.IsCompleted && result != null && result.Failure == null, result == null ? "no result" : result.Failure ?? "");
                        if (result != null) foreach (var st in result.Done) L("step " + st);
                        L("result: " + (done.Task.IsCompleted ? done.Task.Result.Replace("\n", " ") : "-"));
                        var v = Settings.Current; var h = Hardware.Current;
                        Check("test result saved", h.Tested && v.benchResolution > 0, v.benchResolution + "p " + v.benchFps + " fps " + v.benchCodec + " " + v.benchDecoding + "; " + h.Recommended + "; hwdec " + v.Hwdec());
                        // another card: the test no longer counts (the question is not asked in the test)
                        v.benchCard = "another"; Check("test of another card does not count", !h.Tested, h.Recommended);
                    }
                    else if (co == "interests")
                    {
                        // at first the earlier searches of the search box count
                        File.Delete(Paths.InData("interests" + Settings.ModeSuffix + ".json"));
                        Files.Write(Paths.InData("searches" + Settings.ModeSuffix + ".json"), new List<string> { "Lego Technic", "lego technic", "kočky" });
                        var seeded = Interests.Top(4);
                        Check("interests from earlier searches", seeded.Count == 2 && seeded[0] == "lego technic", string.Join(" | ", seeded));
                        // learning from searches: similar searches strengthen each other, titles with their words get points
                        foreach (var q in new[] { "vlaky v zimě", "Vlaky v zimě", "parní vlak", "pečení chleba" }) Interests.Add(q);
                        var top = Interests.Top(4); var words = Interests.Words();
                        Check("interests top", top.Count > 0 && top[0] == "vlaky v zimě" && top[1] == "parní vlak", string.Join(" | ", top));
                        Check("interests boost", Interests.Boost("Parní vlaky na Šumavě", words) > 0 && Interests.Boost("Fotbal dnes", words) == 0,
                            Interests.Boost("Parní vlaky na Šumavě", words) + " / " + Interests.Boost("Fotbal dnes", words));
                        Check("interests file", File.Exists(Paths.InData("interests" + Settings.ModeSuffix + ".json")), Settings.ModeSuffix);
                    }
                    else if (co == "refresh")
                    {
                        // one real refresh of the catalog given with -Data (asks YouTube, only a few queries)
                        while (refresh != null) await Task.Delay(200);
                        int before = catalog.Count; var ids = new HashSet<string>(catalog.Keys); var sw = Stopwatch.StartNew();
                        StartRefresh(); Check("refresh started", refresh != null, "");
                        while (refresh != null && sw.Elapsed.TotalSeconds < 150) await Task.Delay(200);
                        int queries = File.ReadAllLines(Paths.InData("refresh.log")).Count(x => x.Contains(" videos: "));
                        Check("refresh of a full catalog", refresh == null && !YouTubePause.Active && catalog.Keys.Any(k => !ids.Contains(k)) && (before < 200 || queries <= 12),
                            before + " -> " + catalog.Count + " videos, " + catalog.Keys.Count(k => !ids.Contains(k)) + " new, " + queries + " queries in " + (int)sw.Elapsed.TotalSeconds + " s");
                    }
                    else await TestAll();
                }
                catch (Exception x) { L("ERROR in the test: " + x); }
                if (!exiting) Exit();       // closing the window only hides it
            };
        }

        void Screenshot(Visual v, int w, int h, string name)
        {
            var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); r.Render(v);
            var en = new PngBitmapEncoder(); en.Frames.Add(BitmapFrame.Create(r));
            using (var f = File.Create(Paths.InData(name + ".png"))) en.Save(f);
        }
        void Screenshot(string name) { Win.UpdateLayout(); Screenshot(Win, 1366, 768, name); }

        async Task<string> Measure(Func<bool> condition, bool scroll)
        {
            var gaps = new List<double>(); var sw = Stopwatch.StartNew();
            var t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
            t.Tick += (s, e) => { gaps.Add(sw.Elapsed.TotalMilliseconds); sw.Restart(); if (scroll) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + 25); };
            t.Start();
            while (condition()) await Task.Delay(100);
            t.Stop();
            gaps.Sort(); gaps.Reverse();
            return string.Format("longest stall {0:N0} ms, next {1:N0}, {2:N0}; over 100 ms: {3} of {4}", gaps[0], gaps[1], gaps[2], gaps.Count(x => x > 100), gaps.Count);
        }
        static long MemoryMb() { var p = Process.GetCurrentProcess(); p.Refresh(); return p.PrivateMemorySize64 / 1048576; }

        async Task TestEmpty()
        {
            var sw = Stopwatch.StartNew(); double first = 0;
            L("footer: " + footer.Text);
            while (refresh != null && sw.Elapsed.TotalSeconds < 200) { await Task.Delay(200); if (first == 0 && tiles.Count > 0) { first = sw.Elapsed.TotalSeconds; L("first videos after " + (int)first + " s"); } }
            Check("empty catalog fills up", catalog.Count > 50, catalog.Count + " videos in " + (int)sw.Elapsed.TotalSeconds + " s");
        }

        int RowSize(ItemsControl ic, out double ended)
        {
            double? y = null; int n = 0; ended = 0;
            for (int i = 0; i < Math.Min(15, ic.Items.Count); i++)
            {
                var k = (FrameworkElement)ic.ItemContainerGenerator.ContainerFromIndex(i);
                var b = k.TransformToAncestor(Win).Transform(new Point());
                if (y == null) y = b.Y;
                if (Math.Abs(b.Y - y.Value) < 1) { n++; ended = b.X + k.ActualWidth * contentScale.ScaleX; }
            }
            return n;
        }

        // All languages: completeness, dates, look
        void TestLanguages()
        {
            string original = Settings.Current.language; var keys = Language.Keys.ToList();
            foreach (var j in Language.All)
            {
                var missing = keys.Where(k => k != "title-pattern" && !j.Value.ContainsKey(k)).Concat(j.Value.Keys.Where(k => !keys.Contains(k)))
                    .Concat(keys.Where(k => j.Value.ContainsKey(k) && Language.All["en"][k].Contains("{0}") && j.Value[k].Split(new[] { " || " }, 0).Any(t => !t.Contains("{0}")))).ToList();
                Settings.Current.language = j.Key;
                foreach (int mode in new[] { 0, 1 })
                {
                    Settings.Current.kids = mode; ApplyTexts(); ApplySize(); ShowSettings(); Win.UpdateLayout();
                    if (mode == 1 || j.Key == "en") Screenshot("language-" + j.Key + (mode == 0 ? "-videos" : ""));
                }
                Check("language " + j.Key, missing.Count == 0 && Language.T("search").Split(';').Length >= 4 && j.Value["search-young"].Split(';').Length >= 4 && j.Value["search-senior"].Split(';').Length >= 4, Language.T("title") + ", " + DateTime.Now.ToString("g", Language.Culture) + (missing.Count > 0 ? ", wrong: " + string.Join(" ", missing) : ""));
            }
            Settings.Current.language = original; Settings.Current.kids = 1; ApplyTexts(); ShowSettings();
        }

        async Task TestModes()
        {
            Action<string> print = t => { var v = Videos("new"); L(t + ": " + v.Count + " videos (" + string.Join(", ", v.GroupBy(x => x.audience ?? "unknown").Select(g => g.Key + " " + g.Count())) + "); " + string.Join(" / ", v.Take(6).Select(x => x.title))); };
            print("kids mode");
            Check("young mode without unsuitable", Videos("new").All(v => (v.audience == "kids" || v.audience == "general") && !Picker.ForLittleOnes(v.title + " " + v.channel) && !Picker.Blocked(v.title + " " + v.channel)), catalog.Values.Count(v => v.audience == "restricted") + " restricted, " + catalog.Values.Count(v => v.audience == "general") + " general in the catalog");
            Settings.Current.kids = 2; print("strict"); Check("strict only marked", Videos("new").All(v => v.audience == "kids"), ""); Settings.Current.kids = 1;
            foreach (var l in new[] { "en", "de" })
            {
                if (l == "en") Settings.Current.kids = 0; else Settings.Current.kids = 1;
                Settings.Current.language = l; ModeChanged(); Show("new");
                var sw = Stopwatch.StartNew(); double first = 0;
                while (refresh != null && sw.Elapsed.TotalSeconds < 240) { await Task.Delay(100); if (first == 0 && tiles.Count > 0) first = sw.Elapsed.TotalSeconds; }
                print(l + (Settings.Kids ? " kids" : " normal mode") + ", first after " + first.ToString("N0") + " s, done in " + (int)sw.Elapsed.TotalSeconds + " s");
                Check("catalog " + l, Videos("new").Count > 30 && File.Exists(Settings.CatalogFile), Path.GetFileName(Settings.CatalogFile));
                while (adding || tiles.Take(15).Any(d => d.Image == null) && sw.Elapsed.TotalSeconds < 260) await Task.Delay(100);
                Screenshot("window-" + l);
            }
            Settings.Current.language = ""; Settings.Current.kids = 1; ModeChanged(); Show("new");
            Check("back to the Windows language", catalog.Count > 100 && Language.Code == Language.FromWindows(), Language.Code + ", " + catalog.Count);
            var v2 = new Settings(); L("format: " + v2.Format() + " | " + v2.Hwdec()); v2.codec = "vp9"; v2.resolution = 1080; v2.fps = 60; v2.decoding = "cpu"; L("format: " + v2.Format() + " | " + v2.Hwdec());
        }

        // the search box is at the top of the New page when the mode allows it
        bool SearchBarShown()
        {
            Element<RadioButton>("MenuNew").IsChecked = true; Show("new"); Win.UpdateLayout();
            return Element<FrameworkElement>("SearchBar").Visibility == Visibility.Visible;
        }

        // The search in the Young mode: results only of what the mode allows
        async Task TestSearch()
        {
            Settings.Current.kids = 1; Settings.Current.youngSearch = true; ApplyTexts(); ApplySize();
            Check("search box on the New page", SearchBarShown(), "");
            findBox.Text = "lego build"; Find(findBox.Text);
            var sw = Stopwatch.StartNew();
            while (findStatus == T("find-searching") && sw.Elapsed.TotalSeconds < 90) await Task.Delay(100);
            L("search: " + found.Count + " videos after " + (int)sw.Elapsed.TotalSeconds + " s; " + string.Join(" / ", found.Take(6).Select(v => v.title)));
            Check("search results", found.Count > 0 && found.All(v => Audience.Suitable(v.audience, v.title, v.channel, v.channelId, v.duration)), findStatus);
            while ((adding || tiles.Take(10).Any(d => d.Image == null)) && sw.Elapsed.TotalSeconds < 120) await Task.Delay(100);
            Screenshot("window-search");
            Check("results with the search button", page == "find" && Element<UIElement>("BtnFind").IsVisible && !Element<UIElement>("BtnFindBack").IsVisible && Element<RadioButton>("MenuNew").IsChecked == true, page);

            // the earlier searches are hidden until a click into the box
            Check("earlier searches hidden", !recentPopup.IsOpen, "");
            Action click = () => findBox.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
            click(); Win.UpdateLayout(); await Task.Delay(300);
            var pills = Element<WrapPanel>("FindRecent").Children.Cast<RadioButton>().ToList();
            Check("earlier searches after a click into the box", recentPopup.IsOpen && pills.Any(b => (string)b.Content == "lego build"), pills.Count + "");
            var panel = (FrameworkElement)recentPopup.Child; Screenshot(panel, (int)panel.ActualWidth, (int)panel.ActualHeight, "window-recent");
            findBox.Text = "zzz"; Win.UpdateLayout(); Check("writing hides the earlier searches", !recentPopup.IsOpen, "");
            click(); pills = Element<WrapPanel>("FindRecent").Children.Cast<RadioButton>().ToList(); int before = findRun;
            pills.First(b => (string)b.Content == "lego build").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Win.UpdateLayout();
            Check("a click on an earlier search looks for it and hides them", findRun == before + 1 && findBox.Text == "lego build" && !recentPopup.IsOpen, findBox.Text);

            // suggestions: earlier searches of this mode only, without blocked words
            SearchLog.Add("lego city");
            var log = SearchLog.Read(); log.Insert(0, new SearchEntry { query = "lego horror", time = "", mode = 1 }); log.Insert(0, new SearchEntry { query = "lego technic", time = "", mode = 0 });
            Files.Write(Paths.InData("search-log.json"), log);
            Win.Activate(); findBox.Focus(); Keyboard.Focus(findBox); findBox.Text = ""; findBox.Text = "leg"; Win.UpdateLayout(); await Task.Delay(300);
            Check("suggestions", suggestions.Contains("lego build") && suggestions.Contains("lego city") && suggestPopup.IsOpen, string.Join(", ", suggestions) + "; focused " + findBox.IsKeyboardFocused);
            Check("no suggestions of another mode or with blocked words", !suggestions.Contains("lego technic") && !suggestions.Contains("lego horror"), string.Join(", ", suggestions));
            Screenshot("window-suggest");
            suggestPopup.IsOpen = false;
            Check("clear button", Element<UIElement>("BtnFindClear").IsVisible, "");
            Element<Button>("BtnFindClear").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Win.UpdateLayout();
            Check("cleared", findBox.Text == "" && !Element<UIElement>("BtnFindClear").IsVisible && !suggestPopup.IsOpen, findBox.Text);
            Check("emptied box: Back to Home in place of Search", page == "find" && Element<UIElement>("BtnFindBack").IsVisible && !Element<UIElement>("BtnFind").IsVisible, page);
            Screenshot("window-search-empty");
            findBox.Text = "x"; Win.UpdateLayout(); Check("writing again: Search", Element<UIElement>("BtnFind").IsVisible && !Element<UIElement>("BtnFindBack").IsVisible, ""); findBox.Text = ""; Win.UpdateLayout();
            Find(findBox.Text); Win.UpdateLayout(); Check("Enter in the empty box goes back to the offer", page == "new", page); Show("find");
            Element<Button>("BtnFindBack").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Win.UpdateLayout();
            Check("Back goes to the offer", page == "new" && !recentPopup.IsOpen && Element<UIElement>("BtnFind").IsVisible && !Element<UIElement>("BtnFindBack").IsVisible && found.Count == 0, page);
            Show("find"); EndSearch(); Win.UpdateLayout();
            Check("back to the offer", page == "new" && !Element<UIElement>("BtnFindBack").IsVisible && found.Count == 0, page);

            Settings.Current.kids = 2; ApplyTexts(); Check("no search in Kids", !SearchBarShown(), "");
            Settings.Current.kids = 1; ApplyTexts(); ApplySize();
            await TestOverviewTabs();
            Element<RadioButton>("MenuOverview").IsChecked = true; Show("overview");
        }

        // The tabs of the Overview: searches (deleting one), hidden (offering one again), words (own ones in every mode, built-in ones turned off)
        async Task TestOverviewTabs()
        {
            Element<RadioButton>("MenuOverview").IsChecked = true; Show("overview");
            Element<RadioButton>("OvBtnSearches").IsChecked = true; Win.UpdateLayout();
            int rows = Element<StackPanel>("SearchList").Children.Count;
            Check("overview searches", rows >= 3 && Element<UIElement>("OvSearches").IsVisible && !Element<UIElement>("OvWatched").IsVisible, rows + " rows");
            Screenshot("window-overview-searches");
            ForgetSearch("lego city", 1); ShowOverview();
            Check("search deleted", !SearchLog.Read().Any(e => e.query == "lego city") && !Recent().Contains("lego city") && Element<StackPanel>("SearchList").Children.Count == rows - 1, "");

            var v = catalog.Values.FirstOrDefault(); bool hid = v != null && !hidden.Videos.Contains(v.id);
            if (hid) { hidden.Videos.Add(v.id); hidden.Names[v.id] = v.title + "  ·  " + v.channel; hidden.Save(); }
            Element<RadioButton>("OvBtnHidden").IsChecked = true; Win.UpdateLayout();
            Check("overview hidden", Element<StackPanel>("HiddenVideos").Children.Count == Math.Max(1, hidden.Videos.Count) && Element<UIElement>("OvHidden").IsVisible, hidden.Videos.Count + " hidden");
            Screenshot("window-overview-hidden");
            if (hid) { hidden.Videos.Remove(v.id); hidden.Save(); Check("offered again", HiddenItems.Read().Allows(v.id, "") && !HiddenItems.Read().Names.ContainsKey(v.id), ""); }

            Element<RadioButton>("OvBtnWords").IsChecked = true; Win.UpdateLayout();
            Check("overview words", Element<WrapPanel>("BuiltinWords").Children.Count > 10 && Element<UIElement>("OvWords").IsVisible, Element<WrapPanel>("BuiltinWords").Children.Count + " built-in");
            BlockedWords.AddOwn("Lego"); int kids = Settings.Current.kids; Settings.Current.kids = 0;
            Check("own word in every mode", !Audience.Suitable("general", "Big LEGO set", "", "", 600) && Audience.Suitable("general", "Big set", "", "", 600), "");
            Settings.Current.kids = kids; ShowOverview(); Screenshot("window-overview-words");
            BlockedWords.RemoveOwn("Lego");
            Check("own word removed", Audience.Suitable("general", "Big LEGO set", "", "", 600) || Settings.Kids, "");
            BlockedWords.SetOff("horror", true);
            Check("built-in word off", !Picker.Blocked("horror film") && Picker.Blocked("scary film"), "");
            BlockedWords.SetOff("horror", false);
            Check("built-in word on", Picker.Blocked("horror film"), "");
            Element<RadioButton>("OvBtnWatched").IsChecked = true; Win.UpdateLayout(); Screenshot("window-overview-history");
            Element<RadioButton>("MenuHistory").IsChecked = true; Show("history"); Win.UpdateLayout();
            Win.UpdateLayout(); await Task.Delay(1500); Screenshot("window-history");
            Check("history page", page == "history" && (videos.Count > 0) == history.Values.Any(z => z.ForThisMode), videos.Count + " of " + history.Count);
        }

        // The search page in the Kids mode: hidden until a parent turns it on, then only videos made for kids and full-length fairy tales
        async Task TestKidsSearch()
        {
            Settings.Current.kids = 2; Settings.Current.kidsSearch = false; ApplyTexts(); ApplySize();
            Check("no search in Kids while off", !SearchBarShown(), "");
            Settings.Current.kidsSearch = true; ShowSearchMenu(); ApplySize(); Win.UpdateLayout();
            Check("search in Kids when on", SearchBarShown(), "");
            var queries = (Environment.GetEnvironmentVariable("SIMPLETUBE_QUERIES") ?? "pohádka;lego;dinosauři;hasičské auto;horor;vražda").Split(';');
            int n = 0;
            foreach (var q in queries)
            {
                findBox.Text = q; Find(q);
                var sw = Stopwatch.StartNew();
                await Task.Delay(300);
                while (findStatus == T("find-searching") && sw.Elapsed.TotalSeconds < 120) await Task.Delay(100);
                L("search '" + q + "': " + found.Count + " videos after " + (int)sw.Elapsed.TotalSeconds + " s, " + found.Count(v => v.audience == "kids") + " made for kids, "
                    + found.Count(v => v.audience != "kids") + " for everyone (fairy tales or from kids channels); " + findStatus);
                foreach (var v in found) L("    " + (v.audience ?? "?") + " " + v.duration / 60 + " min | " + v.channel + " | " + v.title);
                Check("search '" + q + "' only suitable", found.All(v => v.audience == "kids" || (v.audience == "general" && !Picker.Blocked(v.title + " " + v.channel)
                    && ((v.duration >= 45 * 60 && Picker.FairyTale(v.title)) || KidsChannels(null).Contains(v.channelId) || found.Any(k => k.audience == "kids" && k.channelId == v.channelId)))), "");
                while ((adding || tiles.Take(10).Any(d => d.Image == null)) && sw.Elapsed.TotalSeconds < 150) await Task.Delay(100);
                Screenshot("window-kidssearch-" + (++n));
            }
        }

        // A parent allows a channel in the Kids mode: its videos for everyone appear in the search, without young-block words; taking it back removes them
        async Task<List<Video>> KidsSearchFor(string q)
        {
            findBox.Text = q; Find(q);
            var sw = Stopwatch.StartNew();
            await Task.Delay(300);
            while (findStatus == T("find-searching") && sw.Elapsed.TotalSeconds < 120) await Task.Delay(100);
            return found.ToList();
        }
        async Task TestAllowChannel()
        {
            string q = Environment.GetEnvironmentVariable("SIMPLETUBE_QUERIES") ?? "lego";
            Settings.Current.kids = 2; Settings.Current.kidsSearch = true; ShowSearchMenu(); ApplyTexts(); ApplySize(); Win.UpdateLayout();
            SearchBarShown();
            var before = await KidsSearchFor(q);
            L("search '" + q + "' before: " + before.Count + " videos");
            var all = await Task.Run(() => Refresher.SearchNow(q, SearchResults));
            var channel = all.Where(v => v.audience == "general" && !Paths.NoChannel(v.channelId) && !before.Any(b => b.channelId == v.channelId))
                .GroupBy(v => v.channelId).OrderByDescending(g => g.Count()).FirstOrDefault();
            Check("a channel to allow", channel != null, "");
            if (channel == null) return;
            var c = channel.First();
            L("allowing " + c.channel + " (" + channel.Count() + " videos for everyone in the results)");
            AllowedChannels.Add(c.channelId, c.channel);
            var after = await KidsSearchFor(q);
            L("search '" + q + "' after: " + after.Count + " videos");
            foreach (var v in after) L("    " + (v.audience ?? "?") + " " + v.duration / 60 + " min | " + v.channel + " | " + v.title);
            Check("allowed channel found", after.Any(v => v.channelId == c.channelId), after.Count(v => v.channelId == c.channelId) + " of it");
            Check("allowed channel without blocked words", after.Where(v => v.channelId == c.channelId).All(v => v.audience != "restricted" && !Picker.Blocked(v.title + " " + v.channel)), "");
            while ((adding || tiles.Take(10).Any(d => d.Image == null))) await Task.Delay(100);
            Screenshot("window-allowchannel");
            AllowedChannels.Remove(c.channelId);
            var back = await KidsSearchFor(q);
            Check("taken back", !back.Any(v => v.channelId == c.channelId), back.Count + " videos");
        }

        // The report for the developer: its parts, without the user's name; sent only when SIMPLETUBE_FEEDBACK_URL is set
        async Task TestFeedback()
        {
            Show("settingsPage"); ShowSettingsTab("Program"); Win.UpdateLayout();
            Element<TextBox>("FeedbackText").Text = "Test report, please ignore.";
            Element<ScrollViewer>("SettingsPage").ScrollToEnd(); await Task.Delay(500);
            Screenshot("window-feedback");
            var sw = Stopwatch.StartNew();
            string modes = OfferedInModes();
            string r = await Task.Run(() => Report(modes));
            File.WriteAllText(Paths.InData("report.txt"), r, Files.Utf8);
            L("report: " + r.Length / 1024 + " kB in " + (int)sw.Elapsed.TotalSeconds + " s, data\\report.txt");
            foreach (var part in new[] { "settings.json", "playback.log", "errors.log", "hardware.log", "mpv.log", "What the modes offer", "DirectX diagnostics", "Display Devices", "Card name" })
                Check("report has " + part, r.Contains(part), "");
            Check("report without the user's name", !r.ToLowerInvariant().Contains(Environment.UserName.ToLowerInvariant() + "\\") && !r.Contains("Machine name"), "");
            if (Environment.GetEnvironmentVariable("SIMPLETUBE_FEEDBACK_URL") == null) return;
            SendFeedback(false);
            while (feedbackBusy && sw.Elapsed.TotalSeconds < 300) await Task.Delay(200);
            string status = Element<TextBlock>("TxtFeedbackStatus").Text;
            Check("report sent", status == Language.T("feedback-sent", status.Split(' ').Last().TrimEnd('.')), status);
            Element<ScrollViewer>("SettingsPage").ScrollToEnd(); await Task.Delay(300);
            Screenshot("window-feedback-sent");
        }

        async Task TestAll()
        {
            L("computer: " + Hardware.Current + " -> " + Hardware.Current.Codec + " " + Hardware.Current.Resolution + "p " + Hardware.Current.Fps);
            var waiting = Stopwatch.StartNew(); while (tiles.Count < 15 && waiting.Elapsed.TotalSeconds < 120) await Task.Delay(50);
            L("first 15 after " + waiting.ElapsedMilliseconds + " ms");
            while (adding || tiles.Take(15).Any(d => d.Image == null)) await Task.Delay(50);
            L("list with pictures " + (int)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds + " ms after start, " + tiles.Count + " of " + videos.Count + ", first: " + tiles[0].Title + " (" + tiles[0].Length + ", " + tiles[0].Info + ")");
            Screenshot("window-new");
            {
                // the look under the mouse without moving the real mouse
                var key = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
                var c = (ContentPresenter)panel.ItemContainerGenerator.ContainerFromIndex(1); var r = (FrameworkElement)VisualTreeHelper.GetChild(c, 0);
                r.SetValue(key, true); Win.UpdateLayout();
                Check("tile under the mouse", ((FrameworkElement)((DataTemplate)Win.FindResource("Tile")).FindName("shadow", c)).IsVisible, "");
            }
            L("look as in Windows: " + (Theme.IsLight ? "light" : "dark")); Settings.Current.theme = "light"; Theme.Apply(); Screenshot("window-new-light"); Settings.Current.theme = "dark"; Theme.Apply(); Screenshot("window-new"); Settings.Current.theme = "auto"; Theme.Apply();
            if (Environment.GetEnvironmentVariable("SIMPLETUBE_TEST") == "look")
            {
                Element<RadioButton>("MenuSettings").IsChecked = true; Show("settingsPage"); ShowSettingsTab("Look"); TestLanguages(); Screenshot("window-settings-look");
                ShowSettingsTab("Limits"); Win.UpdateLayout(); Screenshot("window-settings");
                // the playback options for README, without the graphics card of this computer and the values it recommends
                // Automatic shows the values of the slow test laptop (H.264, 720p, 30 fps), not those of this computer
                var hw = Hardware.Current; string codec = hw.Codec; int resolution = hw.Resolution, fps = hw.Fps;
                hw.Codec = "h264"; hw.Resolution = 720; hw.Fps = 30; ShowOptions();
                string adapter = txtAdapter.Text; txtAdapter.Text = "—"; var recommended = Element<UIElement>("TxtRecommended"); recommended.Visibility = Visibility.Hidden; ShowSettingsTab("Playback"); Win.UpdateLayout();
                Screenshot("window-settings-playback"); hw.Codec = codec; hw.Resolution = resolution; hw.Fps = fps; ShowOptions();
                recommended.Visibility = Visibility.Visible; ShowSettingsTab("Limits");
                Element<RadioButton>("MenuOverview").IsChecked = true; Show("overview"); Screenshot("window-overview"); Settings.Current.kids = 0; ApplyTexts(); Screenshot("window-overview-normal"); Settings.Current.kids = 1; ApplyTexts();
                Check("overview", page == "overview" && table.Items.Count == history.Count && !settingsPage.IsVisible && !scroller.IsVisible, table.Items.Count + " rows; " + txtSummary.Text);
                await TestSearch();
                for (int n = (int)-sizeSlider.Maximum; n <= (int)-sizeSlider.Minimum; n++) { sizeSlider.Value = -n; Win.UpdateLayout(); Check("menu with " + n + " columns", sideMenu.DesiredSize.Height + topBar.DesiredSize.Height <= 768.5 && Element<RadioButton>("MenuOverview").TranslatePoint(new Point(), Win).Y >= Element<RadioButton>("MenuFavorites").TranslatePoint(new Point(0, Element<RadioButton>("MenuFavorites").ActualHeight), Win).Y - 0.5
                    && Element<RadioButton>("MenuSettings").TranslatePoint(new Point(), Win).Y >= Element<RadioButton>("MenuOverview").TranslatePoint(new Point(0, Element<RadioButton>("MenuOverview").ActualHeight), Win).Y - 0.5, "" + (int)Element<RadioButton>("MenuOverview").TranslatePoint(new Point(), Win).Y); }
                var q = CreateDialog(T("kids-ask"), T("mode-all"), T("back")); q.ShowActivated = false; q.Show(); q.UpdateLayout(); Screenshot(q, (int)q.ActualWidth, (int)q.ActualHeight, "window-question"); q.Close();
                var pd = PinDialog(T("pin-enter"), x => { }); pd.ShowActivated = false; pd.Show(); pd.UpdateLayout(); Screenshot(pd, (int)pd.ActualWidth, (int)pd.ActualHeight, "window-pin"); pd.Close();
                bool hadLock = Locked; if (!hadLock) { SetPin("2468"); Check("parental lock", Locked && PinMatches("2468") && !PinMatches("2469"), File.ReadAllText(LockFile).Length + " characters in the file"); File.Delete(LockFile); }
                return;
            }
            var sw = Stopwatch.StartNew();
            L("scrolling: " + await Measure(() => sw.Elapsed.TotalSeconds < 15, true) + "; " + tiles.Count + " tiles, memory " + MemoryMb() + " MB");

            double initial = sizeSlider.Value, rowEnd; int inRow;
            for (int n = (int)-sizeSlider.Maximum; n <= (int)-sizeSlider.Minimum; n++)
            {
                sizeSlider.Value = -n; scroller.ScrollToTop(); Win.UpdateLayout();
                inRow = RowSize(panel, out rowEnd);
                Check(n + " columns", inRow == n && Math.Abs(1349 - rowEnd) < 1.1 && sideMenu.DesiredSize.Height <= 768, "actual " + inRow + ", row ends at " + rowEnd.ToString("N1") + " of 1349");
            }
            Settings.Current.columns = 0; ComputeRange(); Check("size by the screen", sizeSlider.Value == initial, "" + -initial);
            Element<RadioButton>("MenuSettings").IsChecked = true;
            Element<RadioButton>("MenuSettings").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            ShowSettingsTab("Look"); await Task.Delay(800);
            inRow = RowSize(preview, out rowEnd); Check("settings", page == "settingsPage" && inRow == -initial, "preview " + inRow + "; " + txtSize.Text + "; " + txtVersion.Text);
            Screenshot("window-settings"); foreach (var tab in new[] { "Limits", "Playback", "Program" }) { ShowSettingsTab(tab); Win.UpdateLayout(); Screenshot("window-settings-" + tab.ToLower()); }
            ShowSettingsTab("Look");
            TestLanguages();
            var w = CreateDialog(T("kids-ask"), T("mode-all"), T("back")); w.ShowActivated = false; w.Show(); w.UpdateLayout();
            Screenshot(w, (int)w.ActualWidth, (int)w.ActualHeight, "window-question"); w.Close();

            // sorting and hiding on an artificial history (not saved)
            var original = history;
            Func<int, int, bool, string, string, WatchRecord> Z = (pl, co, cancel, hr, finished) => new WatchRecord { plays = pl, completes = co, unfinished = cancel, lastPlayed = hr, lastCompleted = finished, title = "", channelId = "k" + pl, audience = "kids" };
            history = new Dictionary<string, WatchRecord> {
                { "a", Z(1, 0, true, "2026-12-01T10:00:00", "") }, { "b", Z(5, 2, true, "2026-12-03T10:00:00", "2026-12-01T10:00:00") },
                { "c", Z(2, 1, false, "2026-12-02T10:00:00", "2026-12-02T10:00:00") }, { "d", Z(9, 0, true, "2026-12-02T12:00:00", "") } };
            Func<string, string> I = st => string.Concat(Videos(st).Select(v => v.id));
            Check("history", I("history") == "bdca", I("history")); Check("favorites", I("favorites") == "dbc", I("favorites"));
            Check("new starts with the unfinished one", Videos("new")[0].id == "b" && !history.ContainsKey(Videos("new")[1].id), Videos("new").Count + " videos");
            hidden.Channels.Add("k5"); Check("hidden channel", I("history") == "dca", I("history")); hidden.Channels.Remove("k5");
            history["b"].audience = "restricted"; Check("history in the kids mode", I("history") == "dca", I("history"));
            history = original;

            // playback
            Show("history"); while (adding) await Task.Delay(50);
            if (tiles.Count > 0)
            {
                var d = tiles[0]; int plays = history[d.Id].plays, startAt = history[d.Id].position;
                sw.Restart(); Play(d);
                string texts = "";
                while (mpv != null && sw.Elapsed.TotalSeconds < 90) { if (!texts.EndsWith(txtOverlay.Text)) texts += " > " + txtOverlay.Text; await Task.Delay(50); }
                if (mpv != null) { mpv.Kill(); await Task.Delay(1000); }
                var z = history[d.Id];
                Check("playback", z.plays == plays + 1 && overlay.Visibility == Visibility.Collapsed, "plays " + plays + " -> " + z.plays + ", position " + startAt + " -> " + z.position + ", texts" + texts);
                var saved = Database.ReadHistory(); Check("history on disk", saved[d.Id].plays == z.plays && saved[d.Id].position == z.position, saved.Count + " records");
            }
            // refreshing the catalog while scrolling
            Show("new"); if (refresh != null) L("refresh still running"); int before = catalog.Count; StartRefresh(); sw.Restart();
            L("while searching YouTube: " + await Measure(() => refresh != null && sw.Elapsed.TotalSeconds < 360, true) + "; memory " + MemoryMb() + " MB");
            Check("catalog refresh", refresh == null && catalog.Count >= before, before + " -> " + catalog.Count + " videos in " + (int)sw.Elapsed.TotalSeconds + " s");
            await TestModes();
        }
    }
}
#endif
