// Colors of the application: shades of gray, white and black, and one accent color the user chooses (red by default).
// MainWindow.xaml uses them under the names "c.<name>".
using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SimpleTube
{
    static class Theme
    {
        // skeleton: gray shapes in place of videos; darker than the controls, so that they are seen also on poor screens of old laptops
        static readonly string[] names = { "c.back", "c.card", "c.cardhover", "c.line", "c.control", "c.hover", "c.thumb", "c.text", "c.dim", "c.accent", "c.accenttext", "c.skeleton", "c.skeletonshape" };
        static readonly string[] dark = { "#121212", "#1E1E1E", "#2C2C2C", "#3A3A3A", "#272727", "#3D3D3D", "#5A5A5A", "#F1F1F1", "#AAAAAA", "#E0122F", "#FF5A68", "#262626", "#3C3C3C" };
        static readonly string[] light = { "#F2F2F3", "#FFFFFF", "#FFFFFF", "#C6C6CB", "#E6E6E9", "#D9D9DC", "#B8B8B8", "#0F0F0F", "#5F5F5F", "#E0122F", "#E0122F", "#E2E2E5", "#C2C2C6" };

        // Accent colors: name, accent in the dark theme, text in the accent color in the dark theme (lighter), accent in the light theme.
        // White text must be readable on each accent; graphite is the neutral one.
        public static readonly string[][] Accents =
        {
            new[] { "red", "#E0122F", "#FF5A68", "#E0122F" },
            new[] { "orange", "#E8590C", "#FF8A3D", "#D9480F" },
            new[] { "green", "#2B8A3E", "#51CF66", "#2B8A3E" },
            new[] { "blue", "#1C6FD9", "#5C9DFF", "#1C6FD9" },
            new[] { "pink", "#D6336C", "#FF6B9A", "#C2255C" },
            new[] { "graphite", "#6A6A6A", "#E0E0E0", "#2E2E2E" },
        };
        static string[] AccentOf(string name) { foreach (var a in Accents) if (a[0] == name) return a; return Accents[0]; }
        // The accent as it looks now (used also for the circles in the settings)
        public static string AccentColor(string name) { var a = AccentOf(name); return IsLight ? a[3] : a[1]; }
        // For the player (player.lua): the accent as BBGGRR of the ASS subtitles
        public static string AccentBgr { get { string c = AccentColor(Settings.Current.accent); return c.Substring(5, 2) + c.Substring(3, 2) + c.Substring(1, 2); } }

        // The color of applications chosen in Windows; systems without this setting are light
        static bool WindowsIsLight
        {
            get { try { return !Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1), 0); } catch (Exception) { return true; } }
        }
        public static bool IsLight { get { return Settings.Current.theme == "light" || (Settings.Current.theme != "dark" && WindowsIsLight); } }
        // Windows was switched while the application is running
        public static void FollowWindows()
        {
            SystemEvents.UserPreferenceChanged += (s, e) => { if (e.Category == UserPreferenceCategory.General && Settings.Current.theme == "auto") Application.Current.Dispatcher.BeginInvoke(new Action(Apply)); };
        }

        // Resources of the application, not of the window, so that menus and questions have the colors too
        public static void Apply()
        {
            var colors = (string[])(IsLight ? light : dark).Clone();
            var a = AccentOf(Settings.Current.accent);
            colors[Array.IndexOf(names, "c.accent")] = IsLight ? a[3] : a[1];
            colors[Array.IndexOf(names, "c.accenttext")] = IsLight ? a[3] : a[2];
            for (int i = 0; i < names.Length; i++)
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i])); b.Freeze();
                Application.Current.Resources[names[i]] = b;
            }
        }
        public static Brush Brush(string name) { return (Brush)Application.Current.Resources[name]; }
    }
}