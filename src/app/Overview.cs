// The Overview for parents (behind the parental lock), in tabs:
//   history    what was played, how often and how long (the last 200)
//   searches   every search of every mode (SearchLog), each can be deleted with what its mode learned from it
//   hidden     hidden videos and channels (right-click on a picture), each can be offered again
//   words      own blocked words (all modes) and the built-in words of the Kids and Young modes, which can be turned off one by one
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SimpleTube
{
    public partial class MainWindow
    {
        const int OverviewRows = 200;       // a longer list would take long to draw on a slow computer
        string overviewTab = "Watched";

        void PrepareOverview()
        {
            foreach (var tab in new[] { "Watched", "Searches", "Hidden", "Words" })
            {
                string name = tab;
                Element<RadioButton>("OvBtn" + name).Checked += (s, e) => { overviewTab = name; ShowOverview(); };
            }
            var box = Element<TextBox>("WordBox");
            Action add = () => { if (BlockedWords.AddOwn(box.Text)) box.Text = ""; ShowOverview(); box.Focus(); };
            Element<Button>("BtnWordAdd").Click += (s, e) => add();
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; add(); } };
        }

        void ShowOverview()
        {
            foreach (var tab in new[] { "Watched", "Searches", "Hidden", "Words" })
                Element<FrameworkElement>("Ov" + tab).Visibility = tab == overviewTab ? Visibility.Visible : Visibility.Collapsed;
            if (overviewTab == "Searches") ShowSearchLog();
            else if (overviewTab == "Hidden") ShowHidden();
            else if (overviewTab == "Words") ShowWords();
            else ShowWatched();
        }

        void ShowWatched()
        {
            int seconds = history.Values.Sum(z => z.watchedSec);
            txtSummary.Text = string.Join("     ", T("col-played") + ": " + history.Values.Sum(z => z.plays), T("col-finished") + ": " + history.Values.Sum(z => z.completes),
                T("total-time") + ": " + Duration(seconds), T("hidden") + ": " + (hidden.Videos.Count + hidden.Channels.Count));
            table.ItemsSource = history.Values.OrderByDescending(z => z.Played).Take(OverviewRows).Select(z => new TableRow
            {
                Title = z.title, Channel = z.channel, Plays = z.plays.ToString(), Completed = z.completes.ToString(), Minutes = Math.Round(z.watchedSec / 60.0).ToString(), Ended = Ended(z),
                LastPlayed = z.Played.ToString("g", Language.Culture)
            }).ToList();
        }

        // where the last play ended: 100 % when watched to the end
        static string Ended(WatchRecord z)
        {
            if (z.unfinished != true) return z.completes > 0 ? "100 %" : "";
            return z.duration > 0 ? Math.Min(99, (int)(100.0 * z.position / z.duration)) + " %" : "";
        }

        static string ModeName(int kids) { return T(kids == 1 ? "mode-young" : kids == 2 ? "mode-kids" : kids == 3 ? "mode-senior" : "mode-all"); }

        // one search per line with its mode, the last time and how many times; newest first
        void ShowSearchLog()
        {
            var list = Element<StackPanel>("SearchList");
            list.Children.Clear();
            var groups = SearchLog.Read().GroupBy(e => e.mode + "\n" + e.query.ToLowerInvariant()).Take(OverviewRows).ToList();
            foreach (var g in groups)
            {
                var first = g.First(); DateTime t;
                string when = DateTime.TryParse(first.time, CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t.ToString("g", Language.Culture) : "";
                string details = string.Join("  ·  ", new[] { ModeName(first.mode), when, g.Count() > 1 ? g.Count() + "×" : "" }.Where(x => x != ""));
                list.Children.Add(OverviewRow(first.query, details, T("ov-delete"), () => { ForgetSearch(first.query, first.mode); ShowOverview(); }));
            }
            if (groups.Count == 0) list.Children.Add(OverviewNote(T("ov-search-none")));
        }

        void ShowHidden()
        {
            var videos = Element<StackPanel>("HiddenVideos"); var channels = Element<StackPanel>("HiddenChannels");
            videos.Children.Clear(); channels.Children.Clear();
            foreach (var id in hidden.Videos.Take(OverviewRows).ToList())
            {
                string x = id;
                videos.Children.Add(OverviewRow(HiddenVideoName(x), "", T("ov-show-again"), () => { hidden.Videos.Remove(x); hidden.Save(); ShowOverview(); }));
            }
            foreach (var id in hidden.Channels.Take(OverviewRows).ToList())
            {
                string x = id;
                channels.Children.Add(OverviewRow(HiddenChannelName(x), "", T("ov-show-again"), () => { hidden.Channels.Remove(x); hidden.Save(); ShowOverview(); }));
            }
            if (hidden.Videos.Count == 0) videos.Children.Add(OverviewNote(T("ov-hidden-none")));
            if (hidden.Channels.Count == 0) channels.Children.Add(OverviewNote(T("ov-hidden-none")));
            Element<FrameworkElement>("BtnUnhide").Visibility = hidden.Videos.Count + hidden.Channels.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        // hidden before 0.21 have no name: from the catalog or the history, else the address of the video
        string HiddenVideoName(string id)
        {
            string n; Video v; WatchRecord z;
            if (hidden.Names.TryGetValue(id, out n) && n != "") return n;
            if (catalog.TryGetValue(id, out v)) return v.title + "  ·  " + v.channel;
            if (history.TryGetValue(id, out z)) return z.title + "  ·  " + z.channel;
            return "youtube.com/watch?v=" + id;
        }
        string HiddenChannelName(string id)
        {
            string n;
            if (hidden.Names.TryGetValue(id, out n) && n != "") return n;
            var v = catalog.Values.FirstOrDefault(x => x.channelId == id);
            if (v != null) return v.channel;
            var z = history.Values.FirstOrDefault(x => x.channelId == id);
            if (z != null) return z.channel;
            return "youtube.com/channel/" + id;
        }

        void ShowWords()
        {
            var own = Element<WrapPanel>("OwnWords"); var builtin = Element<WrapPanel>("BuiltinWords");
            own.Children.Clear(); builtin.Children.Clear();
            var action = (Style)Win.FindResource("ActionButton");
            foreach (var w in BlockedWords.Own)
            {
                string word = w;
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new TextBlock { Text = word, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
                content.Children.Add(new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 2, 0, 0) });
                var b = new Button { Style = action, Content = content, Padding = new Thickness(16, 7, 14, 7), Margin = new Thickness(0, 0, 8, 8), ToolTip = T("ov-delete") };
                b.SetResourceReference(Control.BackgroundProperty, "c.hover"); b.SetResourceReference(Control.ForegroundProperty, "c.text");
                b.Click += (s, e) => { BlockedWords.RemoveOwn(word); ShowOverview(); };
                own.Children.Add(b);
            }
            Element<FrameworkElement>("TxtNoWords").Visibility = own.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // the words of the chosen language and of English (the lists of all languages block, these are the ones a parent reads)
            var off = new HashSet<string>(BlockedWords.Off); var seen = new HashSet<string>(); var pill = (Style)Win.FindResource("Pill");
            foreach (var code in new[] { Language.Code, "en" }.Distinct())
            {
                Dictionary<string, string> texts; string pattern;
                if (!Language.All.TryGetValue(code, out texts) || !texts.TryGetValue("young-block", out pattern)) continue;
                foreach (var w in BlockedWords.Split(pattern))
                {
                    if (!seen.Add(w)) continue;
                    string word = w;
                    var b = new RadioButton { Style = pill, Content = BlockedWords.Shown(word), GroupName = "word" + seen.Count, IsChecked = !off.Contains(word) };
                    b.Click += (s, e) => { bool turnOff = !BlockedWords.Off.Contains(word); BlockedWords.SetOff(word, turnOff); b.IsChecked = !turnOff; };
                    builtin.Children.Add(b);
                }
            }
        }

        // a line of a list: a text, a smaller one under it and a button on the right
        FrameworkElement OverviewRow(string main, string details, string button, Action click)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Text = main, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
            t.SetResourceReference(TextBlock.ForegroundProperty, "c.text");
            texts.Children.Add(t);
            if (details != "")
            {
                var d = new TextBlock { Text = details, FontSize = 13, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                d.SetResourceReference(TextBlock.ForegroundProperty, "c.dim");
                texts.Children.Add(d);
            }
            g.Children.Add(texts);
            var b = new Button { Style = (Style)Win.FindResource("ActionButton"), Content = button, Padding = new Thickness(16, 6, 16, 6), FontSize = 15, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            b.SetResourceReference(Control.BackgroundProperty, "c.hover"); b.SetResourceReference(Control.ForegroundProperty, "c.text");
            b.Click += (s, e) => click();
            Grid.SetColumn(b, 1); g.Children.Add(b);
            var row = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 8, 0, 8), Child = g };
            row.SetResourceReference(Border.BorderBrushProperty, "c.control");
            return row;
        }
        FrameworkElement OverviewNote(string text) { return new TextBlock { Text = text, Style = (Style)Win.FindResource("Note") }; }
    }
}
