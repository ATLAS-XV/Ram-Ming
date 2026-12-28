// The part that always runs: the guard's thread and the icon next to the clock. The window is opened only when asked for.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using Microsoft.Win32;

[assembly: AssemblyTitle("Ram-Ming")]
[assembly: AssemblyDescription("Makes room in RAM by compressing apps you are not using")]

namespace RamMing
{
    sealed class App : ApplicationContext, IEngine
    {
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Ram-Ming";

        readonly string file, label;
        readonly Guard guard;
        readonly Control ui = new Control(); // only for getting back to the window thread
        readonly ConcurrentQueue<Action> jobs = new ConcurrentQueue<Action>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolStripMenuItem reveal = new ToolStripMenuItem(), hit = new ToolStripMenuItem(), pause = new ToolStripMenuItem(), quit = new ToolStripMenuItem();
        Shell shell;
        volatile bool stop, open;
        bool told, testBoot, watching;

        public Settings S { get { return guard.S; } }
        public Snapshot Last { get; private set; }
        public string Busy { get; private set; }
        public IList<Sample> History { get; internal set; }
        public IList<Happening> Log { get; private set; }
        public bool Test { get; private set; }
        public string Label { get { return L.T(label); } }
        public Updater Updates { get; private set; }
        internal Func<IList<Starter>> Starts;
        readonly Starters starters = new Starters { NoSwitch = Pack.On ? "Has its switch in Windows Settings|Έχει τον διακόπτη της στις Ρυθμίσεις των Windows" : null }; // what a Windows package writes there, Windows does not see
        readonly System.Windows.Forms.Timer daily = new System.Windows.Forms.Timer { Interval = 2 * 60 * 1000 }; // soon after the start, then once a day

        public App(string file, bool test, string label, Guard g, Updater updates, bool hidden)
        {
            this.file = file;
            Test = test;
            this.label = label;
            Updates = updates;
            Updates.Ui = Ui;
            Updates.Changed = delegate { if (shell != null) shell.ShowUpdate(); };
            Updates.Found = delegate { if (S.Notify && (Last == null || !Last.Fullscreen)) tray.ShowBalloonTip(5000, L.T("A new version of Ram-Ming is ready|Υπάρχει νέα έκδοση του Ram-Ming"), L.T("Open Ram-Ming, Settings, to install it.|Για εγκατάσταση, άνοιξε το Ram-Ming και πήγαινε στις Ρυθμίσεις."), ToolTipIcon.None); };
            daily.Tick += delegate { if (!S.Welcomed) return; daily.Interval = 24 * 60 * 60 * 1000; Updates.Check(true); };
            if (Pack.On) { daily.Start(); Pack.ComeBackAfterUpdate(); }
            guard = g;
            Starts = starters.Read;
            History = new List<Sample>();
            Log = new List<Happening>();
            guard.S = Settings.Load(file);
            guard.Busy = t => Ui(delegate { Busy = t; if (shell != null) shell.Refresh(); });
            guard.Say = h => Ui(delegate { Note(h); });
            IntPtr make = ui.Handle;
            Watch();

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.AddRange(new ToolStripItem[] { reveal, hit, pause, new ToolStripSeparator(), quit });
            Words();
            reveal.Click += delegate { Reveal(); };
            hit.Click += delegate { MakeRoom(); };
            quit.Click += delegate { Quit(); };
            menu.Opening += delegate { pause.Checked = S.Auto; };
            pause.Click += delegate { if (!S.Welcomed) { Reveal(); return; } Change(s => s.Auto = !s.Auto); if (shell != null) { shell.Load(); shell.Refresh(); } };
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) tray.Icon = new Icon(s, SystemInformation.SmallIconSize);
            tray.Text = "Ram-Ming";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Reveal(); };
            tray.BalloonTipClicked += delegate { Reveal(); };
            tray.Visible = true;

            new Thread(Work) { IsBackground = true, Name = "guard" }.Start();
            if (!hidden || !S.Welcomed) Reveal(); else Slim();
        }

        void Words() { reveal.Text = L.T("Open Ram-Ming|Άνοιγμα Ram-Ming"); hit.Text = L.T("Ram it now|RAM IT τώρα"); pause.Text = L.T("Automatic|Αυτόματο"); quit.Text = L.T("Quit|Έξοδος"); }

        /// <summary>Notices quick visits to a window, but only once the terms are accepted.</summary>
        void Watch()
        {
            if (!guard.Watch || watching || !S.Welcomed) return;
            watching = true;
            Native.WatchFront();
        }

        // ---- the guard's own thread
        void Work()
        {
            while (!stop)
            {
                try
                {
                    Action job;
                    while (jobs.TryDequeue(out job)) job();
                    if (S.Welcomed) // before the terms are accepted it does not even look
                    {
                        Snapshot s = guard.Tick(DateTime.UtcNow);
                        Ui(delegate { Seen(s); });
                    }
                }
                catch (Exception ex) { string m = ex.Message; Ui(delegate { Note(new Happening { Kind = Kind.Problem, Title = L.T("Something went wrong|Κάτι πήγε στραβά"), Detail = m }); }); }
                wake.WaitOne(open ? 3000 : 10000);
            }
        }

        void Ui(Action a) { try { ui.BeginInvoke(a); } catch (InvalidOperationException) { } }
        void Post(Action a) { jobs.Enqueue(a); wake.Set(); }

        void Seen(Snapshot s)
        {
            Last = s;
            DateTime now = DateTime.Now;
            if (History.Count == 0 || (now - History[History.Count - 1].At).TotalSeconds >= 9) History.Add(new Sample { At = now, Free = s.Ram.Available });
            while (History.Count > 0 && (now - History[0].At).TotalMinutes > 60) History.RemoveAt(0);
            tray.Text = L.F("Ram-Ming: {0} free of {1}|Ram-Ming: {0} ελεύθερα από {1}", Fmt.Size(s.Ram.Available), Fmt.Size(s.Ram.Total));
            if (shell != null) shell.Refresh();
        }

        void Note(Happening h)
        {
            Log.Insert(0, h);
            while (Log.Count > 100) Log.RemoveAt(Log.Count - 1);
            if (shell != null) { shell.Happened(h); shell.Refresh(); }
            else if (h.ByItself && h.Kind == Kind.Closed && S.Notify && (Last == null || !Last.Fullscreen)) tray.ShowBalloonTip(4000, h.Title, h.Detail, ToolTipIcon.None);
        }

        // ---- what the window asks for
        public void Change(Action<Settings> edit)
        {
            Settings s = guard.S.Copy();
            edit(s);
            guard.S = s;
            Watch();
            try { s.Save(file); }
            catch (Exception ex) { Note(new Happening { Kind = Kind.Problem, Title = L.T("Settings were not saved|Οι ρυθμίσεις δεν αποθηκεύτηκαν"), Detail = ex.Message }); }
            wake.Set();
        }

        public void MakeRoom() { if (!S.Welcomed) { Reveal(); return; } Post(delegate { guard.MakeRoom(DateTime.UtcNow); }); }
        public void Compress(string key) { Post(delegate { guard.CompressNow(key, DateTime.UtcNow); }); }
        public void Close(string key, bool force, Action<CloseResult> then) { Post(delegate { CloseResult r = guard.CloseNow(key, force, DateTime.UtcNow); Ui(delegate { if (shell != null) then(r); }); }); }

        public IList<Starter> Starting()
        {
            try { return Starts(); }
            catch (Exception ex) { Note(new Happening { Kind = Kind.Problem, Title = L.T("Could not read what opens with Windows|Δεν μπόρεσα να διαβάσω τι ανοίγει με τα Windows"), Detail = ex.Message }); return new Starter[0]; }
        }

        public void Switch(Starter s, bool on)
        {
            if (Test) { s.On = on; return; } // nothing real is touched
            try
            {
                starters.Switch(s, on);
                Note(new Happening { Kind = Kind.Info, Title = L.F(on ? "{0} opens with Windows again|Ανοίγει ξανά με τα Windows: {0}" : "{0} no longer opens with Windows|Δεν ανοίγει πια με τα Windows: {0}", s.Name), Detail = L.T("From your next sign-in. You can change it back in Startup|Από την επόμενη σύνδεσή σου. Το αλλάζεις πάλι στην Εκκίνηση") });
            }
            catch (Exception ex) { Note(new Happening { Kind = Kind.Problem, Title = L.T("Could not change what opens with Windows|Δεν μπόρεσα να αλλάξω τι ανοίγει με τα Windows"), Detail = ex.Message }); }
        }

        static string Command { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }
        public bool Boot
        {
            get
            {
                if (Test) return testBoot;
                if (Pack.On) { try { return Pack.Boot; } catch (InvalidOperationException) { return false; } }
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && (k.GetValue(RunName) as string) == Command;
            }
            set
            {
                if (Test) { testBoot = value; return; }
                try
                {
                    if (Pack.On)
                    {
                        if (!Pack.SetBoot(value)) Note(new Happening { Kind = Kind.Problem, Title = L.T("Windows keeps this switched off|Τα Windows το κρατούν κλειστό"), Detail = L.T("Turn Ram-Ming on in Windows Settings, Apps, Startup|Άνοιξε το Ram-Ming στις Ρυθμίσεις των Windows, Εφαρμογές, Εκκίνηση") });
                        return;
                    }
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue(RunName, Command); else k.DeleteValue(RunName, false);
                    }
                }
                catch (Exception ex) { Note(new Happening { Kind = Kind.Problem, Title = L.T("Could not change what starts with Windows|Δεν μπόρεσα να αλλάξω την έναρξη με τα Windows"), Detail = ex.Message }); }
            }
        }

        // ---- opening, hiding, leaving
        public void Reveal()
        {
            if (shell == null) Build(null);
            if (shell.W.WindowState == System.Windows.WindowState.Minimized) shell.W.WindowState = System.Windows.WindowState.Normal;
            shell.W.Activate();
        }

        void Build(Shell old)
        {
            Shell mine = shell = new Shell(this);
            ElementHost.EnableModelessKeyboardInterop(mine.W);
            mine.W.Closed += delegate { if (shell != mine) return; shell = null; open = false; if (S.Welcomed) Hidden(); else Quit(); }; // nothing runs without a yes to the terms
            if (old != null) mine.Follow(old);
            mine.W.Show();
            open = true;
            wake.Set();
        }

        /// <summary>Another language: en or el. The window is built again, in the same place.</summary>
        public void Speak(string lang)
        {
            bool was = L.Greek;
            Change(s => s.Lang = lang);
            L.Choose(lang);
            if (L.Greek == was) return;
            Words();
            Ui(delegate
            {
                Shell old = shell;
                if (old == null) return;
                Build(old);
                old.W.Close();
            });
        }

        void Hidden()
        {
            if (stop) return;
            if (!told) tray.ShowBalloonTip(5000, L.T("Still on watch, next to the clock|Συνεχίζω να προσέχω, δίπλα στο ρολόι"), L.T("To stop it completely: right-click the icon and choose Quit.|Για να σταματήσει τελείως: δεξί κλικ στο εικονίδιο και Έξοδος."), ToolTipIcon.None);
            told = true;
            Slim();
        }

        /// <summary>Practise what we preach: give back what starting up or the window used.</summary>
        void Slim()
        {
            System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += delegate
            {
                t.Stop();
                if (shell != null) return;
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                EmptyWorkingSet(new IntPtr(-1));
            };
            t.Start();
        }

        public void Quit()
        {
            if (stop) return;
            stop = true;
            wake.Set();
            tray.Visible = false;
            if (shell != null) shell.W.Close();
            ExitThread();
        }
    }

    static class Program
    {
        /// <summary>--settings file: another settings file. --dry: decide but touch nothing. --demo: made-up programs, for tests and store pictures. --en, --el: the language, this time only.</summary>
        [STAThread]
        static void Main(string[] args)
        {
            SetDefaultDllDirectories(0x800); // before anything else loads: libraries by name come only from Windows' own folder
            uint strict = 1 | 2 | 4; // and no code from another computer, from a file a browser wrote in its sandbox, or before Windows' own
            SetProcessMitigationPolicy(10, ref strict, 4);
            Start(args);
        }

        /// <summary>How the installer asks a running Ram-Ming to stop. Null when another program uses the name: then Quit in the menu is the way.</summary>
        static EventWaitHandle Leave(string name)
        {
            bool made;
            try { return new EventWaitHandle(false, EventResetMode.AutoReset, name, out made); }
            catch (Exception ex) { if (ex is UnauthorizedAccessException || ex is WaitHandleCannotBeOpenedException || ex is IOException) return null; throw; }
        }

        /// <summary>The address of the project, from home.txt.</summary>
        static string Home()
        {
            using (StreamReader r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("home.txt"))) { string s = r.ReadToEnd().Trim(); return s == "" ? null : s; }
        }

        [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint where);
        [DllImport("kernel32.dll")] static extern bool SetProcessMitigationPolicy(int policy, ref uint flags, int size);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Start(string[] args)
        {
            args = Launch.Flags(args, Pack.On);
            int i = Array.IndexOf(args, "--settings");
            bool demo = args.Contains("--demo"), test = demo || args.Contains("--dry") || i >= 0;
            string file = i >= 0 && i + 1 < args.Length ? args[i + 1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ram-Ming", "settings.txt");
            L.Choose(args.Contains("--en") ? "en" : args.Contains("--el") ? "el" : Settings.Load(file).Lang);
            if (Launch.TooPowerful(Native.ElevationType()))
            {
                if (!args.Contains("--tray")) MessageBox.Show(L.T("Ram-Ming does not run as administrator, because it does not need those rights.\n\nPlease start it normally.|Το Ram-Ming δεν τρέχει ως διαχειριστής, γιατί δεν χρειάζεται αυτά τα δικαιώματα.\n\nΆνοιξέ το κανονικά."), "Ram-Ming");
                return;
            }
            bool first;
            EventWaitHandle only;
            try { only = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Ram-Ming" + (test ? "-test" : ""), out first); }
            catch (Exception ex)
            {
                if (!(ex is UnauthorizedAccessException || ex is WaitHandleCannotBeOpenedException || ex is IOException)) throw;
                if (!args.Contains("--tray")) MessageBox.Show(L.T("Ram-Ming is already running as administrator, or another program uses its name.|Το Ram-Ming τρέχει ήδη ως διαχειριστής, ή κάποιο άλλο πρόγραμμα χρησιμοποιεί το όνομά του."), "Ram-Ming");
                return;
            }
            using (EventWaitHandle show = only)
            using (EventWaitHandle leave = Leave("Local\\Ram-Ming" + (test ? "-test" : "") + "-quit"))
            {
                bool hidden = args.Contains("--tray") || (Pack.On && Pack.StartedByWindows());
                if (!first) { if (!hidden) show.Set(); return; } // already running: just show it
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Guard g;
                if (demo) g = Demo.Guard();
                else
                {
                    Scanner sc = new Scanner();
                    g = new Guard { Dry = args.Contains("--dry"), Watch = true, Scan = sc.Scan, Fullscreen = () => sc.Fullscreen, Gaming = () => sc.Gaming, Ram = Native.Ram, Store = () => Native.CompressedStore, Close = Closer.Close, Compress = Squeezer.Squeeze, Settle = () => Thread.Sleep(1500) };
                }
                App app = new App(file, test, g.Dry ? "test: nothing real is touched|δοκιμή: δεν αγγίζεται τίποτα αληθινό" : test && !demo ? "test settings|δοκιμαστικές ρυθμίσεις" : "by ATLAS-XV, beta|από τον ATLAS-XV, beta", g, demo ? new Updater(false) { Home = Home() ?? "https://github.com/ATLAS-XV/Ram-Ming" } : new Updater(Pack.On) { Home = Home(), Look = () => Pack.LookForUpdate(), Install = (h, done) => Pack.InstallUpdate(h, done) }, hidden);
                if (demo) { app.History = Demo.Past(); IList<Starter> made = Demo.Starting(); bool greek = L.Greek; app.Starts = () => { if (greek != L.Greek) { greek = L.Greek; made = Demo.Starting(); } return made; }; }
                Control ui = new Control();
                IntPtr make = ui.Handle;
                RegisteredWaitHandle w = ThreadPool.RegisterWaitForSingleObject(show, delegate { try { ui.BeginInvoke((Action)app.Reveal); } catch (InvalidOperationException) { } }, null, -1, false);
                RegisteredWaitHandle q = leave == null ? null : ThreadPool.RegisterWaitForSingleObject(leave, delegate { try { ui.BeginInvoke((Action)app.Quit); } catch (InvalidOperationException) { } }, null, -1, true);
                Application.Run(app);
                w.Unregister(null);
                if (q != null) q.Unregister(null);
            }
        }
    }
}
