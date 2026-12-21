// Updates of all components from GitHub releases. Each component has its own folder with the version number:
//   app\<version>\              application (program, translations, player scripts)
//   tools\<name>\<version>\     helper programs (mpv, deno, yt-dlp, anything else in the future)
//   SimpleTube.exe     launcher, the application brings a newer one as launcher.exe
// The release "updates" contains update.json: {"components":[{"name":"app","version":"0.2.0","url":"app-0.2.0.zip","sha256":"..."}, ...]}
// Each zip contains component.json (see Launcher.cs). A new version is stored next to the old one and used at the next start,
// nothing that is running is overwritten. Updates never touch the data folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

public class Component { public string name, version, url, sha256; public long size; }
public class UpdateManifest { public List<Component> components; }

static partial class Launcher
{
    static void RunUpdates(Process application)
    {
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        foreach (var d in Directory.GetDirectories(updatesDir, "new-*")) try { Directory.Delete(d, true); } catch { }       // unfinished downloads
        CleanUp();
        try { ReplaceSelf(); } catch (Exception e) { Log("Launcher replacement: " + e.Message); }
        SetStatus(null);        // the application that runs now is the newest one
        // the application asks for a check at once with this event (the button in its settings)
        using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SimpleTubeCheckUpdates" + Suffix))
        {
#if TEST
            bool now = true;
#else
            if (application.WaitForExit(15000)) return;       // let the application start first
            bool now = false;
#endif
            while (true)
            {
                CheckForUpdates(now);
                now = false;
                for (int s = 0; s < 3600 && !now; s++)      // about once an hour
                {
                    if (application.WaitForExit(0)) return;
                    now = request.WaitOne(1000);
                }
            }
        }
    }

    static void CheckForUpdates(bool now)
    {
        try
        {
            // the repository is given by the version in use, so an update can change it too
            var current = Versions("app").FirstOrDefault(p => File.Exists(F("verified", p.version)) && !File.Exists(F("broken", p.version)));
            string repo = current == null ? "" : current.repository ?? "", baseUrl;
#if TEST
            if (repo.StartsWith("file:")) baseUrl = repo; else
#endif
            if (!Regex.IsMatch(repo, @"^[\w.-]+/[\w.-]+$")) return;      // updates are off without a repository
            else baseUrl = "https://github.com/" + repo + "/releases";
            // the files for updates are in the release "updates", replaced with each version, so that the release of a version
            // shows only the installer and the portable zip (launchers up to 1.1.0 read the latest release instead)
            string files = baseUrl + (repo.StartsWith("file:") ? "/latest/download/" : "/download/updates/");

            string checkFile = Path.Combine(updatesDir, "last-check.txt");
            // about once an hour: a new start soon after the last check does not ask again
            if (!now && File.Exists(checkFile) && (DateTime.Now - File.GetLastWriteTime(checkFile)).TotalMinutes < 50) return;
            List<Component> components;
            string manifest;
            try { manifest = DownloadText(files + "update.json"); }
            catch (WebException e)
            {
                // for development: a firewall that asks about the first connection blocks it before the user answers
                int wait = FirewallWait(); if (wait == 0) throw;
                Log("Checking for updates failed (" + e.Message + "), trying again in " + wait + " s");
                Thread.Sleep(wait * 1000);
                manifest = DownloadText(files + "update.json");
            }
            components = new JavaScriptSerializer().Deserialize<UpdateManifest>(manifest).components;
            // the newest version of the application, shown in its settings
            var newest = components.FirstOrDefault(x => x.name == "app");
            if (newest != null && Regex.IsMatch(newest.version ?? "", @"^\d+\.\d+\.\d+$")) try { File.WriteAllText(Path.Combine(updatesDir, "newest-version.txt"), newest.version); } catch { }
            // an older version chosen in the installer stays (hold.txt): only the button in the settings offers the newest, the tools update as always
            bool held = File.Exists(Path.Combine(updatesDir, "hold.txt")), available = false;
            // the application last and only if everything else succeeded, because it may need newer tools
            bool ok = true;
            foreach (var c in components.OrderBy(x => x.name == "app" ? 1 : 0))
            {
                if (c.name == "app" && !ok) { Log("The application waits until the other components are downloaded"); break; }
                if (c.name == "app" && held)
                {
                    var mine = Versions("app").FirstOrDefault(); Version v;
                    available = now && mine != null && Version.TryParse(c.version, out v) && v > Version.Parse(mine.version);
                    if (available) Log("Version " + c.version + " is out, the application stays on " + mine.version + " until the user wants it");
                    continue;
                }
                try { if (Download(c, files)) downloaded = true; }
                catch (Exception e) { ok = false; Log(c.name + " " + c.version + " could not be updated: " + e.Message); }
            }
            // "available": the application asks whether to install it (only after the button, held versions)
            SetStatus(downloaded ? "ready" : available ? "available" : null);
            // written last: the application takes a newer file as the end of a check it asked for
            File.WriteAllText(checkFile, "");
        }
        catch (Exception e) { Log("Checking for updates failed: " + e.Message); SetStatus(downloaded ? "ready" : null); }
    }
#if TEST
    // Test builds connect through curl.exe of Windows, see TestNet.cs of the application
    static string Curl(string args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe"), "-s -S -f -L -m 120 -A simpletube " + args)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        using (var p = Process.Start(psi))
        {
            var err = p.StandardError.ReadToEndAsync(); string o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
            if (p.ExitCode != 0) throw new WebException("curl " + p.ExitCode + ": " + err.Result.Trim());
            return o;
        }
    }
    static string DownloadText(string url) { return Curl("\"" + url + "\""); }
    static void DownloadFile(string url, string file) { Curl("-o \"" + file + "\" \"" + url + "\""); }
#else
    static string DownloadText(string url) { using (var wc = new WebClient()) { wc.Headers["User-Agent"] = "simpletube"; return wc.DownloadString(url); } }
    static void DownloadFile(string url, string file) { using (var wc = new WebClient()) { wc.Headers["User-Agent"] = "simpletube"; wc.DownloadFile(url, file); } }
#endif
    // SIMPLETUBE_FIREWALL_WAIT=<seconds>, see CLAUDE.md; off (0) by default
    static int FirewallWait()
    {
        int s; string v = Environment.GetEnvironmentVariable("SIMPLETUBE_FIREWALL_WAIT") ?? Environment.GetEnvironmentVariable("SIMPLETUBE_FIREWALL_WAIT", EnvironmentVariableTarget.User);
        return int.TryParse(v, out s) && s > 0 ? Math.Min(s, 120) : 0;
    }
    // data\updates\status.txt tells the application what is going on: "downloading" or "ready" (used at the next start).
    // Optional: an application that does not read it still works.
    static bool downloaded;
    static void SetStatus(string status)
    {
        string f = Path.Combine(updatesDir, "status.txt");
        try { if (status == null) File.Delete(f); else File.WriteAllText(f, status); } catch { }
    }

    // Returns true when a new version was downloaded
    static bool Download(Component c, string files)
    {
        if (!Regex.IsMatch(c.name ?? "", "^[a-z0-9][a-z0-9-]*$") || !Regex.IsMatch(c.version ?? "", @"^\d+\.\d+\.\d+$") || !Regex.IsMatch(c.sha256 ?? "", "^[0-9a-fA-F]{64}$")) throw new Exception("invalid update.json");
        string target = Path.Combine(DirOf(c.name), c.version); var existing = Versions(c.name).FirstOrDefault();
        if (existing != null && Version.Parse(c.version) <= Version.Parse(existing.version)) return false;      // a broken version counts too, it is not downloaded again
        string url = Regex.IsMatch(c.url ?? "", @"^[\w.-]+\.zip$") ? files + c.url : c.url;
        if (url == null || (!url.StartsWith(files) && !url.StartsWith("https://github.com/"))) throw new Exception("address not allowed");

        string tempDir = Path.Combine(updatesDir, "new-" + Guid.NewGuid().ToString("N"));
        SetStatus("downloading");
        try
        {
            string dir = Path.Combine(tempDir, c.version), zip = Path.Combine(tempDir, "new.zip");
            Directory.CreateDirectory(dir);
            DownloadFile(url, zip);
            using (var s = File.OpenRead(zip)) using (var sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(s)).Replace("-", ""), c.sha256, StringComparison.OrdinalIgnoreCase)) throw new Exception("checksum does not match");
            using (var z = ZipFile.OpenRead(zip))
                foreach (var e in z.Entries)
                {
                    if (!IsInside(dir, e.FullName) || e.FullName.Contains(":")) throw new Exception("file outside the folder: " + e.FullName);
                    string f = Path.GetFullPath(Path.Combine(dir, e.FullName));
                    if (e.Name == "") { Directory.CreateDirectory(f); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(f));
                    e.ExtractToFile(f);
                }
            var p = ReadDescriptor(dir, c.name);
            if (p == null) throw new Exception("component.json is missing or does not match");
            if (!string.IsNullOrEmpty(p.test)) TryRun(Path.Combine(dir, p.run), p.test);
            // a damaged folder of the same version (not recognized by Versions()) would block the move
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.CreateDirectory(DirOf(c.name));
            // the move is a single step, so an unfinished version never starts; antivirus may hold a new file for a while
            for (int attempt = 1; ; attempt++)
            {
                try { Directory.Move(dir, target); break; }
                catch (Exception e)
                {
                    if (attempt >= 30 || !(e is IOException || e is UnauthorizedAccessException)) throw;
                    Thread.Sleep(1000);
                }
            }
            Log("Downloaded: " + c.name + " " + c.version + ", will be used at the next start");
            return true;
        }
        finally { try { Directory.Delete(tempDir, true); } catch { } }
    }

    // The program must start on this computer, otherwise the previous one stays
    static void TryRun(string exe, string arguments)
    {
        using (var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) }))
        {
            if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } throw new Exception("the program does not respond"); }
            if (p.ExitCode != 0) throw new Exception("the program cannot be started, code " + p.ExitCode);
        }
    }

    // Of each component keep the version in use and one previous; delete tools that no version of the application uses
    static void CleanUp()
    {
        var current = Versions("app").FirstOrDefault(p => File.Exists(F("verified", p.version)) && !File.Exists(F("broken", p.version)));
        if (current == null) return;
        foreach (var p in Versions("app").Where(p => Version.Parse(p.version) < Version.Parse(current.version)).Skip(1)) Delete(Path.Combine(DirOf("app"), p.version));
        var application = Versions("app");
        if (!Directory.Exists(Path.Combine(root, "tools")) || application.Any(p => p.tools == null)) return;
        foreach (var n in Directory.GetDirectories(Path.Combine(root, "tools")).Select(Path.GetFileName))
            if (application.Any(p => p.tools.Contains(n))) foreach (var p in Versions(n).Skip(2)) Delete(Path.Combine(DirOf(n), p.version));
            else Delete(DirOf(n));
    }
    static void Delete(string dir) { try { Directory.Delete(dir, true); Log("Deleted: " + dir.Substring(root.Length + 1)); } catch (Exception e) { Log("Cannot delete " + dir.Substring(root.Length + 1) + ": " + e.Message); } }

    // A running program can be renamed, so the launcher can replace itself. The new one is tried first.
    static void ReplaceSelf()
    {
        string self = Path.Combine(root, "SimpleTube.exe"), oldFile = Path.Combine(updatesDir, "launcher-old.exe"), tmp = self + ".new";
        var current = Versions("app").FirstOrDefault(p => File.Exists(F("verified", p.version)) && !File.Exists(F("broken", p.version)));
        string candidate = current == null ? null : Path.Combine(DirOf("app"), current.version, "launcher.exe");
        if (candidate == null || !File.Exists(candidate) || !File.Exists(self) || FileVersionOf(candidate) <= FileVersionOf(self)) return;
        File.Copy(candidate, tmp, true);
        TryRun(tmp, "--check");
        if (File.Exists(oldFile)) File.Delete(oldFile);
        File.Move(self, oldFile);
        try { File.Move(tmp, self); } catch { File.Move(oldFile, self); throw; }
        Log("Launcher replaced, new version " + FileVersionOf(candidate));
    }
    static Version FileVersionOf(string exe) { Version v; return Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion, out v) ? v : new Version(0, 0); }
}
