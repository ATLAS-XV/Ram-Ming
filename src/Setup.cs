// The installer: one window, one button. The same file, copied next to the program as Uninstall.exe, removes it again.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("Ram-Ming Setup")]
[assembly: AssemblyDescription("Installs or removes Ram-Ming")]

namespace RamMing
{
    sealed class SetupWindow
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        [DllImport("shell32.dll")] internal static extern void SHChangeNotify(int what, uint flags, IntPtr a, IntPtr b);

        public readonly Window W;
        readonly Installer to;
        readonly bool remove;
        readonly string self, version, openWith, openHidden;
        const string Remove = "Remove|Αφαίρεση", Again = "Try again|Δοκίμασε ξανά", Shut = "Close|Κλείσιμο", Failed = "That did not work|Κάτι δεν πήγε καλά";
        bool busy;
        Action yes;

        T Get<T>(string name) where T : class
        {
            T x = W.FindName(name) as T;
            if (x == null) throw new InvalidOperationException("Setup.xaml has no " + name);
            return x;
        }

        /// <summary>What an installed copy is started with: nothing, or in a trial what keeps it away from the real one.</summary>
        internal static string Trial(Installer to, string trial) { return trial == null ? "" : "--dry --settings \"" + Path.Combine(to.SettingsFolder, "settings.txt") + "\""; }

        static Stream Part(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        static string Text(string name) { using (StreamReader r = new StreamReader(Part(name))) return r.ReadToEnd(); }

        public SetupWindow(Installer to, bool remove, string self, string trial)
        {
            this.to = to; this.remove = remove; this.self = self;
            openWith = Trial(to, trial);
            openHidden = (openWith + " --tray").Trim();
            version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            string look = Text("Window.xaml");
            const string from = "<Window.Resources>", until = "</Window.Resources>";
            int a = look.IndexOf(from, StringComparison.Ordinal), b = look.IndexOf(until, StringComparison.Ordinal) + until.Length;
            W = (Window)XamlReader.Parse(Text("Setup.xaml").Replace("<!--styles: the same as in Window.xaml, put here at the start-->", look.Substring(a, b - a)));
            using (Stream s = Part("app.ico"))
                W.Icon = Get<Image>("Logo").Source = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).First();
            W.SourceInitialized += delegate { int on = 1; DwmSetWindowAttribute(new WindowInteropHelper(W).Handle, 20, ref on, 4); }; // a dark frame
            W.Closing += (o, e) => e.Cancel = busy;
            Get<Button>("Min").Click += delegate { W.WindowState = WindowState.Minimized; };
            Get<Button>("Shut").Click += delegate { W.Close(); };
            Get<Button>("No").Click += delegate { W.Close(); };
            Get<Button>("Yes").Click += delegate { if (yes != null) yes(); };
            Get<TextBlock>("Sub").Text = L.F("by ATLAS-XV, beta {0}|από τον ATLAS-XV, beta {0}", version);
            Ask();
        }

        /// <summary>One page of the window, in both languages. An empty yes or where is not shown.</summary>
        void Page(string heading, string body, string where, string yesText, Action yes, string noText)
        {
            Get<TextBlock>("Heading").Text = L.T(heading);
            Get<TextBlock>("Body").Text = body;
            Get<TextBlock>("Where").Text = where;
            Get<TextBlock>("Where").Visibility = where == "" ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("YesText").Text = L.T(yesText);
            Get<Button>("Yes").Visibility = yesText == "" ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("NoText").Text = L.T(noText);
            Get<CheckBox>("Forget").Visibility = remove && yesText == Remove ? Visibility.Visible : Visibility.Collapsed;
            this.yes = yes;
        }

        void Ask()
        {
            if (remove)
            {
                Page("Remove Ram-Ming?|Αφαίρεση του Ram-Ming;", L.T("This deletes the program and its entry in the Start menu. If Ram-Ming is running, it stops first.|Σβήνει το πρόγραμμα και τη θέση του στο μενού Έναρξης. Αν το Ram-Ming τρέχει, σταματά πρώτα."), to.Folder, Remove, Go, "Keep it|Να μείνει");
                return;
            }
            string old = to.Installed;
            if (old == null) Page("Install Ram-Ming|Εγκατάσταση Ram-Ming", L.T("It makes room in RAM by compressing apps you are not using.\n\nFree and open source. It is installed for you only and needs no administrator. It asks for your yes before it does anything.|Κάνει χώρο στη RAM συμπιέζοντας τις εφαρμογές που δεν χρησιμοποιείς.\n\nΔωρεάν και ανοιχτού κώδικα. Εγκαθίσταται μόνο για σένα και δεν χρειάζεται διαχειριστή. Σου ζητά το ναι σου πριν κάνει οτιδήποτε."), L.F("Goes to {0}|Θα μπει στο {0}", to.Folder), "Install|Εγκατάσταση", Go, "Cancel|Άκυρο");
            else Page("Update Ram-Ming|Ενημέρωση Ram-Ming", L.F(old == version ? "Version {1} is already here. You can install it again.|Η έκδοση {1} υπάρχει ήδη. Μπορείς να την εγκαταστήσεις ξανά." : "You have version {0}. This is version {1}.|Έχεις την έκδοση {0}. Αυτή είναι η έκδοση {1}.", old, version) + L.T(" Your settings stay as they are.\n\nIf Ram-Ming is running, it stops for a moment and comes back.| Οι ρυθμίσεις σου μένουν όπως είναι.\n\nΑν το Ram-Ming τρέχει, σταματά για λίγο και ξανανοίγει."), to.Folder, old == version ? "Install again|Εγκατάσταση ξανά" : "Update|Ενημέρωση", Go, "Cancel|Άκυρο");
        }

        void Go()
        {
            bool forget = Get<CheckBox>("Forget").IsChecked == true;
            busy = true;
            Get<Button>("Yes").IsEnabled = Get<Button>("No").IsEnabled = Get<Button>("Shut").IsEnabled = Get<CheckBox>("Forget").IsEnabled = false;
            Get<TextBlock>("YesText").Text = L.T(remove ? "Removing…|Αφαιρείται…" : "Installing…|Εγκαθίσταται…");
            bool had = to.Installed != null;
            DateTime began = DateTime.UtcNow;
            new Thread(delegate()
            {
                bool stopped = false, ran = false;
                string wrong = null;
                try
                {
                    ran = to.Running;
                    stopped = to.Quit(8000);
                    if (stopped && remove) to.Uninstall(forget);
                    else if (stopped)
                    {
                        using (Stream app = Part("Ram-Ming.exe")) using (Stream licence = Part("LICENSE")) to.Install(app, licence, self, version, Text("home.txt").Trim());
                        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // Windows remembers icons: without this the old one can stay in the Start menu
                        if (ran) to.Open(openHidden);
                    }
                }
                catch (Exception ex) { wrong = ex.Message; }
                TimeSpan rest = TimeSpan.FromSeconds(1) - (DateTime.UtcNow - began); // it is often done at once: then a double click would press the next button too
                if (rest > TimeSpan.Zero) Thread.Sleep(rest);
                W.Dispatcher.BeginInvoke((Action)delegate { Done(stopped, wrong, had, ran); });
            }) { IsBackground = true, Name = "setup" }.Start();
        }

        void Done(bool stopped, string wrong, bool had, bool ran)
        {
            busy = false;
            Get<Button>("Yes").IsEnabled = Get<Button>("No").IsEnabled = Get<Button>("Shut").IsEnabled = Get<CheckBox>("Forget").IsEnabled = true;
            if (wrong != null) Page(Failed, wrong, to.Folder, Again, Go, Shut);
            else if (!stopped) Page("Ram-Ming is still running|Το Ram-Ming τρέχει ακόμα", L.T("Right-click its icon next to the clock and choose Quit. Then press Try again.|Κάνε δεξί κλικ στο εικονίδιό του δίπλα στο ρολόι και διάλεξε Έξοδος. Μετά πάτα Δοκίμασε ξανά."), "", Again, Go, Shut);
            else if (remove) { W.Closed += delegate { to.Sweep(self); }; Page("Ram-Ming is removed|Το Ram-Ming αφαιρέθηκε", L.T("Thank you for trying it.|Ευχαριστούμε που το δοκίμασες."), "", "", null, Shut); }
            else Page(had ? "Ram-Ming is up to date|Το Ram-Ming ενημερώθηκε" : "Ram-Ming is installed|Το Ram-Ming εγκαταστάθηκε", L.T(ran ? "It is running again, next to the clock.|Τρέχει ξανά, δίπλα στο ρολόι." : had ? "Your settings are as they were.|Οι ρυθμίσεις σου είναι όπως ήταν." : "You find it in the Start menu. The first time, it asks for your yes before it does anything.|Θα το βρεις στο μενού Έναρξης. Την πρώτη φορά ζητά το ναι σου πριν κάνει οτιδήποτε.") + L.T("\n\nTo remove it: Windows Settings, Apps, Ram-Ming.|\n\nΓια να το αφαιρέσεις: Ρυθμίσεις των Windows, Εφαρμογές, Ram-Ming."), "", "Open Ram-Ming|Άνοιγμα Ram-Ming", OpenApp, Shut);
            Get<Button>(remove && wrong == null && stopped ? "No" : "Yes").Focus();
        }

        void OpenApp()
        {
            try { to.Open(openWith); }
            catch (Exception ex) { Page(Failed, ex.Message, to.Folder, Again, OpenApp, Shut); return; }
            W.Close();
        }
    }

    static class SetupProgram
    {
        [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint where);
        [DllImport("kernel32.dll")] static extern bool SetProcessMitigationPolicy(int policy, ref uint flags, int size);

        /// <summary>--uninstall: remove it. --test folder: try everything below that folder, away from the real program. --quiet: install without a window, for Com-Manding. --en, --el: the language.</summary>
        [STAThread]
        static void Main(string[] args)
        {
            SetDefaultDllDirectories(0x800); // as in App.cs: it is often started from the Downloads folder, next to anything
            uint strict = 1 | 2 | 4;
            SetProcessMitigationPolicy(10, ref strict, 4);
            Start(args);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Start(string[] args)
        {
            int i = Array.IndexOf(args, "--test");
            string trial = i >= 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : null, self = Assembly.GetExecutingAssembly().Location;
            Installer to = trial == null ? Installer.Real() : Installer.Trial(trial);
            L.Choose(args.Contains("--en") ? "en" : args.Contains("--el") ? "el" : Settings.Load(Path.Combine(to.SettingsFolder, "settings.txt")).Lang); // as chosen in the program, if it was here before
            if (Launch.TooPowerful(Native.ElevationType()))
            {
                MessageBox.Show(L.T("Ram-Ming is installed for you only, and does not need an administrator.\n\nPlease start this file normally.|Το Ram-Ming εγκαθίσταται μόνο για σένα και δεν χρειάζεται διαχειριστή.\n\nΆνοιξε αυτό το αρχείο κανονικά."), "Ram-Ming Setup");
                return;
            }
            bool first;
            using (new Mutex(false, to.Signal + "-setup", out first))
            {
                if (!first) return; // its window is already open
                if (args.Contains("--quiet") && !args.Contains("--uninstall") && Quiet(to, self, trial)) return; // when that fails, the window says why
                bool remove = args.Contains("--uninstall") || string.Equals(self, to.Remover, StringComparison.OrdinalIgnoreCase);
                new Application().Run(new SetupWindow(to, remove, self, trial).W);
            }
        }

        /// <summary>The same as the button Install, for whoever pressed it in Com-Manding already. The terms are asked by Ram-Ming itself, when it is opened for the first time.</summary>
        static bool Quiet(Installer to, string self, string trial)
        {
            try
            {
                bool ran = to.Running;
                if (!to.Quit(8000)) return false;
                Assembly me = Assembly.GetExecutingAssembly();
                using (Stream app = me.GetManifestResourceStream("Ram-Ming.exe")) using (Stream licence = me.GetManifestResourceStream("LICENSE")) using (StreamReader home = new StreamReader(me.GetManifestResourceStream("home.txt")))
                    to.Install(app, licence, self, me.GetName().Version.ToString(3), home.ReadToEnd().Trim());
                SetupWindow.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                if (ran) to.Open((SetupWindow.Trial(to, trial) + " --tray").Trim());
                return true;
            }
            catch (Exception ex) { if (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception) return false; throw; }
        }
    }
}
