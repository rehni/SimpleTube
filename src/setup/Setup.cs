// Installer for the current user, no administrator rights. Two programs from this file:
//   SimpleTube-<version>-setup.exe   contains the whole package (resource package.zip); run again, it repairs or updates the installation
//   uninstall.exe                    the same program without the package, the installer puts it into the installed folder
// Silent installation: --silent [--no-desktop] [--no-menu] [--autostart[=maximized|minimized|tray]] (--autostart alone = tray). Silent removal: uninstall.exe --silent
// After the installation the application updates itself (src\launcher), the installer is not needed again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("SimpleTube Setup")]
[assembly: AssemblyProduct("SimpleTube")]

static class Setup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
#if TEST
    const string Name = "SimpleTubeTest", AppMutex = "SimpleTubeAppTest";
    static readonly string testDir = Environment.GetEnvironmentVariable("SIMPLETUBE_SETUP");
    static readonly string installDir = Path.Combine(testDir, "Programs", "SimpleTube"), desktop = Path.Combine(testDir, "Desktop"), startMenu = Path.Combine(testDir, "Menu");
#else
    const string Name = "SimpleTube", AppMutex = "SimpleTubeApp";      // as Program.MutexName of the application
    static readonly string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SimpleTube"),
        desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
#endif
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Name;
    static readonly string exe = Path.Combine(installDir, "SimpleTube.exe");
    static string DesktopLink { get { return Path.Combine(desktop, "SimpleTube.lnk"); } }
    static string MenuLink { get { return Path.Combine(startMenu, "SimpleTube.lnk"); } }

    // ---------------- texts (languages.txt of the application) ----------------
    static Dictionary<string, Dictionary<string, string>> all;
    static Dictionary<string, string> texts; static string code = "en", windowsCode = "en";
    static string SettingsFile { get { return Path.Combine(installDir, "data", "settings.json"); } }
    static void ReadTexts()
    {
        all = new Dictionary<string, Dictionary<string, string>>(); Dictionary<string, string> j = null;
        using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("languages.txt"), Encoding.UTF8))
            for (string s; (s = r.ReadLine()) != null; )
            {
                if (s.Length == 0 || s[0] == '#') continue;
                if (s[0] == '[') { all[s.Trim('[', ']', ' ')] = j = new Dictionary<string, string>(); continue; }
                int i = s.IndexOf(" = "); if (i > 0) j[s.Substring(0, i).Trim()] = s.Substring(i + 3).Trim().Replace("\\n", "\n");
            }
        string k = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (all.ContainsKey(k)) windowsCode = k;
        // a language chosen before (in the installer or in the application) is offered again
        string chosen = ReadSettings().ContainsKey("language") ? ReadSettings()["language"] as string : null;
        SetLanguage(!string.IsNullOrEmpty(chosen) && all.ContainsKey(chosen) ? chosen : windowsCode);
    }
    static void SetLanguage(string c)
    {
        code = c;
        texts = new Dictionary<string, string>(all["en"]); foreach (var t in all[code]) texts[t.Key] = t.Value;
    }
    static Dictionary<string, object> ReadSettings()
    {
        try { return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(SettingsFile, Encoding.UTF8)) ?? new Dictionary<string, object>(); }
        catch { return new Dictionary<string, object>(); }
    }
    // The application uses the language of the installation; the language of Windows is kept as "follow Windows"
    static void SaveLanguage(string c) { SaveSetting("language", c == windowsCode ? "" : c); }
    static void SaveSetting(string key, string value)
    {
        var v = ReadSettings();
        v[key] = value;
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
        File.WriteAllText(SettingsFile, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(v), new UTF8Encoding(false));
    }
    static string T(string key) { return texts[key]; }

    // ---------------- installation ----------------
    static void Install(bool onDesktop, bool inMenu, string startup, string language, Action<double> progress)
    {
        StopApp();
        Directory.CreateDirectory(installDir);
        string temp = Path.Combine(installDir, "setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            // everything is unpacked first, so an interrupted installation does not damage the existing one
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip"))
            using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
            {
                double total = zip.Entries.Sum(e => (double)e.Length), done = 0; var buffer = new byte[1 << 20];
                foreach (var e in zip.Entries.Where(e => e.Name != ""))
                {
                    string f = Path.Combine(temp, e.FullName.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(f));
                    using (var from = e.Open()) using (var to = File.Create(f))
                        for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0; ) { to.Write(buffer, 0, n); done += n; progress(done / total); }
                }
            }
            // versions of components: app\<version>, tools\<name>\<version>
            var components = Directory.GetDirectories(Path.Combine(temp, "app")).Concat(Directory.GetDirectories(Path.Combine(temp, "tools")).SelectMany(Directory.GetDirectories)).ToList();
            foreach (var dir in components)
            {
                string target = Path.Combine(installDir, dir.Substring(temp.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                Retry(() => { if (Directory.Exists(target)) Directory.Delete(target, true); Directory.Move(dir, target); });
            }
            foreach (var f in Directory.GetFiles(temp))
            {
                string target = Path.Combine(installDir, Path.GetFileName(f));
                Retry(() => { File.Delete(target); File.Move(f, target); });
            }
            // a version marked as broken gets another chance after a repair
            string updates = Path.Combine(installDir, "data", "updates");
            foreach (var v in Directory.GetDirectories(Path.Combine(installDir, "app")).Select(Path.GetFileName))
                foreach (var kind in new[] { "broken-", "attempts-" }) { string f = Path.Combine(updates, kind + v + ".txt"); if (File.Exists(f)) File.Delete(f); }
            // the first start after the installation looks for updates at once, even if an older version did a while ago
            string lastCheck = Path.Combine(updates, "last-check.txt");
            if (File.Exists(lastCheck)) File.Delete(lastCheck);
        }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }

        if (language != null) SaveLanguage(language);
        if (onDesktop) CreateLink(DesktopLink);
        if (inMenu) CreateLink(MenuLink);
        // start with Windows: off, or how the window shows itself (Settings.startup of the application)
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) if (startup != "off") k.SetValue(Name, "\"" + exe + "\" --tray --autostart"); else k.DeleteValue(Name, false);
        if (startup != "off") SaveSetting("startup", startup);
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "SimpleTube"); k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", installDir); k.SetValue("Publisher", "SimpleTube");
            k.SetValue("UninstallString", "\"" + Path.Combine(installDir, "uninstall.exe") + "\""); k.SetValue("QuietUninstallString", "\"" + Path.Combine(installDir, "uninstall.exe") + "\" --silent");
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            k.SetValue("EstimatedSize", (int)(new DirectoryInfo(installDir).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024));
        }
    }

    // Removes only what belongs to the application; other files in the folder stay
    static void Uninstall()
    {
        StopApp();
        foreach (var link in new[] { DesktopLink, MenuLink }) if (File.Exists(link) && string.Equals(LinkTarget(link), exe, StringComparison.OrdinalIgnoreCase)) File.Delete(link);
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.DeleteValue(Name, false);
        foreach (var d in new[] { "app", "tools", "data" }.Select(d => Path.Combine(installDir, d))) Retry(() => { if (Directory.Exists(d)) Directory.Delete(d, true); });
        Retry(() => File.Delete(exe));
        // a running program cannot be deleted, but it can be moved away
        string self = Assembly.GetExecutingAssembly().Location;
        if (string.Equals(Path.GetDirectoryName(self), installDir, StringComparison.OrdinalIgnoreCase)) File.Move(self, Path.Combine(Path.GetTempPath(), "simpletube-uninstall-" + Guid.NewGuid().ToString("N") + ".exe"));
        Directory.SetCurrentDirectory(Path.GetTempPath());
        if (!Directory.EnumerateFileSystemEntries(installDir).Any()) Directory.Delete(installDir);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
    }

    // Only programs running from the installed folder
    static void StopApp()
    {
        Func<List<Process>> running = () => new[] { "PlayerApp", "mpv", "yt-dlp", "deno", "SimpleTube" }.SelectMany(n => Process.GetProcessesByName(n)).Where(p =>
        {
            try { return p.MainModule.FileName.StartsWith(installDir + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }).ToList();
        // first ask the application to end properly, then the rest is killed
        if (running().Count == 0) return;
        try
        {
            using (var e = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\" + AppMutex + "Exit"))
            {
                e.Set();
                for (int i = 0; i < 50 && running().Any(p => p.ProcessName == "PlayerApp"); i++) Thread.Sleep(100);
                e.Reset();
            }
        }
        catch { }
        foreach (var p in running()) try { p.Kill(); p.WaitForExit(5000); } catch { }
    }
    // antivirus may hold a new file for a while
    static void Retry(Action a)
    {
        for (int i = 1; ; i++)
            try { a(); return; }
            catch (Exception e) { if (i >= 20 || !(e is IOException || e is UnauthorizedAccessException)) throw; Thread.Sleep(500); }
    }

    // ---------------- shortcuts ----------------
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, IntPtr data, int flags);
        void GetIDList(out IntPtr list); void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int length); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int length); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int length); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key); void SetHotkey(short key);
        void GetShowCmd(out int show); void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
        void Resolve(IntPtr window, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
    static void CreateLink(string link)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link));
        var l = (IShellLink)new ShellLink();
        l.SetPath(exe); l.SetWorkingDirectory(installDir); l.SetIconLocation(exe, 0); l.SetDescription("SimpleTube");
        ((IPersistFile)l).Save(link, true);
    }
    static string LinkTarget(string link)
    {
        try { var l = (IShellLink)new ShellLink(); ((IPersistFile)l).Load(link, 0); var s = new StringBuilder(1024); l.GetPath(s, s.Capacity, IntPtr.Zero, 4); return s.ToString(); } catch { return ""; }
    }

    // ---------------- window ----------------
    static Brush C(string c) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); }
    static Button NewButton(string text, string color, Action click)
    {
        // own look, the standard button turns blue under the mouse
        var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.BackgroundProperty, C(color)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10)); border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; over.Setters.Add(new Setter(UIElement.OpacityProperty, 0.8)); template.Triggers.Add(over);
        var b = new Button { Content = text, Template = template, Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, 0, 12, 0), Padding = new Thickness(26, 11, 26, 12) };
        b.Click += (s, e) => click();
        return b;
    }
    static CheckBox NewCheck(string text, bool on)
    {
        // own look like the buttons: a rounded square, red with a white tick when on
        var box = new FrameworkElementFactory(typeof(Border), "box"); box.SetValue(Border.WidthProperty, 24.0); box.SetValue(Border.HeightProperty, 24.0);
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(6)); box.SetValue(Border.BackgroundProperty, C("#3D3D3D")); box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var tick = new FrameworkElementFactory(typeof(TextBlock), "tick"); tick.SetValue(TextBlock.TextProperty, "\uE73E"); tick.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets, Segoe Fluent Icons"));
        tick.SetValue(TextBlock.FontSizeProperty, 14.0); tick.SetValue(TextBlock.ForegroundProperty, Brushes.White); tick.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        tick.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); tick.SetValue(UIElement.VisibilityProperty, Visibility.Hidden);
        box.AppendChild(tick);
        var content = new FrameworkElementFactory(typeof(ContentPresenter)); content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var row = new FrameworkElementFactory(typeof(StackPanel)); row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal); row.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
        row.AppendChild(box); row.AppendChild(content);
        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = row };
        var check = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        check.Setters.Add(new Setter(Border.BackgroundProperty, C("#E0122F"), "box")); check.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "tick"));
        template.Triggers.Add(check);
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; over.Setters.Add(new Setter(UIElement.OpacityProperty, 0.8)); template.Triggers.Add(over);
        return new CheckBox { IsChecked = on, Template = template, Content = new TextBlock { Text = text, FontSize = 16, Foreground = C("#F1F1F1"), TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(12, 0, 0, 0) },
            Margin = new Thickness(0, 0, 0, 14), Cursor = System.Windows.Input.Cursors.Hand };
    }
    static TextBlock NewText(string text, double size, string color) { return new TextBlock { Text = text, FontSize = size, Foreground = C(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) }; }

    static bool working;
    internal static Window CreateWindow(bool removing)
    {
        var w = new Window { Title = "SimpleTube", Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = C("#0F0F0F"),
            FontFamily = new FontFamily("Segoe UI") };
        w.Closing += (s, e) => e.Cancel = working;
        Fill(w, removing, false);
        return w;
    }
    // Content of the window, built again after a change of the language
    static void Fill(Window w, bool removing, bool languagesOpen)
    {
        w.FlowDirection = code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var page = new StackPanel { Margin = new Thickness(30, 26, 30, 28) }; w.Content = page;
        var logo = new Grid { Width = 44, Height = 44, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 14, 0) };
        logo.Children.Add(new System.Windows.Shapes.Ellipse { Fill = C("#E0122F") });
        logo.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L15,9 L0,18 Z"), Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(logo); head.Children.Add(new TextBlock { Text = "SimpleTube", FontSize = 30, FontWeight = FontWeights.Bold, Foreground = C("#F1F1F1"), VerticalAlignment = VerticalAlignment.Center });
        page.Children.Add(head);
        var body = new StackPanel(); page.Children.Add(body);

        Action<string, Button[]> finish = (text, buttons) =>
        {
            body.Children.Clear(); body.Children.Add(NewText(text, 17, "#F1F1F1"));
            var row = new WrapPanel(); foreach (var b in buttons) row.Children.Add(b); body.Children.Add(row);
        };
        Action<string, Action<Action<double>>, Action> run = (text, work, after) =>
        {
            body.Children.Clear(); body.Children.Add(NewText(text, 17, "#F1F1F1"));
            var bar = new Border { Background = C("#E0122F"), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            body.Children.Add(new Border { Background = C("#272727"), CornerRadius = new CornerRadius(4), Height = 8, Child = bar });
            working = true; int shown = -1;
            new Thread(() =>
            {
                Exception error = null;
                try { work(x => { int p = (int)(x * 100); if (p != shown) { shown = p; w.Dispatcher.BeginInvoke(new Action(() => bar.Width = 4.84 * p)); } }); } catch (Exception e) { error = e; }
                w.Dispatcher.BeginInvoke(new Action(() => { working = false; if (error == null) after(); else finish(T("setup-failed") + "\n\n" + error.Message, new[] { NewButton(T("close"), "#3D3D3D", w.Close) }); }));
            }) { IsBackground = true }.Start();
        };

        if (removing)
        {
            finish(T("uninstall-ask"), new[] {
                NewButton(T("uninstall"), "#E0122F", () => run(T("uninstall-working"), p => Uninstall(), () => finish(T("uninstall-done"), new[] { NewButton(T("close"), "#3D3D3D", w.Close) }))),
                NewButton(T("back"), "#3D3D3D", w.Close) });
            return;
        }
        body.Children.Add(NewText(T("slogan"), 16, "#AAAAAA"));
        // a newer version on GitHub: told above the choices, filled when the answer comes (CheckNewer)
        notice = new StackPanel(); body.Children.Add(notice); ShowNewer();
        // language of the installation and of the application: one button, the list opens below it
        body.Children.Add(new WrapPanel { Margin = new Thickness(0, 0, 0, 16), Children = { NewButton(T("language") + ":  " + all[code]["name"] + (languagesOpen ? "  \u25B4" : "  \u25BE"), "#3D3D3D", () => Fill(w, false, !languagesOpen)) } });
        if (languagesOpen)
        {
            var list = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var c in all.Keys)
            {
                string c0 = c;
                var b = NewButton(all[c]["name"], c == code ? "#E0122F" : "#272727", () => { SetLanguage(c0); Fill(w, false, false); });
                b.FontSize = 15; b.Margin = new Thickness(0, 0, 8, 8);
                list.Children.Add(b);
            }
            body.Children.Add(list);
            return;
        }
        bool before = File.Exists(exe); string run0; using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) run0 = k == null ? null : k.GetValue(Name) as string;
        var c1 = NewCheck(T("setup-desktop"), true); var c2 = NewCheck(T("setup-menu"), true);
        foreach (var c in new[] { c1, c2 }) body.Children.Add(c);
        // start with Windows as in the settings of the application; an installed one keeps its choice
        string startup = "off";
        if (before && run0 != null) { startup = "tray"; object o; if (run0.Contains("--autostart") && ReadSettings().TryGetValue("startup", out o) && (o as string == "maximized" || o as string == "minimized")) startup = (string)o; }
        // one button like the language, the choices open below it
        var startPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 6) }; body.Children.Add(startPanel);
        Func<string, string> startName = x => T(x == "off" ? "off" : "start-" + x);
        Action<bool> drawStart = null;
        drawStart = open =>
        {
            startPanel.Children.Clear();
            var choice = NewButton(T("autostart") + ":  " + startName(startup) + (open ? "  \u25B4" : "  \u25BE"), "#3D3D3D", () => drawStart(!open));
            choice.HorizontalAlignment = HorizontalAlignment.Left; choice.FontSize = 16; choice.Padding = new Thickness(20, 9, 20, 10); choice.Margin = new Thickness(0, 0, 0, 8);
            startPanel.Children.Add(choice);
            if (!open) return;
            var list = new WrapPanel();
            foreach (var o in new[] { "maximized", "minimized", "tray", "off" })
            {
                string key = o;
                var b = NewButton(startName(key), key == startup ? "#E0122F" : "#272727", () => { startup = key; drawStart(false); });
                b.FontSize = 15; b.Padding = new Thickness(16, 8, 16, 9); b.Margin = new Thickness(0, 0, 8, 8); list.Children.Add(b);
            }
            startPanel.Children.Add(list);
        };
        drawStart(false);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { NewButton(T("setup-install"), "#E0122F", () =>
        {
            bool a = c1.IsChecked == true, b = c2.IsChecked == true; string c = startup;
            string language = code;
            run(T("setup-working"), p => Install(a, b, c, language, p), () => finish(T("setup-done"), new[] {
                NewButton(T("open"), "#E0122F", () => { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = installDir }); w.Close(); }),
                // the test of this computer alone (Benchmark.cs in the application): the window of the program comes after it, if the user wants
                NewButton(T("bench-run"), "#3D3D3D", () => { Process.Start(new ProcessStartInfo(exe, "--benchmark") { UseShellExecute = false, WorkingDirectory = installDir }); w.Close(); }),
                NewButton(T("close"), "#3D3D3D", w.Close) }));
        }) } });
    }

    // ---------------- a newer version than this installer ----------------
    // about.txt (added by build.ps1, missing in the uninstaller): the version of the package and the GitHub repository
    static string newer, newerPage, own;      // shown versions ("0.18", "0.17") and the release page, once found
    static StackPanel notice;
    static void CheckNewer(Window w)
    {
        new Thread(() => { if (FindNewer()) w.Dispatcher.BeginInvoke(new Action(ShowNewer)); }) { IsBackground = true }.Start();
    }
    static bool FindNewer()
    {
        try
        {
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("about.txt");
            if (s == null) return false;
            string[] about; using (var r = new StreamReader(s, Encoding.UTF8)) about = r.ReadToEnd().Split('\n');
            if (about.Length < 2) return false;
            string mine = about[0].Trim(), repo = about[1].Trim();
#if TEST
            mine = Environment.GetEnvironmentVariable("SIMPLETUBE_SETUP_VERSION") ?? mine;      // an older version, to see the notice
#endif
            if (!Regex.IsMatch(mine, @"^\d+\.\d+\.\d+$") || !Regex.IsMatch(repo, @"^[\w.-]+/[\w.-]+$")) return false;
            // the latest release redirects to its tag: .../releases/tag/v0.18
            var m = Regex.Match(LatestRelease("https://github.com/" + repo + "/releases/latest") ?? "", @"/releases/tag/(v(\d+)\.(\d+)(?:\.(\d+))?)$");
            if (!m.Success) return false;
            var latest = new Version(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0);
            if (latest <= new Version(mine)) return false;
            own = Regex.Replace(mine, @"\.0$", "");
            newer = latest.Major + "." + latest.Minor + (latest.Build > 0 ? "." + latest.Build : "");
            newerPage = "https://github.com/" + repo + "/releases/tag/" + m.Groups[1].Value;
            return true;
        }
        catch { return false; }      // no internet or a firewall: the installation goes on as without the check
    }
    static void ShowNewer()
    {
        if (newer == null || notice == null || notice.Children.Count > 0) return;
        var box = new StackPanel();
        var t = NewText(string.Format(T("setup-newer"), newer, own), 16, "#F1F1F1"); t.Margin = new Thickness(0, 0, 0, 12); box.Children.Add(t);
        var b = NewButton(T("setup-download"), "#E0122F", () => { try { Process.Start(new ProcessStartInfo(newerPage) { UseShellExecute = true }); } catch { } });
        b.HorizontalAlignment = HorizontalAlignment.Left; box.Children.Add(b);
        notice.Children.Add(new Border { Background = C("#272727"), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 14, 18, 16), Margin = new Thickness(0, 0, 0, 18), Child = box });
    }
#if TEST
    // Test builds connect through curl.exe of Windows (see CLAUDE.md)
    static string LatestRelease(string url)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe"), "-s -S -o NUL -m 10 -A simpletube -w \"%{redirect_url}\" \"" + url + "\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using (var p = Process.Start(psi)) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return o.Trim(); }
    }
#else
    static string LatestRelease(string url)
    {
        System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
        var q = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
        q.AllowAutoRedirect = false; q.Timeout = 10000; q.UserAgent = "simpletube"; q.Method = "HEAD";
        using (var a = (System.Net.HttpWebResponse)q.GetResponse()) return a.Headers["Location"];
    }
#endif

    static string SilentStartup(string[] arg)
    {
        var a = arg.FirstOrDefault(x => x.StartsWith("--autostart"));
        if (a == null) return "off";
        string v = a.Contains("=") ? a.Substring(a.IndexOf('=') + 1) : "tray";
        return v == "maximized" || v == "minimized" ? v : "tray";
    }

    [STAThread]
    static int Main(string[] arg)
    {
        ReadTexts();
        bool removing = Assembly.GetExecutingAssembly().GetManifestResourceInfo("package.zip") == null, silent = arg.Contains("--silent");
        if (silent)
        {
            try { if (removing) Uninstall(); else Install(!arg.Contains("--no-desktop"), !arg.Contains("--no-menu"), SilentStartup(arg), null, x => { }); return 0; }
            catch (Exception e) { try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "simpletube-setup-error.txt"), e.ToString()); } catch { } return 1; }
        }
#if TEST
        if (arg.Contains("--screenshot"))
        {
            if (arg.Contains("--newer")) FindNewer();
            var t = CreateWindow(removing); bool langs = arg.Contains("--languages"); if (langs) Fill(t, false, true); t.WindowStartupLocation = WindowStartupLocation.Manual; t.Left = -4000; t.ShowActivated = false; t.Show(); t.UpdateLayout();
            var v = (FrameworkElement)t.Content; var m = new System.Windows.Media.Imaging.RenderTargetBitmap((int)v.ActualWidth + 60, (int)v.ActualHeight + 54, 96, 96, PixelFormats.Pbgra32); m.Render(t);
            var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(m)); using (var f = File.Create(Path.Combine(testDir, removing ? "uninstall.png" : langs ? "setup-languages.png" : newer != null ? "setup-newer.png" : "setup.png"))) en.Save(f);
            return 0;
        }
#endif
        var window = CreateWindow(removing);
        if (!removing) window.ContentRendered += (s, e) => CheckNewer(window);
        new Application().Run(window);
        return 0;
    }
}
