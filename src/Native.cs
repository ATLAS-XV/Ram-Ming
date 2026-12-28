// Everything we read from Windows: memory, programs, windows, sound, network. Reading only.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

// Only Windows' own libraries, never one that somebody put next to Ram-Ming.exe.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace RamMing
{
    public struct RamState
    {
        public long Total, Available, Committed;
    }

    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemStatus
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt;
        }

        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, [Out] long[] buf, int len, IntPtr need);
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int need);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);

        public delegate bool EnumProc(IntPtr hwnd, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder sb, int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr m, ref MonitorInfo mi);

        [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

        public static RamState Ram()
        {
            MemStatus m = new MemStatus();
            m.Length = (uint)Marshal.SizeOf(typeof(MemStatus));
            GlobalMemoryStatusEx(ref m);
            return new RamState { Total = (long)m.TotalPhys, Available = (long)m.AvailPhys, Committed = (long)(m.TotalPage - m.AvailPage) };
        }

        /// <summary>Started as administrator. Then nothing may be started from a folder that others can write to.</summary>
        public static readonly bool Elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int need);
        /// <summary>1 ordinary, 2 started with "Run as administrator", 3 the everyday half of an administrator.</summary>
        public static int ElevationType()
        {
            int type, need;
            using (WindowsIdentity me = WindowsIdentity.GetCurrent()) return GetTokenInformation(me.Token, 18, out type, 4, out need) ? type : 1;
        }

        // Path and company of each program: read once, then remembered.
        static readonly Dictionary<string, string> paths = new Dictionary<string, string>();
        static readonly Dictionary<string, string[]> about = new Dictionary<string, string[]>();

        public static string PathOf(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid); // QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return "";
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : "";
            }
            finally { CloseHandle(h); }
        }

        /// <summary>Network bytes a program has moved, or -1 when Windows will not say.</summary>
        static long NetOf(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return -1;
            try
            {
                long[] b = new long[54]; // ProcessEnergyValues; number 11 is the network bytes
                return NtQueryInformationProcess(h, 76, b, b.Length * 8, IntPtr.Zero) == 0 ? b[11] : -1;
            }
            finally { CloseHandle(h); }
        }

        /// <summary>All programs, with a single question to Windows.</summary>
        public static List<Proc> Processes(int mySession)
        {
            int len = 1 << 20, need;
            IntPtr buf = Marshal.AllocHGlobal(len);
            try
            {
                int st;
                while ((st = NtQuerySystemInformation(5, buf, len, out need)) == unchecked((int)0xC0000004))
                {
                    Marshal.FreeHGlobal(buf);
                    buf = IntPtr.Zero; // freed only once, also when the next line fails
                    len = Math.Max(len * 2, need + 65536);
                    buf = Marshal.AllocHGlobal(len);
                }
                if (st < 0) throw new InvalidOperationException(L.T("Windows did not give the list of programs.|Τα Windows δεν έδωσαν τη λίστα των προγραμμάτων."));
                List<Proc> list = new List<Proc>();
                HashSet<string> alive = new HashSet<string>();
                IntPtr p = buf;
                while (true)
                {
                    Proc x = new Proc();
                    x.Ram = Marshal.ReadInt64(p, 8);
                    x.Created = Marshal.ReadInt64(p, 32);
                    x.Cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
                    int chars = (ushort)Marshal.ReadInt16(p, 56) / 2;
                    IntPtr name = Marshal.ReadIntPtr(p, 64);
                    x.Name = name == IntPtr.Zero ? "" : Marshal.PtrToStringUni(name, chars);
                    x.Pid = (int)Marshal.ReadInt64(p, 80);
                    x.Parent = (int)Marshal.ReadInt64(p, 88);
                    x.Session = Marshal.ReadInt32(p, 100);
                    x.Reserved = Marshal.ReadInt64(p, 200);
                    x.Io = Marshal.ReadInt64(p, 232) + Marshal.ReadInt64(p, 240) + Marshal.ReadInt64(p, 248);
                    if (x.Session == mySession && x.Pid > 4)
                    {
                        string id = x.Pid + ":" + x.Created, path;
                        alive.Add(id);
                        if (!paths.TryGetValue(id, out path)) paths[id] = path = PathOf(x.Pid);
                        x.Path = path;
                        if (path != "") x.Net = NetOf(x.Pid);
                        string[] a = About(path);
                        x.Company = a[0];
                        x.Product = a[1];
                        x.Game = Games.Is(path);
                    }
                    if (x.Name == "MemCompression" || x.Name == "Memory Compression") CompressedStore = Math.Max(x.Ram, Marshal.ReadInt64(p, 144));
                    list.Add(x);
                    int next = Marshal.ReadInt32(p, 0);
                    if (next == 0) break;
                    p = IntPtr.Add(p, next);
                }
                foreach (string k in paths.Keys.Where(k => !alive.Contains(k)).ToList()) paths.Remove(k);
                return list;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>RAM that holds other programs' compressed memory.</summary>
        public static long CompressedStore;

        /// <summary>The maker and the product of a program.</summary>
        public static string[] About(string path)
        {
            string[] a;
            if (path == "") return new[] { "", "" };
            lock (about) if (about.TryGetValue(path, out a)) return a; // the guard and the window both ask
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                a = new[] { v.CompanyName ?? "", string.IsNullOrWhiteSpace(v.ProductName) ? v.FileDescription ?? "" : v.ProductName };
            }
            catch (Exception) { a = new[] { "", "" }; }
            lock (about) return about[path] = a;
        }

        static int Owner(IntPtr h)
        {
            int pid;
            GetWindowThreadProcessId(h, out pid);
            StringBuilder c = new StringBuilder(64);
            GetClassNameW(h, c, 64);
            if (c.ToString() != "ApplicationFrameWindow") return pid;
            // Store apps live inside a shared Windows frame: find the real one.
            int real = pid;
            EnumChildWindows(h, delegate(IntPtr ch, IntPtr l)
            {
                int q;
                GetWindowThreadProcessId(ch, out q);
                if (q != pid) { real = q; return false; }
                return true;
            }, IntPtr.Zero);
            return real;
        }

        /// <summary>Programs with a window you can see, even a minimised one.</summary>
        public static HashSet<int> WithWindow()
        {
            HashSet<int> r = new HashSet<int>();
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                int cloak;
                if (DwmGetWindowAttribute(h, 14, out cloak, 4) == 0 && cloak == 1) return true; // hidden by the app itself
                if (!IsIconic(h))
                {
                    Rect a;
                    GetWindowRect(h, out a);
                    if (a.R - a.L < 60 || a.B - a.T < 60) return true;
                    long ex = GetWindowLongPtr(h, -20).ToInt64();
                    if ((ex & 0x20) != 0 && (ex & 0x80000) != 0) return true; // a see-through overlay that clicks pass through
                }
                r.Add(Owner(h));
                return true;
            }, IntPtr.Zero);
            return r;
        }

        /// <summary>The program you are using now, and whether it fills the screen.</summary>
        public static int Foreground(out bool fullscreen)
        {
            fullscreen = false;
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return 0;
            StringBuilder c = new StringBuilder(64);
            GetClassNameW(h, c, 64);
            string cls = c.ToString();
            Rect a;
            MonitorInfo mi = new MonitorInfo();
            mi.Size = Marshal.SizeOf(typeof(MonitorInfo));
            if (cls != "Progman" && cls != "WorkerW" && GetWindowRect(h, out a) && GetMonitorInfoW(MonitorFromWindow(h, 2), ref mi))
                fullscreen = a.L <= mi.Monitor.L && a.T <= mi.Monitor.T && a.R >= mi.Monitor.R && a.B >= mi.Monitor.B;
            return Owner(h);
        }

        /// <summary>Everything that has passed through the network, in and out.</summary>
        public static long Network()
        {
            long sum = 0;
            NetworkInterface[] all;
            try { all = NetworkInterface.GetAllNetworkInterfaces(); } catch (NetworkInformationException) { return 0; }
            foreach (NetworkInterface n in all)
            {
                if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                try { IPInterfaceStatistics s = n.GetIPStatistics(); sum += s.BytesReceived + s.BytesSent; }
                catch (NetworkInformationException) { }
            }
            return sum;
        }

        // ---- quick visits: Windows tells us each time another window comes to the front
        delegate void WinEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEvent cb, int pid, int thread, uint flags);
        static WinEvent keep;
        public static readonly ConcurrentDictionary<int, bool> Visited = new ConcurrentDictionary<int, bool>();

        /// <summary>Call from a thread with a message loop.</summary>
        public static void WatchFront()
        {
            keep = delegate(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time) { if (h != IntPtr.Zero) Visited[Owner(h)] = true; };
            SetWinEventHook(3, 3, IntPtr.Zero, keep, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND
        }

        // ---- sound: who is playing or listening now, e.g. a call
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IDevices d); }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice d); }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSessionEnumerator(out ISessions s);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessions { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, out ISession2 s); }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISession2
        {
            [PreserveSig] int GetState(out int s);
            [PreserveSig] int GetDisplayName(out IntPtr s);
            [PreserveSig] int SetDisplayName(IntPtr s, IntPtr c);
            [PreserveSig] int GetIconPath(out IntPtr s);
            [PreserveSig] int SetIconPath(IntPtr s, IntPtr c);
            [PreserveSig] int GetGroupingParam(out Guid g);
            [PreserveSig] int SetGroupingParam(ref Guid g, IntPtr c);
            [PreserveSig] int Register(IntPtr n);
            [PreserveSig] int Unregister(IntPtr n);
            [PreserveSig] int GetSessionIdentifier(out IntPtr s);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s);
            [PreserveSig] int GetProcessId(out int pid);
        }

        /// <summary>null when we could not find out: then everyone may be using sound.</summary>
        public static HashSet<int> WithAudio()
        {
            HashSet<int> r = new HashSet<int>();
            List<object> com = new List<object>();
            try
            {
                object e = new DeviceEnumerator();
                com.Add(e);
                IDevices ds;
                if (((IDeviceEnumerator)e).EnumAudioEndpoints(2, 1, out ds) != 0) return null; // speakers and microphones
                com.Add(ds);
                int n;
                ds.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IDevice d;
                    object o;
                    ISessions ss;
                    Guid iid = typeof(ISessionManager2).GUID;
                    if (ds.Item(i, out d) != 0) continue;
                    com.Add(d);
                    if (d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) continue;
                    com.Add(o);
                    if (((ISessionManager2)o).GetSessionEnumerator(out ss) != 0) continue;
                    com.Add(ss);
                    int k;
                    ss.GetCount(out k);
                    for (int j = 0; j < k; j++)
                    {
                        ISession2 s;
                        int state, pid;
                        if (ss.GetSession(j, out s) != 0) continue;
                        com.Add(s);
                        if (s.GetState(out state) == 0 && state == 1 && s.GetProcessId(out pid) >= 0) r.Add(pid);
                    }
                }
                return r;
            }
            catch (Exception) { return null; }
            finally { foreach (object o in com) Marshal.ReleaseComObject(o); }
        }
    }

    /// <summary>Games that are in no known place. Windows keeps a list of those it has recognised, and most carry a file that says so.</summary>
    public static class Games
    {
        public static string Keys = @"System\GameConfigStore\Children"; // tests have a list of their own

        // Libraries of the game stores and engines lie next to a game. The others lie at the top of its folder: Wargaming, Blizzard, Xbox.
        static readonly string[] Beside = { "steam_api64.dll", "steam_api.dll", "EOSSDK-Win64-Shipping.dll", "Galaxy64.dll", "UnityPlayer.dll" }, Top = { "game_info.xml", ".build.info", "MicrosoftGame.config" };
        // Launchers, and the Unreal engine with its tools: they carry the files of games, but are none. A launcher that counts as a game would seem to run one all day.
        static readonly string[] Not = { "\\battle.net\\", "\\gog galaxy\\", "\\ea desktop\\", "\\ubisoft game launcher\\", "\\riot client\\", "\\rockstar games\\launcher\\", "\\social club\\", "\\epic games\\launcher\\", "\\epic online services\\", "\\wargaming.net\\gamecenter\\", "\\engine\\binaries\\" };
        static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        static readonly Dictionary<string, bool> marked = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        static HashSet<string> listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static DateTime read;

        public static bool Is(string path)
        {
            if (path.Length < 4 || path[1] != ':' || path.StartsWith(Windows, StringComparison.OrdinalIgnoreCase)) return false; // nor on another computer: asking takes too long
            if (Not.Any(n => path.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            if ((DateTime.UtcNow - read).Duration().TotalMinutes > 1) { read = DateTime.UtcNow; listed = List(); }
            if (listed.Contains(path)) return true;
            bool yes;
            if (!marked.TryGetValue(path, out yes)) marked[path] = yes = Marked(path);
            return yes;
        }

        internal static void Forget() { read = default(DateTime); marked.Clear(); }

        static HashSet<string> List()
        {
            HashSet<string> all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Keys))
                    foreach (string n in k == null ? new string[0] : k.GetSubKeyNames())
                        using (Microsoft.Win32.RegistryKey g = k.OpenSubKey(n))
                        {
                            string f = g == null ? null : g.GetValue("MatchedExeFullPath") as string;
                            if (!string.IsNullOrEmpty(f)) all.Add(f);
                        }
            }
            catch (Exception ex) { if (!(ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)) throw; }
            return all;
        }

        static bool Marked(string path)
        {
            if (path.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase)) return true; // how the Unreal engine names a finished game
            try
            {
                string d = System.IO.Path.GetDirectoryName(path);
                if (Beside.Any(f => System.IO.File.Exists(System.IO.Path.Combine(d, f)))) return true;
                for (int up = 0; up < 4 && d != null && d.Length > 3; up++, d = System.IO.Path.GetDirectoryName(d))
                    if (Top.Any(f => System.IO.File.Exists(System.IO.Path.Combine(d, f)))) return true;
            }
            catch (ArgumentException) { } // a path that makes no sense
            return false;
        }
    }

    /// <summary>One picture of the situation, compared with the previous one.</summary>
    public sealed class Scanner
    {
        readonly int session = Process.GetCurrentProcess().SessionId, me = Process.GetCurrentProcess().Id;
        Dictionary<string, long[]> before = new Dictionary<string, long[]>();
        readonly Dictionary<string, double[]> rate = new Dictionary<string, double[]>();
        DateTime last;
        long netBefore;
        double net;
        public bool Fullscreen, Gaming; // Gaming: full screen that may be a game

        public List<AppGroup> Scan(Memory memory, DateTime now)
        {
            List<AppGroup> groups = Rules.Group(Native.Processes(session), session, me);
            HashSet<int> win = Native.WithWindow(), snd = Native.WithAudio();
            int front = Native.Foreground(out Fullscreen);
            Gaming = Fullscreen && !groups.Any(g => g.Procs.Any(p => p.Pid == front && Rules.IsViewer(p.Name)));
            double dt = last == default(DateTime) ? 0 : (now - last).TotalSeconds;
            last = now;
            long total = Native.Network();
            if (dt > 0) net += (Math.Max(0, total - netBefore) / dt - net) * (1 - Math.Exp(-dt / 40));
            netBefore = total;
            Dictionary<string, long[]> next = new Dictionary<string, long[]>();
            bool agree = net < 100 * 1024 || rate.Values.Sum(r => r[2]) > net * 0.2;
            foreach (AppGroup g in groups)
            {
                double io = 0, cpu = 0, own = 0;
                bool known = true;
                foreach (Proc p in g.Procs)
                {
                    string id = p.Pid + ":" + p.Created;
                    long[] b;
                    next[id] = new[] { p.Io, p.Cpu, p.Net };
                    if (p.Net < 0) known = false;
                    if (dt > 0 && before.TryGetValue(id, out b)) { io += p.Io - b[0]; cpu += p.Cpu - b[1]; if (p.Net >= 0 && b[2] >= 0) own += p.Net - b[2]; }
                    if (win.Contains(p.Pid)) g.HasWindow = true;
                    if (snd == null || snd.Contains(p.Pid)) g.Audio = true;
                    if (p.Pid == front) g.Front = true;
                    bool visit;
                    if (Native.Visited.TryRemove(p.Pid, out visit)) g.WasFront = true;
                }
                double[] r;
                if (!rate.TryGetValue(g.Key, out r)) rate[g.Key] = r = new double[3];
                if (dt > 0)
                {
                    double a = 1 - Math.Exp(-dt / 40); // average over about a minute
                    r[0] += (io / dt - r[0]) * a;
                    r[2] += (own / dt - r[2]) * a;
                    r[1] += (cpu / 1e7 / dt / Environment.ProcessorCount - r[1]) * a;
                }
                // Many programs send messages to themselves all day. It only counts when it also passes through the network.
                g.NetPerSec = known && agree ? r[2] : Math.Min(r[0], net);
                g.CpuShare = r[1];
            }
            memory.Note(groups, now);
            before = next;
            return groups;
        }
    }
}
