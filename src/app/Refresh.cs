// Looking for new videos in the background (yt-dlp): queries by language (languages.txt), sources from sources.txt, videos similar to favorites, and thumbnails.
// In the modes for children the audience of each video is detected once (Audience in Settings.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace SimpleTube
{
    public class RefreshResult { public Dictionary<string, Video> Catalog; public List<string> Order; public Dictionary<string, string> Audiences; public bool Finished; }

    // YouTube asks "are you a robot" when too much comes from one internet address, and then no video plays without the sign-in.
    // So SimpleTube asks little: a refresh twice a day with a part of the topics (Refresher), and after such a question
    // nothing in the background for some hours (data\youtube-pause.txt, its time is the last question). A video that plays without the sign-in ends the pause.
    public static class YouTubePause
    {
        public const double Hours = 6;
        static string Mark { get { return Paths.InData("youtube-pause.txt"); } }
        public static bool Active
        {
            get { try { return File.Exists(Mark) && Math.Abs((DateTime.Now - File.GetLastWriteTime(Mark)).TotalHours) < Hours; } catch { return false; } }
        }
        public static void Set(string why)
        {
            try { File.WriteAllText(Mark, why); Files.Log("refresh.log", "YouTube wants a sign-in or fewer queries (" + why + "): no refresh for " + Hours + " hours"); } catch { }
        }
        public static void Clear() { try { File.Delete(Mark); } catch { } }
        // the answers of yt-dlp and of YouTube itself
        public static bool Says(string error) { return error != null && (error.IndexOf("not a bot", StringComparison.OrdinalIgnoreCase) >= 0 || error.Contains("HTTP Error 429")); }
        public static bool Says(Exception e)
        {
            var w = e as WebException; var r = w == null ? null : w.Response as HttpWebResponse;
            return r != null && (int)r.StatusCode == 429;
        }
    }

    public class Refresher
    {
        // hours between refreshes; a full catalog gets only a part of the topics each time, with pauses between the queries
        public const double RefreshHours = 12;
        const int FullCatalog = 200, PauseSeconds = 2;
        // audience queries (one for each video) in one refresh, the rest next time
        const int AudienceQueries = 120, AudienceQueriesEmpty = 400;
        int audienceLeft;
        bool full, limited;       // limited = YouTube refused, nothing more is asked
        public bool OnlyAudience;       // the catalog is fresh, only the audience of some videos is missing
        const int MaxVideos = 800;
        // the strict kids mode keeps only about a quarter of the found videos, so it looks for more
        static int PerSource { get { return Settings.Current.kids == 2 ? 80 : Settings.Young ? 50 : 40; } }
        readonly Action<RefreshResult> report;
        readonly List<string> previous;
        readonly string file = Settings.CatalogFile, language = Language.Code;
        readonly Dictionary<string, string> audiences = new Dictionary<string, string>();      // detected audiences of videos in the history
        readonly object sync = new object();
        volatile bool cancelled;
        volatile Process process;
        Dictionary<string, Video> catalog;
        Dictionary<string, WatchRecord> history;
        bool showEarly;       // empty catalog: show videos as soon as their audience is known, not only after each search

        // report is called from a background thread
        public Refresher(List<string> order, Action<RefreshResult> report) { previous = order; this.report = report; }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "refresh" }.Start();
        }
        public void Cancel()
        {
            cancelled = true;
            var p = process;
            if (p != null) try { p.Kill(); } catch { }
        }
        static void Log(string t) { Files.Log("refresh.log", t); }

        void Report(bool ended)
        {
            if (cancelled) return;
            Dictionary<string, string> v; lock (sync) v = new Dictionary<string, string>(audiences);
            report(new RefreshResult { Catalog = new Dictionary<string, Video>(catalog), Order = Picker.Order(catalog, history, previous), Audiences = v, Finished = ended });
        }
        // Save what is known so far, the user may close the application at any time. The file keeps its old time, so the next start continues with the refresh.
        void SaveProgress()
        {
            if (cancelled || catalog.Count == 0) return;
            try
            {
                var time = File.Exists(file) ? File.GetLastWriteTime(file) : new DateTime(2000, 1, 1);
                lock (sync) Files.Write(file, catalog.Values.ToList());
                File.SetLastWriteTime(file, time);
            }
            catch (Exception e) { Log("  saving: " + e.Message); }
        }
        static bool Suitable(Video v) { return Audience.Suitable(v.audience, v.title, v.channel, v.channelId, v.duration); }

        // Find out the audience of videos where it is not known yet
        void DetectAudience(bool includeHistory)
        {
            if (!Settings.Kids || cancelled || limited || audienceLeft <= 0) return;
            var order = new Dictionary<string, int>(); foreach (var id in previous) order[id] = order.Count;
            var id2 = new List<string>();
            if (includeHistory) id2.AddRange(history.Where(h => string.IsNullOrEmpty(h.Value.audience)).OrderByDescending(h => h.Value.Played).Select(h => h.Key));
            int x;
            id2.AddRange(catalog.Values.Where(v => string.IsNullOrEmpty(v.audience) && !id2.Contains(v.id)).OrderBy(v => order.TryGetValue(v.id, out x) ? x : int.MaxValue).Select(v => v.id).ToList());
            if (id2.Count == 0) return;
            id2 = id2.Take(audienceLeft).ToList();
            int done = 0;
            bool paused = YouTubePause.Active;
            int n = Audience.CheckAll(id2, () => cancelled, (id, audience) =>
            {
                lock (sync)
                {
                    Video v; if (catalog.TryGetValue(id, out v)) v.audience = audience;
                    if (history.ContainsKey(id)) audiences[id] = audience;
                    if (++done % 15 != 0) return;
                    SaveProgress();
                }
                if (showEarly) Report(false);
            }, showEarly ? 3 : 1, showEarly ? 200 : 500);
            audienceLeft -= n;
            if (!paused && YouTubePause.Active) limited = true;
            Log("  audience detected for " + n + " of " + id2.Count + " videos" + (Audience.Unavailable ? " (the YouTube mark cannot be recognized, words in the title decide)" : ""));
        }

        string YtDlp(string arguments, out int exitCode)
        {
            var psi = new ProcessStartInfo(Paths.YtDlp, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Files.Utf8, StandardErrorEncoding = Files.Utf8, WorkingDirectory = Paths.Data
            };
            using (var p = Process.Start(psi))
            {
                process = p;
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }      // do not slow down scrolling or playback
                if (cancelled) try { p.Kill(); } catch { }
                var errors = p.StandardError.ReadToEndAsync();
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                process = null;
                exitCode = p.ExitCode;
                string e = errors.Result.Trim();
                if (YouTubePause.Says(e) && arguments.Contains("--flat-playlist")) { limited = true; YouTubePause.Set("search"); }
                if (e.Length > 0 && !cancelled) Log("  error: " + string.Join(" ", e.Split('\n').Take(2)).Replace("\r", ""));
                return output;
            }
        }

        static readonly string[] live = { "is_live", "is_upcoming", "post_live" };
        // Videos of a search, a channel or a playlist, without live streams, short clips and endless loops
        List<Video> List(string address, int count, string source)
        {
            int exitCode; var list = new List<Video>();
            string v = YtDlp(string.Format("--ignore-config --cache-dir \"{0}\" --encoding utf-8 --js-runtimes \"deno:{1}\" --extractor-args \"youtube:lang={4}\" --flat-playlist --playlist-end {2} --ignore-errors --no-warnings " +
                "--print \"%(id)s\t%(duration)s\t%(channel,playlist_channel)s\t%(channel_id,playlist_channel_id)s\t%(live_status)s\t%(title)s\" \"{3}\"",
                Path.Combine(Paths.Data, @"cache\yt-dlp"), Paths.Deno, count, address.Replace("\"", ""), language == "zh" ? "zh-CN" : language), out exitCode);
            foreach (var r in v.Split('\n'))
            {
                var c = r.TrimEnd('\r').Split(new[] { '\t' }, 6);
                if (c.Length < 6 || c[0].Length != 11 || live.Contains(c[4])) continue;
                double length; double.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out length);
                if (length < 150 || length > 4 * 3600) continue;       // no short clips or endless loops
                // the videos of a channel's page name it only as the playlist's; a video of several channels together has no channel id (NA)
                list.Add(new Video { id = c[0], title = c[5], channel = c[2], channelId = c[3] == "NA" ? "" : c[3], duration = (int)length, source = source, added = DateTime.Now.ToString("o") });
            }
            if (exitCode != 0 && list.Count == 0) throw new WebException("yt-dlp ended with " + exitCode);
            return list;
        }
        void Find(string address, int count, string source, bool onlyLanguage)
        {
            if (cancelled || limited) return;
            if (full && !Files.Wait(PauseSeconds, () => cancelled)) return;
            int found = 0;
            List<Video> list;
            try { list = List(address, count, source); } catch (WebException) { list = new List<Video>(); }
            foreach (var n in list)
            {
                if (onlyLanguage && !Picker.InLanguage(n)) continue;
                found++;
                Video s;
                if (catalog.TryGetValue(n.id, out s))
                {
                    s.title = n.title; if (Weight(source) > Weight(s.source)) s.source = source;
                    if (Paths.NoChannel(s.channelId) && !Paths.NoChannel(n.channelId)) { s.channel = n.channel; s.channelId = n.channelId; }     // read before without it
                }
                else catalog[n.id] = n;
            }
            Log(string.Format("  {0} videos: {1}", found, address));
            DetectAudience(false);
            if (found > 0) SaveProgress();
            // new videos are offered after each search: the user may be waiting at the end of the list
            if (found > 0) Report(false);
        }
        static int Weight(string z) { return z == "similar" ? 2 : z == "source" ? 1 : 0; }
        // Young: older children know some English or read subtitles, so videos in other languages stay (those in the chosen language come first, Picker.Order)
        void Search(string query, string source) { Find("ytsearch" + PerSource + ":" + query, PerSource, source, !Settings.Young); }

        // The search page (Search.cs): videos for what the user wrote, in the modes for children with their audience detected.
        // Throws WebException when nothing could be loaded. Called from a background thread.
        // known = audiences found before, YouTube is not asked about these videos again
        public static List<Video> SearchNow(string query, int count, IDictionary<string, string> known = null)
        {
            var list = new Refresher(new List<string>(), x => { }).List("ytsearch" + count + ":" + query.Replace(":", " "), count, "search");
            if (Settings.Kids)
            {
                var byId = list.GroupBy(v => v.id).ToDictionary(g => g.Key, g => g.First());
                string a;
                if (known != null) foreach (var v in byId.Values) if (known.TryGetValue(v.id, out a)) v.audience = a;
                Audience.CheckAll(byId.Values.Where(v => string.IsNullOrEmpty(v.audience)).Select(v => v.id).ToList(), () => false, (id, audience) => { lock (byId) byId[id].audience = audience; }, 3, 0);
            }
            return list;
        }

        // Name of the show from the title: the part before | • - ( : and emoji, at most 5 words
        static string ShowName(string title)
        {
            string t = Regex.Split(title ?? "", @"[|•\(\[:–—]| - ")[0];
            var words = Regex.Replace(t, @"[^\p{L}\p{N} ]", " ").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length < 2 ? null : string.Join(" ", words.Take(5));
        }

        void Run()
        {
            try
            {
                Log("Refresh starts: " + Path.GetFileName(file) + (OnlyAudience ? ", only the audience" : ""));
                catalog = Database.ReadCatalog(file);
                history = Database.ReadHistory();
                showEarly = catalog.Values.Count(Suitable) < 30;
                full = catalog.Values.Count(Suitable) >= FullCatalog;
                audienceLeft = showEarly ? AudienceQueriesEmpty : AudienceQueries;
                DetectAudience(true);
                SaveProgress();
                if (OnlyAudience) { Report(true); return; }
                if (audiences.Count > 0 || showEarly) Report(false);
                // YouTube changes often, so update yt-dlp once a day
                string updatesDir = Paths.InData("yt-dlp-update.txt");
                if (!File.Exists(updatesDir) || (DateTime.Now - File.GetLastWriteTime(updatesDir)).TotalHours > 20)
                {
                    int exitCode; string v = YtDlp("--ignore-config --encoding utf-8 -U", out exitCode).Trim().Split('\n').Last().Trim();
                    if (exitCode != 0 && Files.FirewallWait > 0 && Files.Wait(Files.FirewallWait, () => cancelled))
                    {
                        Log("yt-dlp -U failed, trying again");
                        v = YtDlp("--ignore-config --encoding utf-8 -U", out exitCode).Trim().Split('\n').Last().Trim();
                    }
                    Log("yt-dlp -U: " + v);
                    if (exitCode == 0 && !cancelled) File.WriteAllText(updatesDir, v);
                }

                var queries = Language.T(Settings.Young ? "search-young" : Settings.Senior ? "search-senior" : "search").Split(';').Select(q => q.Trim()).ToList();
                if (Settings.Young && Language.Code != "en") queries.AddRange(Language.All["en"]["search-young"].Split(';').Select(q => q.Trim()));       // and the English topics
                // a full catalog needs only a few topics each time, others the next time
                var random = new Random();
                Func<IEnumerable<string>, int, List<string>> some = (all, n) => full ? all.OrderBy(q => random.Next()).Take(n).ToList() : all.ToList();
                foreach (var q in some(queries, 3)) Search(q, "search");
                // full-length fairy tales for children (Audience.Suitable lets them into the Kids mode)
                if (Settings.Kids) foreach (var q in some(Language.T("fairy-tales").Split(';').Select(q => q.Trim()).Where(q => q.Length > 0), 1)) Search(q, "fairy");
                // channels a parent allowed in the Kids mode
                if (Settings.Kids && !Settings.Young) foreach (var k in some(AllowedChannels.Ids, 3)) Find("https://www.youtube.com/channel/" + k + "/videos", 30, "source", false);
                // what the user often searches for (Interests.cs)
                foreach (var q in some(Interests.Top(4), 2)) { Log("learned: " + q); Search(q, "learned"); }
                foreach (var r0 in File.ReadAllLines(Path.Combine(Paths.AppDir, "sources.txt"), Files.Utf8))
                {
                    var m = Regex.Match(r0.Trim(), @"^(\w+)\s*:\s*(.+)$");
                    if (!m.Success || r0.TrimStart().StartsWith("#")) continue;
                    string h = m.Groups[2].Value.Trim();
                    switch (m.Groups[1].Value.ToLowerInvariant())
                    {
                        case "search": Search(h, "search"); break;
                        case "channel":
                            h = h.TrimEnd('/');
                            Find(Regex.IsMatch(h, "/(videos|streams|playlists)$") ? h : h + "/videos", 30, "source", false); break;
                        case "playlist": Find(h, 100, "source", false); break;
                        case "video": Find(h, 1, "source", false); break;
                    }
                }

                // similar videos: channels and shows of the favorites
                foreach (var v in audiences) history[v.Key].audience = v.Value;
                var favorites = history.Values.Where(z => z.plays > 0 && z.ForThisMode && Audience.Suitable(z.audience, z.title, z.channel, z.channelId, z.duration)).OrderByDescending(z => z.Preference()).Take(6).ToList();
                foreach (var k in some(favorites.Select(z => z.channelId).Where(x => !Paths.NoChannel(x)).Distinct().Take(3), 2))
                    Find("https://www.youtube.com/channel/" + k + "/videos", 30, "similar", false);
                var shows = favorites.Select(z => ShowName(z.title)).Where(x => x != null).Distinct().Take(3).ToList();
                foreach (var p in some(shows, 1)) Search(p, "similar");

                // widening the offer: shows of a few random videos
                foreach (var p in catalog.Values.Where(v => Suitable(v) && Picker.InLanguage(v)).OrderBy(v => random.Next()).Take(12)
                    .Select(v => ShowName(v.title)).Where(x => x != null && !shows.Contains(x)).Distinct().Take(full ? 1 : 3).ToList()) Search(p, "search");
                if (cancelled) return;

                // remove the oldest videos that were never played, first those that are not offered anyway
                foreach (var v in catalog.Values.Where(v => !history.ContainsKey(v.id)).OrderBy(v => Suitable(v) ? 1 : 0).ThenBy(v => WatchRecord.ParseTime(v.added)).Take(Math.Max(0, catalog.Count - MaxVideos)).ToList())
                {
                    catalog.Remove(v.id);
                    try { File.Delete(Path.Combine(Paths.Thumbnails, v.id + ".jpg")); } catch { }
                }
                if (catalog.Count > 0) Files.Write(file, catalog.Values.ToList());
                Log("Catalog: " + catalog.Count + " videos, suitable " + catalog.Values.Count(Suitable));
                Report(true);

                // pictures in advance, so that they are already on the disk when scrolling
                foreach (var v in catalog.Values.Where(Suitable).OrderByDescending(v => WatchRecord.ParseTime(v.added)).ToList()) { if (cancelled) return; ThumbnailStore.Download(v.id); }
            }
            catch (Exception e) { Log("ERROR: " + e); if (catalog != null) Report(true); else report(null); }
        }
    }

    public static class ThumbnailStore
    {
        // Returns the path of the thumbnail (320x180), downloads a missing one; null = cannot be downloaded
        public static string Download(string id)
        {
            string f = Path.Combine(Paths.Thumbnails, id + ".jpg");
            if (File.Exists(f)) return f;
            string tmp = f + "." + Thread.CurrentThread.ManagedThreadId + ".tmp";
            try
            {
#if TEST
                TestNet.Download("https://i.ytimg.com/vi/" + id + "/mqdefault.jpg", tmp);
#else
                using (var wc = new WebClient()) wc.DownloadFile("https://i.ytimg.com/vi/" + id + "/mqdefault.jpg", tmp);
#endif
                if (!File.Exists(f)) File.Move(tmp, f); else File.Delete(tmp);
                return f;
            }
            catch { try { File.Delete(tmp); } catch { } return File.Exists(f) ? f : null; }
        }
    }
}
