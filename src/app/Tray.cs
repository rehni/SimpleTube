// Start with Windows: the application waits next to the clock and its window opens at once. Only in the installed version (src\setup), off by default.
// While it is on, closing the window only hides it.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SimpleTube
{
    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
#if TEST
        const string Name = "SimpleTubeTest";
#else
        const string Name = "SimpleTube";
#endif
        public static bool Installed
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey + Name)) return k != null && string.Equals(k.GetValue("InstallLocation") as string, Paths.Root, StringComparison.OrdinalIgnoreCase); }
        }
        public static bool Enabled
        {
            get { if (!Installed) return false; using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(Name) != null; }
            set { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) if (value) k.SetValue(Name, "\"" + System.IO.Path.Combine(Paths.Root, "SimpleTube.exe") + "\" --tray --autostart"); else k.DeleteValue(Name, false); }
        }
    }

    public partial class MainWindow
    {
        Forms.NotifyIcon trayIcon; bool exiting;

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
        static EventWaitHandle ShowRequest() { return new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + Program.MutexName + "Show"); }
        // Called by a second copy of the program: the running one shows its window
        public static void ShowRunning() { AllowSetForegroundWindow(-1); using (var r = ShowRequest()) r.Set(); }
        // Set by the installer: end properly, so that the icon next to the clock is removed (a killed program leaves it there)
        static EventWaitHandle ExitRequest() { return new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\" + Program.MutexName + "Exit"); }

        // The window of mpv gets the icon of this application, otherwise the taskbar shows the logo of mpv
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
        const int GetIcon = 0x7F, SetIcon = 0x80;
        static System.Drawing.Icon smallIcon, bigIcon; bool playerIconSet;
        static System.Drawing.Icon LoadIcon(System.Drawing.Size size) { using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) return new System.Drawing.Icon(s, size); }
        void SetPlayerIcon()
        {
            if (mpv == null || playerIconSet) return;
            playerIconSet = GiveIcon(mpv);
        }
        // false while the player has no window yet
        internal static bool GiveIcon(System.Diagnostics.Process player)
        {
            try
            {
                player.Refresh(); IntPtr w = player.MainWindowHandle, r;
                if (w == IntPtr.Zero) return false;
                if (bigIcon == null) { smallIcon = LoadIcon(Forms.SystemInformation.SmallIconSize); bigIcon = LoadIcon(Forms.SystemInformation.IconSize); }
                SendMessageTimeout(w, SetIcon, (IntPtr)0, smallIcon.Handle, 2, 500, out r); SendMessageTimeout(w, SetIcon, (IntPtr)1, bigIcon.Handle, 2, 500, out r);
                return true;
            }
            catch (InvalidOperationException) { return false; }       // the player has just ended
        }

        void PrepareTray()
        {
            ThreadPool.RegisterWaitForSingleObject(ShowRequest(), (s, timeout) => Win.Dispatcher.BeginInvoke(new Action(ShowWindow)), null, Timeout.Infinite, false);
            Win.Closing += (s, e) => { if (trayIcon != null && !exiting) { e.Cancel = true; Win.Hide(); } };
            ThreadPool.RegisterWaitForSingleObject(ExitRequest(), (s, timeout) => Win.Dispatcher.BeginInvoke(new Action(Exit)), null, Timeout.Infinite, true);
            Win.Closed += (s, e) => RemoveTray();
            Application.Current.Exit += (s, e) => RemoveTray();        // also when the window was never shown (start next to the clock)
            Application.Current.SessionEnding += (s, e) => exiting = true;
            // closing only hides the window, the program waits next to the clock and can update itself;
            // it ends only by "Exit" in the menu of the icon
            CreateTray();
        }
        void CreateTray()
        {
            if (trayIcon != null) return;
            trayIcon = new Forms.NotifyIcon { Icon = LoadIcon(Forms.SystemInformation.SmallIconSize), Text = "SimpleTube" };
            trayIcon.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
            var open = new Forms.MenuItem("", (s, e) => ShowWindow()); var exit = new Forms.MenuItem("", (s, e) => Exit());
            trayIcon.ContextMenu = new Forms.ContextMenu(new[] { open, exit });
            trayIcon.ContextMenu.Popup += (s, e) => { open.Text = T("open"); exit.Text = T("exit"); };        // the language may have changed
            trayIcon.Visible = true;
        }
        void RemoveTray() { if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); trayIcon = null; } }
        void Exit() { Exit(0); }
        void Exit(int code) { exiting = true; RemoveTray(); Application.Current.Shutdown(code); }      // closes the window too; closing it first would end with code 0

        void ShowWindow()
        {
            Win.Show();
#if !TEST
            Win.WindowState = WindowState.Maximized; Win.Activate();
#endif
        }
        // Started with Windows: no window, only the icon. The launcher learns that the program works.
        public void StartHidden()
        {
            CreateTray();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (s, e) => { t.Stop(); Confirm(); };
            t.Start();
        }

        void ShowAutostart()
        {
            bool installed = Autostart.Installed;
            Element<FrameworkElement>("AutostartPanel").Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            // off, or how the window shows itself when Windows starts it (Settings.startup)
            if (installed) Options("OptAutostart", Autostart.Enabled ? Settings.Current.startup : "off", x =>
                {
                    if (x != "off") { Settings.Current.startup = x; Settings.Save(); }
                    Autostart.Enabled = x != "off";
                }, M("maximized", T("start-maximized")), M("minimized", T("start-minimized")), M("tray", T("start-tray")), M("off", T("off")));
        }
    }
}
