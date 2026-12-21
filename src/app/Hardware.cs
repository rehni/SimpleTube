// What this computer can do. Nothing is guessed from the name of the graphics card: its driver itself tells which codecs
// it can decode and up to which resolution (D3D11 Video). Drivers older than Windows 8 (WDDM 1.1, e.g. the first Intel HD Graphics)
// have no D3D11 Video; DXVA2 is asked then, which mpv uses for them (dxva2 without copying the frames back when it can, else dxva2-copy). The "Automatic" settings are chosen from that.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace SimpleTube
{
    public class Hardware
    {
        public string Adapter = "";
        public readonly Dictionary<string, int> MaxResolution = new Dictionary<string, int>();      // codec -> highest resolution, missing = not supported
        public int ScreenHeight = 1080, Cores = Environment.ProcessorCount;
        public string Driver = "";      // version and date of the driver, for reports
        public string ProcessorName = ""; public int PhysicalCores, Mhz;      // "Intel Pentium P6200", 2, 2128
        // "Intel Pentium P6200 · 2 × 2,13 GHz": the name without (R), (TM), "CPU" and the frequency, the cores and the base frequency
        public string Processor
        {
            get
            {
                string s = ProcessorName == "" ? "?" : ProcessorName;
                if (PhysicalCores > 0) s += "  ·  " + PhysicalCores + (Mhz > 0 ? " × " + (Mhz / 1000.0).ToString("0.00", Language.Culture) + " GHz" : "");
                return s;
            }
        }
        public bool OnlyDxva2;      // an old driver: frames are copied back from the card (dxva2-copy), which costs too much at 1080p
        // chosen values
        public string Codec = "h264";
        public int Resolution = 720, Fps = 30;

        static readonly Lazy<Hardware> current = new Lazy<Hardware>(Detect);
        public static Hardware Current { get { return current.Value; } }

        static Hardware Detect()
        {
            var h = new Hardware();
            try { h.ScreenHeight = GetSystemMetrics(1); } catch { }
            try { int most = LargestScreen(); if (most > 0) h.ScreenHeight = most; } catch { }
            h.Adapter = PrimaryAdapter();
            try { if (h.Adapter != "") h.Driver = DriverOf(h.Adapter); } catch { }
            try { h.DetectProcessor(); } catch (Exception e) { Files.Error("processor detection: " + e.Message); }
            try { if (Environment.GetEnvironmentVariable("SIMPLETUBE_ONLY_DXVA2") == null) h.DetectDecoders(); } catch (Exception e) { Files.Error("graphics detection: " + e.Message); }
            if (h.MaxResolution.Count == 0)
                try { h.DetectDxva2(); } catch (Exception e) { Files.Error("graphics detection (DXVA2): " + e.Message); }
            h.Choose();
            Files.Log("hardware.log", h + (h.Driver == "" ? "" : ", " + h.Driver) + "; screen " + h.ScreenHeight + ", cores " + h.Cores + " -> " + h.Codec + " " + h.Resolution + "p " + h.Fps + " fps");
            return h;
        }

        int Max(string codec) { int r; return MaxResolution.TryGetValue(codec, out r) ? r : 0; }
        public void Choose()
        {
            ChooseByComputer();
            // lower after videos stuttered (MainWindow.CheckStutter); up to 1080p the easiest codec, H.264, is used again
            var v = Settings.Current;
            if (v.autoMaxResolution > 0 && Resolution > v.autoMaxResolution)
            {
                Resolution = v.autoMaxResolution;
                if (Codec != "h264" && Resolution <= 1080 && (Max("h264") >= Resolution || MaxResolution.Count == 0)) Codec = "h264";
            }
            if (v.autoMaxFps > 0) Fps = Math.Min(Fps, v.autoMaxFps);
        }
        // The graphics card and its driver: a test (Benchmark.cs) counts only for the same ones
        public string Card { get { return Adapter; } }      // a new driver keeps the test result, another card asks for a new test
        // the graphics card of the main screen, quickly (without the detection of its decoders)
        public static string PrimaryAdapter()
        {
            try { var d = new DisplayDevice(); d.cb = Marshal.SizeOf(d); for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++) if ((d.StateFlags & 4) != 0) return d.DeviceString.Trim(); } catch { }
            return "";
        }
        // DXVA2 as it played last on this card (FRAMES in player.lua): "DXVA2 copy" when mpv had to copy the frames back (dxva2-copy), the card cannot do it directly
        public string Dxva2Name { get { var v = Settings.Current; return v.dxva2Seen == "dxva2-copy" && v.dxva2Card == Card ? "DXVA2 copy" : "DXVA2"; } }
        public bool Tested { get { var v = Settings.Current; return v.benchResolution > 0 && v.benchCard == Card; } }
        // the automatic decoding: Direct3D 11, for old drivers DXVA2; mpv takes the first one that works (Settings.Hwdec)
        public string AutoHwdec { get { return OnlyDxva2 ? "dxva2,dxva2-copy" : "d3d11va,dxva2,dxva2-copy"; } }
        // the name of the automatic decoding in the settings
        public string AutoDecoding { get { return Tested ? (Settings.Current.benchDecoding == "cpu" ? Language.T("cpu") : OnlyDxva2 ? Dxva2Name : "Direct3D 11") : MaxResolution.Count == 0 ? Language.T("cpu") : OnlyDxva2 ? Dxva2Name : "Direct3D 11"; } }
        // what the driver alone suggests, without a test
        public void Estimate(out string codec, out int resolution, out int fps)
        {
            string c = Codec; int r = Resolution, f = Fps;
            ChooseByDriver(); codec = Codec; resolution = Resolution; fps = Fps;
            Codec = c; Resolution = r; Fps = f;
        }
        void ChooseByComputer()
        {
            var v = Settings.Current;
            if (Tested) { Codec = Settings.Codecs.Contains(v.benchCodec) ? v.benchCodec : "h264"; Resolution = v.benchResolution; Fps = v.benchFps > 0 ? v.benchFps : 30; return; }
            ChooseByDriver();
        }
        void ChooseByDriver()
        {
            // the lowest resolution that (almost) fills the screen; 768 lines = 720p
            int r = Settings.Resolutions.Where(x => x >= 0.9 * ScreenHeight).DefaultIfEmpty(2160).Min();
            if (r < 720) r = 720;
            if (MaxResolution.Count == 0) { Codec = "h264"; Resolution = Cores >= 4 ? Math.Min(r, 720) : 480; Fps = 30; return; }
            // H.264 is the easiest for the computer, but YouTube offers it only up to 1080p
            string k = null;
            if (r > 1080) k = new[] { "vp9", "av1" }.FirstOrDefault(x => Max(x) >= r);
            if (k == null) { r = Math.Min(r, 1080); k = new[] { "h264", "vp9", "av1" }.FirstOrDefault(x => Max(x) >= r) ?? MaxResolution.OrderByDescending(x => x.Value).First().Key; }
            Codec = k; Resolution = Math.Min(r, Max(k));
            if (OnlyDxva2) Resolution = Math.Min(Resolution, 720);
            // cards without VP9 are older than about 2016, keep them at 30 frames
            Fps = Cores >= 4 && (Max("vp9") > 0 || Max("av1") > 0) ? 60 : 30;
        }

        public override string ToString()
        {
            return Adapter + ": " + (MaxResolution.Count == 0 ? "–" : string.Join(", ", MaxResolution.Select(x => CodecName(x.Key) + " " + x.Value + "p"))) + (OnlyDxva2 && MaxResolution.Count > 0 ? " (" + Dxva2Name + ")" : "");
        }
        // The height of the largest picture a 16:9 video fills on any screen, in real pixels (1080 on a Full HD screen,
        // 2160 on a 4K one; a narrow or turned screen gives less): no resolution above it is chosen or tested
        static int LargestScreen()
        {
            int most = 0;
            foreach (var x in Screens())
            {
                var p = x.Value.Split('×'); int w, ht;
                if (p.Length == 2 && int.TryParse(p[0], out w) && int.TryParse(p[1], out ht)) most = Math.Max(most, Math.Min(ht, w * 9 / 16));
            }
            return most;
        }
        // Screens: Windows name -> resolution in real pixels ("1920×1080"), in the order of Windows
        public static List<KeyValuePair<string, string>> Screens()
        {
            var r = new List<KeyValuePair<string, string>>();
            foreach (var s in System.Windows.Forms.Screen.AllScreens)
            {
                var m = new DevMode(); m.dmSize = (short)Marshal.SizeOf(m);
                string size = EnumDisplaySettings(s.DeviceName, -1, ref m) ? m.dmPelsWidth + "×" + m.dmPelsHeight : s.Bounds.Width + "×" + s.Bounds.Height;
                r.Add(new KeyValuePair<string, string>(s.DeviceName, size));
            }
            return r;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DevMode m);      // -1 = the current settings

        // For the settings: the card and the most it can decode ("Intel HD Graphics · H.264 max 1080p")
        public string Limits { get { return Adapter + (MaxResolution.Count == 0 ? "" : "  ·  " + string.Join(", ", MaxResolution.Select(x => CodecName(x.Key) + " max " + x.Value + "p"))); } }
        // What "Restore recommended settings" gives: chosen by the computer only, without the limits after stuttering; the decoding as "Automatic" chooses it
        public string Recommended
        {
            get
            {
                string c = Codec; int r = Resolution, f = Fps;
                ChooseByComputer(); string s = CodecName(Codec) + "  ·  " + Resolution + "p  ·  " + Fps + " fps  ·  " + AutoDecoding + (Tested ? "  (" + Language.T("bench-tested") + ")" : "");
                Codec = c; Resolution = r; Fps = f;
                return s;
            }
        }
        public static string CodecName(string codec) { return codec == "h264" ? "H.264" : codec == "vp9" ? "VP9" : "AV1"; }

        // ---------------- processor ----------------
        void DetectProcessor()
        {
            using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                if (k != null)
                {
                    string n = (k.GetValue("ProcessorNameString") as string ?? "").Trim();
                    n = System.Text.RegularExpressions.Regex.Replace(n, @"\((R|TM|tm|r)\)|\bCPU\b|\bProcessor\b|@.*$|\d+-Core", "");
                    ProcessorName = System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ").Trim();
                    object m = k.GetValue("~MHz"); if (m is int) Mhz = (int)m;
                }
            // physical cores: the processor core relations of Windows (24 or 48 bytes each, the size is in the answer)
            int length = 0; GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref length);
            if (length <= 0) return;
            IntPtr buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buffer, ref length)) return;
                int cores = 0;
                for (int offset = 0; offset < length; ) { cores++; offset += Marshal.ReadInt32(buffer, offset + 4); }
                PhysicalCores = cores;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref int length);      // 0 = RelationProcessorCore

        // ---------------- D3D11 ----------------
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint i, ref DisplayDevice d, uint flags);
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, IntPtr levels, uint count, uint sdk, out IntPtr device, IntPtr level, IntPtr context);

        [StructLayout(LayoutKind.Sequential)] struct Descriptor { public Guid Profile; public uint Width, Height; public int Format; }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint CountFn(IntPtr d);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ProfileFn(IntPtr d, uint i, out Guid g);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ConfigFn(IntPtr d, ref Descriptor p, out uint count);
        static T Method<T>(IntPtr instance, int order) { return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), order * IntPtr.Size)); }

        void DetectDecoders()
        {
            IntPtr d, v;
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x800, IntPtr.Zero, 0, 7, out d, IntPtr.Zero, IntPtr.Zero));      // the real card, for video
            try
            {
                var iid = new Guid("10EC4D5B-975A-4689-B9E4-D0AAC30FE333");      // ID3D11VideoDevice
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d, ref iid, out v));
                try
                {
                    var profiles = new HashSet<Guid>(); uint n = Method<CountFn>(v, 11)(v); Guid g;
                    for (uint i = 0; i < n; i++) if (Method<ProfileFn>(v, 12)(v, i, out g) >= 0) profiles.Add(g);
                    var config = Method<ConfigFn>(v, 14);
                    foreach (var k in new Dictionary<string, string> { { "h264", "1b81be68-a0c7-11d3-b984-00c04f2e73c5" }, { "vp9", "463707f8-a1d0-4585-876d-83aa6d60b89e" }, { "av1", "b8be4ccb-cf53-46ba-8d59-d6b8a6da5d2a" } })
                    {
                        var profile = new Guid(k.Value);
                        if (!profiles.Contains(profile)) continue;
                        foreach (int r in Settings.Resolutions.Reverse())
                        {
                            var p = new Descriptor { Profile = profile, Width = (uint)(r * 16 / 9 + 1) & ~1u, Height = (uint)r, Format = 103 };      // NV12
                            uint count;
                            if (config(v, ref p, out count) >= 0 && count > 0) { MaxResolution[k.Key] = r; break; }
                        }
                    }
                }
                finally { Marshal.Release(v); }
            }
            finally { Marshal.Release(d); }
        }

        // "driver 8.15.10.2900 from 2012-11-26": the display adapters in the registry, the one with the name of the card
        static string DriverOf(string adapter)
        {
            using (var c = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                foreach (var n in c == null ? new string[0] : c.GetSubKeyNames())
                    try
                    {
                        using (var k = c.OpenSubKey(n))
                            if (k != null && (k.GetValue("DriverDesc") as string ?? "").Trim() == adapter)
                            {
                                DateTime d; string date = k.GetValue("DriverDate") as string ?? "";
                                if (DateTime.TryParseExact(date, "M-d-yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) date = d.ToString("yyyy-MM-dd");
                                return "driver " + k.GetValue("DriverVersion") + (date == "" ? "" : " from " + date);
                            }
                    }
                    catch { }
            return "";
        }

        // ---------------- DXVA2 (older drivers) ----------------
        [DllImport("d3d9.dll")] static extern IntPtr Direct3DCreate9(uint sdk);
        [DllImport("dxva2.dll")] static extern int DXVA2CreateVideoService(IntPtr device, ref Guid iid, out IntPtr service);
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [StructLayout(LayoutKind.Sequential)]
        struct PresentParameters
        {
            public uint BackBufferWidth, BackBufferHeight, BackBufferFormat, BackBufferCount, MultiSampleType, MultiSampleQuality, SwapEffect;
            public IntPtr DeviceWindow;
            public int Windowed, EnableAutoDepthStencil; public uint AutoDepthStencilFormat, Flags, RefreshRate, PresentationInterval;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct VideoDesc { public uint Width, Height, SampleFormat, Format, InNum, InDen, OutNum, OutDen, Protection, Reserved; }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateDevice9Fn(IntPtr d3d, uint adapter, int type, IntPtr window, uint flags, ref PresentParameters p, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GuidsFn(IntPtr s, out uint count, out IntPtr guids);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Configs9Fn(IntPtr s, ref Guid g, ref VideoDesc desc, IntPtr reserved, out uint count, out IntPtr configs);

        void DetectDxva2()
        {
            IntPtr d3d = Direct3DCreate9(32);
            if (d3d == IntPtr.Zero) return;
            try
            {
                var pp = new PresentParameters { BackBufferWidth = 16, BackBufferHeight = 16, SwapEffect = 1, DeviceWindow = GetDesktopWindow(), Windowed = 1 };
                IntPtr dev;
                Marshal.ThrowExceptionForHR(Method<CreateDevice9Fn>(d3d, 16)(d3d, 0, 1, pp.DeviceWindow, 0x20 | 0x4 | 0x2, ref pp, out dev));      // HAL, software vertices, multithreaded, keep the FPU
                try
                {
                    var iid = new Guid("FC51A551-D5E7-11D9-AF55-00054E43FF02");      // IDirectXVideoDecoderService
                    IntPtr v;
                    Marshal.ThrowExceptionForHR(DXVA2CreateVideoService(dev, ref iid, out v));
                    try
                    {
                        uint n; IntPtr list;
                        Marshal.ThrowExceptionForHR(Method<GuidsFn>(v, 4)(v, out n, out list));
                        var profiles = new List<Guid>();
                        for (int i = 0; i < n; i++) profiles.Add((Guid)Marshal.PtrToStructure(list + i * 16, typeof(Guid)));
                        Marshal.FreeCoTaskMem(list);
                        OnlyDxva2 = true;
                        var configs = Method<Configs9Fn>(v, 6);
                        // H.264 only: these cards are older than VP9. The Intel ClearVideo profile of the first Intel HD Graphics is used by FFmpeg too.
                        foreach (var g in new[] { "1b81be68-a0c7-11d3-b984-00c04f2e73c5", "1b81be69-a0c7-11d3-b984-00c04f2e73c5", "604f8e68-4951-4c54-88fe-abd25c15b3d6" }.Select(x => new Guid(x)))
                        {
                            if (!profiles.Contains(g)) continue;
                            var guid = g;
                            foreach (int r in Settings.Resolutions.Where(x => x <= 1080).Reverse())      // decoders of that time end at 1080p
                            {
                                var desc = new VideoDesc { Width = (uint)(r * 16 / 9 + 1) & ~1u, Height = (uint)r, Format = 0x3231564E, InNum = 30, InDen = 1, OutNum = 30, OutDen = 1 };      // NV12
                                uint count; IntPtr c;
                                if (configs(v, ref guid, ref desc, IntPtr.Zero, out count, out c) >= 0 && count > 0) { Marshal.FreeCoTaskMem(c); if (Max("h264") < r) MaxResolution["h264"] = r; break; }
                            }
                        }
                    }
                    finally { Marshal.Release(v); }
                }
                finally { Marshal.Release(dev); }
            }
            finally { Marshal.Release(d3d); }
        }
    }
}
