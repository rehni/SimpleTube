#if TEST
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;

namespace SimpleTube
{
    // Test builds connect through curl.exe of Windows: the firewall of the development computer
    // remembers each program by its file, and test builds change with every build (see CLAUDE.md).
    public static class TestNet
    {
        static readonly string Curl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe");

        // Returns the answer; throws WebException when curl fails
        public static string Run(string args, string input)
        {
            var psi = new ProcessStartInfo(Curl, "-s -S -f -L --compressed -m 30 -A simpletube " + args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                RedirectStandardInput = input != null, StandardOutputEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                if (input != null) { var b = new UTF8Encoding(false).GetBytes(input); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); }
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new WebException("curl " + p.ExitCode + ": " + err.Result.Trim());
                return o;
            }
        }
        public static string Post(string url, string json) { return Run("-H \"Content-Type: application/json\" --data-binary @- \"" + url + "\"", json); }
        public static void Download(string url, string file) { Run("-o \"" + file + "\" \"" + url + "\"", null); }
    }
}
#endif
