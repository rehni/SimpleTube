// Installer for the current user, no administrator rights. Two programs from this file:
//   SimpleTube-<version>-setup.exe   contains the whole package (resource package.zip); run again, it repairs or updates the installation
//   uninstall.exe                    the same program without the package, the installer puts it into the installed folder
// Silent installation: --silent [--no-desktop] [--no-menu] [--autostart]. Silent removal: uninstall.exe --silent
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
    const string Name = "SimpleTubeTest";
    static readonly string testDir = Environment.GetEnvironmentVariable("SIMPLETUBE_SETUP");
    static readonly string installDir = Path.Combine(testDir, "Programs", "SimpleTube"), desktop = Path.Combine(testDir, "Desktop"), startMenu = Path.Combine(testDir, "Menu");
#else
    const string Name = "SimpleTube";
    static readonly string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SimpleTube"),
        desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
#endif
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Name;
    static readonly string exe = Path.Combine(installDir, "SimpleTube.exe");
    static string DesktopLink { get { return Path.Combine(desktop, "SimpleTube.lnk"); } }
    static string MenuLink { get { return Path.Combine(startMenu, "SimpleTube.lnk"); } }

    // ---------------- texts (languages.txt of the application) ----------------
    static Dictionary<string, string> texts; static string code = "en";
    static void ReadTexts()
    {
        var all = new Dictionary<string, Dictionary<string, string>>(); Dictionary<string, string> j = null;
        using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("languages.txt"), Encoding.UTF8))
            for (string s; (s = r.ReadLine()) != null; )
            {
                if (s.Length == 0 || s[0] == '#') continue;
                if (s[0] == '[') { all[s.Trim('[', ']', ' ')] = j = new Dictionary<string, string>(); continue; }
                int i = s.IndexOf(" = "); if (i > 0) j[s.Substring(0, i).Trim()] = s.Substring(i + 3).Trim().Replace("\\n", "\n");
            }
        string k = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (all.ContainsKey(k)) code = k;
        texts = all["en"]; foreach (var t in all[code]) texts[t.Key] = t.Value;
    }
    static string T(string key) { return texts[key]; }

    // ---------------- installation ----------------
    static void Install(bool onDesktop, bool inMenu, bool autostart, Action<double> progress)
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
        }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }

        if (onDesktop) CreateLink(DesktopLink);
        if (inMenu) CreateLink(MenuLink);
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) if (autostart) k.SetValue(Name, "\"" + exe + "\" --tray"); else k.DeleteValue(Name, false);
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
        var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.BackgroundProperty, C(color)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10)); border.SetValue(Border.PaddingProperty, new Thickness(26, 11, 26, 12));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; over.Setters.Add(new Setter(UIElement.OpacityProperty, 0.8)); template.Triggers.Add(over);
        var b = new Button { Content = text, Template = template, Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(0, 0, 12, 0) };
        b.Click += (s, e) => click();
        return b;
    }
    static CheckBox NewCheck(string text, bool on)
    {
        return new CheckBox { IsChecked = on, Content = new TextBlock { Text = text, FontSize = 16, Foreground = C("#F1F1F1"), TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(8, 0, 0, 0) },
            VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 14), Cursor = System.Windows.Input.Cursors.Hand };
    }
    static TextBlock NewText(string text, double size, string color) { return new TextBlock { Text = text, FontSize = size, Foreground = C(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) }; }

    internal static Window CreateWindow(bool removing)
    {
        var w = new Window { Title = "SimpleTube", Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = C("#0F0F0F"),
            FontFamily = new FontFamily("Segoe UI"), FlowDirection = code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        var page = new StackPanel { Margin = new Thickness(30, 26, 30, 28) }; w.Content = page;
        var logo = new Grid { Width = 44, Height = 44, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 14, 0) };
        logo.Children.Add(new System.Windows.Shapes.Ellipse { Fill = C("#E0122F") });
        logo.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L15,9 L0,18 Z"), Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(logo); head.Children.Add(new TextBlock { Text = "SimpleTube", FontSize = 30, FontWeight = FontWeights.Bold, Foreground = C("#F1F1F1"), VerticalAlignment = VerticalAlignment.Center });
        page.Children.Add(head);
        var body = new StackPanel(); page.Children.Add(body);
        bool working = false; w.Closing += (s, e) => e.Cancel = working;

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
            return w;
        }
        body.Children.Add(NewText(T("slogan"), 16, "#AAAAAA"));
        bool before = File.Exists(exe); string run0; using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) run0 = k == null ? null : k.GetValue(Name) as string;
        var c1 = NewCheck(T("setup-desktop"), true); var c2 = NewCheck(T("setup-menu"), true); var c3 = NewCheck(T("autostart"), before && run0 != null);
        foreach (var c in new[] { c1, c2, c3 }) body.Children.Add(c);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { NewButton(T("setup-install"), "#E0122F", () =>
        {
            bool a = c1.IsChecked == true, b = c2.IsChecked == true, c = c3.IsChecked == true;
            run(T("setup-working"), p => Install(a, b, c, p), () => finish(T("setup-done"), new[] {
                NewButton(T("open"), "#E0122F", () => { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = installDir }); w.Close(); }), NewButton(T("close"), "#3D3D3D", w.Close) }));
        }) } });
        return w;
    }

    [STAThread]
    static int Main(string[] arg)
    {
        ReadTexts();
        bool removing = Assembly.GetExecutingAssembly().GetManifestResourceInfo("package.zip") == null, silent = arg.Contains("--silent");
        if (silent)
        {
            try { if (removing) Uninstall(); else Install(!arg.Contains("--no-desktop"), !arg.Contains("--no-menu"), arg.Contains("--autostart"), x => { }); return 0; }
            catch (Exception e) { try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "simpletube-setup-error.txt"), e.ToString()); } catch { } return 1; }
        }
#if TEST
        if (arg.Contains("--screenshot"))
        {
            var t = CreateWindow(removing); t.WindowStartupLocation = WindowStartupLocation.Manual; t.Left = -4000; t.ShowActivated = false; t.Show(); t.UpdateLayout();
            var v = (FrameworkElement)t.Content; var m = new System.Windows.Media.Imaging.RenderTargetBitmap((int)v.ActualWidth + 60, (int)v.ActualHeight + 54, 96, 96, PixelFormats.Pbgra32); m.Render(t);
            var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(m)); using (var f = File.Create(Path.Combine(testDir, removing ? "uninstall.png" : "setup.png"))) en.Save(f);
            return 0;
        }
#endif
        new Application().Run(CreateWindow(removing));
        return 0;
    }
}
