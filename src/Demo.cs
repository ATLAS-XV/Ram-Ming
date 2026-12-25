// Made-up programs on a made-up 8 GB computer, so the window can be tried and photographed without real data.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RamMing
{
    static class Demo
    {
        const long Total = 8L << 30, Own = 2300L << 20;

        static AppGroup App(string key, string name, int ram, string path, bool window, double idleMinutes, bool launcher = false)
        {
            AppGroup g = new AppGroup { Id = new Identity { Key = key, Name = name, Launcher = launcher }, HasWindow = window };
            g.Procs.Add(new Proc { Pid = 1, Path = path, Ram = (long)ram << 20, Reserved = (long)(ram * 1.4) << 20 });
            g.LastFront = DateTime.UtcNow.AddMinutes(-idleMinutes);
            return g;
        }

        /// <summary>An hour in which free RAM slowly runs out.</summary>
        public static List<Sample> Past()
        {
            List<Sample> past = new List<Sample>();
            for (int i = 358; i > 0; i--)
            {
                double left = i / 358.0, mb = 880 + 1150 * Math.Pow(left, 1.4) + 55 * Math.Sin(i / 9.0) * left + 30 * Math.Sin(i / 2.7) * left;
                past.Add(new Sample { At = DateTime.Now.AddSeconds(-10 * i), Free = (long)mb << 20 });
            }
            return past;
        }

        /// <summary>What opens with Windows on the made-up computer.</summary>
        public static List<Starter> Starting()
        {
            return new List<Starter> {
                new Starter { Name = "Game launcher", Key = "launcher", File = "glyph:\uE7FC", Miss = "no game updates until you open it" },
                new Starter { Name = "Team chat", Key = "chat", File = "glyph:\uE8BD", Miss = "no messages or calls until you open it" },
                new Starter { Name = "Cloud sync", Key = "sync", File = "glyph:\uE753", Miss = "your files do not sync until you open it" },
                new Starter { Name = "Music", Key = "music", File = "glyph:\uE8D6", On = false },
                new Starter { Name = "Old printer helper", Gone = true },
                new Starter { Name = "Virus guard", File = "glyph:\uE774", Why = "Security" },
                new Starter { Name = "Sound driver", Why = "Part of Windows" } };
        }

        public static Guard Guard()
        {
            List<AppGroup> apps = new List<AppGroup> {
                App("browser", "Web browser", 1640, "glyph:\uE774", true, 0), App("editor", "Photo editor", 910, "glyph:\uE790", true, 9), App("music", "Music", 340, "glyph:\uE8D6", false, 0),
                App("chat", "Team chat", 620, "glyph:\uE8BD", false, 25), App("launcher", "Game launcher", 480, "glyph:\uE7FC", false, 50, true), App("notes", "Notes", 190, "glyph:\uE70B", true, 14),
                App("sync", "Cloud sync", 160, "glyph:\uE753", false, 12), App("mail", "Mail", 260, "glyph:\uE715", true, 3) };
            Dictionary<string, DateTime> since = apps.ToDictionary(a => a.Key, a => a.LastFront);
            apps[0].Front = true;
            apps[2].Audio = true;
            long store = 420L << 20;
            object gate = new object();
            Func<long> free = () => Total - Own - store - apps.Sum(a => a.Ram);
            return new Guard
            {
                Scan = (m, now) =>
                {
                    lock (gate)
                    {
                        m.Note(apps, now);
                        foreach (AppGroup a in apps) if (!a.Front && !a.Audio) a.IdleSince = a.HiddenSince = since[a.Key];
                        return apps.ToList();
                    }
                },
                Fullscreen = () => false, Gaming = () => false, Store = () => store, Settle = () => Thread.Sleep(500),
                Ram = () => new RamState { Total = Total, Available = free() },
                Compress = a => { Thread.Sleep(300); long gone = a.Ram * 9 / 10; a.Procs[0].Ram -= gone; store += gone / 2; return true; },
                Close = (a, f) => { Thread.Sleep(400); lock (gate) apps.Remove(a); return CloseResult.Closed; }
            };
        }
    }
}
