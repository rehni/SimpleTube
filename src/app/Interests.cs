// What the user searches for, so that the offer brings more of it. Each mode has its own file (data\interests[-young|-senior].json).
//   - every search is counted with the time of the last one; older searches slowly fade (half of the weight after 30 days)
//   - words shared by several searches add up, so similar searches strengthen each other ("trains", "steam trains", "trains in winter")
//   - the refresh searches the strongest ones (Refresh.cs, source "learned"), and titles with their words come earlier (Picker.Order)
// Only what was written into the search box is used (at first also its earlier searches); nothing leaves the computer.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleTube
{
    public class Interest
    {
        public string query;
        public int count;
        public string last;         // ISO time of the last search
    }

    public static class Interests
    {
        const int Kept = 60;                    // searches remembered
        const double HalfLifeDays = 30;
        static readonly object sync = new object();
        static string FilePath { get { return Paths.InData("interests" + Settings.ModeSuffix + ".json"); } }

        // a parent deleted the search in the Overview (only the file of that mode, which may not be the current one)
        public static void Remove(string query, int mode)
        {
            string q = Normalize(query), file = Paths.InData("interests" + Settings.SuffixOf(mode) + ".json");
            lock (sync)
            {
                var list = Files.Read<List<Interest>>(file);
                if (list != null && list.RemoveAll(x => x.query == q) > 0) Files.Write(file, list);
            }
        }

        static string Normalize(string q) { return Regex.Replace((q ?? "").Trim().ToLowerInvariant(), @"\s+", " "); }
        // words of 3 and more letters (in any script), cut to 4 letters so that forms of one word meet (vlak, vlaky, vlakem);
        // numbers and short words say little
        static IEnumerable<string> WordsOf(string text)
        {
            return Regex.Matches((text ?? "").ToLowerInvariant(), @"\p{L}[\p{L}\p{M}]{2,}").Cast<Match>()
                .Select(m => m.Value.Length > 4 ? m.Value.Substring(0, 4) : m.Value).Distinct();
        }
        static List<Interest> Read()
        {
            lock (sync)
            {
                var list = Files.Read<List<Interest>>(FilePath);
                if (list != null) return list;
                // before the first search of this version: the earlier searches of the search box (newest first), each once, a day apart
                var earlier = Files.Read<List<string>>(Paths.InData("searches" + Settings.ModeSuffix + ".json")) ?? new List<string>();
                var now = DateTime.UtcNow;
                return earlier.Select(Normalize).Where(q => q.Length > 0).Distinct()
                    .Select((q, i) => new Interest { query = q, count = 1, last = now.AddDays(-i).ToString("o", CultureInfo.InvariantCulture) }).ToList();
            }
        }

        static double Weight(Interest i, DateTime now)
        {
            DateTime t;
            double days = DateTime.TryParse(i.last, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t) ? Math.Max(0, (now - t).TotalDays) : 365;
            return i.count * Math.Pow(0.5, days / HalfLifeDays);
        }

        // Called by the search page for every search
        public static void Add(string query)
        {
            string q = Normalize(query);
            if (q.Length < 2) return;
            lock (sync)
            {
                var list = Read(); var now = DateTime.Now;
                var i = list.FirstOrDefault(x => x.query == q);
                if (i == null) list.Add(i = new Interest { query = q });
                i.count++; i.last = now.ToString("o", CultureInfo.InvariantCulture);
                Files.Write(FilePath, list.OrderByDescending(x => Weight(x, now)).Take(Kept).ToList());
            }
        }

        // the searches of this mode, strongest first (suggestions in the search box)
        public static List<string> Queries()
        {
            var now = DateTime.Now;
            lock (sync) return Read().OrderByDescending(i => Weight(i, now)).Select(i => i.query).ToList();
        }

        // Word -> weight from all searches
        public static Dictionary<string, double> Words()
        {
            var r = new Dictionary<string, double>(); var now = DateTime.Now;
            foreach (var i in Read())
            {
                double w = Weight(i, now);
                foreach (var word in WordsOf(i.query)) { double o; r.TryGetValue(word, out o); r[word] = o + w; }
            }
            return r;
        }

        // The strongest searches: searched at least twice, or once in the last few days; a search with words of other searches gets their weight too
        public static List<string> Top(int n)
        {
            var list = Read(); var words = Words(); var now = DateTime.Now;
            return list.Select(i =>
                {
                    double own = Weight(i, now);
                    double shared = WordsOf(i.query).Sum(w => words[w]) - own * WordsOf(i.query).Count();      // what other searches add
                    return new { i.query, score = own + 0.5 * shared };
                })
                .Where(x => x.score >= 0.85)
                .OrderByDescending(x => x.score).Take(n).Select(x => x.query).ToList();
        }

        // Extra points for a title with words the user searches for (at most 2, so that the rest of the offer stays)
        public static double Boost(string title, Dictionary<string, double> words)
        {
            if (words.Count == 0) return 0;
            return Math.Min(2, WordsOf(title).Sum(w => { double o; return words.TryGetValue(w, out o) ? o : 0; }));
        }
    }
}
