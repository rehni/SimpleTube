// Colors of the application: only shades of red, white, black and gray. MainWindow.xaml uses them under the names "c.<name>".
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
            var colors = IsLight ? light : dark;
            for (int i = 0; i < names.Length; i++)
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i])); b.Freeze();
                Application.Current.Resources[names[i]] = b;
            }
        }
        public static Brush Brush(string name) { return (Brush)Application.Current.Resources[name]; }
    }
}