// Closing, the way Windows does it at shutdown: ask, wait, and end only what agreed but stayed open.
// Compressing, by telling Windows that nobody needs a program's memory right now.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace RamMing
{
    public enum CloseResult { Closed, Refused, NoAnswer, StillOpen, Failed }

    /// <summary>
    /// Windows then compresses that memory or moves it to disk, and brings it back when the program is used. Nothing is lost.
    /// </summary>
    public static class Squeezer
    {
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);

        public static bool Squeeze(AppGroup g)
        {
            if (g.Id.Lock != null) return false;
            bool any = false;
            foreach (Proc p in g.Procs)
            {
                IntPtr h = Native.OpenProcess(0x1100, false, p.Pid); // QUERY_LIMITED_INFORMATION + SET_QUOTA
                if (h == IntPtr.Zero) continue;
                try { if (Closer.Same(h, p) && EmptyWorkingSet(h)) any = true; }
                finally { Native.CloseHandle(h); }
            }
            return any;
        }
    }

    public static class Closer
    {
        const uint QueryEnd = 0x11, End = 0x16;
        static readonly IntPtr CloseApp = new IntPtr(1);
        const int AskMs = 5000, LeaveMs = 8000, StopMs = 25000;

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr res);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long c, out long e, out long k, out long u);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);

        /// <summary>Still the same program? Windows reuses process numbers.</summary>
        static bool Alive(Proc p)
        {
            IntPtr h = Native.OpenProcess(0x101000, false, p.Pid);
            if (h == IntPtr.Zero) return false;
            try { return Same(h, p) && WaitForSingleObject(h, 0) != 0; }
            finally { Native.CloseHandle(h); }
        }

        internal static bool Same(IntPtr h, Proc p)
        {
            long c, e, k, u;
            return GetProcessTimes(h, out c, out e, out k, out u) && c == p.Created;
        }

        public static int Remaining(AppGroup g) { return g.Procs.Count(Alive); }

        public static CloseResult Close(AppGroup g, bool force)
        {
            if (g.Id.Lock != null || g.Id.Keep != null) return CloseResult.Failed; // second safety: locked programs and parts of Windows never close
            List<Proc> alive = g.Procs.Where(Alive).OrderByDescending(p => p.Reserved).ToList();
            if (alive.Count == 0) return CloseResult.Closed;
            Proc main = alive[0];

            if (force || g.Id.KillSafe)
            {
                Kill(alive);
                Wait(g, 3000);
            }
            else if (g.Id.StopExe != null && !Native.Elevated)
            {
                // The program has its own command for closing.
                try { using (Process.Start(new ProcessStartInfo(g.Id.StopExe, g.Id.StopArgs) { UseShellExecute = false })) { } }
                catch (Exception) { return CloseResult.Failed; }
                Wait(g, StopMs);
            }
            else
            {
                HashSet<int> agreed;
                CloseResult answer = Ask(alive, out agreed);
                if (answer != CloseResult.Closed) return answer;
                Wait(g, LeaveMs);
                // They agreed and were told it is over. End what is left, as Windows does.
                List<Proc> rest = Family(alive, agreed).Where(Alive).ToList();
                if (rest.Count > 0) { Kill(rest); Wait(g, 2000); }
            }
            // A few helpers may stay. What counts is that the main part is gone.
            int left = Remaining(g);
            return left == 0 || (!Alive(main) && left <= alive.Count / 2) ? CloseResult.Closed : CloseResult.StillOpen;
        }

        static void Wait(AppGroup g, int ms)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms && Remaining(g) > 0) Thread.Sleep(200);
        }

        /// <summary>Closed means every window agreed to close.</summary>
        static CloseResult Ask(List<Proc> alive, out HashSet<int> agreed)
        {
            HashSet<int> pids = new HashSet<int>(alive.Select(p => p.Pid)), yes = new HashSet<int>();
            agreed = yes;
            List<KeyValuePair<IntPtr, int>> windows = new List<KeyValuePair<IntPtr, int>>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                int pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pids.Contains(pid)) windows.Add(new KeyValuePair<IntPtr, int>(h, pid));
                return true;
            }, IntPtr.Zero);

            List<IntPtr> asked = new List<IntPtr>();
            CloseResult bad = CloseResult.Closed;
            foreach (KeyValuePair<IntPtr, int> w in windows)
            {
                IntPtr res;
                if (SendMessageTimeoutW(w.Key, QueryEnd, IntPtr.Zero, CloseApp, 2, AskMs, out res) == IntPtr.Zero)
                {
                    if (Marshal.GetLastWin32Error() == 1400) continue; // the window closed in the meantime
                    bad = CloseResult.NoAnswer;
                    break;
                }
                asked.Add(w.Key);
                if (res == IntPtr.Zero) { bad = CloseResult.Refused; break; }
                yes.Add(w.Value);
            }
            if (asked.Count == 0 && bad == CloseResult.Closed) return CloseResult.StillOpen; // there was nobody to ask
            // If even one refuses, all are told that they are not closing after all.
            IntPtr go = bad == CloseResult.Closed ? new IntPtr(1) : IntPtr.Zero;
            foreach (IntPtr h in asked)
            {
                IntPtr res;
                SendMessageTimeoutW(h, End, go, CloseApp, 2, bad == CloseResult.Closed ? AskMs : 300u, out res);
            }
            return bad;
        }

        /// <summary>Those that agreed, with the helpers they started.</summary>
        static List<Proc> Family(List<Proc> alive, HashSet<int> agreed)
        {
            Dictionary<int, Proc> by = alive.ToDictionary(p => p.Pid);
            return alive.Where(delegate(Proc p)
            {
                for (int hop = 0; hop < 16; hop++)
                {
                    if (agreed.Contains(p.Pid)) return true;
                    Proc up;
                    if (!by.TryGetValue(p.Parent, out up) || up.Created > p.Created) return false;
                    p = up;
                }
                return false;
            }).ToList();
        }

        static void Kill(IEnumerable<Proc> list)
        {
            foreach (Proc p in list)
            {
                IntPtr h = Native.OpenProcess(0x1001, false, p.Pid);
                if (h == IntPtr.Zero) continue;
                try { if (Same(h, p)) TerminateProcess(h, 0); }
                finally { Native.CloseHandle(h); }
            }
        }
    }
}
