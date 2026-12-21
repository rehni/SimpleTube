// The YouTube sign-in of a browser, for the videos YouTube gives only to a signed-in user: when it asks the computer to confirm
// it is not a robot, or for a video for adults (only in Unrestricted and Senior). player.lua tries such a video once more with
// the cookies of the browser (yt-dlp --cookies-from-browser); other videos never use them. Only Firefox: Chrome and Edge lock
// their cookies on Windows (app-bound encryption) so that yt-dlp cannot read them.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace SimpleTube
{
    public static class SignIn
    {
        public const string SignInPage = "https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fwww.youtube.com%2F";
        public const string FirefoxPage = "https://www.mozilla.org/firefox/";

        // firefox.exe from the registry of installed programs, null when it is not installed
        public static string Firefox
        {
            get
            {
                foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
                    try
                    {
                        using (var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\firefox.exe"))
                        {
                            var p = k == null ? null : k.GetValue("") as string;
                            if (!string.IsNullOrEmpty(p) && File.Exists(p.Trim('"'))) return p.Trim('"');
                        }
                    }
                    catch { }
                return null;
            }
        }

        // Firefox keeps cookies unencrypted in cookies.sqlite of each profile; the YouTube sign-in is the cookie LOGIN_INFO.
        // A rough look at the bytes, enough to tell the user whether signing in is still needed.
        public static bool FirefoxSignedIn
        {
            get
            {
                try
                {
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Mozilla\Firefox\Profiles");
                    if (!Directory.Exists(dir)) return false;
                    foreach (var f in Directory.GetFiles(dir, "cookies.sqlite*", SearchOption.AllDirectories))
                    {
                        byte[] b;
                        using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var m = new MemoryStream()) { s.CopyTo(m); b = m.ToArray(); }
                        if (Contains(b, Encoding.ASCII.GetBytes("LOGIN_INFO")) && Contains(b, Encoding.ASCII.GetBytes("youtube.com"))) return true;
                    }
                }
                catch { }
                return false;
            }
        }
        static bool Contains(byte[] a, byte[] w)
        {
            for (int i = 0; i + w.Length <= a.Length; i++)
            {
                if (a[i] != w[0]) continue;
                int j = 1; while (j < w.Length && a[i + j] == w[j]) j++;
                if (j == w.Length) return true;
            }
            return false;
        }

        public static void Open()
        {
            try
            {
                var f = Firefox;
                if (f != null) Process.Start(f, "\"" + SignInPage + "\"");
                else Process.Start(FirefoxPage);      // the default browser shows where to get it
            }
            catch (Exception e) { Files.Error("opening Firefox: " + e.Message); }
        }
    }
}
