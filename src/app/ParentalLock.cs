// Parental lock: a PIN guards Settings, For parents and hiding videos, so that a child cannot change the mode or the playback.
// Only a salted hash of the PIN is kept, in data\parental-lock.txt. A forgotten PIN: delete that file.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SimpleTube
{
    public partial class MainWindow
    {
        static string LockFile { get { return Paths.InData("parental-lock.txt"); } }
        static bool Locked { get { return File.Exists(LockFile); } }
        // without the name of the user, which is in the path
        static string ShortPath(string path)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return path.StartsWith(local + "\\", StringComparison.OrdinalIgnoreCase) ? "%LOCALAPPDATA%" + path.Substring(local.Length) : path;
        }
        bool unlocked; int wrongPins; DateTime pinBlockedUntil;

        static string Hash(string salt, string pin)
        {
            using (var h = SHA256.Create()) return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(salt + ":" + pin)));
        }
        static bool PinMatches(string pin)
        {
            try { var p = File.ReadAllText(LockFile).Trim().Split(' '); return p.Length == 2 && Hash(p[0], pin) == p[1]; }
            catch (Exception) { return false; }
        }
        static void SetPin(string pin)
        {
            var salt = new byte[16];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(salt);
            string s = Convert.ToBase64String(salt);
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllText(LockFile, s + " " + Hash(s, pin));
        }

        // True when there is no lock or the right PIN is entered. It stays unlocked until the videos are shown again or the window is hidden.
        bool Unlock()
        {
            if (!Locked || unlocked) return true;
            if (DateTime.Now < pinBlockedUntil) { Ask(T("pin-wait"), T("back"), null); return false; }
            string message = T("pin-enter");
            while (true)
            {
                string pin = AskPin(message);
                if (pin == null) return false;
                if (PinMatches(pin)) { unlocked = true; wrongPins = 0; return true; }
                // a child cannot try all the numbers
                if (++wrongPins >= 5) { wrongPins = 0; pinBlockedUntil = DateTime.Now.AddMinutes(1); Ask(T("pin-wait"), T("back"), null); return false; }
                message = T("pin-wrong");
            }
        }
        void Relock()
        {
            unlocked = false;
            if (Locked && (page == "settingsPage" || page == "overview")) { Element<RadioButton>("MenuNew").IsChecked = true; Show("new"); }
        }
        void ChangeLock(bool on)
        {
            if (on && !Locked)
            {
                string message = T("pin-new");
                while (true)
                {
                    string a = AskPin(message); if (a == null) break;
                    string b = AskPin(T("pin-again")); if (b == null) break;
                    if (a == b) { SetPin(a); unlocked = true; break; }
                    message = T("pin-differ");
                }
            }
            else if (!on && Locked)
            {
                try { File.Delete(LockFile); } catch (Exception e) { Files.Error("parental lock: " + e.Message); }
            }
            ShowOptions();
        }

        string AskPin(string text)
        {
            string result = null;
            PinDialog(text, pin => result = pin).ShowDialog();
            return result;
        }
        // Four digits on big buttons, because the application is used by clicking; the keyboard works too
        internal Window PinDialog(string text, Action<string> done)
        {
            var w = new Window { Title = "SimpleTube", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false,
                FontFamily = new FontFamily("Segoe UI"), Background = Theme.Brush("c.card"), BorderBrush = Theme.Brush("c.accent"), BorderThickness = new Thickness(3) };
            if (Win.IsVisible) { w.Owner = Win; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; } else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            string pin = "";
            var dots = new TextBlock { FontSize = 30, Foreground = Theme.Brush("c.accent"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
            Action show = () => dots.Text = string.Join("  ", Enumerable.Range(0, 4).Select(i => i < pin.Length ? "\u25CF" : "\u25CB"));
            Action<string> press = k =>
            {
                if (k == "back") { if (pin.Length > 0) pin = pin.Substring(0, pin.Length - 1); }
                else if (pin.Length < 4) pin += k;
                show();
                if (pin.Length == 4) { done(pin); w.DialogResult = true; }
            };
            var style = (Style)Win.FindResource("ActionButton");
            var keys = new UniformGrid { Columns = 3, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (string k in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "cancel", "0", "back" })
            {
                string key = k;
                var b = new Button { Style = style, Width = 84, Height = 64, Margin = new Thickness(5), Padding = new Thickness(0), FontSize = 26, Background = Theme.Brush("c.hover"), Foreground = Theme.Brush("c.text") };
                if (k == "back") { b.Content = "\uE750"; b.FontFamily = new FontFamily("Segoe MDL2 Assets"); b.FontSize = 22; }
                else if (k == "cancel") { b.Content = "\uE711"; b.FontFamily = new FontFamily("Segoe MDL2 Assets"); b.FontSize = 20; b.IsCancel = true; }
                else b.Content = k;
                b.Click += (s, e) => { if (key == "cancel") w.DialogResult = false; else press(key); };
                keys.Children.Add(b);
            }
            w.PreviewKeyDown += (s, e) =>
            {
                if (e.Key >= Key.D0 && e.Key <= Key.D9) press(((int)(e.Key - Key.D0)).ToString());
                else if (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9) press(((int)(e.Key - Key.NumPad0)).ToString());
                else if (e.Key == Key.Back) press("back");
                else return;
                e.Handled = true;
            };
            var sp = new StackPanel { Margin = new Thickness(30, 24, 30, 24) };
            sp.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = Theme.Brush("c.text"), TextWrapping = TextWrapping.Wrap, MaxWidth = 420, TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = Win.FlowDirection, Margin = new Thickness(0, 0, 0, 14) });
            sp.Children.Add(dots);
            sp.Children.Add(keys);
            w.Content = sp;
            show();
            return w;
        }
    }
}
