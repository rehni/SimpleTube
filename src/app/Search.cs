// The search box at the top of the New page: the user writes what to watch, the results replace the offer until Back. Offered in Unrestricted and Senior, and in Young when a parent turns it on in Settings;
// and in Kids when a parent turns it on there; the results are checked like the catalog (YouTube's restricted mode and the word lists, Audience.Suitable).
// In Kids also videos for everyone from channels that make videos for kids (YouTube marks few toy videos as made for kids, e.g. Lego).
// Earlier searches stay as buttons, so that a search written once is only clicked next time. They are shown only after a click into the box (privacy, room for the videos).
// Every search of every mode also goes to data\search-log.json, which the Overview shows to parents (SearchLog).
// While writing, earlier searches of the same mode are suggested (never those of another mode, never with blocked words).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SimpleTube
{
    public partial class MainWindow
    {
        const int SearchResults = 40, RecentSearches = 8;
        List<Video> found = new List<Video>();
        string findStatus = "";
        int findRun;          // only the answer to the last search is shown
        TextBox findBox;

        static bool SearchAllowed { get { return !Settings.Kids || (Settings.Young ? Settings.Current.youngSearch : Settings.Current.kidsSearch); } }
        // each mode has its own earlier searches, a child does not see what adults looked for
        static string RecentFile { get { return Paths.InData("searches" + Settings.ModeSuffix + ".json"); } }
        static List<string> Recent() { return Files.Read<List<string>>(RecentFile) ?? new List<string>(); }

        void PrepareSearch()
        {
            findBox = Element<TextBox>("FindBox");
            Element<Button>("BtnFind").Click += (s, e) => Find(findBox.Text);
            Element<Button>("BtnFindBack").Click += (s, e) => EndSearch();
            Element<Button>("BtnFindClear").Click += (s, e) => { findBox.Text = ""; findBox.Focus(); ShowRecent(); };
            // on the release of the button: the press closes an open list (StaysOpen)
            findBox.PreviewMouseLeftButtonUp += (s, e) => { if (!suggestPopup.IsOpen) ShowRecent(); };
            findBox.PreviewKeyDown += (s, e) =>
            {
                if ((e.Key == Key.Down || e.Key == Key.Up) && suggestPopup.IsOpen) { e.Handled = true; MarkSuggestion(suggestIndex + (e.Key == Key.Down ? 1 : -1)); }
                else if (e.Key == Key.Enter) { e.Handled = true; Find(suggestPopup.IsOpen && suggestIndex >= 0 ? suggestions[suggestIndex] : findBox.Text); }
                else if (e.Key == Key.Escape && suggestPopup.IsOpen) { e.Handled = true; suggestPopup.IsOpen = false; }
                else if (e.Key == Key.Down && !recentPopup.IsOpen) { e.Handled = true; ShowRecent(); }
                else if (e.Key == Key.Escape && recentPopup.IsOpen) { e.Handled = true; recentPopup.IsOpen = false; }
                else if (e.Key == Key.Escape && page == "find") { e.Handled = true; EndSearch(); }
            };
            findBox.TextChanged += (s, e) => { ShowFindHint(); Suggest(); };
            suggestPopup = Element<System.Windows.Controls.Primitives.Popup>("FindSuggest");
            recentPopup = Element<System.Windows.Controls.Primitives.Popup>("FindRecentPopup");
        }
        void ShowFindHint()
        {
            Element<FrameworkElement>("FindHint").Visibility = findBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Element<FrameworkElement>("BtnFindClear").Visibility = findBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            // over the results with the box emptied there is nothing to search for: the search button turns into Back to Home
            bool back = page == "find" && findBox.Text.Trim().Length == 0;
            Element<FrameworkElement>("BtnFindBack").Visibility = back ? Visibility.Visible : Visibility.Collapsed;
            Element<FrameworkElement>("BtnFind").Visibility = back ? Visibility.Collapsed : Visibility.Visible;
        }

        // Earlier searches of this mode only (the log and what the mode learned), which begin like the text or have a word that does.
        // Own blocked words never, and in Kids and Young neither the built-in ones (a child does not get them offered).
        System.Windows.Controls.Primitives.Popup suggestPopup, recentPopup;
        List<string> suggestions = new List<string>();
        int suggestIndex = -1;
        const int Suggestions = 6;
        void Suggest()
        {
            string text = findBox.Text.Trim();
            suggestions = new List<string>(); suggestIndex = -1;
            if (text.Length > 0 && SearchAllowed && findBox.IsKeyboardFocused)
            {
                int mode = Settings.Current.kids;
                var earlier = SearchLog.Read().Where(e => e.mode == mode).Select(e => e.query).Concat(Interests.Queries());
                var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase) { text };
                foreach (var q in earlier)
                {
                    if (suggestions.Count >= Suggestions) break;
                    if (string.IsNullOrWhiteSpace(q) || !seen.Add(q.Trim()) || !Begins(q, text)) continue;
                    if (BlockedWords.Matches(q) || (Settings.Kids && Picker.Blocked(q))) continue;
                    suggestions.Add(q.Trim());
                }
            }
            var list = Element<StackPanel>("FindSuggestList");
            list.Children.Clear();
            foreach (var q in suggestions)
            {
                string query = q;
                var t = new TextBlock { Text = query, FontSize = 19, TextTrimming = TextTrimming.CharacterEllipsis };
                t.SetResourceReference(TextBlock.ForegroundProperty, "c.text");
                var item = new Border { Child = t, Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(8), Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.Hand };
                item.MouseEnter += (s, e) => MarkSuggestion(suggestions.IndexOf(query));
                item.MouseLeftButtonUp += (s, e) => { e.Handled = true; Find(query); };
                list.Children.Add(item);
            }
            if (text.Length > 0) recentPopup.IsOpen = false;
            suggestPopup.IsOpen = suggestions.Count > 0;
        }
        static bool Begins(string query, string text)
        {
            var c = System.Globalization.CultureInfo.CurrentCulture.CompareInfo; var o = System.Globalization.CompareOptions.IgnoreCase;
            if (c.IsPrefix(query, text, o)) return true;
            int i = c.IndexOf(query, " " + text, o);
            return i >= 0;
        }
        void MarkSuggestion(int index)
        {
            var list = Element<StackPanel>("FindSuggestList");
            if (list.Children.Count == 0) return;
            suggestIndex = Math.Max(-1, Math.Min(list.Children.Count - 1, index));
            for (int i = 0; i < list.Children.Count; i++)
            {
                var b = (Border)list.Children[i];
                if (i == suggestIndex) b.SetResourceReference(Border.BackgroundProperty, "c.hover"); else b.Background = System.Windows.Media.Brushes.Transparent;
            }
        }

        // Back to the offer of the New page
        void EndSearch()
        {
            findRun++; found = new List<Video>(); findStatus = ""; findBox.Text = "";
            Element<RadioButton>("MenuNew").IsChecked = true;
            Show("new");
        }

        // after a change of the mode or of the option
        void ShowSearchMenu()
        {
            if (!SearchAllowed) { findRun++; found = new List<Video>(); findStatus = ""; findBox.Text = ""; if (page == "find") Show("new"); }
            ShowSearchBar();
        }

        // the box is on the New page and on its results
        void ShowSearchBar()
        {
            bool shown = SearchAllowed && (page == "new" || page == "find");
            Element<FrameworkElement>("SearchBar").Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (page == "new" && findBox.Text.Length > 0 && !findBox.IsKeyboardFocused) findBox.Text = "";
            ShowFindHint();
            recentPopup.IsOpen = false;
        }

        // the earlier searches of this mode under the box
        void ShowRecent()
        {
            var p = Element<WrapPanel>("FindRecent"); var style = (Style)Win.FindResource("Pill");
            p.Children.Clear();
            foreach (var q in Recent())
            {
                string query = q;
                var b = new RadioButton { Style = style, Content = query, GroupName = "recent", Focusable = false, IsChecked = string.Equals(query, findBox.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) && found.Count > 0 };
                b.Click += (s, e) => Find(query);
                p.Children.Add(b);
            }
            recentPopup.IsOpen = SearchAllowed && p.Children.Count > 0;
        }

        void Find(string query)
        {
            query = (query ?? "").Trim();
            suggestPopup.IsOpen = recentPopup.IsOpen = false;
            // nothing to look for: from the results the same as Back
            if (query.Length == 0 && page == "find") { EndSearch(); return; }
            if (query.Length == 0 || !SearchAllowed) { findBox.Focus(); return; }
            if (findBox.Text != query) { findBox.Text = query; suggestPopup.IsOpen = false; }
            findBox.CaretIndex = findBox.Text.Length;
            var recent = Recent().Where(x => !string.Equals(x, query, StringComparison.CurrentCultureIgnoreCase)).ToList();
            recent.Insert(0, query);
            try { Files.Write(RecentFile, recent.Take(RecentSearches).ToList()); Interests.Add(query); SearchLog.Add(query); } catch (Exception e) { Files.Error("searches: " + e.Message); }

            int run = ++findRun;
            found = new List<Video>(); findStatus = T("find-searching");
            Element<RadioButton>("MenuNew").IsChecked = true;
            Show("find");
            var known = new Dictionary<string, string>();
            foreach (var h in history) if (!string.IsNullOrEmpty(h.Value.audience)) known[h.Key] = h.Value.audience;
            foreach (var v in catalog.Values) if (!string.IsNullOrEmpty(v.audience)) known[v.id] = v.audience;
            ThreadPool.QueueUserWorkItem(x =>
            {
                List<Video> list = null;
                try { list = Refresher.SearchNow(query, SearchResults, known); }
                catch (Exception e) { Files.Error("search: " + e.Message); }
                Win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (run != findRun) return;
                    var kidsChannels = KidsChannels(list);
                    found = (list ?? new List<Video>()).Where(v => hidden.Allows(v.id, v.channelId)
                        && (Audience.Suitable(v.audience, v.title, v.channel, v.channelId, v.duration) || FromKidsChannel(v, kidsChannels))).ToList();
                    findStatus = list == null ? T("offline") : found.Count == 0 ? T("find-none") : "";
                    if (page == "find") Show("find");
                }));
            });
        }

        // Kids mode: channels with videos made for kids in the catalog, the history of this mode or these results
        HashSet<string> KidsChannels(List<Video> results)
        {
            var c = new HashSet<string>();
            if (!Settings.Kids || Settings.Young) return c;
            foreach (var v in catalog.Values) if (v.audience == "kids" && !Paths.NoChannel(v.channelId)) c.Add(v.channelId);
            foreach (var z in history.Values) if (z.audience == "kids" && z.ForThisMode && !Paths.NoChannel(z.channelId)) c.Add(z.channelId);
            foreach (var v in results ?? new List<Video>()) if (v.audience == "kids" && !Paths.NoChannel(v.channelId)) c.Add(v.channelId);
            return c;
        }

        // a video for everyone (YouTube's restricted mode allows it) from such a channel, without young-block words
        static bool FromKidsChannel(Video v, HashSet<string> kidsChannels)
        {
            return v.audience == "general" && !Paths.NoChannel(v.channelId) && kidsChannels.Contains(v.channelId) && !Picker.Blocked(v.title + " " + v.channel);
        }

        // the Overview deletes a search: from the log, the buttons of its mode and what its mode learned from it
        static void ForgetSearch(string query, int mode)
        {
            SearchLog.Remove(query, mode);
            string file = Paths.InData("searches" + Settings.SuffixOf(mode) + ".json");
            var recent = Files.Read<List<string>>(file);
            if (recent != null) Files.Write(file, recent.Where(x => !string.Equals(x, query, StringComparison.CurrentCultureIgnoreCase)).ToList());
            Interests.Remove(query, mode);
        }

        // a played result is not in the catalog, the history takes its title from here
        Video KnownVideo(string id)
        {
            Video v;
            if (catalog.TryGetValue(id, out v)) return v;
            return found.FirstOrDefault(x => x.id == id) ?? new Video();
        }
    }

    public class SearchEntry
    {
        public string query;
        public string time;     // ISO local time, empty for searches from before the log
        public int mode;        // kids of the settings
    }

    // All searches of all modes, newest first, for the Overview
    public static class SearchLog
    {
        const int Kept = 500;
        static string FilePath { get { return Paths.InData("search-log.json"); } }

        public static List<SearchEntry> Read()
        {
            var list = Files.Read<List<SearchEntry>>(FilePath);
            if (list != null) return list;
            // before this version: the buttons of each mode, without a time
            list = new List<SearchEntry>();
            foreach (int mode in new[] { 0, 1, 2, 3 })
                foreach (var q in Files.Read<List<string>>(Paths.InData("searches" + Settings.SuffixOf(mode) + ".json")) ?? new List<string>())
                    list.Add(new SearchEntry { query = q, time = "", mode = mode });
            return list;
        }
        public static void Add(string query)
        {
            var list = Read();
            list.Insert(0, new SearchEntry { query = query, time = DateTime.Now.ToString("s", System.Globalization.CultureInfo.InvariantCulture), mode = Settings.Current.kids });
            Files.Write(FilePath, list.Take(Kept).ToList());
        }
        public static void Remove(string query, int mode)
        {
            Files.Write(FilePath, Read().Where(e => e.mode != mode || !string.Equals(e.query, query, StringComparison.CurrentCultureIgnoreCase)).ToList());
        }
    }
}
