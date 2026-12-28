// The guard: looks, decides, does one thing at a time, and measures what it gained.
// Reading and acting come from outside, so it can be tested without real programs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace RamMing
{
    public enum Kind { Compressed, Closed, Problem, Info }

    public sealed class Happening
    {
        public Kind Kind;
        public string Title, Detail = "";
        public DateTime At = DateTime.Now;
        public bool ByItself;
        public string[] Keys = new string[0]; // which programs
    }

    public sealed class Row
    {
        public string Key, Name, Note, Status, Path, Why; // Why: the reason it cannot be closed now
        public Mode Mode;
        public bool CanClose, CanCompress, Compressed, AtOnce, Stays; // AtOnce: closing ends it without asking it. Stays: it is never closed
        public long Ram, Reserved;
        public double Heat; // 1 in use, 0.5 halfway, 0 cold
    }

    public sealed class Snapshot
    {
        public RamState Ram;
        public long Store; // what Windows keeps compressed
        public List<Row> Rows;
        public Plan Plan;
        public string Next;
        public bool Fullscreen;
    }

    public sealed class Guard
    {
        public volatile Settings S;
        public Func<Memory, DateTime, List<AppGroup>> Scan;
        public Func<bool> Fullscreen, Gaming;
        public Func<RamState> Ram;
        public Func<long> Store = () => 0;
        public Func<AppGroup, bool, CloseResult> Close;
        public Func<AppGroup, bool> Compress;
        public Action Settle = delegate { };
        public Action<string> Busy = delegate { };
        public Action<Happening> Say = delegate { };
        public bool Dry, Watch; // Watch: also notice quick visits to a window

        public readonly Memory Memory = new Memory();
        DateTime nextAuto;

        Plan PlanFor(RamState r) { return Plan.For(S.Pace, (double)r.Available / r.Total); }

        public Snapshot Tick(DateTime now)
        {
            List<AppGroup> groups = Scan(Memory, now);
            RamState ram = Ram();
            if (S.Auto && now >= nextAuto)
            {
                // Compress first, because it loses nothing. Close only when there is nothing left to compress.
                Plan plan = PlanFor(ram);
                AppGroup cold = groups.Where(g => Judge.CanCompress(g, S, Memory, now, plan.CompressAfter)).OrderByDescending(g => g.Ram).FirstOrDefault();
                AppGroup spare = cold != null ? null : groups.Where(g => Judge.CanClose(g, S, Memory, now, Gaming(), plan.CloseAfter)).OrderByDescending(g => g.Gain).FirstOrDefault();
                if (cold != null) DoCompress(new List<AppGroup> { cold }, true, now);
                if (spare != null) { DoClose(spare, false, true, now); nextAuto = now.AddSeconds(15); } // let RAM settle before deciding again
                if (cold != null || spare != null) { groups = Scan(Memory, now); ram = Ram(); }
            }
            return Picture(groups, ram, now);
        }

        Snapshot Picture(List<AppGroup> groups, RamState ram, DateTime now)
        {
            Settings s = S;
            Plan plan = PlanFor(ram);
            bool gaming = Gaming();
            Snapshot shot = new Snapshot { Ram = ram, Store = Store(), Plan = plan, Fullscreen = Fullscreen(), Rows = new List<Row>() };
            foreach (AppGroup g in groups.Where(g => g.Id.Lock == null && g.Reserved >= Judge.WorthShowing).OrderByDescending(g => g.Reserved))
            {
                bool awake = g.Front || Judge.Working(g) != null;
                double cool = double.IsInfinity(plan.CompressAfter) ? 15 : Math.Max(2, plan.CompressAfter);
                shot.Rows.Add(new Row
                {
                    Key = g.Key, Name = g.Name, Note = g.Id.Note, Path = g.MainPath, Mode = s.ModeOf(g.Id), Ram = g.Ram, Reserved = g.Reserved,
                    Status = Judge.Status(g, s, Memory, now, gaming, plan),
                    Why = Judge.NoClose(g, gaming),
                    CanClose = Judge.NoClose(g, gaming) == null,
                    AtOnce = g.Id.KillSafe, Stays = g.Id.Keep != null,
                    CanCompress = Judge.CanCompress(g, s, Memory, now, 0),
                    Compressed = !awake && Memory.Was(g, now) > 0,
                    Heat = awake ? 1 : Memory.Was(g, now) > 0 ? 0 : Math.Max(0, 1 - (now - g.IdleSince).TotalMinutes / cool)
                });
            }
            shot.Next = Next(groups, s, plan, gaming, now);
            return shot;
        }

        /// <summary>The next thing that will happen by itself, in one sentence.</summary>
        string Next(List<AppGroup> groups, Settings s, Plan plan, bool gaming, DateTime now)
        {
            if (!s.Auto) return L.T("Automatic is off. I act only when you press the button.|Το αυτόματο είναι κλειστό. Κάνω κάτι μόνο όταν πατάς το κουμπί.");
            double best = double.PositiveInfinity;
            string text = L.T(plan.Level == 0 ? "Plenty of room. Just watching.|Άφθονος χώρος. Απλώς παρακολουθώ." : "Nothing is idle long enough yet.|Καμία εφαρμογή δεν είναι ακόμα αρκετή ώρα αδρανής.");
            foreach (AppGroup g in groups)
            {
                bool close;
                double soon = Judge.Soon(g, s, Memory, now, gaming, plan, out close);
                if (soon >= best) continue;
                best = soon;
                text = L.F(close ? "Next: close {0} {1}.|{1} κλείνω: {0}" : "Next: compress {0} {1}.|{1} συμπιέζω: {0}", g.Name, best <= 0 ? L.T("now|Τώρα") : L.F("in {0}|Σε {0}", Fmt.Minutes(Math.Ceiling(best))));
            }
            return text;
        }

        /// <summary>The big button: compress everything not in use, then close what may be closed.</summary>
        public void MakeRoom(DateTime now)
        {
            List<AppGroup> groups = Scan(Memory, now);
            List<AppGroup> spare = groups.Where(g => Judge.CanClose(g, S, Memory, now, Gaming(), 1)).ToList();
            List<AppGroup> cold = groups.Where(g => !spare.Contains(g) && Judge.CanCompress(g, S, Memory, now, 0)).OrderByDescending(g => g.Ram).ToList();
            if (cold.Count + spare.Count == 0) { Say(new Happening { Kind = Kind.Info, Title = L.T("Nothing to do right now|Δεν έχω κάτι να κάνω τώρα"), Detail = L.T("Everything is in use or already compressed|Όλες είναι σε χρήση ή ήδη συμπιεσμένες") }); return; }
            if (cold.Count > 0) DoCompress(cold, false, now);
            foreach (AppGroup g in spare) DoClose(g, false, false, now);
        }

        AppGroup Find(string key, DateTime now) { return Scan(Memory, now).FirstOrDefault(x => x.Key == key); }

        public void CompressNow(string key, DateTime now)
        {
            AppGroup g = Find(key, now);
            if (g != null && g.Id.Lock == null) DoCompress(new List<AppGroup> { g }, false, now);
        }

        /// <summary>Looks again first, because you may have opened it in the meantime.</summary>
        public CloseResult CloseNow(string key, bool force, DateTime now)
        {
            AppGroup g = Find(key, now);
            if (g == null) return CloseResult.Closed;
            string why = Judge.NoClose(g, Gaming());
            if (why != null) { Say(new Happening { Kind = Kind.Info, Title = L.F("Left {0} open|Έμεινε ανοιχτή: {0}", g.Name), Detail = why }); return CloseResult.Failed; }
            return DoClose(g, force, false, now);
        }

        static string FreeNow(long before, long after) { return L.F("Free RAM {0} to {1}|Ελεύθερη RAM: από {0} σε {1}", Fmt.Mb(before), Fmt.Mb(after)); }

        void DoCompress(List<AppGroup> all, bool byItself, DateTime now)
        {
            string names = all.Count == 1 ? all[0].Name : L.F("{0} idle apps|{0} αδρανείς εφαρμογές", all.Count), list = all.Count == 1 ? "" : string.Join(", ", all.Select(g => g.Name)) + ". ";
            Dictionary<string, long> ram = all.ToDictionary(g => g.Key, g => g.Ram);
            if (Dry)
            {
                foreach (AppGroup g in all) Memory.Compressed(g, g.Ram, now);
                Say(new Happening { Kind = Kind.Info, Title = L.F("Test: would compress {0}|Δοκιμή, θα συμπίεζα: {0}", names), Detail = list, ByItself = byItself });
                return;
            }
            long before = Ram().Available;
            bool any = false;
            Busy(L.F("Compressing {0}…|Συμπιέζω: {0}…", names));
            try { foreach (AppGroup g in all) any |= Compress(g); Settle(); }
            finally { Busy(null); }
            long after = Ram().Available;
            foreach (AppGroup g in all) Memory.Compressed(g, ram[g.Key], now); // noted even on failure, so it is not retried all the time
            Say(any ? new Happening { Kind = Kind.Compressed, Title = L.F("Compressed {0}|Συμπίεσα: {0}", names), Detail = list + FreeNow(before, after), ByItself = byItself, Keys = ram.Keys.ToArray() }
                    : new Happening { Kind = Kind.Problem, Title = L.F("Could not compress {0}|Δεν μπόρεσα να συμπιέσω: {0}", names), Detail = L.T("Windows did not allow it|Τα Windows δεν το επέτρεψαν"), ByItself = byItself });
        }

        CloseResult DoClose(AppGroup g, bool force, bool byItself, DateTime now)
        {
            if (Dry)
            {
                Memory.Failed(g.Key, now);
                Say(new Happening { Kind = Kind.Info, Title = L.F("Test: would close {0}|Δοκιμή, θα έκλεινα: {0}", g.Name), ByItself = byItself });
                return CloseResult.Failed;
            }
            long before = Ram().Available;
            CloseResult r;
            Busy(L.F("Closing {0}…|Κλείνω: {0}…", g.Name));
            try { r = Close(g, force); if (r == CloseResult.Closed) Settle(); }
            finally { Busy(null); }
            if (r == CloseResult.Closed)
            {
                if (byItself) Memory.Closed(g.Key, now);
                Say(new Happening { Kind = Kind.Closed, Title = L.F("Closed {0}|Έκλεισα: {0}", g.Name), Detail = FreeNow(before, Ram().Available), ByItself = byItself, Keys = new[] { g.Key } });
                return r;
            }
            Memory.Failed(g.Key, now);
            Say(new Happening
            {
                Kind = Kind.Problem, Title = L.F("Left {0} open|Έμεινε ανοιχτή: {0}", g.Name), ByItself = byItself,
                Detail = L.T(r == CloseResult.Refused ? "It refused to close, maybe something is unsaved|Αρνήθηκε να κλείσει, ίσως κάτι δεν έχει αποθηκευτεί" : r == CloseResult.NoAnswer ? "It did not answer|Δεν απάντησε" : "It did not close normally|Δεν έκλεισε κανονικά")
            });
            return r;
        }
    }
}
