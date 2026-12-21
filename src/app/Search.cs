// The search page: the user writes what to watch. Offered in Unrestricted and Senior, and in Young when a parent turns it on in Settings;
// and in Kids when a parent turns it on there; the results are checked like the catalog (YouTube's restricted mode and the word lists, Audience.Suitable).
// In Kids also videos for everyone from channels that make videos for kids (YouTube marks few toy videos as made for kids, e.g. Lego).
// Earlier searches stay as buttons, so that a search written once is only clicked next time.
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
            findBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Find(findBox.Text); } };
        }

        // after a change of the mode or of the option
        void ShowSearchMenu()
        {
            Element<RadioButton>("MenuSearch").Visibility = SearchAllowed ? Visibility.Visible : Visibility.Collapsed;
            if (!SearchAllowed) { found = new List<Video>(); findStatus = ""; findBox.Text = ""; }
        }

        void ShowSearchPage()
        {
            ShowRecent();
            Win.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (page == "find") { findBox.Focus(); findBox.SelectAll(); } }));
        }

        void ShowRecent()
        {
            var p = Element<WrapPanel>("FindRecent"); var style = (Style)Win.FindResource("Pill");
            p.Children.Clear();
            foreach (var q in Recent())
            {
                string query = q;
                var b = new RadioButton { Style = style, Content = query, GroupName = "recent", IsChecked = string.Equals(query, findBox.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) && found.Count > 0 };
                b.Click += (s, e) => { findBox.Text = query; Find(query); };
                p.Children.Add(b);
            }
        }

        void Find(string query)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0 || !SearchAllowed) { findBox.Focus(); return; }
            var recent = Recent().Where(x => !string.Equals(x, query, StringComparison.CurrentCultureIgnoreCase)).ToList();
            recent.Insert(0, query);
            try { Files.Write(RecentFile, recent.Take(RecentSearches).ToList()); Interests.Add(query); } catch (Exception e) { Files.Error("searches: " + e.Message); }

            int run = ++findRun;
            found = new List<Video>(); findStatus = T("find-searching");
            Show("find");
            ThreadPool.QueueUserWorkItem(x =>
            {
                List<Video> list = null;
                try { list = Refresher.SearchNow(query, SearchResults); }
                catch (Exception e) { Files.Error("search: " + e.Message); }
                Win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (run != findRun) return;
                    var kidsChannels = KidsChannels(list);
                    found = (list ?? new List<Video>()).Where(v => hidden.Allows(v.id, v.channelId)
                        && (Audience.Suitable(v.audience, v.title, v.channel, v.duration) || FromKidsChannel(v, kidsChannels))).ToList();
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
            foreach (var v in catalog.Values) if (v.audience == "kids" && !string.IsNullOrEmpty(v.channelId)) c.Add(v.channelId);
            foreach (var z in history.Values) if (z.audience == "kids" && z.ForThisMode && !string.IsNullOrEmpty(z.channelId)) c.Add(z.channelId);
            foreach (var v in results ?? new List<Video>()) if (v.audience == "kids" && !string.IsNullOrEmpty(v.channelId)) c.Add(v.channelId);
            return c;
        }

        // a video for everyone (YouTube's restricted mode allows it) from such a channel, without young-block words
        static bool FromKidsChannel(Video v, HashSet<string> kidsChannels)
        {
            return v.audience == "general" && !string.IsNullOrEmpty(v.channelId) && kidsChannels.Contains(v.channelId) && !Picker.Blocked(v.title + " " + v.channel);
        }

        // a played result is not in the catalog, the history takes its title from here
        Video KnownVideo(string id)
        {
            Video v;
            if (catalog.TryGetValue(id, out v)) return v;
            return found.FirstOrDefault(x => x.id == id) ?? new Video();
        }
    }
}
