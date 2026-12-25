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

        public readonly Window W;
        readonly Installer to;
        readonly bool remove;
        readonly string self, version, openWith, openHidden;
        bool busy;
        Action yes;

        T Get<T>(string name) where T : class
        {
            T x = W.FindName(name) as T;
            if (x == null) throw new InvalidOperationException("Setup.xaml has no " + name);
            return x;
        }

        static Stream Part(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        static string Text(string name) { using (StreamReader r = new StreamReader(Part(name))) return r.ReadToEnd(); }

        public SetupWindow(Installer to, bool remove, string self, string trial)
        {
            this.to = to; this.remove = remove; this.self = self;
            openWith = trial == null ? "" : "--dry --settings \"" + Path.Combine(to.SettingsFolder, "settings.txt") + "\"";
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
            Get<TextBlock>("Sub").Text = "by ATLAS-XV, beta " + version;
            Ask();
        }

        /// <summary>One page of the window. An empty yes or where is not shown.</summary>
        void Page(string heading, string body, string where, string yesText, Action yes, string noText)
        {
            Get<TextBlock>("Heading").Text = heading;
            Get<TextBlock>("Body").Text = body;
            Get<TextBlock>("Where").Text = where;
            Get<TextBlock>("Where").Visibility = where == "" ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("YesText").Text = yesText;
            Get<Button>("Yes").Visibility = yesText == "" ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("NoText").Text = noText;
            Get<CheckBox>("Forget").Visibility = remove && yesText == "Remove" ? Visibility.Visible : Visibility.Collapsed;
            this.yes = yes;
        }

        void Ask()
        {
            if (remove)
            {
                Page("Remove Ram-Ming?", "This deletes the program and its entry in the Start menu. If Ram-Ming is running, it stops first.", to.Folder, "Remove", Go, "Keep it");
                return;
            }
            string old = to.Installed;
            if (old == null) Page("Install Ram-Ming", "It makes room in RAM by compressing apps you are not using.\n\nFree and open source. It is installed for you only and needs no administrator. It asks for your yes before it does anything.", "Goes to " + to.Folder, "Install", Go, "Cancel");
            else Page("Update Ram-Ming", (old == version ? "Version " + version + " is already here. You can install it again." : "You have version " + old + ". This is version " + version + ".") + " Your settings stay as they are.\n\nIf Ram-Ming is running, it stops for a moment and comes back.", to.Folder, old == version ? "Install again" : "Update", Go, "Cancel");
        }

        void Go()
        {
            bool forget = Get<CheckBox>("Forget").IsChecked == true;
            busy = true;
            Get<Button>("Yes").IsEnabled = Get<Button>("No").IsEnabled = Get<Button>("Shut").IsEnabled = Get<CheckBox>("Forget").IsEnabled = false;
            Get<TextBlock>("YesText").Text = remove ? "Removing…" : "Installing…";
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
            if (wrong != null) Page("That did not work", wrong, to.Folder, "Try again", Go, "Close");
            else if (!stopped) Page("Ram-Ming is still running", "Right-click its icon next to the clock and choose Quit. Then press Try again.", "", "Try again", Go, "Close");
            else if (remove) { W.Closed += delegate { to.Sweep(self); }; Page("Ram-Ming is removed", "Thank you for trying it.", "", "", null, "Close"); }
            else Page(had ? "Ram-Ming is up to date" : "Ram-Ming is installed", (ran ? "It is running again, next to the clock." : had ? "Your settings are as they were." : "You find it in the Start menu. The first time, it asks for your yes before it does anything.") + "\n\nTo remove it: Windows Settings, Apps, Installed apps.", "", "Open Ram-Ming", OpenApp, "Close");
            Get<Button>(remove && wrong == null && stopped ? "No" : "Yes").Focus();
        }

        void OpenApp()
        {
            try { to.Open(openWith); }
            catch (Exception ex) { Page("That did not work", ex.Message, to.Folder, "Try again", OpenApp, "Close"); return; }
            W.Close();
        }
    }

    static class SetupProgram
    {
        [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint where);
        [DllImport("kernel32.dll")] static extern bool SetProcessMitigationPolicy(int policy, ref uint flags, int size);

        /// <summary>--uninstall: remove it. --test folder: try everything below that folder, away from the real program.</summary>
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
            if (Launch.TooPowerful(Native.ElevationType()))
            {
                MessageBox.Show("Ram-Ming is installed for you only, and does not need an administrator.\n\nPlease start this file normally.", "Ram-Ming Setup");
                return;
            }
            int i = Array.IndexOf(args, "--test");
            string trial = i >= 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : null, self = Assembly.GetExecutingAssembly().Location;
            Installer to = trial == null ? Installer.Real() : Installer.Trial(trial);
            bool first;
            using (new Mutex(false, to.Signal + "-setup", out first))
            {
                if (!first) return; // its window is already open
                bool remove = args.Contains("--uninstall") || string.Equals(self, to.Remover, StringComparison.OrdinalIgnoreCase);
                new Application().Run(new SetupWindow(to, remove, self, trial).W);
            }
        }
    }
}
