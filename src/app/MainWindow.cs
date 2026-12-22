// Main window. Pages in the left menu:
//   new         first the last unfinished video, then suggestions the user has not seen yet (ordered by Picker.Order)
//   find        results of the search box at the top of new (Search.cs), when the mode allows searching; Back returns to new
//   history     everything played, the last first; unfinished ones show how far (and continue there), finished ones a check mark
//   favorites   played more than once, by the number of plays
//   overview    history, searches, hidden videos and channels, blocked words (Overview.cs; in the kids mode called "for parents")
//   settings    mode by age, parental lock, size of the interface, language, look, playback
// All texts are in languages.txt, in the window under the names "t.<key>".
// Colors are in Theme.cs. The standard Windows controls highlight in blue, so they have their own look.
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("SimpleTube")]
[assembly: AssemblyProduct("SimpleTube")]
[assembly: AssemblyCompany("rehni")]
[assembly: AssemblyCopyright("Copyright © 2026 rehni. GPL-3.0, https://github.com/rehni/SimpleTube")]

namespace SimpleTube
{
    public class Tile : INotifyPropertyChanged
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Info { get; set; }
        public string Length { get; set; }
        public double Progress { get; set; }
        public Visibility DoneShown { get; set; }
        public string Channel { get; set; }
        public string ChannelId { get; set; }
        internal volatile bool Cancelled;       // no longer on the screen, do not load the picture
        ImageSource image;
        public ImageSource Image { get { return image; } set { image = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Image")); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }
    // Gray shape in place of a video that is still being looked for
    public class Skeleton { }
    class TileSelector : DataTemplateSelector
    {
        public DataTemplate Tile, Skeleton;
        public override DataTemplate SelectTemplate(object item, DependencyObject container) { return item is Skeleton ? Skeleton : Tile; }
    }
    public class TableRow
    {
        public string Title { get; set; } public string Channel { get; set; } public string Plays { get; set; }
        public string Completed { get; set; } public string Minutes { get; set; } public string Ended { get; set; } public string LastPlayed { get; set; }
    }

    public partial class MainWindow
    {
        const int BatchSize = 15;
        public readonly Window Win;
        readonly ScrollViewer scroller, settingsPage, overviewPage, accountPage;
        readonly ItemsControl panel, preview, table;
        readonly TextBlock footer, txtStatus, txtOverlay, txtSize, txtSummary, txtVersion, txtKids, txtAdapter;
        readonly Border overlay;
        readonly DockPanel topBar, sideMenu;
        readonly StackPanel pageContent;
        readonly Grid sizePanel;
        readonly Slider sizeSlider;
        readonly DispatcherTimer timer;

        Dictionary<string, Video> catalog; Dictionary<string, WatchRecord> history; HiddenItems hidden;
        List<string> newOrder = new List<string>();
        List<Video> videos = new List<Video>();
        readonly ObservableCollection<Tile> tiles = new ObservableCollection<Tile>();
        readonly ObservableCollection<Skeleton> skeletons = new ObservableCollection<Skeleton>();       // displayed after the tiles
        readonly BlockingCollection<Tile> imageQueue = new BlockingCollection<Tile>();
        string page = "new";
        int target; bool adding;
        Process mpv; Refresher refresh; DateTime lastRefresh = DateTime.MinValue;
        bool confirmed; readonly Stopwatch sinceShown = new Stopwatch();
        static string PlaybackLog { get { return Paths.InData("playback.txt"); } }

        T Element<T>(string name) where T : class { return (T)(object)Win.FindName(name); }

        public MainWindow()
        {
            Theme.Apply(); Theme.FollowWindows();
            var assembly = Assembly.GetExecutingAssembly();
            using (var s = assembly.GetManifestResourceStream("MainWindow.xaml")) Win = (Window)XamlReader.Load(s);
            using (var s = assembly.GetManifestResourceStream("app.ico")) Win.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            scroller = Element<ScrollViewer>("Scroller"); settingsPage = Element<ScrollViewer>("SettingsPage"); overviewPage = Element<ScrollViewer>("OverviewPage"); accountPage = Element<ScrollViewer>("AccountPage");
            panel = Element<ItemsControl>("Panel"); preview = Element<ItemsControl>("Preview"); table = Element<ItemsControl>("Table");
            footer = Element<TextBlock>("Footer"); txtStatus = Element<TextBlock>("TxtStatus"); txtOverlay = Element<TextBlock>("TxtOverlay");
            txtSize = Element<TextBlock>("TxtSize"); txtSummary = Element<TextBlock>("TxtSummary"); txtVersion = Element<TextBlock>("TxtVersion"); txtKids = Element<TextBlock>("TxtKids"); txtAdapter = Element<TextBlock>("TxtAdapter");
            overlay = Element<Border>("Overlay"); topBar = Element<DockPanel>("TopBar"); sideMenu = Element<DockPanel>("SideMenu");
            pageContent = Element<StackPanel>("PageContent"); sizePanel = Element<Grid>("SizePanel"); sizeSlider = Element<Slider>("SizeSlider");
            topBar.LayoutTransform = sideMenu.LayoutTransform = frameScale;
            pageContent.LayoutTransform = preview.LayoutTransform = contentScale;
            panel.ItemTemplateSelector = new TileSelector { Tile = (DataTemplate)Win.FindResource("Tile"), Skeleton = (DataTemplate)Win.FindResource("Skeleton") };
            panel.ItemsSource = new CompositeCollection { new CollectionContainer { Collection = tiles }, new CollectionContainer { Collection = skeletons } };
            PrepareSearch();
            PrepareOverview();
            ApplyTexts();

            for (int i = 0; i < 2; i++) new Thread(LoadImages) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "images" }.Start();
            SignIn.InstallRuntimeLater();

            scroller.ScrollChanged += (s, e) => LoadMoreIfNeeded();
            sizeSlider.ValueChanged += (s, e) => { if (!updatingRange) { ApplySize(); SaveSize(); } };
            Win.SizeChanged += (s, e) => ComputeRange();
            panel.MouseLeftButtonUp += (s, e) => { var d = TileUnderMouse(e.OriginalSource); if (d != null) Play(d); };
            var menus = new Dictionary<string, string> { { "MenuNew", "new" }, { "MenuHistory", "history" }, { "MenuFavorites", "favorites" }, { "MenuOverview", "overview" }, { "MenuAccount", "account" }, { "MenuSettings", "settingsPage" } };
            foreach (var m in menus)
            {
                string destination = m.Value;
                Element<RadioButton>(m.Key).Click += (s, e) =>
                {
                    // the pages for parents may be behind the parental lock (ParentalLock.cs)
                    if ((destination == "overview" || destination == "settingsPage" || destination == "account") && !Unlock()) { Element<RadioButton>(menus.First(x => x.Value == (page == "find" ? "new" : page)).Key).IsChecked = true; return; }
                    Show(destination);
                };
            }
            Win.IsVisibleChanged += (s, e) => { if (!Win.IsVisible) Relock(); };
            Element<Button>("BtnClose").Click += (s, e) => Win.Close();
            Element<Button>("BtnMinimize").Click += (s, e) => Win.WindowState = WindowState.Minimized;      // stays on the taskbar
            Element<Button>("BtnUnhide").Click += (s, e) =>
            {
                hidden = new HiddenItems(); hidden.Save(); ShowOverview();
            };
            foreach (var tab in new[] { "Limits", "Look", "Playback", "Program" })
            {
                string name = tab;
                Element<RadioButton>("TabBtn" + name).Checked += (s, e) => ShowSettingsTab(name);
            }
            Element<Button>("BtnSignIn").Click += (s, e) => SignInClicked();
            Element<Button>("BtnAccountManage").Click += (s, e) => ManageClicked();
            Element<Button>("BtnBenchmark").Click += (s, e) => RunBenchmark(false, "settings");
            Element<Button>("BtnRecommended").Click += (s, e) =>
            {
                var d = new Settings(); var v = Settings.Current;
                v.resolution = d.resolution; v.fps = d.fps; v.codec = d.codec; v.decoding = d.decoding; v.columns = d.columns;
                v.autoMaxResolution = 0; v.autoMaxFps = 0; Hardware.Current.Choose();
                Settings.Save(); ComputeRange(); ShowSettings();
            };
            CreateHideMenu(); InitFeedback();
            PrepareTray();
            Element<Button>("BtnCheckUpdates").Click += (s, e) => CheckUpdatesNow();

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (s, e) => Tik();
            var updates = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            updates.Tick += (s, e) => ShowUpdateStatus(); updates.Start();
            Win.Closed += (s, e) => { timer.Stop(); if (sinceShown.IsRunning) Confirm(); if (refresh != null) refresh.Cancel(); };

            ComputeRange();
            history = Database.ReadHistory(); hidden = HiddenItems.Read(); catalog = Database.ReadCatalog(Settings.CatalogFile);
            ImportPlayback();         // record from the last time (e.g. after the computer was switched off during playback)
            LoadCatalog();
            Show("new");
            Win.ContentRendered += (s, e) => { sinceShown.Start(); timer.Start(); ThreadPool.QueueUserWorkItem(x => { var h = Hardware.Current; }); };
            // asked once the window is there: another graphics card or driver than at the test of this computer
            bool cardChecked = false;
            Win.ContentRendered += (s, e) => { if (cardChecked) return; cardChecked = true; Win.Dispatcher.BeginInvoke(new Action(CheckTestedCard), System.Windows.Threading.DispatcherPriority.ApplicationIdle); };
            // the installer can choose the mode: the one who installed it sees Settings > Limits at the very first start (nothing watched yet), once,
            // with the mode and the parental lock (test mode firststart)
            bool fresh = history.Count == 0;
            Win.ContentRendered += (s, e) =>
            {
                if (!fresh || Settings.Current.kids == 0 || Locked || Settings.Current.limitsShown || (Environment.GetEnvironmentVariable("SIMPLETUBE_TEST") ?? "firststart") != "firststart") return;
                fresh = false;
                Win.Dispatcher.BeginInvoke(new Action(ShowLimitsFirst), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };
        }

        void LoadCatalog()
        {
            if (refresh != null) { refresh.Cancel(); refresh = null; }
            catalog = Database.ReadCatalog(Settings.CatalogFile);
            newOrder = Picker.Order(catalog, history, new List<string>());
            if (CatalogAge() > Refresher.RefreshHours) StartRefresh();
            else if (Settings.Kids && catalog.Values.Any(v => string.IsNullOrEmpty(v.audience))) StartRefresh(true);
        }

        // ---------------- language and mode ----------------
        static string T(string key) { return Language.T(key); }
        void ApplyTexts()
        {
            foreach (var k in Language.Keys) Win.Resources["t." + k] = T(k);
            Element<TextBlock>("TitleVersion").Text = Paths.Shown(Paths.MyVersion);
            int mode = Settings.Current.kids;
            Element<TextBlock>("KidsBadgeText").Text = T(mode == 2 ? "mode-kids" : mode == 1 ? "mode-young" : mode == 3 ? "mode-senior" : "mode-all");
            // no badge in Unrestricted: only the modes that change what is offered are shown
            Element<Border>("KidsBadge").Visibility = mode == 0 ? Visibility.Hidden : Visibility.Visible;
            ShowSearchMenu();
            Win.FlowDirection = Language.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Element<ContentControl>("TableHeader").Content = new TableRow { Title = T("col-video"), Channel = T("col-channel"), Plays = T("col-played"), Completed = T("col-finished"), Minutes = T("col-minutes"), Ended = T("col-ended"), LastPlayed = T("col-last") };
        }
        // After a change of the language or the kids mode: other texts and another catalog
        void ModeChanged()
        {
            Settings.Save();
            ApplyTexts();
            LoadCatalog();
            ApplySize();
            ShowSettings();
        }

        static Tile TileUnderMouse(object source)
        {
            var f = source as FrameworkElement;
            return f == null ? null : f.DataContext as Tile;
        }

        // ---------------- timer ----------------
        void Tik()
        {
            // only after a few seconds: a version that crashes right away must be rolled back by the launcher
            if (!confirmed && sinceShown.Elapsed.TotalSeconds > 8) Confirm();
            SetPlayerIcon();
            // the video is already playing: prepare the closing text under the player
            if (mpv != null && File.Exists(PlaybackLog)) txtOverlay.Text = T("closing");
        }
        void Confirm()
        {
            if (confirmed || (videos.Count > 0 && tiles.Count == 0)) return;
            confirmed = true;
            try { Paths.ReportReady(); } catch (Exception e) { Files.Error("reporting to the launcher: " + e.Message); }
        }

        // ---------------- pages ----------------
        IEnumerable<Video> FromHistory(Func<WatchRecord, bool> condition, Func<WatchRecord, DateTime> time, bool byCount)
        {
            return history.Where(e => condition(e.Value) && hidden.Allows(e.Key, e.Value.channelId) && Audience.Suitable(e.Value.audience, e.Value.title, e.Value.channel, e.Value.channelId, e.Value.duration))
                .OrderByDescending(e => byCount ? e.Value.plays : 0).ThenByDescending(e => time(e.Value))
                .Select(e => new Video { id = e.Key, title = e.Value.title, channel = e.Value.channel, channelId = e.Value.channelId, duration = e.Value.duration, audience = e.Value.audience });
        }
        List<Video> Videos(string which)
        {
            switch (which)
            {
                case "history": return FromHistory(z => true, z => z.Played, false).ToList();
                case "favorites": return FromHistory(z => z.plays >= 2, z => z.Played, true).ToList();
                case "find": return found.ToList();
            }
            var v = FromHistory(z => z.unfinished == true, z => z.Played, false).Take(1).ToList();
            foreach (var id in newOrder)
            {
                Video x;
                if (!history.ContainsKey(id) && catalog.TryGetValue(id, out x) && hidden.Allows(id, x.channelId) && Audience.Suitable(x.audience, x.title, x.channel, x.channelId, x.duration)) v.Add(x);
            }
            return v;
        }


        void Show(string which)
        {
            page = which;
            foreach (var d in tiles) d.Cancelled = true;
            tiles.Clear();
            bool isSettings = which == "settingsPage";
            bool isOverview = which == "overview", isAccount = which == "account";
            scroller.Visibility = isSettings || isOverview || isAccount ? Visibility.Collapsed : Visibility.Visible;
            overviewPage.Visibility = isOverview ? Visibility.Visible : Visibility.Collapsed;
            accountPage.Visibility = isAccount ? Visibility.Visible : Visibility.Collapsed;
            settingsPage.Visibility = isSettings ? Visibility.Visible : Visibility.Collapsed;
            if (isSettings) { videos = new List<Video>(); settingsPage.ScrollToTop(); ShowSettings(); return; }
            if (isOverview) { videos = new List<Video>(); overviewPage.ScrollToTop(); ShowOverview(); return; }
            if (isAccount) { videos = new List<Video>(); accountPage.ScrollToTop(); ShowAccount(); return; }
            unlocked = false;
            ShowSearchBar();
            videos = Videos(which);
            scroller.ScrollToTop();
            Footer();
            AddTiles(30);
        }

        // Three rows are filled with gray shapes until enough videos are found
        void ShowSkeletons()
        {
            int n = page == "new" && refresh != null ? Math.Max(0, 3 * (int)-sizeSlider.Value - videos.Count) : 0;
            while (skeletons.Count > n) skeletons.RemoveAt(skeletons.Count - 1);
            while (skeletons.Count < n) skeletons.Add(new Skeleton());
            searchingShown = n > 0;
            ShowStatus();
        }
        // The launcher writes data\updates\status.txt while it downloads an update, so the user knows something is going on
        string updateText = ""; bool searchingShown;
        // a refresh in the background, with enough videos to choose from, is not announced
        void ShowStatus() { txtStatus.Text = searchingShown ? T("searching") : updateText != "" ? updateText : notice; }
        void ShowUpdateStatus()
        {
            string s = "";
            // a status written before this start belongs to the version that runs now: the launcher deletes it only once this one reports that it works,
            // and a slow computer would otherwise ask for the same update again right after the restart
            try { string f = Path.Combine(Paths.UpdatesDir, "status.txt"); if (File.Exists(f) && File.GetLastWriteTime(f) > Process.GetCurrentProcess().StartTime) s = File.ReadAllText(f).Trim(); } catch { }
            updateText = s == "downloading" ? T("update-downloading") : s == "ready" ? ReadyText() : "";
            ShowStatus();
            // A downloaded update is used at the next start, but the program is only hidden when closed.
            // So it restarts itself while nobody uses it: hidden, nothing playing, running for a while.
            // Only with a launcher that can do it (it sets SIMPLETUBE_RESTART: the exit code that asks for the restart).
            int code;
            if (s != "ready" || mpv != null || exiting || !int.TryParse(Environment.GetEnvironmentVariable("SIMPLETUBE_RESTART"), out code)) return;
            bool minimized = Win.IsVisible && Win.WindowState == WindowState.Minimized;
            if ((!Win.IsVisible || minimized) && (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMinutes > 1)
            {
                // hidden or minimized: quietly, no question and no window of the launcher; a minimized one comes back minimized
                Files.Log("updates.log", "Restarting the application to use the downloaded update" + (minimized ? ", minimized" : ""));
                if (minimized) try { File.WriteAllText(MinimizedAfterRestart, ""); } catch { }
                Exit(code);
            }
            // in the window: a countdown, without a click the program restarts and shows the window again; once per run
            else if (Win.IsVisible && !minimized && !updateAsked && Win.OwnedWindows.Count == 0)
            {
                updateAsked = true;
                if (!AskUpdate()) { Files.Log("updates.log", "The restart for the update was postponed"); return; }
                Files.Log("updates.log", "Restarting the application to use the downloaded update, with the window");
                try { File.WriteAllText(ShowAfterRestart, T("update-restarting")); } catch { }        // the launcher shows this text until the new window appears
                Exit(code);
            }
        }
        bool updateAsked;
        const int UpdateCountdown = 30;

        // The button at the end of the settings: the launcher checks for a new version at once (see Updates.cs).
        // It writes data\updates\last-check.txt at the end of the check and status.txt while it downloads.
#if TEST
        const string LauncherSuffix = "Test";
#else
        const string LauncherSuffix = "";
#endif
        DateTime checkAsked; DispatcherTimer checkTimer;
        void CheckUpdatesNow()
        {
            try { using (var e = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SimpleTubeCheckUpdates" + LauncherSuffix)) e.Set(); }
            catch (Exception e) { Files.Error("asking for an update check: " + e.Message); }
            checkAsked = DateTime.Now;
            Element<TextBlock>("TxtUpdateCheck").Text = T("update-checking");
            if (checkTimer == null) { checkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; checkTimer.Tick += (s, e) => CheckProgress(); }
            checkTimer.Start();
        }
        void CheckProgress()
        {
            string status = "", last = Path.Combine(Paths.UpdatesDir, "last-check.txt");
            try { string f = Path.Combine(Paths.UpdatesDir, "status.txt"); if (File.Exists(f)) status = File.ReadAllText(f).Trim(); } catch { }
            bool checkedNow = File.Exists(last) && File.GetLastWriteTime(last) >= checkAsked.AddSeconds(-2);
            if (status == "available" && checkedNow) { checkTimer.Stop(); OfferNewest(); return; }
            string text = status == "downloading" ? T("update-downloading") : status == "ready" && checkedNow ? ReadyText()
                : checkedNow ? T("update-none") : (DateTime.Now - checkAsked).TotalSeconds > 60 ? T("update-failed") : T("update-checking");
            Element<TextBlock>("TxtUpdateCheck").Text = text;
            ShowVersion();      // the launcher writes the newest version at the start of the check, before it downloads it
            if (text != T("update-checking") && text != T("update-downloading")) { checkTimer.Stop(); if (page == "settingsPage") ShowSettings(); ShowUpdateStatus(); }
        }
        // An older version chosen in the installer stays (data\updates\hold.txt, see Updates.cs of the launcher); after the button it asks for the newest
        void OfferNewest()
        {
            string v = "";
            try { v = File.ReadAllText(Path.Combine(Paths.UpdatesDir, "newest-version.txt")).Trim(); } catch { }
            var t = Element<TextBlock>("TxtUpdateCheck");
            if (Ask(Language.T("update-available", Paths.Shown(v)), T("update-install"), T("update-later")))
            {
                Files.Log("updates.log", "The user wants version " + v + ", no longer staying on " + Paths.MyVersion);
                try { File.Delete(Path.Combine(Paths.UpdatesDir, "hold.txt")); } catch { }
                CheckUpdatesNow();      // now the launcher downloads it, then the restart is offered as for any update
            }
            else { Files.Log("updates.log", "The user stays on " + Paths.MyVersion); t.Text = Language.T("update-held", Paths.Shown(v)); }
        }
        // with the number of the new version of the application; only tools (yt-dlp, mpv, deno) have none
        static string ReadyText() { string v = Paths.PendingVersion(); return v == null ? T("update-ready") : Language.T("update-ready-version", Paths.Shown(v)); }
        static string RestartText() { string v = Paths.PendingVersion(); return v == null ? T("update-restart") : Language.T("update-restart-version", Paths.Shown(v)); }
        // the seconds left are in the button, the text stays still
        static string RestartButton(int seconds) { return T("update-now") + " (" + seconds + ")"; }
        // the application started after the restart shows its window, although the launcher starts it next to the clock
        public static readonly string ShowAfterRestart = Path.Combine(Paths.UpdatesDir, "show-after-restart.txt");
        public static readonly string MinimizedAfterRestart = Path.Combine(Paths.UpdatesDir, "minimized-after-restart.txt");
        bool AskUpdate()
        {
            var w = CreateDialog(RestartText(), RestartButton(UpdateCountdown), T("update-later"));
            var now = (Button)((StackPanel)((StackPanel)w.Content).Children[1]).Children[0];
            w.ContentRendered += (s, e) => now.MinWidth = now.ActualWidth;      // the same width when the seconds get fewer digits
#if TEST
            w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -4000; w.Top = 0;      // not on the screen of the user
            w.ContentRendered += (s, e) => { w.UpdateLayout(); Screenshot(w, (int)w.ActualWidth, (int)w.ActualHeight, "window-update-countdown"); };
#endif
            int left = UpdateCountdown;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) =>
            {
                if (--left <= 0) { timer.Stop(); w.DialogResult = true; return; }
                now.Content = RestartButton(left);
            };
            timer.Start();
#if TEST
            w.Closed += (s, e) => L("countdown closed, result " + w.DialogResult + " after " + (UpdateCountdown - left) + " s");
#endif
            try { return w.ShowDialog() == true; } finally { timer.Stop(); }
        }
        void Footer()
        {
            ShowSkeletons();
            if (tiles.Count < videos.Count) footer.Text = T("loading-more");
            else if (page == "find") footer.Text = findStatus;
            else if (page != "new") footer.Text = videos.Count > 0 ? "" : T("empty");
            else if (refresh != null) footer.Text = T("searching");
            else footer.Text = T(videos.Count > 0 ? "end" : "offline");
        }

        // Tiles are added two at a time with low priority, so that scrolling fits in between
        void AddTiles(int count)
        {
            target = count;
            if (adding) return;
            adding = true;
            Win.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(AddBatch));
        }
        void AddBatch()
        {
            int ended = Math.Min(target, videos.Count);
            for (int n = 0; n < 2 && tiles.Count < ended; n++) tiles.Add(NewTile(videos[tiles.Count]));
            if (tiles.Count < ended) { Win.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(AddBatch)); return; }
            adding = false;
            Footer();
            // with small pictures one batch may not fill the window, so check again after it is drawn
            Win.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(LoadMoreIfNeeded));
        }

        // Add more tiles before the end can be seen. When new videos run out, look for more on YouTube.
        void LoadMoreIfNeeded()
        {
            if (page == "settingsPage" || page == "overview" || page == "account" || adding || scroller.VerticalOffset < scroller.ScrollableHeight - 1.5 * scroller.ViewportHeight) return;
            if (tiles.Count < videos.Count) AddTiles(tiles.Count + BatchSize);
            else if (page == "new" && refresh == null && (DateTime.Now - lastRefresh).TotalMinutes >= 30 && CatalogAge() > 0.5 && MayRefresh) { StartRefresh(); Footer(); }
        }

        static string Duration(int s)
        {
            return s >= 3600 ? string.Format("{0} {2} {1:00} {3}", s / 3600, s % 3600 / 60, T("hours"), T("minutes")) : Math.Max(1, (int)Math.Round(s / 60.0)) + " " + T("minutes");
        }
        Tile NewTile(Video v)
        {
            var d = new Tile { DoneShown = Visibility.Collapsed, Id = v.id, Title = v.title ?? "", Info = v.channel ?? "", Length = Duration(v.duration), Channel = v.channel ?? "", ChannelId = Paths.NoChannel(v.channelId) ? "" : v.channelId };
            WatchRecord h;
            if (history.TryGetValue(v.id, out h))
            {
                d.Info = Language.T("played", h.plays) + (d.Channel == "" ? "" : "  ·  " + d.Channel);
                if (h.unfinished == true && h.duration > 0) d.Progress = 212.0 * Math.Min(1.0, (double)h.position / h.duration);
                else if (h.completes > 0) { d.Progress = 212; d.DoneShown = Visibility.Visible; }
            }
            imageQueue.Add(d);
            return d;
        }
        void LoadImages()
        {
            foreach (var d in imageQueue.GetConsumingEnumerable())
            {
                if (d.Cancelled) continue;
                try
                {
                    string f = ThumbnailStore.Download(d.Id);
                    if (f == null) continue;
                    var b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 320; b.StreamSource = new MemoryStream(File.ReadAllBytes(f)); b.EndInit();
                    b.Freeze();
                    d.Image = b;
                }
                catch (Exception) { try { File.Delete(Path.Combine(Paths.Thumbnails, d.Id + ".jpg")); } catch { } }      // a damaged file is downloaded again next time
            }
        }

        // ---------------- refreshing the catalog ----------------
        static double CatalogAge()
        {
            return File.Exists(Settings.CatalogFile) ? (DateTime.Now - File.GetLastWriteTime(Settings.CatalogFile)).TotalHours : double.MaxValue;
        }
        // after YouTube asked for a sign-in nothing is asked in the background for some hours, only an empty offer is still filled
        bool MayRefresh { get { return !YouTubePause.Active || catalog.Count == 0; } }
        void StartRefresh(bool onlyAudience = false)
        {
            if (refresh != null || !MayRefresh) return;
            lastRefresh = DateTime.Now;
            Refresher o = null;
            o = refresh = new Refresher(new List<string>(newOrder), v => Win.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (refresh == o) AcceptCatalog(v); })));
            refresh.OnlyAudience = onlyAudience;
            refresh.Start();
        }
        void AcceptCatalog(RefreshResult v)
        {
            if (v == null || v.Finished) refresh = null;
            if (v != null)
            {
                catalog = v.Catalog; newOrder = v.Order;
                bool changed = false; WatchRecord z;
                foreach (var x in v.Audiences) if (history.TryGetValue(x.Key, out z) && string.IsNullOrEmpty(z.audience)) { z.audience = x.Value; changed = true; }
                if (changed) Files.Write(Database.HistoryFile, history);
            }
            if (page != "new") return;
            // leave the displayed tiles in place, only append new videos after them
            var existing = new HashSet<string>(videos.Select(x => x.id));
            videos.AddRange(Videos("new").Where(x => !existing.Contains(x.id)));
            if (tiles.Count < 30) AddTiles(30);
            Footer();
            LoadMoreIfNeeded();
        }

        // ---------------- playback ----------------
        static string Quote(string s) { return "\"" + s.Replace("\"", "") + "\""; }
        void Play(Tile d)
        {
            if (mpv != null || benchmark != null) return;
            notice = "";
            // the next three videos of the same page follow, a short page is completed with new ones
            var queued = videos.Skip(Math.Max(0, tiles.IndexOf(d))).Take(4).ToList();
            if (queued.Count < 4 && page != "new")
                queued.AddRange(Videos("new").Where(v => !history.ContainsKey(v.id) && !queued.Any(q => q.id == v.id)).Take(4 - queued.Count).ToList());
            var queue = queued.Select(v => v.id).ToList();
            string queueFile = QueueForPlayer(queued);
            // unfinished videos continue (a few seconds earlier) if the user saw at least a minute of them
            var position = new List<string>();
            foreach (var id in queue) { WatchRecord h; if (history.TryGetValue(id, out h) && h.unfinished == true && h.position > 60) position.Add(id + ":" + (h.position - 5)); }

            string cache = Path.Combine(Paths.Data, "cache");
            var a = new List<string> {
                // no configuration from the computer, everything needed is here
                "--no-config", "--profile=fast", "--vo=gpu", "--hwdec=" + Settings.Current.Hwdec(), "--framedrop=vo",
                Quote("--gpu-shader-cache-dir=" + Path.Combine(cache, "mpv")),
                Quote("--ytdl-format=" + Settings.Current.Format()),
                Quote("--script-opts-append=ytdl_hook-ytdl_path=" + Paths.YtDlp),
                Quote("--ytdl-raw-options-append=js-runtimes=deno:" + Paths.Deno),
                Quote("--ytdl-raw-options-append=cache-dir=" + Path.Combine(cache, "yt-dlp")),
                "--ytdl-raw-options-append=ignore-config=",
                "--cache=yes", "--demuxer-max-bytes=150MiB", "--demuxer-readahead-secs=30", "--sid=no", "--sub-auto=no",
                "--fs", "--ontop", "--idle=no", "--force-window=immediate", "--keep-open=no", Quote("--title=SimpleTube"),
                Quote("--script-opts-append=player-opening=" + T("opening")), Quote("--script-opts-append=player-closing=" + T("closing")),
                Quote("--script-opts-append=player-noads=" + T("no-ads")), "--screen=" + PlaybackScreen(), "--fs-screen=" + PlaybackScreen(), "--script-opts-append=player-accent=" + Theme.AccentBgr,
                // no mpv controls or keys, player.lua draws the controls
                "--osc=no", "--osd-bar=no", "--taskbar-progress=no", "--osd-playing-msg=", "--input-default-bindings=no", "--input-doubleclick-time=0",
                "--window-dragging=no", "--drag-and-drop=no", "--load-console=no", "--load-select=no", "--load-commands=no",
                "--load-stats-overlay=no", "--load-positioning=no", "--load-context-menu=no",
                Quote("--script=" + Path.Combine(Paths.AppDir, "player.lua")),
                Quote("--input-conf=" + Path.Combine(Paths.AppDir, "input.conf")),
                Quote("--script-opts-append=player-log=" + PlaybackLog),
                // the player's own record for reports (Feedback.cs): this playback and the one before
                Quote("--log-file=" + MpvLog),
                Quote("--script-opts-append=player-cannot-play=" + T("cannot-play")), Quote("--script-opts-append=player-back=" + T("click-back")),
                Quote("--script-opts-append=player-queue=" + queueFile), Quote("--script-opts-append=player-next=" + T("next-video")),
                Quote("--script-opts-append=player-stop=" + T("next-stop")), Quote("--script-opts-append=player-then=" + T("next-then"))
            };
            foreach (var r in WhyNotLoaded) a.Add(Quote("--script-opts-append=player-why-" + r + "=" + T("why-" + r)));
            // a video YouTube gives only to a signed-in user is tried once more with the YouTube sign-in (SignIn.cs); for adults only in Unrestricted and Senior
            if (SignIn.SignedIn) a.Add(Quote("--script-opts-append=player-signin=" + SignIn.CookiesFile));
            // YouTube wanted it a while ago: with the sign-in at once, not one refused query before each video
            if (SignIn.SignedIn && YouTubePause.Active) a.Add("--script-opts-append=player-signin-first=yes");
            if (!Settings.Kids && Settings.Current.signInAdult) a.Add("--script-opts-append=player-signin-age=yes");
            try { if (File.Exists(MpvLog)) File.Copy(MpvLog, Paths.InData("mpv-previous.log"), true); } catch { }
            Files.Log("playback.log", "Start: hwdec " + Settings.Current.Hwdec() + ", format " + Settings.Current.Format() + ", screen " + PlaybackScreen() + ", " + string.Join(" ", queue));
            if (position.Count > 0) a.Add("--script-opts-append=player-start=" + string.Join(";", position));
#if TEST
            a.Add(Environment.GetEnvironmentVariable("SIMPLETUBE_MPV") ?? "");
#endif
            a.AddRange(queue.Select(id => "https://www.youtube.com/watch?v=" + id));
            try
            {
                playerIconSet = false;
                txtOverlay.Text = T("opening");
                overlay.Visibility = Visibility.Visible;
                mpv = new Process { EnableRaisingEvents = true, StartInfo = new ProcessStartInfo(Paths.Mpv, string.Join(" ", a)) { UseShellExecute = false, WorkingDirectory = Paths.Data } };
                var started = DateTime.Now; var process = mpv;
                mpv.Exited += (s, e) =>
                {
                    int code = -1; try { code = process.ExitCode; } catch { }
                    Files.Log("playback.log", "The player ended with code " + code + " after " + (int)(DateTime.Now - started).TotalSeconds + " s");
                    Win.Dispatcher.BeginInvoke(new Action(PlaybackEnded));
                };
                mpv.Start();
            }
            catch (Exception e) { mpv = null; overlay.Visibility = Visibility.Collapsed; Files.Error("mpv did not start: " + e.Message); }
        }
        string askSignIn;
        // the same choice as in player.lua: the robot check, a sign-in YouTube no longer accepts, a video for adults where they may play
        static bool WantsSignIn(string reason) { return reason == "bot" || reason == "signin" || (reason == "age" && !Settings.Kids && Settings.Current.signInAdult); }
        void PlaybackEnded()
        {
            mpv = null; askSignIn = null;
            try { ImportPlayback(); } catch (Exception e) { Files.Error("writing history: " + e); }
            ShowStatus();
            Show(page);
            overlay.Visibility = Visibility.Collapsed;
#if !TEST
            Win.WindowState = WindowState.Maximized; Win.Activate();
#endif
            if (CatalogAge() > Refresher.RefreshHours) StartRefresh();
            if (askSignIn != null) { string r = askSignIn; askSignIn = null; Win.Dispatcher.BeginInvoke(new Action(() => AskSignIn(r))); }
        }

        // The queue for the screen while the next video loads (player.lua): a line "id, title, channel, picture, width, height" for each video.
        // The pictures are raw BGRA for mpv's overlay-add, in pixels of the playback screen: the next video large, the later ones smaller
        // and dimmed. A video whose picture is not downloaded yet gets none.
        string QueueForPlayer(List<Video> queued)
        {
            string file = Path.Combine(Paths.TempDir, "queue.txt");
            double scale = 1;
            try { var size = Hardware.Screens()[PlaybackScreen()].Value; scale = int.Parse(size.Substring(size.IndexOf('×') + 1)) / 768.0; } catch { }
            Func<string, string> clean = x => (x ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            var lines = new List<string>();
            for (int i = 0; i < queued.Count; i++)
            {
                var v = queued[i];
                string picture = "", jpg = Path.Combine(Paths.Thumbnails, v.id + ".jpg");
                // the first is the clicked one; any later one can be the next
                int w = (int)Math.Round(480 * scale), h = (int)Math.Round(270 * scale);
                try
                {
                    if (File.Exists(jpg))
                    {
                        for (int k = 0; k < 2; k++)
                        {
                            // large (when this one is next) and small, dimmed (when it waits after another)
                            int pw = k == 0 ? w : w / 2, ph = k == 0 ? h : h / 2;
                            string raw = Path.Combine(Paths.TempDir, "queue-" + i + (k == 0 ? "" : "-small") + ".bgra");
                            WriteBgra(jpg, raw, pw, ph, k == 0 ? 1 : 0.55, 12 * scale);
                            if (k == 0) picture = raw;
                        }
                    }
                }
                catch (Exception e) { picture = ""; Files.Error("picture for the player " + v.id + ": " + e.Message); }
                lines.Add(string.Join("\t", v.id, clean(v.title), clean(v.channel), picture, w, h));
            }
            try { File.WriteAllLines(file, lines); } catch (Exception e) { Files.Error("writing the queue: " + e.Message); }
            return file;
        }
        // a picture filling w×h (cut to its shape), brightness 0 to 1, corners rounded like the cards of the program (radius in pixels)
        static void WriteBgra(string jpg, string raw, int w, int h, double brightness, double radius)
        {
            var src = new BitmapImage();
            src.BeginInit(); src.CacheOption = BitmapCacheOption.OnLoad; src.UriSource = new Uri(jpg); src.EndInit();
            double k = Math.Max((double)w / src.PixelWidth, (double)h / src.PixelHeight);
            var scaled = new TransformedBitmap(src, new ScaleTransform(k, k));
            int cx = Math.Max(0, (scaled.PixelWidth - w) / 2), cy = Math.Max(0, (scaled.PixelHeight - h) / 2);
            var cut = new CroppedBitmap(scaled, new Int32Rect(cx, cy, Math.Min(w, scaled.PixelWidth - cx), Math.Min(h, scaled.PixelHeight - cy)));
            var bgra = new FormatConvertedBitmap(cut, PixelFormats.Bgra32, null, 0);
            var px = new byte[w * h * 4];
            bgra.CopyPixels(new Int32Rect(0, 0, bgra.PixelWidth, bgra.PixelHeight), px, w * 4, 0);
            for (int i = 0; i < px.Length; i++) px[i] = (i & 3) == 3 ? (byte)255 : (byte)(px[i] * brightness);
            // mpv takes premultiplied alpha: outside the rounded corner everything is 0, on its edge partly
            int r = (int)Math.Ceiling(radius);
            for (int y = 0; y < Math.Min(r, h); y++)
                for (int x = 0; x < Math.Min(r, w); x++)
                {
                    double dx = radius - (x + 0.5), dy = radius - (y + 0.5);
                    double cover = Math.Max(0, Math.Min(1, radius - Math.Sqrt(dx * dx + dy * dy) + 0.5));
                    if (cover >= 1) continue;
                    foreach (int p in new[] { y * w + x, y * w + (w - 1 - x), (h - 1 - y) * w + x, (h - 1 - y) * w + (w - 1 - x) })
                        for (int c = 0; c < 4; c++) px[p * 4 + c] = (byte)(px[p * 4 + c] * cover);
                }
            File.WriteAllBytes(raw, px);
        }

        // why yt-dlp could not get a video (why_of in player.lua), each has the text "why-<reason>"
        static readonly string[] WhyNotLoaded = { "bot", "private", "age", "upcoming", "country", "removed", "network", "signin", "other" };
        class Playback { public string Id, Reason, Decoder; public int Position, Duration, Watched, Dropped, Height; public double Fps; }
        static string MpvLog { get { return Paths.InData("mpv.log"); } }
        // one line per video for reports (Feedback.cs): what was played and how it went
        void LogPlayback(Playback p)
        {
            WatchRecord z; history.TryGetValue(p.Id, out z);
            Files.Log("playback.log", string.Format(CultureInfo.InvariantCulture, "{0} | {1} | {2}: watched {3} s, position {4} of {5} s, end {6}, dropped {7} frames ({8:P1}) at {9:0.##} fps {10}p, decoder {11}",
                p.Id, z != null ? z.title : "", z != null ? z.channel : "", p.Watched, p.Position, p.Duration, p.Reason ?? "none (the player closed without an end)",
                p.Dropped, p.Watched > 0 && p.Fps > 0 ? p.Dropped / (p.Watched * p.Fps) : 0, p.Fps, p.Height, p.Decoder == "no" ? "processor" : p.Decoder ?? "?"));
        }
        Playback worst;      // the video with the most dropped frames in the last playback
        static double DropShare(Playback p) { return p == null || p.Watched < 60 || p.Fps <= 0 ? 0 : p.Dropped / (p.Watched * p.Fps); }
        void SavePlayback(Playback p)
        {
            if (p == null) return;
            LogPlayback(p);
            if (DropShare(p) > DropShare(worst)) worst = p;
            var z = history[p.Id];
            z.watchedSec += p.Watched;
            if (p.Duration <= 0) return;
            z.duration = p.Duration;
            bool completed = p.Position >= 0.9 * p.Duration;
            if (completed) { z.completes++; z.lastCompleted = z.lastPlayed; }
            z.unfinished = !completed;
            z.position = completed ? 0 : p.Position;
        }
        // Turn what was played and for how long (written by player.lua) into history
        void ImportPlayback()
        {
            if (!File.Exists(PlaybackLog)) return;
            DateTime current = DateTime.Now; int order = 0; Playback p = null; worst = null;
            bool withSignIn = false;      // since a line SIGNIN the videos are played with it
            foreach (var r in File.ReadAllLines(PlaybackLog, Files.Utf8))
            {
                var c = r.Split('\t');
                if (c[0] == "START" && c.Length > 1)
                {
                    SavePlayback(p);
                    if (!withSignIn) YouTubePause.Clear();       // YouTube gives videos without questions again
                    WatchRecord z;
                    if (!history.TryGetValue(c[1], out z))
                    {
                        var v = KnownVideo(c[1]);
                        history[c[1]] = z = new WatchRecord { unfinished = true, title = v.title ?? "", channel = v.channel ?? "", channelId = v.channelId ?? "", duration = v.duration, audience = v.audience };
                    }
                    z.plays++; z.kids = Settings.Kids; z.mode = Settings.Current.kids;
                    z.lastPlayed = current.AddSeconds(order++).ToString("o");       // keep the order of the queue
                    p = new Playback { Id = c[1] };
                }
                else if (p != null && (c[0] == "POSITION" || c[0] == "END") && c.Length > 5 && c[1] == p.Id)
                {
                    int.TryParse(c[2], out p.Position); int.TryParse(c[4], out p.Duration); int.TryParse(c[5], out p.Watched);
                    if (c[0] == "END") p.Reason = c.Length > 6 ? c[6] : "?";
                    if (c.Length > 6 && c[6] == "error") Files.Error("mpv: playback error " + p.Id);
                }
                else if (p != null && c[0] == "FRAMES" && c.Length > 4 && c[1] == p.Id)
                {
                    int.TryParse(c[2], out p.Dropped); double.TryParse(c[3], NumberStyles.Float, CultureInfo.InvariantCulture, out p.Fps); int.TryParse(c[4], out p.Height);
                    if (c.Length > 5) p.Decoder = c[5];
                    // DXVA2 directly or copied back: the settings name it (Hardware.Dxva2Name)
                    if ((p.Decoder == "dxva2" || p.Decoder == "dxva2-copy") ) { string card = Hardware.PrimaryAdapter(); if (p.Decoder != Settings.Current.dxva2Seen || card != Settings.Current.dxva2Card) { Settings.Current.dxva2Seen = p.Decoder; Settings.Current.dxva2Card = card; Settings.Save(); } }
                }
                else if (c[0] == "SIGNIN" && c.Length > 2)
                {
                    withSignIn = true; if (c[2] == "bot") YouTubePause.Set("playback");
                    Files.Log("playback.log", "Tried again with the YouTube sign-in (" + c[2] + "): " + c[1]);
                }
                else if (c[0] == "ERROR")
                {
                    Files.Error("mpv: cannot load video " + (c.Length > 1 ? c[1] : "")); Files.Log("playback.log", "Cannot load " + (c.Length > 1 ? c[1] : ""));
                    // the clicked video itself: the reason stays in the status line. When the sign-in would help, player.lua closed at once
                    // and the window explains it (AskSignIn); other reasons the player showed itself.
                    string reason = c.Length > 2 && WhyNotLoaded.Contains(c[2]) ? c[2] : "other";
                    if (reason == "bot") YouTubePause.Set("playback");
                    // a later video of the queue refused by the robot check: the player closed too, without asking the others
                    if (p != null && reason == "bot") notice = T("cannot-play") + ": " + T("why-bot");
                    if (p == null) { notice = T("cannot-play") + ": " + T("why-" + reason); if (WantsSignIn(reason)) askSignIn = reason; }
                }
            }
            SavePlayback(p);
            Files.Write(Database.HistoryFile, history);
            File.Delete(PlaybackLog);
            CheckStutter();
        }

        // The graphics card says what it can decode, but not whether the whole computer manages it. When more than a tenth of the frames
        // of a video watched for at least a minute were not shown, the automatic values go one step down: first 30 frames instead of 60,
        // then a lower resolution (up to 1080p with H.264 again). Values chosen by the user are kept, only advice is shown.
        public const double StutterShare = 0.1;
        string notice = "";
        void CheckStutter()
        {
            if (DropShare(worst) <= StutterShare) return;
            var v = Settings.Current; var h = Hardware.Current;
            string before = h.Codec + " " + h.Resolution + "p " + h.Fps;
            // from what really stuttered: a video may have had less than the chosen resolution, or only 30 frames
            int played = worst.Height > 0 ? Settings.Resolutions.Where(x => x >= 0.9 * worst.Height).DefaultIfEmpty(2160).Min() : h.Resolution;
            int lower = Settings.Resolutions.Where(x => x < Math.Min(h.Resolution, played)).DefaultIfEmpty(0).Max();
            if (v.fps == 0 && h.Fps > 30 && worst.Fps > 31) v.autoMaxFps = 30;
            else if (v.resolution == 0 && lower > 0) v.autoMaxResolution = lower;
            else
            {
                Files.Log("hardware.log", string.Format("Stuttering ({0:P0} of frames dropped, {1}), nothing automatic left to lower", DropShare(worst), worst.Id));
                notice = T("stutter-manual"); ShowStatus(); return;
            }
            Settings.Save(); h.Choose();
            Files.Log("hardware.log", string.Format("Stuttering ({0:P0} of frames dropped at {1}p, {2}): {3} -> {4} {5}p {6}", DropShare(worst), worst.Height, worst.Id, before, h.Codec, h.Resolution, h.Fps));
            notice = Language.T("stutter-lowered", h.Resolution + "p, " + h.Fps + " fps"); ShowStatus();
        }

        // ---------------- size of items ----------------
        // The user chooses the number of pictures in a row. The range and the size come from the window width: a picture is
        // a whole number of pixels wide and the few remaining pixels go to the left menu, so a row always fills the width exactly.
        readonly ScaleTransform frameScale = new ScaleTransform(1, 1), contentScale = new ScaleTransform(1, 1);
        bool updatingRange;
        double? scrollRatio;

        double WindowWidth { get { return Win.ActualWidth > 0 ? Win.ActualWidth : SystemParameters.PrimaryScreenWidth; } }
        double WindowHeight { get { return Win.ActualHeight > 0 ? Win.ActualHeight : SystemParameters.PrimaryScreenHeight; } }

        void ComputeRange()
        {
            int min = (int)Math.Max(2, Math.Round(WindowWidth / 600)), max = (int)Math.Max(min + 1, Math.Floor(WindowWidth / 145));
            int n = Settings.Current.columns > 0 ? Settings.Current.columns : (int)Math.Round((WindowWidth - 210) / 227);
            updatingRange = true;
            sizeSlider.Minimum = -max; sizeSlider.Maximum = -min; sizeSlider.Value = -Math.Max(min, Math.Min(max, n));
            updatingRange = false;
            ApplySize();
        }
        void ApplySize()
        {
            int n = (int)-sizeSlider.Value;
            // base: a picture is 227 units including the gap, the menu is 170 units; with many pictures in a row (chosen for a small screen)
            // the menu is narrower, down to 115 units, and its texts shrink to fit
            double menuBase = Math.Max(115, 170 - 14 * Math.Max(0, n - 5));
            double scrollBar = SystemParameters.VerticalScrollBarWidth, maxScale = WindowHeight / (SearchAllowed ? 790 : 650);       // the menu must fit the height, beyond that only the pictures grow
            double space = WindowWidth - scrollBar - 18.5, m = space / (227.0 * n + menuBase);
            if (m > maxScale) m = (space - menuBase * maxScale) / (227.0 * n);
            double dpi = VisualTreeHelper.GetDpi(Win).DpiScaleX, pitch = Math.Floor(227 * m * dpi) / dpi;
            double contentM = pitch / 227, frameM = Math.Min(contentM, maxScale), menu = space - n * pitch;
            txtSize.Text = Language.T("per-row", n);
            if (scrollRatio == null)
            {
                // after the change stay at about the same place in the list
                scrollRatio = scroller.ExtentHeight > 0 ? scroller.VerticalOffset / scroller.ExtentHeight : 0;
                Win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    double p = scrollRatio ?? 0; scrollRatio = null;
                    scroller.ScrollToVerticalOffset(p * scroller.ExtentHeight); LoadMoreIfNeeded();
                }));
            }
            contentScale.ScaleX = contentScale.ScaleY = contentM;
            frameScale.ScaleX = frameScale.ScaleY = frameM;
            sideMenu.Width = menu / frameM;
            sizePanel.Margin = new Thickness(0, 0, Math.Max(0, menu + 18 - scrollBar), 0);      // keep the slider in the middle of the window
            ShowSkeletons();
            if (page == "settingsPage") ShowPreview(n);
        }
        void SaveSize()
        {
            Settings.Current.columns = (int)-sizeSlider.Value; Settings.Save();
            OptSize();
        }

        // ---------------- settings and overview ----------------
        // A row of buttons, exactly one of which is selected
        void Options<X>(string panel, X current, Action<X> onChange, params KeyValuePair<X, string>[] options)
        {
            var p = Element<WrapPanel>(panel); var style = (Style)Win.FindResource("Pill");
            p.Children.Clear();
            foreach (var m in options)
            {
                X value = m.Key;
                var b = new RadioButton { Style = style, Content = m.Value, GroupName = panel, IsChecked = Equals(value, current) };
                b.Click += (s, e) => onChange(value);
                p.Children.Add(b);
            }
        }
        static KeyValuePair<X, string> M<X>(X value, string text) { return new KeyValuePair<X, string>(value, text); }
        static string Auto(string value) { return T("auto") + " (" + value + ")"; }
        void OptSize() { Options("OptSize", Settings.Current.columns == 0, x => { Settings.Current.columns = 0; Settings.Save(); ComputeRange(); OptSize(); }, M(true, T("auto"))); }
        void ShowOptions()
        {
            var v = Settings.Current; var h = Hardware.Current;
            Options("OptKids", v.kids, SetKids, M(0, T("mode-all")), M(2, T("mode-kids")), M(1, T("mode-young")), M(3, T("mode-senior")));
            txtKids.Text = T(v.kids == 0 ? "kids-off-info" : v.kids == 1 ? "kids-on-info" : v.kids == 3 ? "senior-info" : "kids-strict-info");
            // the search box for children, one choice for Young and one for Kids (only videos made for kids are found there)
            Element<FrameworkElement>("YoungSearchPanel").Visibility = Settings.Kids ? Visibility.Visible : Visibility.Collapsed;
            Element<System.Windows.Documents.Run>("TxtFindInfo").Text = T(Settings.Young ? "find-young-info" : "find-kids-info");
            Options("OptYoungSearch", Settings.Young ? v.youngSearch : v.kidsSearch, x => { if (Settings.Young) v.youngSearch = x; else v.kidsSearch = x; Settings.Save(); ShowSearchMenu(); ApplySize(); }, M(true, T("on")), M(false, T("off")));
            Options("OptLock", Locked, ChangeLock, M(true, T("on")), M(false, T("off")));
            Element<TextBlock>("TxtLock").Text = Language.T("lock-info", ShortPath(LockFile));
            Options("OptLanguage", v.language, x => { if (x != Settings.Current.language) { Settings.Current.language = x; ModeChanged(); } },
                new[] { M("", T("by-windows") + " (" + Language.All[Language.FromWindows()]["name"] + ")") }.Concat(Language.All.OrderBy(j => j.Key == "en" ? "" : j.Key, StringComparer.Ordinal).Select(j => M(j.Key, j.Value["name"]))).ToArray());      // English, then by the ISO code
            Options("OptTheme", v.theme, x => { v.theme = x; Settings.Save(); Theme.Apply(); ShowAccents(); }, M("auto", T("auto")), M("dark", "\uE708"), M("light", "\uE706"));
            foreach (RadioButton b in Element<WrapPanel>("OptTheme").Children.Cast<RadioButton>().Skip(1)) { b.FontFamily = new FontFamily("Segoe MDL2 Assets"); b.LayoutTransform = new ScaleTransform(1.3, 1.3); }
            ShowAccents();
            OptSize();
            Options("OptResolution", v.resolution, x => { v.resolution = x; Settings.Save(); }, new[] { M(0, Auto(h.Resolution + "p")) }.Concat(Settings.Resolutions.Select(r => M(r, r == 2160 ? "4K (2160p)" : r + "p"))).ToArray());
            Options("OptCodec", v.codec, x => { v.codec = x; Settings.Save(); }, new[] { M("auto", Auto(Hardware.CodecName(h.Codec))) }.Concat(Settings.Codecs.Select(k => M(k, Hardware.CodecName(k)))).ToArray());
            Options("OptFps", v.fps, x => { v.fps = x; Settings.Save(); }, new[] { M(0, Auto(h.Fps.ToString())) }.Concat(Settings.FrameRates.Select(f => M(f, f.ToString()))).ToArray());
            Options("OptDecoding", v.decoding, x => { v.decoding = x; Settings.Save(); }, M("auto", Auto(h.AutoDecoding)), M("d3d11", "Direct3D 11"), M("dxva2", h.Dxva2Name), M("cpu", T("cpu")));
            // the processor, the card and its limits, then each screen with its resolution (a number only when there are more)
            var screens = Hardware.Screens();
            txtAdapter.Text = "CPU: " + h.Processor + "\nGPU: " + h.Limits + "\n" + string.Join("   ·   ", screens.Select((x, i) =>
                (screens.Count == 1 ? T("screen-alone") : Language.T("screen-n", i + 1)) + ": " + Language.T("pixels", x.Value.Replace("×", " × "))));
            Element<FrameworkElement>("ScreenPanel").Visibility = screens.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (screens.Count > 1)
            {
                int now = Math.Max(0, screens.FindIndex(x => x.Key == WindowScreen()));
                Options("OptScreen", screens.Any(x => x.Key == v.screen) ? v.screen : "", x => { v.screen = x; Settings.Save(); },
                    new[] { M("", Auto(Language.T("screen-n", now + 1))) }.Concat(screens.Select((x, i) => M(x.Key, Language.T("screen-n", i + 1) + "  ·  " + x.Value))).ToArray());
            }
            Element<TextBlock>("TxtRecommended").Text = h.Recommended + (v.autoMaxResolution > 0 || v.autoMaxFps > 0 ? "\n" + T("stutter-limit") : "");
            ShowAutostart();
        }
        // The page YouTube account: who is signed in on this computer, signing in and out, the settings of the Google account,
        // whether videos for adults may use the sign-in. Signing in first installs WebView2 when it is missing (SignIn.cs).
        bool installingWebView;
        void ShowAccount()
        {
            bool signed = SignIn.SignedIn;
            var acc = SignIn.Account();
            string name = acc.Length > 0 ? acc[0] : "", handle = acc.Length > 1 ? acc[1] : "";
            DateTime since;
            Element<TextBlock>("TxtAccount").Text = !signed ? T("account-not-signed") : name != "" ? Language.T("account-signed-as", name) : T("account-signed");
            Element<TextBlock>("TxtAccountMore").Text = !signed ? T("account-not-signed-info")
                : (handle != "" ? handle + "\n" : "") + (acc.Length > 2 && DateTime.TryParse(acc[2], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out since) ? Language.T("account-since", since.ToString("D", Language.Culture)) : "");
            var b = Element<Button>("BtnSignIn");
            b.Content = T(signed ? "account-signout" : "account-open"); b.IsEnabled = !installingWebView;
            var manage = Element<Button>("BtnAccountManage");
            manage.Visibility = signed ? Visibility.Visible : Visibility.Collapsed; manage.IsEnabled = !installingWebView;
            SignInNote(installingWebView ? T("account-installing") : "");
            // videos for adults never in Kids and Young
            Element<FrameworkElement>("AccountAdultPanel").Visibility = Settings.Kids ? Visibility.Collapsed : Visibility.Visible;
            Options("OptSignInAdult", Settings.Current.signInAdult, x => { Settings.Current.signInAdult = x; Settings.Save(); ShowAccount(); }, M(true, T("on")), M(false, T("off")));
        }
        void SignInNote(string text) { var t = Element<TextBlock>("TxtSignIn"); t.Text = text; t.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible; }
        async Task<bool> WebViewReady()
        {
            if (SignIn.RuntimeInstalled) return true;
            installingWebView = true; ShowAccount();
            bool ok = await Task.Run(() => SignIn.InstallRuntime());
            installingWebView = false; ShowAccount();
            if (!ok) SignInNote(T("account-install-failed"));
            return ok;
        }
        async void SignInClicked()
        {
            if (SignIn.SignedIn) { if (Ask(T("account-signout-ask"), T("account-signout"), T("back"))) { SignIn.SignOut(); ShowAccount(); } return; }
            if (await WebViewReady()) SignIn.Show(Win, T("account-open"), null, saved => ShowAccount());
        }
        async void ManageClicked()
        {
            if (await WebViewReady()) SignIn.Show(Win, T("account-manage"), "https://myaccount.google.com/", saved => ShowAccount());
        }
        // After the player closed because YouTube wanted a signed-in user for the clicked video: why, and the way to avoid it next time
        void AskSignIn(string reason)
        {
            bool again = SignIn.SignedIn;
            string text = again ? T("account-ask-again") : reason == "age" ? T("account-ask-age") : T("account-ask-bot");
            if (!Ask(text, T(again ? "account-again" : "account-open"), T("not-now"))) return;
            if (!Unlock()) return;
            if (again) SignIn.SignOut();
            Element<RadioButton>("MenuAccount").IsChecked = true;
            Show("account");
            SignInClicked();
        }
        // Circles in the accent colors, without texts
        void ShowAccents()
        {
            var p = Element<WrapPanel>("OptAccent"); var style = (Style)Win.FindResource("Swatch");
            p.Children.Clear();
            foreach (var a in Theme.Accents)
            {
                string name = a[0];
                var b = new RadioButton { Style = style, GroupName = "OptAccent", IsChecked = name == Settings.Current.accent, Tag = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Theme.AccentColor(name))) };
                b.Click += (s, e) => { Settings.Current.accent = name; Settings.Save(); Theme.Apply(); };
                p.Children.Add(b);
            }
        }
        // The screen of the SimpleTube window (its Windows name, \\.\DISPLAY1)
        string WindowScreen()
        {
            try { return System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(Win).Handle).DeviceName; }
            catch (Exception) { return System.Windows.Forms.Screen.PrimaryScreen.DeviceName; }
        }
        // Videos go to the chosen screen when it is connected, otherwise to the screen of the window.
        // mpv numbers the screens in the same order as Windows lists them (from 0).
        int PlaybackScreen()
        {
            var screens = Hardware.Screens(); string s = Settings.Current.screen;
            int i = s == "" ? -1 : screens.FindIndex(x => x.Key == s);
            if (i < 0) i = screens.FindIndex(x => x.Key == WindowScreen());
            return Math.Max(0, i);
        }
        void SetKids(int x)
        {
            if (x == Settings.Current.kids) return;
            // a less strict mode cannot be turned on by a single mistake
            if (x == 0 && !Ask(T("kids-ask"), T("mode-all"), T("back"))) { ShowOptions(); return; }
            if (x == 3 && Settings.Kids && !Ask(T("senior-ask"), T("mode-senior"), T("back"))) { ShowOptions(); return; }
            Settings.Current.kids = x; ModeChanged();
            // a parent who chooses a mode for children gets the lock offered at once
            if (Settings.Kids && !Locked && Ask(T("lock-offer"), T("lock-set"), T("not-now"))) ChangeLock(true);
        }

        // Tabs of the settings: Limits, Look, Playback, Program
        void ShowSettingsTab(string name)
        {
            foreach (var tab in new[] { "Limits", "Look", "Playback", "Program" })
                Element<FrameworkElement>("Tab" + tab).Visibility = tab == name ? Visibility.Visible : Visibility.Collapsed;
            var b = Element<RadioButton>("TabBtn" + name); if (b.IsChecked != true) b.IsChecked = true;
            settingsPage.ScrollToTop();
        }
        void ShowLimitsFirst()
        {
            Settings.Current.limitsShown = true; Settings.Save();
            Element<RadioButton>("MenuSettings").IsChecked = true; Show("settingsPage"); ShowSettingsTab("Limits");
        }
        void ShowSettings()
        {
            ShowOptions();
            ShowVersion();
            ShowPreview((int)-sizeSlider.Value);
        }
        void ShowVersion()
        {
            string pending = Paths.PendingVersion();
            // here with all three numbers; the newest one is written by the launcher at each check
            string newest = null;
            try { string f = Path.Combine(Paths.UpdatesDir, "newest-version.txt"); if (File.Exists(f)) newest = File.ReadAllText(f).Trim(); } catch { }
            txtVersion.Text = Language.T("version", Paths.MyVersion)
                + (string.IsNullOrEmpty(newest) ? "" : "\n" + Language.T("version-newest", newest))
                + (pending == null ? "" : "\n" + Language.T("new-version", pending));
        }
        // one row of gray shapes in Settings shows the chosen size without loading pictures
        void ShowPreview(int n)
        {
            preview.ItemsSource = Enumerable.Range(0, n).Select(i => new Skeleton()).ToList();
        }
        void CreateHideMenu()
        {
            Tile selected = null;
            var style = (Style)Win.FindResource("PopupItem");
            var video = new MenuItem { Style = style };
            var channel = new MenuItem { Style = style };
            video.Click += (s, e) =>
            {
                if (!Unlock() || !Ask(Language.T("hide-video", selected.Title), T("hide"), T("back"))) return;
                hidden.Videos.Add(selected.Id); hidden.Names[selected.Id] = selected.Title + (string.IsNullOrEmpty(selected.Channel) ? "" : "  ·  " + selected.Channel); hidden.Save(); Show(page);
            };
            channel.Click += (s, e) =>
            {
                if (selected.ChannelId == "" || !Unlock() || !Ask(Language.T("hide-channel", selected.Channel), T("hide"), T("back"))) return;
                hidden.Channels.Add(selected.ChannelId); hidden.Names[selected.ChannelId] = selected.Channel; hidden.Save(); Show(page);
            };
            // a parent allows a channel in the Kids mode from another mode, and takes it back in the Kids mode (AllowedChannels)
            var allow = new MenuItem { Style = style };
            allow.Click += (s, e) =>
            {
                bool allowed = AllowedChannels.Contains(selected.ChannelId);
                string text = Language.T(allowed ? "disallow-channel" : "allow-channel", selected.Channel);
                if (selected.ChannelId == "" || !Unlock() || !Ask(text + (allowed ? "" : "\n\n" + T("allow-channel-info")), T(allowed ? "disallow" : "allow"), T("back"))) return;
                if (allowed) { AllowedChannels.Remove(selected.ChannelId); Show(page); return; }
                AllowedChannels.Add(selected.ChannelId, selected.Channel);
                // the catalog of the Kids mode is refreshed when that mode is chosen next time, then it gets the videos of the channel
                string kidsCatalog = Paths.InData("catalog-" + Language.Code + "-kids.json");
                try { if (File.Exists(kidsCatalog)) File.SetLastWriteTime(kidsCatalog, DateTime.Now.AddDays(-1)); } catch (Exception x) { Files.Error("kids catalog: " + x.Message); }
            };
            panel.ContextMenu = new ContextMenu { FontSize = 17, Style = (Style)Win.FindResource("PopupMenu"), Items = { video, channel, allow } };
            panel.ContextMenuOpening += (s, e) =>
            {
                selected = TileUnderMouse(e.OriginalSource);
                if (selected == null) { e.Handled = true; return; }
                // a TextBlock, so that an underscore in the title is not an access key
                video.Header = new TextBlock { Text = Language.T("hide-video", selected.Title), MaxWidth = 700, TextTrimming = TextTrimming.CharacterEllipsis };
                channel.Header = new TextBlock { Text = Language.T("hide-channel", selected.Channel), MaxWidth = 700, TextTrimming = TextTrimming.CharacterEllipsis };
                bool kids = Settings.Kids && !Settings.Young, allowed = AllowedChannels.Contains(selected.ChannelId);
                allow.Visibility = selected.ChannelId != "" && (kids ? allowed : !allowed) ? Visibility.Visible : Visibility.Collapsed;
                allow.Header = new TextBlock { Text = Language.T(allowed ? "disallow-channel" : "allow-channel", selected.Channel), MaxWidth = 700, TextTrimming = TextTrimming.CharacterEllipsis };
            };
        }

        // A question in the look of the application; without "cancel" it has only one button
        internal Window CreateDialog(string text, string confirm, string cancel)
        {
            var w = new Window { Title = "SimpleTube", FlowDirection = Win.FlowDirection, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false,
                FontFamily = new FontFamily("Segoe UI"), Background = Theme.Brush("c.card"), BorderBrush = Theme.Brush("c.accent"), BorderThickness = new Thickness(3) };
            if (Win.IsVisible) { w.Owner = Win; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; } else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var style = (Style)Win.FindResource("ActionButton");
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var b = new Button { Style = style, Content = confirm, MinWidth = 130, IsDefault = cancel == null, IsCancel = cancel == null };
            b.Click += (s, e) => w.DialogResult = true;
            buttons.Children.Add(b);
            if (cancel != null) buttons.Children.Add(new Button { Style = style, Content = cancel, MinWidth = 130, IsCancel = true, Margin = new Thickness(16, 0, 0, 0), Background = Theme.Brush("c.hover"), Foreground = Theme.Brush("c.text") });
            var sp = new StackPanel { Margin = new Thickness(30, 24, 30, 24) };
            sp.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = Theme.Brush("c.text"), TextWrapping = TextWrapping.Wrap, MaxWidth = 620, Margin = new Thickness(0, 0, 0, 24) });
            sp.Children.Add(buttons);
            w.Content = sp;
            return w;
        }
        bool Ask(string text, string confirm, string cancel) { return CreateDialog(text, confirm, cancel).ShowDialog() == true; }
    }

    static class Program
    {
#if TEST
        public const string MutexName = "SimpleTubeAppTest";
#else
        public const string MutexName = "SimpleTubeApp";
#endif
        [STAThread]
        static int Main(string[] arg)
        {
            bool first;
            using (new Mutex(true, @"Local\" + MutexName, out first))
            {
                if (!first) { MainWindow.ShowRunning(); return 3; }         // already running (the launcher does not count it as a failure)
                try
                {
                    Paths.Prepare();
                    System.Net.ServicePointManager.DefaultConnectionLimit = 8;
                    Settings.Load();
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var o = new MainWindow();
                    // an error in a window handler must not bring the application down
                    app.DispatcherUnhandledException += (s, e) => { Files.Error("window: " + e.Exception); e.Handled = true; };
                    bool tray = arg.Contains("--tray");
                    if (arg.Contains("--benchmark"))
                    {
                        // from the installer: only the test of this computer, then the program if the user wants it
                        o.StartTest();
                        return app.Run();
                    }
                    if (File.Exists(MainWindow.ShowAfterRestart))
                    {
                        // after a restart for an update with the window open: show it again; the launcher waits for the file to go
                        tray = false;
                        o.Win.ContentRendered += (s, e) => { try { File.Delete(MainWindow.ShowAfterRestart); } catch { } };
                    }
                    bool minimized = tray && File.Exists(MainWindow.MinimizedAfterRestart);
                    // started by Windows: as chosen in Settings (an update restart passes only --tray and stays hidden)
                    if (tray && arg.Contains("--autostart") && Settings.Current.startup != "tray")
                    {
                        if (Settings.Current.startup == "minimized") minimized = true; else tray = false;
                    }
#if TEST
                    o.Test();
#endif
                    if (minimized)
                    {
                        // minimized before a quiet restart for an update, or started so with Windows: on the taskbar, minimized
                        tray = false;
                        try { File.Delete(MainWindow.MinimizedAfterRestart); } catch { }
                        o.Win.ShowActivated = false; o.Win.WindowState = WindowState.Minimized;
#if !TEST
                        // a window that starts minimized would come back in its normal size; it is maximized as always
                        EventHandler restore = null;
                        restore = (s, e) => { if (o.Win.WindowState == WindowState.Normal) { o.Win.StateChanged -= restore; o.Win.WindowState = WindowState.Maximized; } };
                        o.Win.StateChanged += restore;
#endif
                    }
                    if (tray) o.StartHidden();
#if TEST
                    o.TestAutostart();
#endif
                    return tray ? app.Run() : app.Run(o.Win);        // exit code of Shutdown(), e.g. the restart for an update
                }
                catch (Exception e)
                {
                    Files.Error("start: " + e);
                    return 1;
                }
            }
        }
    }
}
