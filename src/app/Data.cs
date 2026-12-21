// Paths, application data and choosing of videos.
// Layout of the portable folder:
//   SimpleTube.exe   launcher and updates (see src\launcher)
//   app\<version>\            the application itself, each version in its own folder
//   tools\mpv\<version>\      the player; deno and yt-dlp likewise
//   data\                     history, catalogs, thumbnails, settings, temporary files; updates never touch it
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SimpleTube
{
    public static class Paths
    {
        public static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static readonly string Root = Environment.GetEnvironmentVariable("SIMPLETUBE_ROOT") ?? Path.GetDirectoryName(Path.GetDirectoryName(AppDir));
        public static readonly string Data = Path.Combine(Root, "data");
        public static readonly string Thumbnails = Path.Combine(Data, "thumbnails");
        public static readonly string UpdatesDir = Path.Combine(Data, "updates");
        public static readonly string TempDir = Path.Combine(Data, "temp");
        // the version of a tool is chosen at start, a newer downloaded one is used next time
        public static readonly string Mpv = Program("mpv");
        public static readonly string Deno = Program("deno");
        public static readonly string YtDlp = Program("yt-dlp");      // it also updates itself inside its folder (Refresh.cs), because YouTube changes often
        public static readonly string MyVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        // users see two numbers (0.13); the third is only for the updater and stays 0 (older versions may have another)
        public static string Shown(string version) { return version.EndsWith(".0") ? version.Substring(0, version.Length - 2) : version; }

        // Tell the launcher that the application works (see Launcher.cs)
        public static void ReportReady()
        {
            string f = Environment.GetEnvironmentVariable("SIMPLETUBE_READY");
            if (!string.IsNullOrEmpty(f)) File.WriteAllText(f, "");
        }
        // Downloaded newer version of the application that waits for the next start; null = none
        public static string PendingVersion()
        {
            return Versions("app").FirstOrDefault(x => Version.Parse(x) > Version.Parse(MyVersion) && !File.Exists(Path.Combine(UpdatesDir, "broken-" + x + ".txt")));
        }

        public static string DirOf(string component) { return component == "app" ? Path.Combine(Root, "app") : Path.Combine(Root, "tools", component); }
        // Installed versions of a component, newest first
        public static List<string> Versions(string component)
        {
            Version v; string s = DirOf(component), exe = component == "app" ? "component.json" : component + ".exe";
            if (!Directory.Exists(s)) return new List<string>();
            return Directory.GetDirectories(s).Select(Path.GetFileName).Where(x => Version.TryParse(x, out v) && File.Exists(Path.Combine(s, x, exe))).OrderByDescending(x => Version.Parse(x)).ToList();
        }
        public static string Program(string component) { return Path.Combine(DirOf(component), Versions(component).FirstOrDefault() ?? "0", component + ".exe"); }

        public static string InData(string name) { return Path.Combine(Data, name); }
        // older catalogs and history keep NA for videos of several channels together
        public static bool NoChannel(string id) { return string.IsNullOrEmpty(id) || id == "NA"; }

        public static void Prepare()
        {
            foreach (var d in new[] { Data, Thumbnails, UpdatesDir, TempDir }) Directory.CreateDirectory(d);
            // leftovers of the previous run (yt-dlp unpacks itself into the temporary folder)
            foreach (var d in Directory.GetDirectories(TempDir)) try { Directory.Delete(d, true); } catch { }
            foreach (var f in Directory.GetFiles(TempDir)) try { File.Delete(f); } catch { }
            // started programs must not store anything in the user's profile
            Environment.SetEnvironmentVariable("TEMP", TempDir);
            Environment.SetEnvironmentVariable("TMP", TempDir);
            Environment.SetEnvironmentVariable("DENO_DIR", Path.Combine(Data, @"cache\deno"));
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(Data, "cache"));
        }
    }

    public static class Files
    {
        public static readonly Encoding Utf8 = new UTF8Encoding(false);
        static readonly object sync = new object();

        public static void Log(string file, string text)
        {
            try
            {
                lock (sync)
                {
                    string f = Paths.InData(file);
                    if (File.Exists(f) && new FileInfo(f).Length > 500 * 1024) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine, Utf8);
                }
            }
            catch { }
        }
        public static void Error(string text) { Log("errors.log", text); }
        // For development: a firewall that asks about the first connection of a program blocks it before the user answers.
        // SIMPLETUBE_FIREWALL_WAIT=<seconds> tries a failed connection again after that time. Off (0) by default, to stay fast.
        public static readonly int FirewallWait = ReadFirewallWait();
        static int ReadFirewallWait()
        {
            int s;
            // also from the settings of the user: a program started from an older window does not have the variable
            string v = Environment.GetEnvironmentVariable("SIMPLETUBE_FIREWALL_WAIT") ?? Environment.GetEnvironmentVariable("SIMPLETUBE_FIREWALL_WAIT", EnvironmentVariableTarget.User);
            return int.TryParse(v, out s) && s > 0 ? Math.Min(s, 120) : 0;
        }
        // Returns false when stopped.
        public static bool Wait(int seconds, Func<bool> stop)
        {
            for (int i = 0; i < seconds * 4; i++) { if (stop()) return false; System.Threading.Thread.Sleep(250); }
            return !stop();
        }

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        // A damaged file (e.g. after a power cut while writing) is replaced by the previous copy .bak
        public static T Read<T>(string f) where T : class
        {
            foreach (var x in new[] { f, f + ".bak" })
            {
                if (!File.Exists(x)) continue;
                try { var v = Json().Deserialize<T>(File.ReadAllText(x, Utf8)); if (v != null) return v; }
                catch (Exception e) { Error("cannot read " + Path.GetFileName(x) + ": " + e.Message); }
            }
            return null;
        }
        public static void Write(string f, object data)
        {
            string tmp = f + ".tmp";
            File.WriteAllText(tmp, Json().Serialize(data), Utf8);
            if (File.Exists(f)) File.Replace(tmp, f, f + ".bak"); else File.Move(tmp, f);
        }
    }

    public class Video
    {
        public string id, title, channel, channelId, source, added, audience;      // audience: see Settings.cs
        public int duration;
    }

    public class WatchRecord
    {
        public int plays, completes, watchedSec, duration, position;
        public string lastPlayed, lastCompleted, title, channel, channelId, audience;
        public bool? unfinished;
        public bool kids;
        public int mode = -1;        // Settings.kids when played; -1 in older records, which know only kids

        // Each mode has its own favorites, so that fairy tales do not decide what adults or older children are offered
        [ScriptIgnore] public bool ForThisMode { get { return (mode >= 0 ? mode : kids ? 2 : 0) == Settings.Current.kids; } }

        [ScriptIgnore] public DateTime Played { get { return ParseTime(lastPlayed); } }
        [ScriptIgnore] public DateTime Completed { get { return ParseTime(lastCompleted); } }
        public static DateTime ParseTime(string s)
        {
            DateTime d;
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d) ? d : DateTime.MinValue;
        }

        // Plays and completions, completions weigh more; half-life of 30 days since the last play
        public double Preference()
        {
            double days = Played == DateTime.MinValue ? 0 : Math.Max(0, (DateTime.Now - Played).TotalDays);
            return (plays + 2.0 * completes) * Math.Pow(0.5, days / 30);
        }
    }

    // names: id -> title of the video or name of the channel, for the Overview (hidden before 0.21 have none)
    public class HiddenFile { public List<string> videos = new List<string>(); public List<string> channels = new List<string>(); public Dictionary<string, string> names = new Dictionary<string, string>(); }

    public class HiddenItems
    {
        public readonly HashSet<string> Videos = new HashSet<string>();
        public readonly HashSet<string> Channels = new HashSet<string>();
        public readonly Dictionary<string, string> Names = new Dictionary<string, string>();
        static string FilePath { get { return Paths.InData("hidden.json"); } }
        public static HiddenItems Read()
        {
            var s = new HiddenItems(); var z = Files.Read<HiddenFile>(FilePath);
            if (z == null) return s;
            foreach (var x in z.videos ?? new List<string>()) if (!string.IsNullOrEmpty(x)) s.Videos.Add(x);
            foreach (var x in z.channels ?? new List<string>()) if (!string.IsNullOrEmpty(x)) s.Channels.Add(x);
            foreach (var x in z.names ?? new Dictionary<string, string>()) if (s.Videos.Contains(x.Key) || s.Channels.Contains(x.Key)) s.Names[x.Key] = x.Value;
            return s;
        }
        public void Save()
        {
            foreach (var k in Names.Keys.Where(k => !Videos.Contains(k) && !Channels.Contains(k)).ToList()) Names.Remove(k);
            Files.Write(FilePath, new HiddenFile { videos = Videos.ToList(), channels = Channels.ToList(), names = Names });
        }
        public bool Allows(string id, string channel) { return !Videos.Contains(id) && (Paths.NoChannel(channel) || !Channels.Contains(channel)); }
    }

    // Words a parent manages in the Overview (data\blocked-words.json):
    //   own: videos with them in the title or the channel name are never offered, in any mode (also inside longer words)
    //   off: words of the built-in young-block lists (languages.txt) that no longer block in Kids and Young
    public class BlockedFile { public List<string> own = new List<string>(); public List<string> off = new List<string>(); }

    public static class BlockedWords
    {
        static BlockedFile data; static Regex own;
        static string FilePath { get { return Paths.InData("blocked-words.json"); } }
        static BlockedFile Data
        {
            get
            {
                if (data != null) return data;
                data = Files.Read<BlockedFile>(FilePath) ?? new BlockedFile();
                if (data.own == null) data.own = new List<string>();
                if (data.off == null) data.off = new List<string>();
                return data;
            }
        }
        public static List<string> Own { get { return Data.own.ToList(); } }
        public static List<string> Off { get { return Data.off.ToList(); } }
        public static bool Matches(string text)
        {
            if (Data.own.Count == 0) return false;
            if (own == null) own = new Regex(string.Join("|", Data.own.Select(Regex.Escape)), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return own.IsMatch(text ?? "");
        }
        public static bool AddOwn(string word)
        {
            word = Regex.Replace((word ?? "").Trim(), @"\s+", " ");
            if (word.Length < 2 || Data.own.Any(w => string.Equals(w, word, StringComparison.CurrentCultureIgnoreCase))) return false;
            Data.own.Add(word); Save(); return true;
        }
        public static void RemoveOwn(string word) { Data.own.Remove(word); Save(); }
        public static void SetOff(string word, bool off)
        {
            Data.off.Remove(word); if (off) Data.off.Add(word);
            Save(); Picker.ReadBlockedWords();
        }
        static void Save() { own = null; Files.Write(FilePath, Data); }

        // the alternatives of a pattern of languages.txt: "a|b(c|d)|e" -> a, b(c|d), e
        public static List<string> Split(string pattern)
        {
            var r = new List<string>(); int depth = 0, start = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c == '\\') { i++; continue; }
                if (c == '(' || c == '[') depth++;
                else if ((c == ')' || c == ']') && depth > 0) depth--;
                else if (c == '|' && depth == 0) { r.Add(pattern.Substring(start, i - start)); start = i + 1; }
            }
            r.Add(pattern.Substring(start));
            return r.Where(x => x.Length > 0).ToList();
        }
        // how an alternative is shown: \bguns?\b -> guns?, 18\+ -> 18+
        public static string Shown(string alternative) { return Regex.Replace(Regex.Replace(alternative.Replace("\\b", ""), @"\\(.)", "$1"), @"(?<=\p{L})\?", ""); }
    }

    // Channels a parent allowed in the Kids mode (right-click on a video in another mode): their videos for everyone
    // (YouTube's restricted mode allows them) are offered there too, without young-block words. Many toy channels (Lego) are not marked as made for kids.
    public static class AllowedChannels
    {
        static Dictionary<string, string> channels;      // id: name
        static string FilePath { get { return Paths.InData("kids-channels.json"); } }
        static Dictionary<string, string> All { get { return channels ?? (channels = Files.Read<Dictionary<string, string>>(FilePath) ?? new Dictionary<string, string>()); } }
        public static bool Contains(string id) { return !Paths.NoChannel(id) && All.ContainsKey(id); }
        public static List<string> Ids { get { return All.Keys.ToList(); } }
        public static void Add(string id, string name) { All[id] = name ?? ""; Files.Write(FilePath, All); }
        public static void Remove(string id) { All.Remove(id); Files.Write(FilePath, All); }
    }

    public static class Database
    {

        public static string HistoryFile { get { return Paths.InData("history.json"); } }

        public static Dictionary<string, Video> ReadCatalog(string file)
        {
            var k = new Dictionary<string, Video>();
            foreach (var v in Files.Read<List<Video>>(file) ?? new List<Video>()) if (v != null && !string.IsNullOrEmpty(v.id)) k[v.id] = v;
            return k;
        }
        public static Dictionary<string, WatchRecord> ReadHistory()
        {
            var h = Files.Read<Dictionary<string, WatchRecord>>(HistoryFile) ?? new Dictionary<string, WatchRecord>();
            foreach (var z in h.Values)
            {
                // complete records that lack the newer fields
                if (z.unfinished == null) z.unfinished = z.completes == 0;
                if (string.IsNullOrEmpty(z.lastCompleted) && z.completes > 0) z.lastCompleted = z.lastPlayed;
            }
            return h;
        }

    }

    public static class Picker
    {
        const RegexOptions M = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
        static readonly Dictionary<string, Regex> patterns = new Dictionary<string, Regex>();
        // The search also returns foreign videos. Only some languages can be recognized from the title (title-pattern in languages.txt).
        public static bool InLanguage(Video v)
        {
            string p = Language.T("title-pattern"); Regex r;
            lock (patterns) if (!patterns.TryGetValue(p, out r)) patterns[p] = r = new Regex(p, M);
            return r.IsMatch(v.title + " " + v.channel);
        }
        // Recognizes by words that a video is for children (YouTube marks only some of them, see Settings.cs). Words of all languages are used.
        // Words a parent turned off in the Overview (BlockedWords.Off) are left out.
        static Regex Words(string key)
        {
            var off = key == "young-block" ? new HashSet<string>(BlockedWords.Off) : new HashSet<string>();
            var parts = Language.All.Values.Where(j => j.ContainsKey(key)).Select(j => string.Join("|", BlockedWords.Split(j[key]).Where(w => !off.Contains(w)))).Where(p => p.Length > 0).ToList();
            return new Regex(parts.Count == 0 ? "(?!)" : string.Join("|", parts.Select(p => "(" + p + ")")), M);
        }
        static readonly Regex kidsWords = Words("kids-words"), littleWords = Words("little-words"), fairyWords = Words("fairy-words");
        static Regex blockWords = Words("young-block");
        public static void ReadBlockedWords() { blockWords = Words("young-block"); }
        public static bool LooksForKids(string t) { return kidsWords.IsMatch(t); }
        public static bool FairyTale(string t) { return fairyWords.IsMatch(t); }
        // Young: videos for the smallest children, and words of topics not suitable for them (horror, violence, pranks...)
        public static bool ForLittleOnes(string t) { return littleWords.IsMatch(t); }
        public static bool Blocked(string t) { return blockWords.IsMatch(t); }
        // Similar to favorites, in the chosen language and (in the kids mode) for children first, with a bit of chance. An order once given is kept, new videos go after it.
        public static List<string> Order(Dictionary<string, Video> catalog, Dictionary<string, WatchRecord> history, List<string> previous)
        {
            var known = new HashSet<string>(previous);
            var channels = new Dictionary<string, double>(); var watched = new Dictionary<string, int>();
            foreach (var z in history.Values)
            {
                if (Paths.NoChannel(z.channelId) || !z.ForThisMode) continue;
                double o; channels.TryGetValue(z.channelId, out o); channels[z.channelId] = o + z.Preference();
                int n; watched.TryGetValue(z.channelId, out n); if (z.plays > 0) watched[z.channelId] = n + 1;
            }
            var random = new Random(); var words = Interests.Words();
            var scores = new List<KeyValuePair<string, double>>();
            foreach (var v in catalog.Values)
            {
                if (known.Contains(v.id)) continue;
                // fairy tales come first only in Kids, where little else is long; in Young they would fill the whole page
                double s = v.source == "similar" || v.source == "learned" ? 3 : v.source == "source" || (v.source == "fairy" && !Settings.Young) ? 2 : 1, o;
                s += Interests.Boost(v.title, words);
                if (!Paths.NoChannel(v.channelId) && channels.TryGetValue(v.channelId, out o)) s += Math.Min(3, o);
                if (InLanguage(v)) s += 2;
                if (Settings.Kids && !Settings.Young) s += (v.audience == "kids" ? 1 : 0) + (LooksForKids(v.title + " " + v.channel) ? 1.5 : 0);
                scores.Add(new KeyValuePair<string, double>(v.id, s + 2.5 * random.NextDouble()));
            }
            return previous.Concat(Varied(scores, catalog, history, watched)).ToList();
        }
        // One channel must not fill the page: each further video of a channel not yet seen loses a step of its score.
        // The step is big after two watched videos of the channel and small after ten, so a channel liked for long gets more room.
        static IEnumerable<string> Varied(List<KeyValuePair<string, double>> scores, Dictionary<string, Video> catalog, Dictionary<string, WatchRecord> history, Dictionary<string, int> watched)
        {
            var queues = new Dictionary<string, Queue<KeyValuePair<string, double>>>();
            foreach (var x in scores.OrderByDescending(x => x.Value))
            {
                var v = catalog[x.Key];
                // watched ones are not offered, they do not count; without the id of the channel its name decides
                string c = history.ContainsKey(v.id) ? "#" + v.id : !Paths.NoChannel(v.channelId) ? v.channelId : "name:" + v.channel;
                Queue<KeyValuePair<string, double>> q;
                if (!queues.TryGetValue(c, out q)) queues[c] = q = new Queue<KeyValuePair<string, double>>();
                q.Enqueue(x);
            }
            var placed = new Dictionary<string, int>();
            while (queues.Count > 0)
            {
                string best = null; double top = double.MinValue;
                foreach (var q in queues)
                {
                    int n, w; placed.TryGetValue(q.Key, out n); watched.TryGetValue(q.Key, out w);
                    double s = q.Value.Peek().Value - n * 2.5 / (1 + w);
                    if (s > top) { top = s; best = q.Key; }
                }
                var b = queues[best]; yield return b.Dequeue().Key;
                int k; placed.TryGetValue(best, out k); placed[best] = k + 1;
                if (b.Count == 0) queues.Remove(best);
            }
        }
    }
}
