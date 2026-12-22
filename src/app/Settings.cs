// User settings (data\settings.json), translations (languages.txt) and detection whether a video is for children.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace SimpleTube
{
    public class Settings
    {
        public string language = "";           // "" = as in Windows
        public string theme = "auto";          // auto = as in Windows, dark, light
        public string startup = "tray";        // how to start with Windows: maximized, minimized, tray (next to the clock)
        public string accent = "red";
        public string screen = "";             // the screen for videos (\\.\DISPLAY2), "" = the screen of the window          // the accent color, one of Theme.Accents
        public int kids = 0;                   // modes by age: 0 Unrestricted, 1 Young (what YouTube's restricted mode allows, nothing for the smallest), 2 Kids (only videos marked as made for kids), 3 Senior (unrestricted, topics for seniors)
        public bool limitsShown = false;       // the first start in a mode the installer chose opened Settings > Limits (the mode and the parental lock), once
        public string dxva2Seen = "", dxva2Card = "";       // how DXVA2 played last (dxva2 directly, dxva2-copy copied back) and on which graphics card (Hardware.Dxva2Name)
        public bool youngSearch = false;       // the search page in the Young mode, turned on by a parent
        public bool kidsSearch = false;        // the same in the Kids mode
        public int columns = 0;                // pictures in a row, 0 = by the screen width
        public int resolution = 0, fps = 0;                // 0 and "auto" = by what the computer can do (Hardware.cs)
        public string codec = "auto", decoding = "auto";
        public bool signInAdult = true;          // with the YouTube sign-in also videos for adults (only in Unrestricted and Senior, SignIn.cs)
        public int autoMaxResolution = 0, autoMaxFps = 0;  // lowered automatically when videos stutter (0 = no limit); only "auto" values follow them
        // the result of the test of this computer (Benchmark.cs), valid for this graphics card and driver only (Hardware.Card); "card" or "cpu" decoded
        public string benchCard = "", benchCodec = "", benchDecoding = "";
        public string benchDate = "", benchFrom = "";      // when and from where the last test ran: "installer", "settings", "new card"; also a test that did not finish
        public int benchResolution = 0, benchFps = 0;
        public int format = 1;                             // version of this file, for future conversions

        public static readonly int[] Resolutions = { 480, 720, 1080, 1440, 2160 }, FrameRates = { 30, 60 };
        public static readonly string[] Codecs = { "h264", "vp9", "av1" }, Decodings = { "d3d11", "dxva2", "cpu" };

        public static Settings Current = new Settings();
        static string FilePath { get { return Paths.InData("settings.json"); } }
        public static void Load()
        {
            var v = Files.Read<Settings>(FilePath) ?? new Settings();
            var d = new Settings();
            if (v.language == null || (v.language != "" && !Language.All.ContainsKey(v.language))) v.language = "";
            if (v.theme != "light" && v.theme != "dark") v.theme = d.theme;
            if (!Theme.Accents.Any(a => a[0] == v.accent)) v.accent = d.accent;
            if (v.screen == null) v.screen = "";
            if (v.startup != "maximized" && v.startup != "minimized") v.startup = d.startup;
            if (v.kids < 0 || v.kids > 3) v.kids = d.kids;
            if (!Resolutions.Contains(v.resolution)) v.resolution = 0;
            if (!FrameRates.Contains(v.fps)) v.fps = 0;
            if (!Codecs.Contains(v.codec)) v.codec = "auto";
            if (!Decodings.Contains(v.decoding)) v.decoding = "auto";
            if (!Resolutions.Contains(v.autoMaxResolution)) v.autoMaxResolution = 0;
            if (!FrameRates.Contains(v.autoMaxFps)) v.autoMaxFps = 0;
            if (v.benchCard == null || !Resolutions.Contains(v.benchResolution)) { v.benchCard = ""; v.benchResolution = 0; }
            if (v.benchCodec == null) v.benchCodec = "";
            if (v.benchDecoding == null) v.benchDecoding = "";
            if (v.benchDate == null) v.benchDate = "";
            if (v.benchFrom == null) v.benchFrom = "";
            Current = v;
        }
        public static void Save() { try { Files.Write(FilePath, Current); } catch (Exception e) { Files.Error("settings: " + e.Message); } }
        // the modes for children (Kids, Young); Senior is unrestricted with its own topics
        public static bool Kids { get { return Current.kids == 1 || Current.kids == 2; } }
        public static bool Young { get { return Current.kids == 1; } }
        public static bool Senior { get { return Current.kids == 3; } }
        // part of the names of the files that each mode has for itself
        public static string ModeSuffix { get { return SuffixOf(Current.kids); } }
        public static string SuffixOf(int kids) { return kids == 1 ? "-young" : kids == 2 ? "-kids" : kids == 3 ? "-senior" : ""; }
        // Each language and mode has its own catalog of videos
        public static string CatalogFile { get { return Paths.InData("catalog-" + Language.Code + ModeSuffix + ".json"); } }

        // Format selection for yt-dlp: first the chosen codec, and if the video does not have it, anything up to the chosen resolution
        public string Format()
        {
            int r = resolution > 0 ? resolution : Hardware.Current.Resolution, f = fps > 0 ? fps : Hardware.Current.Fps;
            string c = codec != "auto" ? codec : Hardware.Current.Codec;
            string v = "[height<=" + r + "]", h = v + "[fps<=" + f + "]", k = c == "h264" ? "[vcodec^=avc1]" : c == "vp9" ? "[vcodec^=vp]" : "[vcodec^=av01]";
            return "bv*" + k + h + "+ba/b" + k + h + "/bv*" + h + "+ba/bv*" + v + "+ba/b";
        }
        // automatic: Direct3D 11, for old drivers without it (Hardware.OnlyDxva2) DXVA2 with the frames kept in the card, which spares the processor; copied back as the last way
        // mpv tries them in this order. DXVA2 is one choice: without copying the frames back when the card and its driver can (dxva2),
        // otherwise with copying (dxva2-copy); the report says which one played (FRAMES in player.lua)
        // after the test of this computer automatic is what played better there, the card or the processor
        public string Hwdec()
        {
            var h = Hardware.Current;
            if (decoding == "auto") return h.Tested && benchDecoding == "cpu" ? "no" : h.AutoHwdec;
            return decoding == "d3d11" ? "d3d11va" : decoding == "dxva2" ? "dxva2,dxva2-copy" : "no";
        }
    }

    public static class Language
    {
        public static readonly Dictionary<string, Dictionary<string, string>> All = Read();
        static Dictionary<string, Dictionary<string, string>> Read()
        {
            var v = new Dictionary<string, Dictionary<string, string>>(); Dictionary<string, string> j = null;
            using (var r = new StreamReader(Path.Combine(Paths.AppDir, "languages.txt"), Files.Utf8))
                for (string s; (s = r.ReadLine()) != null; )
                {
                    if (s.Length == 0 || s[0] == '#') continue;
                    if (s[0] == '[') { v[s.Trim('[', ']', ' ')] = j = new Dictionary<string, string>(); continue; }
                    int i = s.IndexOf(" = ");
                    if (i > 0) j[s.Substring(0, i).Trim()] = s.Substring(i + 3).Trim().Replace("\\n", "\n");
                }
            return v;
        }
        // By the display language of Windows; unknown language = English
        public static string FromWindows()
        {
            string k = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return All.ContainsKey(k) ? k : "en";
        }
        public static string Code { get { return Settings.Current.language == "" ? FromWindows() : Settings.Current.language; } }
        public static string T(string key)
        {
            string s;
            if (!All[Code].TryGetValue(key, out s)) s = All["en"][key];
            int i = s.IndexOf(" || ");
            return i < 0 ? s : Settings.Kids ? s.Substring(i + 4) : s.Substring(0, i);
        }
        public static string T(string key, object value) { return T(key).Replace("{0}", value.ToString()); }
        public static IEnumerable<string> Keys { get { return All["en"].Keys; } }
        public static bool RightToLeft { get { return Code == "ar"; } }        // written from right to left
        public static CultureInfo Culture { get { return CultureInfo.GetCultureInfo(T("culture")); } }
    }

    // Who a video is for, according to YouTube. A query for the page of the video in the restricted mode:
    //   kids        the author marked the video as made for kids (YouTube offers YouTube Kids next to it)
    //   restricted  the restricted mode does not allow it (adults, violence, older children)
    //   general     the others
    public static class Audience
    {
        static readonly string[] samples = { "Jt3cs2j8JqI", "xWhLrY3m3B4", "G2IGcYz0k94" };     // videos certainly marked as made for kids
        // YouTube changed its pages and the mark cannot be recognized: only the words in the title decide
        public static volatile bool Unavailable;

        static string Detect(string id)
        {
            const string url = "https://www.youtube.com/youtubei/v1/next?prettyPrint=false";
            string body = "{\"context\":{\"client\":{\"clientName\":\"WEB\",\"clientVersion\":\"2.20261217.00.00\",\"hl\":\"en\"},\"user\":{\"enableSafetyMode\":true}},\"videoId\":\"" + id + "\"}";
            string t;
#if TEST
            t = TestNet.Post(url, body);
#else
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.Method = "POST"; q.ContentType = "application/json"; q.Timeout = q.ReadWriteTimeout = 20000;
            q.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            var b = Files.Utf8.GetBytes(body);
            using (var s = q.GetRequestStream()) s.Write(b, 0, b.Length);
            using (var o = q.GetResponse()) using (var r = new StreamReader(o.GetResponseStream(), Files.Utf8)) t = r.ReadToEnd();
#endif
            if (!t.Contains("\"responseContext\"")) throw new Exception("unexpected response");
            if (!t.Contains("\"videoPrimaryInfoRenderer\"")) return "restricted";
            return t.Contains("YouTube Kids") ? "kids" : "general";
        }

        static DateTime recognized = DateTime.MinValue;      // when the samples were last recognized, they are not asked for before each search again

        // Calls done from several threads (parallel), each waits (pause, milliseconds) after a video. Returns the number of detected videos.
        public static int CheckAll(IList<string> videos, Func<bool> stop, Action<string, string> done, int parallel, int pause)
        {
            if (videos.Count == 0) return 0;
            int failures = 0; bool ok = (DateTime.Now - recognized).TotalHours < 6;
            if (!ok) foreach (var v in samples)
            {
                try { if (Detect(v) == "kids") { ok = true; recognized = DateTime.Now; break; } }
                catch (Exception e)
                {
                    if (++failures == samples.Length) Files.Error("audience detection: " + e.Message);
                    else if (e is WebException && Files.FirewallWait > 0 && !Files.Wait(Files.FirewallWait, stop)) break;
                }
            }
            Unavailable = !ok;
            if (!ok) return 0;
            int next = -1, n = 0, missing = 0;
            var threads = Enumerable.Range(0, parallel).Select(x => new Thread(() =>
            {
                for (int i; (i = Interlocked.Increment(ref next)) < videos.Count && !stop() && missing < 10; )
                    try { done(videos[i], Detect(videos[i])); Interlocked.Increment(ref n); if (pause > 0) Thread.Sleep(pause); }
                    catch (Exception e) { if (YouTubePause.Says(e)) { missing = 10; YouTubePause.Set("audience"); } else Interlocked.Increment(ref missing); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "audience" }).ToList();
            threads.ForEach(t => t.Start()); threads.ForEach(t => t.Join());
            return n;
        }

        // May the video be offered in the current mode?
        //   Kids   only videos marked as made for kids
        //   Young  what YouTube's restricted mode allows, without videos for the smallest (little-words) and without young-block words
        // When the mark cannot be recognized, only words decide, and Young becomes stricter, not looser.
        // channels a parent allowed (AllowedChannels) in the Kids mode
        // full-length fairy tales in the Kids mode: YouTube rarely marks films as made for kids, but the restricted mode allows them
        const int FairyTaleSeconds = 45 * 60;
        public static bool Suitable(string audience, string title, string channel, string channelId, int duration)
        {
            string t = title + " " + channel;
            if (BlockedWords.Matches(t)) return false;      // own words of a parent, in every mode
            if (!Settings.Kids) return true;
            if (!Settings.Young)
                return audience == "kids" || (string.IsNullOrEmpty(audience) && Unavailable && Picker.LooksForKids(t))
                    || (audience == "general" && duration >= FairyTaleSeconds && Picker.FairyTale(title) && !Picker.Blocked(t))
                    || (audience == "general" && AllowedChannels.Contains(channelId) && !Picker.Blocked(t));      // channels a parent allowed
            if (Picker.ForLittleOnes(t) || Picker.Blocked(t)) return false;
            if (string.IsNullOrEmpty(audience)) return Unavailable && Picker.LooksForKids(t);
            return audience == "kids" || audience == "general";
        }
    }
}
