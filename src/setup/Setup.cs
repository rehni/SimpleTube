// Installer for the current user, no administrator rights. One small program, the same for every version:
//   SimpleTube-setup.exe   downloads what it installs: the newest version as the parts of the release "updates" (update.json, checked by sha256),
//                          an older one (from FirstVersion on) as the portable zip of its release; run again, it repairs or updates the installation
//   uninstall.exe          the same file, copied into the installed folder; by this name it removes the installation
// It changes only when its own code or texts change (build.ps1 puts their hash into about.txt and publish-release.ps1 keeps the previous file then),
// so browsers and SmartScreen learn to trust one file instead of a new one with every version.
// An older version stays (data\updates\hold.txt): the launcher does not update the application by itself, the button in its settings offers the newest.
// What the window offers and in which order comes from setup-choices.json of the release "updates" (src\setup\choices.json), see Layout below.
// Silent installation: --silent [--version=0.20] [--no-desktop] [--no-menu] [--autostart[=maximized|minimized|tray]] [--set=kids:2 ...] [--all-versions] (--autostart alone = tray;
// --set writes a value, read as JSON, into settings.json of the application). Silent removal: uninstall.exe --silent
// After the installation the application updates itself (src\launcher), the installer is not needed again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("SimpleTube Setup")]
[assembly: AssemblyProduct("SimpleTube")]
[assembly: AssemblyCompany("rehni")]
[assembly: AssemblyCopyright("Copyright © 2026 rehni. GPL-3.0, https://github.com/rehni/SimpleTube")]
[assembly: AssemblyDescription("Installs SimpleTube for the current user from the GitHub releases of the project")]
[assembly: AssemblyVersion("1.0.1")]        // own version of the installer, raised when it changes (it is one file for many versions of SimpleTube)

// update.json of the release "updates", as the launcher reads it (Updates.cs); size only for the progress
public class Part { public string name, version, url, sha256; public long size; }
public class Parts { public List<Part> components; }
// a version that can be installed: the newest from the parts, older ones from the portable zip of their release
public class Choice { public string version, shown, url; public long size; public bool newest; }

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
    static void SaveSetting(string key, object value)
    {
        var v = ReadSettings();
        v[key] = value;
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
        File.WriteAllText(SettingsFile, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(v), new UTF8Encoding(false));
    }
    static string T(string key) { return texts[key]; }

    // ---------------- installation ----------------
    static void Install(bool onDesktop, bool inMenu, string startup, string language, Dictionary<string, object> values, Choice choice, Action<double> progress)
    {
        StopApp();
        Directory.CreateDirectory(installDir);
        string temp = Path.Combine(installDir, "setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            // everything is downloaded and unpacked first, so an interrupted installation does not damage the existing one
            Fetch(temp, choice, progress);
            // versions of components: app\<version>, tools\<name>\<version>
            string tools = Path.Combine(temp, "tools");       // missing when all tools were installed already
            var components = Directory.GetDirectories(Path.Combine(temp, "app")).Concat(Directory.Exists(tools) ? Directory.GetDirectories(tools).SelectMany(Directory.GetDirectories) : new string[0]).ToList();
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
            // an older version stays until the user asks for the newest in the settings (the launcher reads hold.txt)
            Directory.CreateDirectory(updates); string hold = Path.Combine(updates, "hold.txt");
            if (choice.newest) File.Delete(hold); else File.WriteAllText(hold, choice.version);
        }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }

        if (language != null) SaveLanguage(language);
        foreach (var v in values) SaveSetting(v.Key, v.Value);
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
    // A choice like a select box: the button shows the chosen item, the items float below it one under another (scrolled when many),
    // over the window, which never grows; a choice closes them
    static readonly Dictionary<string, Popup> lists = new Dictionary<string, Popup>();       // for the pictures of the test build
    static Button NewSelect(string name, string label, IList<KeyValuePair<string, string>> items, string chosen, Action<string> choose)
    {
        var b = NewButton(label + ":  " + items.Where(i => i.Key == chosen).Select(i => i.Value).FirstOrDefault() + "  \u25BE", "#3D3D3D", () => { });
        b.HorizontalAlignment = HorizontalAlignment.Left; b.FontSize = 16; b.Padding = new Thickness(20, 9, 20, 10); b.Margin = new Thickness(0, 0, 0, 10);
        var list = new StackPanel();
        var box = new Border { Background = C("#272727"), BorderBrush = C("#3D3D3D"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(6),
            Child = new ScrollViewer { MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } };
        ((ScrollViewer)box.Child).Resources.Add(typeof(ScrollBar), ScrollBarStyle.Value);
        var popup = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, VerticalOffset = 4, StaysOpen = false, AllowsTransparency = true, Child = box };
        foreach (var i in items)
        {
            string key = i.Key;
            var row = NewButton(i.Value, key == chosen ? "#E0122F" : "#272727", () => { popup.IsOpen = false; choose(key); });
            row.FontSize = 16; row.FontWeight = FontWeights.Normal; row.Padding = new Thickness(16, 8, 16, 9); row.Margin = new Thickness(0, 0, 0, 2);
            list.Children.Add(row);
        }
        b.Click += (s, e) => { box.FlowDirection = b.FlowDirection; box.MinWidth = b.ActualWidth; popup.IsOpen = true; };
        lists[name] = popup;
        return b;
    }
    // The scroll bar of the application (MainWindow.xaml) in its dark colors: thin arrows, a rounded handle, red under the mouse; the one of Windows is light gray
    static readonly Lazy<Style> ScrollBarStyle = new Lazy<Style>(() => (Style)System.Windows.Markup.XamlReader.Parse(@"
<Style TargetType='ScrollBar' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style.Resources>
    <Style x:Key='Arrow' TargetType='RepeatButton'>
      <Setter Property='Focusable' Value='False'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'>
        <Border Background='Transparent' Height='20'><TextBlock x:Name='t' Text='{TemplateBinding Tag}' FontFamily='Segoe MDL2 Assets' FontSize='9' Foreground='#AAAAAA' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='t' Property='Foreground' Value='#E0122F'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Blank' TargetType='RepeatButton'>
      <Setter Property='Focusable' Value='False'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter>
    </Style>
  </Style.Resources>
  <Setter Property='Width' Value='14'/>
  <Setter Property='MinWidth' Value='14'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Grid Background='Transparent'>
      <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='*'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
      <RepeatButton Style='{StaticResource Arrow}' Tag='&#xE70E;' Command='ScrollBar.LineUpCommand'/>
      <Track x:Name='PART_Track' Grid.Row='1' IsDirectionReversed='True'>
        <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource Blank}' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource Blank}' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
        <Track.Thumb><Thumb MinHeight='40'><Thumb.Template><ControlTemplate TargetType='Thumb'>
          <Border Background='Transparent'><Border x:Name='b' Margin='3,0' CornerRadius='4' Background='#5A5A5A'/></Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#E0122F'/></Trigger>
            <Trigger Property='IsDragging' Value='True'><Setter TargetName='b' Property='Background' Value='#E0122F'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
      </Track>
      <RepeatButton Grid.Row='2' Style='{StaticResource Arrow}' Tag='&#xE70D;' Command='ScrollBar.LineDownCommand'/>
    </Grid>
  </ControlTemplate></Setter.Value></Setter>
</Style>"));
    static KeyValuePair<string, string> Item(string key, string text) { return new KeyValuePair<string, string>(key, text); }

    static bool working;
    internal static Window CreateWindow(bool removing)
    {
        var w = new Window { Title = "SimpleTube", Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = C("#0F0F0F"),
            FontFamily = new FontFamily("Segoe UI") };
        w.Closing += (s, e) => e.Cancel = working;
        Fill(w, removing);
        return w;
    }
    // Content of the window, built again after a change of the language
    static string startup;      // start with Windows, kept over a change of the language
    static StackPanel versionPanel;
#if TEST
    static int fills;           // how many times the window was built, for --window-test
#endif
    static void Fill(Window w, bool removing)
    {
#if TEST
        fills++;
#endif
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
            var info = new TextBlock { FontSize = 14, Foreground = C("#AAAAAA"), Margin = new Thickness(0, 10, 0, 0) }; body.Children.Add(info);
            working = true; int shown = -1; string told = ""; detail = "";
            new Thread(() =>
            {
                Exception error = null;
                try { work(x => { int p = (int)(x * 100); string d = detail; if (p != shown || d != told) { shown = p; told = d; w.Dispatcher.BeginInvoke(new Action(() => { bar.Width = 4.84 * p; info.Text = d; })); } }); }
                catch (Exception e) { error = e; }
                w.Dispatcher.BeginInvoke(new Action(() =>
                {
                    working = false;
                    if (error == null) after();
                    else finish(T("setup-failed") + "\n\n" + error.Message, removing ? new[] { NewButton(T("close"), "#3D3D3D", w.Close) }
                        : new[] { NewButton(T("setup-again"), "#E0122F", () => Fill(w, false)), NewButton(T("close"), "#3D3D3D", w.Close) });
                }));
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
        // until the versions and the choices are downloaded only a moving bar, so that the choices do not change under the user's hands;
        // without a connection the window says so and fills itself when it comes (Main tries again every 5 s)
        if (!loaded) { Waiting(body); return; }
        var settings = ReadSettings(); bool before = File.Exists(exe);
        // the first value of a choice: as the installed application has it, else the default of the file; kept over a change of the language
        Func<string, object, object> initial = (key, def) => { if (!picked.ContainsKey(key)) picked[key] = before && settings.ContainsKey(key) ? settings[key] : def; return picked[key]; };
        var offered = new List<string>();    // settings of the application this window offers
        foreach (var item in Layout())
        {
            string builtin = Str(item, "builtin"), type = Str(item, "type"), setting = Str(item, "setting");
            if (builtin == "language")
                // language of the installation and of the application
                body.Children.Add(NewSelect("language", T("language"), all.Keys.Select(c => Item(c, all[c]["name"])).ToList(), code, c => { SetLanguage(c); Fill(w, false); }));
            else if (builtin == "autostart")
            {
                // start with Windows as in the settings of the application; an installed one keeps its choice
                if (startup == null)
                {
                    string run0; using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) run0 = k == null ? null : k.GetValue(Name) as string;
                    startup = "off";
                    if (before && run0 != null) { startup = "tray"; object o; if (run0.Contains("--autostart") && settings.TryGetValue("startup", out o) && (o as string == "maximized" || o as string == "minimized")) startup = (string)o; }
                }
                var startPanel = new StackPanel(); body.Children.Add(startPanel);
                Action drawStart = null;
                drawStart = () =>
                {
                    startPanel.Children.Clear();
                    startPanel.Children.Add(NewSelect("autostart", T("autostart"), new[] { "maximized", "minimized", "tray", "off" }.Select(x => Item(x, T(x == "off" ? "off" : "start-" + x))).ToList(), startup, x => { startup = x; drawStart(); }));
                };
                drawStart();
            }
            else if (builtin == "version")
            {
                // shown when there is more than one to choose (FindChoices)
                versionPanel = new StackPanel(); body.Children.Add(versionPanel); ShowVersions();
            }
            else if (builtin == "desktop" || builtin == "menu")
            {
                // the shortcuts: an installed application keeps the ones it has
                string key = "#" + builtin;
                if (!picked.ContainsKey(key)) picked[key] = before ? File.Exists(builtin == "desktop" ? DesktopLink : MenuLink) : !false.Equals(Get(item, "default"));
                body.Children.Add(NewChoiceCheck(T("setup-" + builtin), key));
            }
            else if (builtin != null || setting == null) continue;        // a built-in one of a newer installer, or nothing to write
            else if (type == "select")
            {
                var options = (Get(item, "options") as object[] ?? new object[0]).OfType<Dictionary<string, object>>().Where(x => x.ContainsKey("value")).ToList();
                if (options.Count == 0) continue;
                initial(setting, Get(item, "default") ?? options[0]["value"]);
                if (!options.Any(x => Key(x["value"]) == Key(picked[setting]))) picked[setting] = options[0]["value"];
                var panel = new StackPanel(); body.Children.Add(panel);
                string key = setting; var it = item;
                Action draw = null;
                draw = () =>
                {
                    panel.Children.Clear();
                    panel.Children.Add(NewSelect(key, Text(Get(it, "label")), options.Select(x => Item(Key(x["value"]), Text(Get(x, "label")))).ToList(), Key(picked[key]),
                        v => { picked[key] = options.First(x => Key(x["value"]) == v)["value"]; draw(); }));
                    // what the chosen one means, under the list
                    string hint = Text(Get(options.First(x => Key(x["value"]) == Key(picked[key])), "hint"));
                    if (hint != "") { var t = NewText(hint, 14, "#AAAAAA"); t.Margin = new Thickness(0, 0, 0, 12); panel.Children.Add(t); }
                };
                draw(); offered.Add(setting);
            }
            else if (type == "check")
            {
                initial(setting, true.Equals(Get(item, "default")));
                picked[setting] = true.Equals(picked[setting]);
                body.Children.Add(NewChoiceCheck(Text(Get(item, "label")), setting)); offered.Add(setting);
            }
            // other types are of a newer file, this installer does not know them
        }
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { NewButton(T("setup-install"), "#E0122F", () =>
        {
            bool a = true.Equals(picked["#desktop"]), b = true.Equals(picked["#menu"]); string c = startup;
            string language = code; var values = offered.ToDictionary(x => x, x => picked[x]);
            run(T("setup-working"), p =>
            {
                if (choices == null && !FindChoices()) throw new Exception(T("setup-offline"));
                Install(a, b, c, language, values, chosen ?? choices[0], p);
            }, () => finish(T("setup-done"), new[] {
                NewButton(T("open"), "#E0122F", () => { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = installDir }); w.Close(); }),
                // the test of this computer alone (Benchmark.cs in the application): the window of the program comes after it, if the user wants
                NewButton(T("bench-run"), "#3D3D3D", () => { Process.Start(new ProcessStartInfo(exe, "--benchmark") { UseShellExecute = false, WorkingDirectory = installDir }); w.Close(); }),
                NewButton(T("close"), "#3D3D3D", w.Close) }));
        }) } });
    }
    // a bar moving from left to right, with what the installer waits for
    static void Waiting(StackPanel body)
    {
        body.Children.Add(NewText(offline ? T("setup-waiting") : T("setup-loading"), 17, offline ? "#E0122F" : "#F1F1F1"));
        var bar = new Border { Background = C(offline ? "#5A5A5A" : "#E0122F"), CornerRadius = new CornerRadius(4), Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        var move = new TranslateTransform(); bar.RenderTransform = move;
        body.Children.Add(new Border { Background = C("#272727"), CornerRadius = new CornerRadius(4), Height = 8, Child = bar, ClipToBounds = true, Margin = new Thickness(0, 4, 0, 14) });
        move.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(-120, 500, new Duration(TimeSpan.FromSeconds(1.6))) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        if (offline) body.Children.Add(NewText(T("setup-waiting-info"), 14, "#AAAAAA"));
    }
    static void ShowVersions()
    {
        if (versionPanel == null) return;
        versionPanel.Children.Clear();
        if (choices == null || choices.Count < 2) return;
        var c = chosen ?? choices[0];
        versionPanel.Children.Add(NewSelect("version", T("setup-version"), choices.Select(x => Item(x.version, x.newest ? string.Format(T("setup-newest"), x.shown) : x.shown)).ToList(), c.version,
            v => { chosen = choices.First(x => x.version == v); ShowVersions(); }));
        if (!c.newest) { var t = NewText(string.Format(T("setup-older"), T("settings") + " > " + T("tab-program") + " > " + T("update-check")), 14, "#AAAAAA"); t.Margin = new Thickness(0, 0, 0, 12); versionPanel.Children.Add(t); }
    }

    // A check box of a choice, its value in picked
    static CheckBox NewChoiceCheck(string text, string key)
    {
        var c = NewCheck(text, true.Equals(picked[key])); c.Margin = new Thickness(0, 6, 0, 12);
        c.Click += (s, e) => picked[key] = c.IsChecked == true;
        return c;
    }

    // ---------------- the choices of the window (setup-choices.json) ----------------
    // Shown in the order of the file. Built-in ones ({"builtin": "language"}) are done by this program: language, autostart, version, desktop, menu
    // (a built-in one missing in the file comes at the end, so it never disappears). The others write their "setting" into settings.json of the application:
    // "select" (options, each with a value, a label and an optional hint shown when chosen) and "check" (true or false), with a "default".
    // Texts are {"en": "...", "cs": "..."} (build.ps1 makes them from languages.txt). Types and built-in names this installer does not know are skipped,
    // so the file can offer more than an older installer understands. Without the file the built-in ones are shown.
    static readonly string[] Builtin = { "language", "autostart", "version", "desktop", "menu" };
    static readonly System.Web.Script.Serialization.JavaScriptSerializer Json = new System.Web.Script.Serialization.JavaScriptSerializer();
    static List<Dictionary<string, object>> layout;                 // null until downloaded
    static readonly Dictionary<string, object> picked = new Dictionary<string, object>();       // setting (or #desktop, #menu) -> value
    static bool offline;        // the list of versions could not be downloaded yet
    static bool loaded;         // the versions are known (and the choices, unless the release lacks them): the window shows its choices
    static bool FindLayout()
    {
        try
        {
            var d = (Dictionary<string, object>)Json.DeserializeObject(DownloadText(FilesUrl + "setup-choices.json"));
            layout = ((object[])d["choices"]).OfType<Dictionary<string, object>>().ToList();
            return true;
        }
        catch { return false; }
    }
    static List<Dictionary<string, object>> Layout()
    {
        var order = layout == null ? new List<Dictionary<string, object>>() : new List<Dictionary<string, object>>(layout);
        foreach (var b in Builtin) if (!order.Any(x => Str(x, "builtin") == b)) order.Add(new Dictionary<string, object> { { "builtin", b } });
        return order;
    }
    static object Get(Dictionary<string, object> d, string key) { object o; return d != null && d.TryGetValue(key, out o) ? o : null; }
    static string Str(Dictionary<string, object> d, string key) { return Get(d, key) as string; }
    static string Key(object value) { return Json.Serialize(value); }
    // a text of the file in the language of the window (English when missing)
    static string Text(object o)
    {
        var t = o as Dictionary<string, object>; if (t == null) return o as string ?? "";
        return (Get(t, code) ?? Get(t, "en")) as string ?? "";
    }

    // ---------------- what to install ----------------
    // about.txt (added by build.ps1): the GitHub repository, then the hash of the sources of this installer
    const string FirstVersion = "0.20.0";       // older versions do not know hold.txt and would update themselves at once
    static List<Choice> choices; static Choice chosen; static List<Part> parts; static bool allVersions;
    static string Repo
    {
        get
        {
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("about.txt");
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadLine().Trim();
        }
    }
    static string Shown(string v) { return Regex.Replace(v, @"\.0$", ""); }
#if TEST
    // a folder of a test build (file:///...) with update.json, the parts and releases.json in place of GitHub
    static readonly string source = Environment.GetEnvironmentVariable("SIMPLETUBE_SETUP_SOURCE");
    static string FilesUrl { get { return string.IsNullOrEmpty(source) ? "https://github.com/" + Repo + "/releases/download/updates/" : source.TrimEnd('/') + "/"; } }
    static string ReleasesUrl { get { return string.IsNullOrEmpty(source) ? "https://api.github.com/repos/" + Repo + "/releases?per_page=100" : source.TrimEnd('/') + "/releases.json"; } }
#else
    static string FilesUrl { get { return "https://github.com/" + Repo + "/releases/download/updates/"; } }
    static string ReleasesUrl { get { return "https://api.github.com/repos/" + Repo + "/releases?per_page=100"; } }
#endif
    // The newest version from update.json; the older ones from the list of releases (without it only the newest is offered)
    static bool FindChoices()
    {
        try
        {
            var m = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Parts>(DownloadText(FilesUrl + "update.json"));
            var app = m.components.First(c => c.name == "app");
            if (!Regex.IsMatch(app.version ?? "", @"^\d+\.\d+\.\d+$")) return false;
            var list = new List<Choice> { new Choice { version = app.version, shown = Shown(app.version), newest = true } };
            try
            {
                var releases = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(DownloadText(ReleasesUrl));
                foreach (var r in releases)
                {
                    object o;
                    if ((r.TryGetValue("draft", out o) && true.Equals(o)) || (r.TryGetValue("prerelease", out o) && true.Equals(o))) continue;
                    var t = Regex.Match(r.TryGetValue("tag_name", out o) ? o as string ?? "" : "", @"^v(\d+)\.(\d+)$");
                    if (!t.Success) continue;
                    var v = new Version(int.Parse(t.Groups[1].Value), int.Parse(t.Groups[2].Value), 0);
                    // only the same first number as the newest: after 1.0 the trial versions 0.x are not offered (--all-versions shows them)
                    if (v < new Version(FirstVersion) || v >= new Version(app.version) || (v.Major != new Version(app.version).Major && !allVersions) || !r.TryGetValue("assets", out o) || !(o is System.Collections.IEnumerable)) continue;
                    foreach (var x in (System.Collections.IEnumerable)o)
                    {
                        var a = x as Dictionary<string, object>; object n, u, z;
                        if (a == null || !a.TryGetValue("name", out n) || n as string != "SimpleTube-" + Shown(v.ToString()) + "-portable.zip" || !a.TryGetValue("browser_download_url", out u)) continue;
                        if (!Allowed(u as string)) continue;
                        list.Add(new Choice { version = v.ToString(), shown = Shown(v.ToString()), url = (string)u, size = a.TryGetValue("size", out z) ? Convert.ToInt64(z) : 0 });
                    }
                }
            }
            catch { }
            parts = m.components; choices = list.OrderByDescending(c => new Version(c.version)).ToList();
            return true;
        }
        catch { return false; }      // no internet or a firewall: told when the user installs
    }
    static bool Allowed(string url)
    {
#if TEST
        if (!string.IsNullOrEmpty(source) && url != null && url.StartsWith(source.TrimEnd('/') + "/")) return true;
#endif
        return url != null && url.StartsWith("https://github.com/" + Repo + "/releases/download/");
    }
    // Downloads and unpacks into temp what the installation then moves into place: app\<version>, tools\<name>\<version>, SimpleTube.exe, uninstall.exe
    static string detail;       // "12 of 130 MB" under the bar
    static void Fetch(string temp, Choice choice, Action<double> progress)
    {
        string dl = Path.Combine(temp, "download"); Directory.CreateDirectory(dl);
        if (choice.newest)
        {
            // over an installation: tools it already has in this or a newer version are kept, not downloaded again (an update then takes a moment);
            // the application is always downloaded, it is small and a repair needs it whole
            var needed = parts.Where(x => x.name == "app" || !Installed(x)).ToList();
            long total = Math.Max(1, needed.Sum(x => x.size)), before = 0;
            // tools first and the application last, as the launcher does
            foreach (var x in needed.OrderBy(x => x.name == "app" ? 1 : 0))
            {
                if (!Regex.IsMatch(x.name ?? "", "^[a-z0-9][a-z0-9-]*$") || !Regex.IsMatch(x.version ?? "", @"^\d+\.\d+\.\d+$") || !Regex.IsMatch(x.sha256 ?? "", "^[0-9a-fA-F]{64}$")
                    || !Regex.IsMatch(x.url ?? "", @"^[\w.-]+\.zip$")) throw new Exception("invalid update.json");
                string zip = Path.Combine(dl, x.name + ".zip"); long b0 = before;
                DownloadFile(FilesUrl + x.url, zip, n => Report(b0 + n, total, progress));
                using (var f = File.OpenRead(zip)) using (var sha = SHA256.Create())
                    if (!string.Equals(BitConverter.ToString(sha.ComputeHash(f)).Replace("-", ""), x.sha256, StringComparison.OrdinalIgnoreCase)) throw new Exception(x.url + ": checksum does not match");
                Extract(zip, Path.Combine(temp, x.name == "app" ? "app" : Path.Combine("tools", x.name), x.version), null);
                before += x.size > 0 ? x.size : new FileInfo(zip).Length;
            }
            var app = parts.First(x => x.name == "app");
            File.Copy(Path.Combine(temp, "app", app.version, "launcher.exe"), Path.Combine(temp, "SimpleTube.exe"));
        }
        else
        {
            // the portable zip of the release: SimpleTube\SimpleTube.exe, app\, tools\
            string zip = Path.Combine(dl, "portable.zip");
            DownloadFile(choice.url, zip, n => Report(n, Math.Max(1, choice.size), progress));
            Extract(zip, temp, "SimpleTube/");
        }
        detail = "";
        Directory.Delete(dl, true);
        File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(temp, "uninstall.exe"), true);
    }
    static bool Installed(Part x)
    {
        try
        {
            string dir = Path.Combine(installDir, "tools", x.name ?? "");
            if (!Directory.Exists(dir)) return false;
            Version want, v;
            if (!Version.TryParse(x.version, out want)) return false;
            foreach (var d in Directory.GetDirectories(dir))
            {
                if (!Version.TryParse(Path.GetFileName(d), out v) || v < want) continue;
                // complete: its component.json names the program, which is there
                var j = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(d, "component.json")));
                object run; if (j.TryGetValue("run", out run) && run is string && File.Exists(Path.Combine(d, (string)run))) return true;
            }
        }
        catch { }
        return false;
    }
    static void Report(long done, long total, Action<double> progress) { detail = string.Format(T("setup-percent"), (int)(100 * Math.Min(1, (double)done / Math.Max(1, total))), Math.Max(1, total >> 20)); progress(Math.Min(1, (double)done / total)); }
    static void Extract(string zip, string dir, string prefix)
    {
        string root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        using (var z = ZipFile.OpenRead(zip))
            foreach (var e in z.Entries)
            {
                string name = e.FullName.Replace('\\', '/');
                if (prefix != null) { if (!name.StartsWith(prefix)) continue; name = name.Substring(prefix.Length); }
                if (name == "") continue;
                string f = Path.GetFullPath(Path.Combine(root, name.Replace('/', '\\')));
                if (!f.StartsWith(root, StringComparison.OrdinalIgnoreCase) || name.Contains(":")) throw new Exception("file outside the folder: " + e.FullName);
                if (e.Name == "") { Directory.CreateDirectory(f); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                e.ExtractToFile(f, true);
            }
    }
#if TEST
    // Test builds connect through curl.exe of Windows (see CLAUDE.md); file:/// addresses of a test folder work too
    static Process Curl(string args)
    {
        return Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe"), "-s -S -f -L --connect-timeout 20 -A simpletube " + args)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 });
    }
    static string DownloadText(string url)
    {
        using (var p = Curl("-m 30 \"" + url + "\""))
        {
            var err = p.StandardError.ReadToEndAsync(); string o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
            if (p.ExitCode != 0) throw new WebException("curl " + p.ExitCode + ": " + err.Result.Trim());
            return o;
        }
    }
    static void DownloadFile(string url, string file, Action<long> got)
    {
        using (var p = Curl("-o \"" + file + "\" \"" + url + "\""))
        {
            var err = p.StandardError.ReadToEndAsync();
            while (!p.WaitForExit(200)) if (File.Exists(file)) got(new FileInfo(file).Length);
            if (p.ExitCode != 0) throw new WebException("curl " + p.ExitCode + ": " + err.Result.Trim());
            got(new FileInfo(file).Length);
        }
    }
#else
    static string DownloadText(string url)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        // 20 s as curl of the test build: a connection that hangs (a router down) must not keep the window waiting for minutes
        var q = (HttpWebRequest)WebRequest.Create(url);
        q.UserAgent = "simpletube"; q.Timeout = 20000; q.ReadWriteTimeout = 30000;
        using (var a = q.GetResponse()) using (var r = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return r.ReadToEnd();
    }
    // A slow or broken connection goes on where it stopped, a few times
    static void DownloadFile(string url, string file, Action<long> got)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        for (int attempt = 1; ; attempt++)
        {
            long have = File.Exists(file) ? new FileInfo(file).Length : 0;
            try
            {
                var q = (HttpWebRequest)WebRequest.Create(url);
                q.UserAgent = "simpletube"; q.Timeout = 30000; q.ReadWriteTimeout = 60000;
                if (have > 0) q.AddRange(have);
                using (var a = (HttpWebResponse)q.GetResponse()) using (var s = a.GetResponseStream())
                {
                    if (a.StatusCode != HttpStatusCode.PartialContent) have = 0;        // the server sends it all again
                    using (var f = new FileStream(file, have > 0 ? FileMode.Append : FileMode.Create))
                    {
                        var buffer = new byte[1 << 16];
                        for (int n; (n = s.Read(buffer, 0, buffer.Length)) > 0; ) { f.Write(buffer, 0, n); have += n; got(have); }
                    }
                }
                return;
            }
            catch (Exception e) { if (attempt >= 6 || !(e is WebException || e is IOException)) throw; Thread.Sleep(2000 * attempt); }
        }
    }
#endif

    static string SilentStartup(string[] arg)
    {
        var a = arg.FirstOrDefault(x => x.StartsWith("--autostart"));
        if (a == null) return "off";
        string v = a.Contains("=") ? a.Substring(a.IndexOf('=') + 1) : "tray";
        return v == "maximized" || v == "minimized" ? v : "tray";
    }
    static void SilentInstall(string[] arg)
    {
        if (!FindChoices()) throw new Exception("cannot download the list of versions");
        var v = arg.FirstOrDefault(x => x.StartsWith("--version="));
        var c = v == null ? choices[0] : choices.FirstOrDefault(x => x.shown == v.Substring(10) || x.version == v.Substring(10));
        if (c == null) throw new Exception("no such version: " + v.Substring(10));
        // --set=name:value, the value as JSON (2, true, "text"), else as text
        var values = new Dictionary<string, object>();
        foreach (var a in arg.Where(x => x.StartsWith("--set=") && x.IndexOf(':') > 6))
        {
            string name = a.Substring(6, a.IndexOf(':') - 6), text = a.Substring(a.IndexOf(':') + 1); object value;
            try { value = Json.DeserializeObject(text); } catch { value = text; }
            values[name] = value;
        }
        Install(!arg.Contains("--no-desktop"), !arg.Contains("--no-menu"), SilentStartup(arg), null, values, c, x => { });
    }

    [STAThread]
    static int Main(string[] arg)
    {
        ReadTexts(); allVersions = arg.Contains("--all-versions");
        // the same file is the installer and, by its name in the installed folder, the uninstaller
        bool removing = string.Equals(Path.GetFileName(Assembly.GetExecutingAssembly().Location), "uninstall.exe", StringComparison.OrdinalIgnoreCase)
            || Assembly.GetExecutingAssembly().GetManifestResourceInfo("about.txt") == null, silent = arg.Contains("--silent");
        if (silent)
        {
            try { if (removing) Uninstall(); else SilentInstall(arg); return 0; }
            catch (Exception e) { try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "simpletube-setup-error.txt"), e.ToString()); } catch { } return 1; }
        }
#if TEST
        // pictures: setup.png, uninstall.png, setup-offline.png (no connection: the source does not answer), with --versions also setup-older.png (an older version chosen) and the lists setup-list-<name>.png (language, version, settings of setup-choices.json)
        if (arg.Contains("--screenshot"))
        {
            bool versions = arg.Contains("--versions");
            if (versions && FindChoices() && choices.Count > 1) chosen = choices[1];
            if (!removing && !arg.Contains("--loading")) { if (choices == null && !FindChoices()) offline = true; else { FindLayout(); loaded = true; } }
            var t = CreateWindow(removing); t.WindowStartupLocation = WindowStartupLocation.Manual; t.Left = -4000; t.ShowActivated = false; t.Show(); t.UpdateLayout();
            Action<FrameworkElement, int, int, string> save = (v, width, height, name) =>
            {
                var m = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); m.Render(v);
                var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(m)); using (var f = File.Create(Path.Combine(testDir, name))) en.Save(f);
            };
            var c = (FrameworkElement)t.Content;
            save(t, (int)c.ActualWidth + 60, (int)c.ActualHeight + 54, removing ? "uninstall.png" : offline ? "setup-offline.png" : !loaded ? "setup-loading.png" : versions ? "setup-older.png" : "setup.png");
            // the lists are drawn without opening them, an open one would appear on the screen of the user
            foreach (var l in lists)
            {
                if (!versions || l.Key == "autostart") continue; var p = l.Value;
                var box = (FrameworkElement)p.Child; box.MinWidth = 300; box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); box.Arrange(new Rect(box.DesiredSize)); box.UpdateLayout();
                save(box, (int)box.ActualWidth, (int)box.ActualHeight, "setup-list-" + l.Key + ".png");
            }
            return 0;
        }
#endif
        var window = CreateWindow(removing);
        // the versions are asked for at once, the user may choose one before installing
        // the versions first, then the choices of the window (without setup-choices.json, a broken release, the built-in ones are enough);
        // without a connection again every 5 s, the window then fills itself, once, centered again for its new height
        // only once: WPF raises ContentRendered again after every Fill, which would start this again and again (the window rebuilt itself endlessly, clicks and keys were lost)
        bool started = false;
        if (!removing) window.ContentRendered += (s, e) => { if (started) return; started = true; new Thread(() =>
        {
            for (; ; Thread.Sleep(5000))
            {
                bool found = choices != null || FindChoices();
                if (found) FindLayout();
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (found) { offline = false; loaded = true; Fill(window, false); window.UpdateLayout(); window.Top = Math.Max(0, (SystemParameters.WorkArea.Height - window.ActualHeight) / 2); }
                    else if (!offline) { offline = true; Fill(window, false); }
                }));
                if (found) return;
            }
        }) { IsBackground = true }.Start(); };
#if TEST
        // the real window off the screen for 8 s, then fills.txt says how many times it was built (2: the waiting screen and the choices)
        if (arg.Contains("--window-test"))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = -4000; window.ShowActivated = false;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            timer.Tick += (s, e) => { File.WriteAllText(Path.Combine(testDir, "fills.txt"), fills.ToString()); Application.Current.Shutdown(); };
            timer.Start();
        }
#endif
        new Application().Run(window);
        return 0;
    }
}
