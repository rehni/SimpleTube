// Test of what this computer really plays: neutral videos from YouTube in rising quality, each about 12 seconds after a stock of it
// is loaded (a slow connection must not look like a slow computer). Dropped frames and the processor are measured; the best quality
// played smoothly becomes the automatic setting (Hardware.ChooseByComputer) until the graphics card or its driver changes.
// The program drives mpv through its IPC pipe (JSON lines). The test videos are checked daily by tools\check-youtube.ps1.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;

namespace SimpleTube
{
    public class Benchmark
    {
        // Neutral films on YouTube for years, the best first: only the first is used while it plays; when it does not load or lacks
        // a resolution, the next ones are tried in turn. tools\check-youtube.ps1 checks them daily in the same way.
        // Any frame rate will do: the speed makes every step decode exactly its frames per second (a 60 fps film at half speed = 30 fps).
        public static readonly string[] Videos = {
            "aqz-KE-bpKQ",      // Big Buck Bunny 60 fps (Blender, 2014): H.264 1080p60, VP9 and AV1 2160p60
            "LXb3EKWsInQ",      // Costa Rica in 4K 60 fps (2018): H.264 1080p60, VP9 2160p60 (its HDR versions are left out)
            "UXqq0ZvbOnk",      // Charge (Blender Studio, 2022), 24 fps, wide: H.264 1920×804, VP9 and AV1 3840×1608
            "l5OZu-IrXpw",      // Singularity (Blender Studio), 24 fps, wide: H.264 1920×804, VP9 3840×1608
            "u9lj-c29dxI",      // Wing It! (Blender Studio, 2023), 24 fps: H.264, VP9 and AV1 1080p
            "WhWc3b3KhnY",      // Spring (Blender Studio, 2019), 24 fps, wide: H.264 1920×804, VP9 and AV1 2048×858
            "eRsGyueVLvQ",      // Sintel (Blender, 2010), 24 fps, wide: H.264 1920×818
            "mN0zPOpADL4",      // Agent 327 (Blender Studio, 2017), 24 fps, wide: H.264 1920×804
            "R6MlUcmOul8",      // Tears of Steel (Blender, 2012), 24 fps, wide: H.264 1920×800
            "_cMxraX_5RE",      // Sprite Fright (Blender Studio, 2021), 24 fps, wide: H.264 1920×804
        };
        int video;          // the one in use
        const double MeasureSeconds = 12, StockSeconds = 15, MaxDropped = 0.03,
            MaxCpu = 0.8;      // the player may use at most 80 % of the processor: the rest is for Windows, an antivirus, the program

        public class Step
        {
            public int Resolution, Fps, Height;
            public string Codec, Video, Hwdec, Decoder = "";
            public bool Passed, Network, NotLoaded, Missing, Busy;     // Missing: the video does not offer this resolution
            public double Speed = 1;
            public double Dropped, Cpu;
            public Step Copy() { return new Step { Resolution = Resolution, Fps = Fps, Codec = Codec, Video = Video }; }
            public bool ByCard { get { return Decoder != "" && Decoder != "no"; } }
            public override string ToString()
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}p {1} fps {2} ({3} at speed {11:0.##}), hwdec {4} -> {5}: {6}, dropped {7:P1}, processor {8:P0}, height {9}{10}",
                    Resolution, Fps, Hardware.CodecName(Codec), Video, Hwdec, Decoder == "" ? "?" : Decoder, Passed ? "smooth" : "not smooth", Dropped, Cpu, Height,
                    NotLoaded ? ", not loaded" : Missing ? ", the video has no such resolution" : Busy ? ", the processor was too busy" : Network ? ", the connection was too slow" : "", Speed);
            }
        }
        public readonly List<Step> Done = new List<Step>();
        public Step Best;
        public string Failure;       // null, "youtube" (the test video did not load), "network", "cancelled", "error"
        // our own screen over the video: the video is drawn below it as in real playback (the same work for the card), the user sees only this
        public string Title = "", Stop = "", Accent = "2F12E0";       // Accent: the accent color as BGR for ASS
        Process mpv; StreamReader reader; StreamWriter writer; int request;
        volatile bool cancelled;

        // From 480p at 30 frames up to the resolution of the screen; 60 frames only at that resolution
        public static List<Step> Ladder(Hardware h)
        {
            int top = Settings.Resolutions.Where(x => x >= 0.9 * h.ScreenHeight).DefaultIfEmpty(2160).Min();
            if (top < 720) top = 720;
            var l = Settings.Resolutions.Where(r => r <= top).Select(r => NewStep(h, r, 30)).ToList();
            l.Add(NewStep(h, top, 60));
            return l;
        }
        static Step NewStep(Hardware h, int r, int f)
        {
            int max;
            string codec = r <= 1080 ? "h264" : new[] { "vp9", "av1" }.FirstOrDefault(c => h.MaxResolution.TryGetValue(c, out max) && max >= r) ?? "vp9";
            return new Step { Resolution = r, Fps = f, Codec = codec, };
        }

        public void Cancel() { cancelled = true; try { if (mpv != null && !mpv.HasExited) mpv.Kill(); } catch { } }

        // Starts at the estimate from the driver, goes up while the videos play smoothly, down while they do not
        public void Run(Hardware h, List<string> mpvArgs)
        {
            var ladder = Ladder(h);
            string c; int r, f; h.Estimate(out c, out r, out f);
            int i = Math.Max(0, ladder.FindLastIndex(s => s.Resolution <= r && s.Fps <= f));
            try
            {
                Start(mpvArgs);
                bool? up = null;
                while (i >= 0 && i < ladder.Count && !cancelled)
                {
                    var s = ladder[i];
                    // for the percent: the steps at most still to come in this direction
                    left = up == false ? i : ladder.Count - 1 - i;
                    bool ok = Try(s, h.AutoHwdec, i);
                    if (s.NotLoaded) { if (Best == null) Failure = "youtube"; break; }
                    // the card did not manage: perhaps the processor alone does (copying the frames back costs a lot on old cards)
                    if (!ok && !s.Network && !s.Missing && s.ByCard && !cancelled) { var p = s.Copy(); if (Try(p, "no", i)) { s = p; ok = true; } }
                    if (cancelled) break;
                    if (ok) { Best = s; if (up == false) break; up = true; i++; }
                    else
                    {
                        if (s.Network || Done.Last().Network) { if (Best == null) Failure = "network"; break; }
                        if (up == true) break;
                        up = false; i--;
                    }
                }
            }
            catch (Exception e)
            {
                if (!cancelled && (mpv == null || !mpv.HasExited)) { Failure = "error"; Files.Error("benchmark: " + e.Message); }
                else cancelled = true;
            }
            finally
            {
                try { if (mpv != null && !mpv.HasExited) { Command("quit"); if (!mpv.WaitForExit(3000)) mpv.Kill(); } } catch { }
            }
            if (cancelled) Failure = "cancelled";
            foreach (var s in Done) Files.Log("hardware.log", "Test: " + s);
        }

        void Start(List<string> mpvArgs)
        {
            string pipe = "simpletube-test-" + Process.GetCurrentProcess().Id;
            var a = new List<string>(mpvArgs) { @"--input-ipc-server=\\.\pipe\" + pipe };
            mpv = Process.Start(new ProcessStartInfo(Paths.Mpv, string.Join(" ", a)) { UseShellExecute = false, WorkingDirectory = Paths.Data });
            var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut);
            for (int k = 0; ; k++)
            {
                try { client.Connect(500); break; }
                catch (TimeoutException) { if (k > 30 || mpv.HasExited) throw; }
                catch (IOException) { if (k > 30 || mpv.HasExited) throw; Thread.Sleep(300); }
            }
            // the icon of SimpleTube instead of the logo of mpv on the window and the taskbar
            for (int k = 0; k < 20 && !MainWindow.GiveIcon(mpv); k++) Thread.Sleep(100);
            reader = new StreamReader(client, new UTF8Encoding(false)); writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        }

        // With the video in use, then with the next ones while it does not load or lacks the resolution
        bool Try(Step s, string hwdec, int index)
        {
            try { return TryVideos(s, hwdec, index); }
            finally { finished++; }
        }
        bool TryVideos(Step s, string hwdec, int index)
        {
            for (; ; video++)
            {
                s.NotLoaded = s.Missing = s.Network = false;
                bool ok = TryVideo(s, hwdec, index);
                if (ok || cancelled || (!s.NotLoaded && !s.Missing) || video + 1 >= Videos.Length) return ok;
                Files.Log("hardware.log", "Test: " + s + "; the next video is tried");
                Done.Remove(s);
            }
        }
        bool TryVideo(Step s, string hwdec, int index)
        {
            s.Hwdec = hwdec; s.Video = Videos[video]; s.Speed = 1; Done.Add(s); current = s;
            string k = s.Codec == "h264" ? "[vcodec^=avc1]" : s.Codec == "vp9" ? "[vcodec^=vp]" : "[vcodec^=av01]";
            Progress(0);
            Command("set_property", "hwdec", hwdec);
            string h = "[height<=" + s.Resolution + "]", sdr = "[dynamic_range=SDR]";
            Command("set_property", "speed", "1");
            Command("set_property", "ytdl-format", "bv*" + k + h + sdr + "/bv*" + h + sdr + "/bv*" + h);
            Command("loadfile", "https://www.youtube.com/watch?v=" + s.Video, "replace");
            // the picture: yt-dlp needs some seconds for the address
            var sw = Stopwatch.StartNew();
            while (Number("playback-time") < 0.5)
            {
                if (cancelled) return false;
                if (sw.Elapsed.TotalSeconds > 60 || (sw.Elapsed.TotalSeconds > 5 && Get("idle-active") == "true")) { s.NotLoaded = true; return false; }
                Progress(0.15 * Math.Min(1, sw.Elapsed.TotalSeconds / 10));
                Thread.Sleep(300);
            }
            s.Height = (int)Number("height");
            if (s.Height > 0 && s.Height < 0.7 * s.Resolution) { s.Missing = true; return false; }
            // the frames per second of this step, whatever the video has
            double vfps = Number("container-fps");
            if (vfps > 1) { s.Speed = Math.Min(3, s.Fps / vfps); Command("set_property", "speed", s.Speed.ToString("0.###", CultureInfo.InvariantCulture)); }
            // a stock of the video first
            sw.Restart();
            for (double stock; (stock = Number("demuxer-cache-duration")) < StockSeconds * s.Speed && Get("demuxer-cache-idle") != "true" && sw.Elapsed.TotalSeconds < 30 && !cancelled; )
            {
                Progress(0.15 + 0.3 * Math.Max(stock / (StockSeconds * s.Speed), sw.Elapsed.TotalSeconds / 30));
                Thread.Sleep(300);
            }
            double d0 = Drops(), p0 = Number("playback-time"); var c0 = mpv.TotalProcessorTime; var m = Stopwatch.StartNew();
            while (m.Elapsed.TotalSeconds < MeasureSeconds && !cancelled)
            {
                if (Get("paused-for-cache") == "true") s.Network = true;
                Progress(0.45 + 0.55 * m.Elapsed.TotalSeconds / MeasureSeconds);
#if TEST
                if (finished == 0 && !pictured && m.Elapsed.TotalSeconds > MeasureSeconds / 2) { pictured = true; Command("screenshot-to-file", Paths.InData("benchmark-screen.png"), "window"); }
#endif
                Thread.Sleep(500);
            }
            if (cancelled) return false;
            double d1 = Drops(), played = Number("playback-time") - p0, fps = Number("container-fps"); var c1 = mpv.TotalProcessorTime;
            s.Decoder = (Get("hwdec-current") ?? "").Trim('"'); s.Height = (int)Number("height");
            s.Dropped = played > 0 && fps > 0 ? Math.Min(1, (d1 - d0) / (played * fps)) : 1;
            s.Cpu = (c1 - c0).TotalSeconds / (m.Elapsed.TotalSeconds * Environment.ProcessorCount);
            if (played < 0.8 * MeasureSeconds * s.Speed && s.Dropped < MaxDropped) s.Network = true;
            s.Busy = s.Cpu >= MaxCpu;
            s.Passed = !s.Network && !s.Busy && s.Dropped < MaxDropped && s.Height >= 0.7 * s.Resolution;
            return s.Passed;
        }
        double Drops() { return Number("frame-drop-count") + Number("decoder-frame-drop-count"); }

        // ---------------- mpv IPC ----------------
        static string Json(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\""; }
        // the answer to this request ("data" as JSON text), null for an error; events in between are skipped
        string Send(string command)
        {
            int id = ++request;
            writer.WriteLine("{\"command\":" + command + ",\"request_id\":" + id + "}");
            for (string line; (line = reader.ReadLine()) != null; )
            {
                if (!line.Contains("\"request_id\":" + id + ",") && !line.Contains("\"request_id\":" + id + "}")) continue;
                if (!line.Contains("\"error\":\"success\"")) return null;
                var m = Regex.Match(line, "\"data\":(\"(?:[^\"\\\\]|\\\\.)*\"|[^,}]*)");
                return m.Success ? m.Groups[1].Value : "";
            }
            throw new IOException("the player closed");
        }
        string Command(params string[] parts) { return Send("[" + string.Join(",", parts.Select(Json)) + "]"); }
        string Get(string property) { return Command("get_property", property); }
        double Number(string property)
        {
            double v; string s = Get(property);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }
        // In the middle of a dark screen: the logo, SimpleTube, the title, the step with a bar of the progress; how to stop at the bottom.
        // ASS of 720 lines, as wide as the screen's aspect; rounded like the program (the bar is a pill)
        // The whole test in percent: the steps done and this one, of those that can still come; it never goes back and stays under 100 until the end
        Step current; int finished, left, shown, width;
#if TEST
        bool pictured;
#endif
        void Progress(double step)
        {
            int p = (int)(100 * (finished + Math.Min(1, step)) / (finished + 1 + left));
            shown = Math.Min(99, Math.Max(shown, p));
            Overlay(current, shown);
        }
        void Overlay(Step s, int percent)
        {
            if (width == 0) { double w = Number("osd-width"), h = Number("osd-height"); width = w > 0 && h > 0 ? (int)(720 * w / h) : 1280; }
            int W = width, c = W / 2;
            Func<string, string> clean = x => x.Replace("{", "(").Replace("}", ")").Replace("\n", "\\N");
            Func<double, double, double, double, double, string> pill = (x1, y1, x2, y2, rr) =>
            {
                double k = 0.4477 * rr; Func<double, string> f = v => ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
                return "m " + f(x1 + rr) + " " + f(y1) + " l " + f(x2 - rr) + " " + f(y1) + " b " + f(x2 - k) + " " + f(y1) + " " + f(x2) + " " + f(y1 + k) + " " + f(x2) + " " + f(y1 + rr) +
                    " l " + f(x2) + " " + f(y2 - rr) + " b " + f(x2) + " " + f(y2 - k) + " " + f(x2 - k) + " " + f(y2) + " " + f(x2 - rr) + " " + f(y2) +
                    " l " + f(x1 + rr) + " " + f(y2) + " b " + f(x1 + k) + " " + f(y2) + " " + f(x1) + " " + f(y2 - k) + " " + f(x1) + " " + f(y2 - rr) +
                    " l " + f(x1) + " " + f(y1 + rr) + " b " + f(x1) + " " + f(y1 + k) + " " + f(x1 + k) + " " + f(y1) + " " + f(x1 + rr) + " " + f(y1);
            };
            const string shape = "{\\an7\\pos(0,0)\\bord0\\shad0\\p1";
            var a = new StringBuilder();
            a.Append(shape + "\\1c&H0F0F0F&}m 0 0 l " + W + " 0 l " + W + " 720 l 0 720{\\p0}\n");
            a.Append(shape + "\\1c&H2F12E0&}" + pill(c - 44, 170, c + 44, 258, 44) + "{\\p0}\n");
            a.Append(shape + "\\1c&HFFFFFF&}m " + (c - 13) + " 192 l " + (c + 22) + " 214 l " + (c - 13) + " 236{\\p0}\n");
            a.Append("{\\an8\\pos(" + c + ",280)\\fs56\\b1\\bord0\\shad0\\1c&HF1F1F1&}SimpleTube\n");
            a.Append("{\\an8\\pos(" + c + ",352)\\fs34\\bord0\\shad0\\1c&HAAAAAA&}" + clean(Title) + "\n");
            a.Append("{\\an8\\pos(" + c + ",440)\\fs30\\b1\\bord0\\shad0\\1c&HF1F1F1&}" + s.Resolution + "p, " + s.Fps + " fps\n");
            int bw = 420, x0 = c - bw / 2, done = bw * percent / 100;
            a.Append(shape + "\\1c&H272727&}" + pill(x0, 496, x0 + bw, 508, 6) + "{\\p0}\n");
            if (done >= 12) a.Append(shape + "\\1c&H" + Accent + "&}" + pill(x0, 496, x0 + done, 508, 6) + "{\\p0}\n");
            a.Append("{\\an8\\pos(" + c + ",524)\\fs26\\bord0\\shad0\\1c&HAAAAAA&}" + percent + " %\n");
            a.Append("{\\an2\\pos(" + c + ",680)\\fs24\\bord0\\shad0\\1c&H808080&}" + clean(Stop));
            Send("{\"name\":\"osd-overlay\",\"id\":1,\"format\":\"ass-events\",\"data\":" + Json(a.ToString()) + ",\"res_x\":" + W + ",\"res_y\":720}");
        }
    }

    public partial class MainWindow
    {
        Benchmark benchmark;
#if TEST
        Action<Benchmark, string> benchmarkFinished;     // test mode benchmark: the result instead of the question
#endif
        // alone = started by the installer (--benchmark): no window before, the result asks whether to open the program
        void RunBenchmark(bool alone, string from)
        {
            if (mpv != null || benchmark != null) return;
            // on battery Windows slows the computer down, the result would be lower than it can do
            if (OnBattery() && !Ask(T("bench-battery"), T("bench-run"), T("not-now"))) { if (alone) Exit(); return; }
            if (OnBattery()) from += ", on battery";
            var b = benchmark = new Benchmark(); var h = Hardware.Current;
            b.Title = T("bench-title"); b.Stop = T("bench-stop"); b.Accent = Theme.AccentBgr;
            string cache = Path.Combine(Paths.Data, "cache"), input = Path.Combine(Paths.TempDir, "benchmark-input.conf");
            // only Esc and the right mouse button stop it; other keys and clicks do nothing (no built-in bindings, no default ones)
            File.WriteAllText(input, "ESC quit\nMBTN_RIGHT quit\n");
            int screen = PlaybackScreen();
            var a = new List<string> {
                "--no-config", "--profile=fast", Quote("--osd-font=Segoe UI"), "--vo=gpu", "--framedrop=vo", "--idle=yes", "--force-window=immediate", "--fs", "--ontop",
                "--mute=yes", "--aid=no", "--sid=no", "--keep-open=yes", "--cache=yes", "--demuxer-max-bytes=150MiB", "--demuxer-readahead-secs=40",
                Quote("--title=SimpleTube"), "--screen=" + screen, "--fs-screen=" + screen,
                "--osc=no", "--osd-bar=no", "--osd-playing-msg=", "--input-default-bindings=no", "--input-builtin-bindings=no", Quote("--input-conf=" + input),
                "--cursor-autohide=always", "--window-dragging=no",
                "--load-console=no", "--load-select=no", "--load-commands=no", "--load-stats-overlay=no", "--load-positioning=no", "--load-context-menu=no",
                Quote("--gpu-shader-cache-dir=" + Path.Combine(cache, "mpv")),
                Quote("--script-opts-append=ytdl_hook-ytdl_path=" + Paths.YtDlp),
                Quote("--ytdl-raw-options-append=js-runtimes=deno:" + Paths.Deno),
                Quote("--ytdl-raw-options-append=cache-dir=" + Path.Combine(cache, "yt-dlp")),
                "--ytdl-raw-options-append=ignore-config=",
                Quote("--log-file=" + Paths.InData("mpv-benchmark.log"))
            };
            if (SignIn.SignedIn) a.Add(Quote("--ytdl-raw-options-append=cookies=" + SignIn.CookiesFile));
#if TEST
            a.Add(Environment.GetEnvironmentVariable("SIMPLETUBE_MPV") ?? "");
#endif
            if (!alone) { txtOverlay.Text = T("bench-running"); overlay.Visibility = Visibility.Visible; }
            Files.Log("hardware.log", "Test started: " + h + (h.Driver == "" ? "" : ", " + h.Driver) + "; screen " + h.ScreenHeight + ", cores " + h.Cores);
            new Thread(() =>
            {
                try { b.Run(h, a); } catch (Exception e) { b.Failure = "error"; Files.Error("benchmark: " + e); }
                Win.Dispatcher.BeginInvoke(new Action(() => BenchmarkDone(b, alone, from)));
            }) { IsBackground = true }.Start();
        }

        void BenchmarkDone(Benchmark b, bool alone, string from)
        {
            benchmark = null; overlay.Visibility = Visibility.Collapsed;
            var h = Hardware.Current; var v = Settings.Current;
            // for reports (Feedback.cs): when and from where, also when it did not finish
            v.benchDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); v.benchFrom = from + (b.Failure == null ? "" : ", not finished: " + b.Failure); Settings.Save();
            if (b.Failure != null) Files.Log("hardware.log", "Test not finished (" + from + "): " + b.Failure);
            string text;
            if (b.Failure == "cancelled") text = T("bench-cancelled");
            else if (b.Failure == "youtube") text = T("bench-youtube");
            else if (b.Failure == "network") text = T("bench-network");
            else if (b.Failure == "error") text = T("bench-error");
            else
            {
                // even 480p was not smooth: the lowest quality, decoded by what dropped fewer frames
                var best = b.Best ?? b.Done.Where(s => s.Resolution == 480).OrderBy(s => s.Dropped).FirstOrDefault();
                if (best == null) text = T("bench-error");
                else
                {
                    v.benchCard = h.Card; v.benchResolution = best.Resolution; v.benchFps = best.Fps; v.benchCodec = best.Codec; v.benchDecoding = best.ByCard ? "card" : "cpu";
                    v.autoMaxResolution = 0; v.autoMaxFps = 0;
                    Settings.Save(); h.Choose(); ComputeRange();
                    text = (b.Best == null ? T("bench-weak") : Language.T("bench-result", best.Resolution + "p, " + best.Fps + " fps")) + "\n\n" + T(best.ByCard ? "bench-by-card" : "bench-by-cpu");
                    Files.Log("hardware.log", "Test result: " + best);
                }
            }
            if (settingsPage.Visibility == Visibility.Visible) ShowSettings();
#if TEST
            if (benchmarkFinished != null) { var f = benchmarkFinished; benchmarkFinished = null; f(b, text); return; }
#endif
            if (!alone) { Ask(text, "OK", null); return; }
            if (Ask(text, T("open"), T("close"))) ShowWindow(); else Exit();
        }

        static bool OnBattery()
        {
            try { return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline; }
            catch { return false; }
        }

        // started by the installer: the launcher learns at once that the program works, the window comes only after the test
        public void StartTest()
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += (s, e) => { t.Stop(); Confirm(); RunBenchmark(true, "installer"); };
            t.Start();
        }

        // A test of another graphics card no longer counts; the user is asked whether to test again
        void CheckTestedCard()
        {
            var v = Settings.Current; var h = Hardware.Current;
            if (v.benchCard == "" || v.benchCard == h.Card) return;
            Files.Log("hardware.log", "Another graphics card than at the test: " + v.benchCard + " -> " + h.Card);
            v.benchCard = ""; v.benchResolution = 0; v.benchFps = 0; v.benchCodec = ""; v.benchDecoding = "";
            Settings.Save(); h.Choose(); ComputeRange();
            if (Ask(T("bench-new-card"), T("bench-run"), T("not-now"))) RunBenchmark(false, "new card");
        }
    }
}
