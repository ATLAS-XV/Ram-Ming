// The window: shows what the guard sees and passes your choices on. Built when opened, gone when closed.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RamMing
{
    /// <summary>One line of the list. Only what changed is redrawn.</summary>
    public sealed class AppLine : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public Row Row;
        public string Key { get; private set; }
        public string Name { get; private set; }
        public string Status { get; private set; }
        public string Ram { get; private set; }
        public string Mode { get; private set; }
        public string MenuName { get { return "Options for " + Name + ", now: " + Mode; } }
        public Brush Heat { get; private set; }
        public ImageSource Icon { get; private set; }

        public AppLine(Row r) { Key = r.Key; Name = r.Name; Icon = Icons.Of(r.Path); Set(r); }

        public void Set(Row r)
        {
            Row = r;
            Status = r.Status; Ram = Fmt.Size(r.Ram); Mode = Say(r.Mode); Heat = Paint.B(Paint.Heat(r.Heat));
            if (PropertyChanged != null) foreach (string p in new[] { "Status", "Ram", "Mode", "Heat", "MenuName" }) PropertyChanged(this, new PropertyChangedEventArgs(p));
        }

        public static string Say(Mode m) { return m == RamMing.Mode.Close ? "May close" : m == RamMing.Mode.Never ? "Never touch" : "Compress only"; }
    }

    /// <summary>One program that opens with Windows.</summary>
    public sealed class StartLine : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public readonly Starter S;
        long back = -1; // what you would get back without it, or -1 when that is not counted

        public StartLine(Starter s, IList<Row> rows) { S = s; Count(rows); }

        /// <summary>The icon comes after the line: reading many of them takes a moment.</summary>
        public void Draw(IList<Row> rows)
        {
            Row r = Mine(rows); // what runs has a better one than the small helper that starts it
            if (r != null) Icon = Icons.Of(r.Path); else if (!S.Gone && S.File != "") Icon = Icons.Of(S.File);
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Icon"));
        }

        Row Mine(IList<Row> rows) { return S.Key == null || rows == null ? null : rows.FirstOrDefault(x => x.Key == S.Key); }

        public ImageSource Icon { get; private set; }
        public string Name { get { return S.Name; } }
        public bool On { get { return S.On; } }
        public bool Counts { get { return S.On && back > 0; } }
        public long Back { get { return Math.Max(0, back); } }
        public double Fade { get { return S.On ? 1 : .45; } }
        public string Ram { get { return back < 0 ? "" : Fmt.Size(back); } }
        public Visibility Lever { get { return S.Why == null ? Visibility.Visible : Visibility.Collapsed; } }
        public string LeverName { get { return "Open " + S.Name + " with Windows"; } }
        public string Status
        {
            get
            {
                string now = S.Gone ? "The program is no longer there" : S.On ? (back < 0 ? "Opens with Windows" : "Running now") : "Off"; // what is small or left alone is not counted, so nothing is said about it
                if (S.Why != null) return now + ". " + S.Why;
                if (S.Gone) return S.On ? now + ", so you can switch this off" : "Off. " + now;
                return S.On ? now + (S.Miss == "" ? "" : ". When off, " + S.Miss) : "Off: " + (S.Miss == "" ? "opens only when you open it" : S.Miss);
            }
        }

        public void Count(IList<Row> rows)
        {
            Row r = Mine(rows);
            back = r == null ? -1 : AppGroup.Freed(r.Ram, r.Reserved);
            Tell();
        }

        public void Tell() { if (PropertyChanged != null) foreach (string p in new[] { "On", "Fade", "Ram", "Status" }) PropertyChanged(this, new PropertyChangedEventArgs(p)); }
    }

    public sealed class LogLine
    {
        public string Time { get; private set; }
        public string Glyph { get; private set; }
        public Brush Color { get; private set; }
        public string Title { get; private set; }
        public string Detail { get; private set; }

        public LogLine(Happening h)
        {
            Time = h.At.ToString("HH:mm"); Title = h.Title;
            Detail = string.Join(". ", new[] { h.Detail, h.ByItself ? "Automatic" : "" }.Where(s => s != ""));
            Glyph = h.Kind == Kind.Compressed ? "\uE73F" : h.Kind == Kind.Closed ? "\uE711" : h.Kind == Kind.Problem ? "\uE7BA" : "\uE946";
            Color = h.Kind == Kind.Problem ? Paint.Hot : h.Kind == Kind.Info ? Paint.Dim : Paint.Ink;
        }
    }

    static class Icons
    {
        /// <summary>A simple sign on a plate, for the made-up programs of the demo.</summary>
        static ImageSource Drawn(string glyph)
        {
            GlyphTypeface face;
            if (!new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out face)) return null;
            ushort g = face.CharacterToGlyphMap[glyph[0]];
            GeometryDrawing plate = new GeometryDrawing(Paint.B("#33404C"), null, Paint.Cut(new Rect(0, 0, 32, 32), 7));
            GeometryDrawing sign = new GeometryDrawing(Paint.Ink, null, new GlyphRun(face, 0, false, 18, 1, new[] { g }, new Point(7, 25), new[] { 18.0 }, null, null, null, null, null, null).BuildGeometry());
            DrawingImage i = new DrawingImage(new DrawingGroup { Children = { plate, sign } });
            i.Freeze();
            return i;
        }

        static readonly Dictionary<string, ImageSource> known = new Dictionary<string, ImageSource>();

        public static ImageSource Of(string path)
        {
            ImageSource s;
            if (known.TryGetValue(path, out s)) return s;
            if (path.StartsWith("glyph:")) return known[path] = Drawn(path.Substring(6));
            try
            {
                using (System.Drawing.Icon i = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    s = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    s.Freeze();
                }
            }
            catch (Exception) { s = null; } // no icon is fine, the name is there
            return known[path] = s;
        }
    }

    /// <summary>What the window needs from the part that keeps running.</summary>
    interface IEngine
    {
        Settings S { get; }
        Snapshot Last { get; }
        string Busy { get; }
        IList<Sample> History { get; }
        IList<Happening> Log { get; }
        bool Boot { get; set; }
        string Label { get; }
        Updater Updates { get; }
        void Change(Action<Settings> edit);
        void MakeRoom();
        void Quit();
        void Compress(string key);
        void Close(string key, bool force, Action<CloseResult> then);
        IList<Starter> Starting();
        void Switch(Starter s, bool on);
    }

    sealed class Shell
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);

        public readonly Window W;
        readonly IEngine engine;
        readonly ObservableCollection<AppLine> lines = new ObservableCollection<AppLine>();
        readonly ObservableCollection<LogLine> log = new ObservableCollection<LogLine>();
        readonly ObservableCollection<StartLine> starts = new ObservableCollection<StartLine>();
        readonly Map map;
        readonly Hour hour;
        bool loading;
        Action<bool> answer;

        T Get<T>(string name) where T : class
        {
            T x = W.FindName(name) as T;
            if (x == null) throw new InvalidOperationException("Window.xaml has no " + name);
            return x;
        }
        void Text(string name, string t) { TextBlock b = Get<TextBlock>(name); if (b.Text != t) b.Text = t; }

        public Shell(IEngine e)
        {
            engine = e;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml")) W = (Window)XamlReader.Load(s);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            {
                BitmapDecoder d = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                W.Icon = d.Frames.OrderByDescending(f => f.PixelWidth).First();
            }
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png")) Get<Image>("Logo").Source = Get<Image>("AskLogo").Source = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            map = Get<Map>("Map");
            hour = Get<Hour>("Hour");
            Get<ItemsControl>("Apps").ItemsSource = lines;
            Get<ItemsControl>("Log").ItemsSource = log;
            Get<ItemsControl>("Start").ItemsSource = starts;
            Text("Caption", e.Label);
            Text("About", "Version " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + ", by ATLAS-XV. Free and open source, under the MIT licence. No account. Ram-Ming itself sends nothing about you or your apps." + (Pack.On ? "\n\nTo remove it: Windows Settings, Apps, Ram-Ming, Uninstall. Its settings go too." : ""));

            Click("Min", delegate { W.WindowState = WindowState.Minimized; });
            Click("Max", delegate { W.WindowState = W.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
            Click("Hide", delegate { W.Close(); });
            Click("Ram", delegate { engine.MakeRoom(); });
            Click("Update", delegate
            {
                if (engine.Updates.State == UpdateState.Folder) { if (engine.Updates.Page != null) using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(engine.Updates.Page) { UseShellExecute = true })) { } }
                else if (engine.Updates.State == UpdateState.Ready) engine.Updates.Start(new WindowInteropHelper(W).Handle); else engine.Updates.Check(false);
            });
            Click("AskYes", delegate { Answer(true); });
            Click("AskNo", delegate { Answer(false); });
            Click("AskQuit", delegate { engine.Quit(); });
            foreach (string b in new[] { "Terms", "AskTerms" }) Click(b, delegate { Read("terms.txt"); });
            foreach (string b in new[] { "Privacy", "AskPrivacy" }) Click(b, delegate { Read("privacy.txt"); });
            Click("ReadDone", delegate { Reading(false); });
            Get<ItemsControl>("Apps").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((o, a) =>
            {
                Button b = a.OriginalSource as Button;
                if (b != null && b.Tag is string) Menu((string)b.Tag, b);
            }));
            map.Picked += k => Menu(k, null);
            foreach (string t in new[] { "Apps", "Log", "Start", "Set" })
            {
                string mine = t;
                Get<RadioButton>("Tab" + t).Checked += delegate { foreach (string p in new[] { "Apps", "Log", "Start", "Set" }) Get<FrameworkElement>("Page" + p).Visibility = p == mine ? Visibility.Visible : Visibility.Collapsed; };
            }
            Get<RadioButton>("TabStart").Checked += delegate { Starting(); }; // read again each time: it may have changed elsewhere
            Get<ItemsControl>("Start").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((o, a) =>
            {
                CheckBox c = a.OriginalSource as CheckBox;
                StartLine l = c == null ? null : c.Tag as StartLine;
                if (l == null) return;
                engine.Switch(l.S, c.IsChecked == true);
                l.Tell(); // shows how it is now, also when that did not work
                StartSum();
            }));
            Click("StartMore", delegate { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })) { } });
            SizeChangedEventHandler fit = delegate // in a narrow window the tabs come first
            {
                FrameworkElement tabs = Get<FrameworkElement>("Tabs"), legend = Get<FrameworkElement>("Legend");
                legend.Visibility = map.ActualWidth - tabs.ActualWidth - legend.ActualWidth > 4 ? Visibility.Visible : Visibility.Hidden;
            };
            map.SizeChanged += fit;
            Get<FrameworkElement>("Tabs").SizeChanged += fit;
            foreach (Pace p in new[] { Pace.Gentle, Pace.Balanced, Pace.Eager })
            {
                Pace mine = p;
                Get<RadioButton>(p.ToString()).Checked += delegate { if (!loading) engine.Change(s => s.Pace = mine); };
            }
            Switch("Auto", on => engine.Change(s => s.Auto = on));
            Switch("Notify", on => engine.Change(s => s.Notify = on));
            Switch("Launchers", on => engine.Change(s => s.Launchers = on));
            Switch("Boot", on => { engine.Boot = on; Load(); });
            W.PreviewKeyDown += (o, a) => { if (a.Key != Key.Escape) return; if (Get<Grid>("Read").Visibility == Visibility.Visible) Reading(false); else if (answer != null && engine.S.Welcomed) Answer(false); a.Handled = true; }; // Escape is not a yes to the terms
            W.StateChanged += delegate
            {
                bool full = W.WindowState == WindowState.Maximized; // a borderless window hangs over the edges when maximised
                Get<Grid>("Main").Margin = full ? new Thickness(29, 7, 29, 25) : new Thickness(22, 0, 22, 18);
                Get<Button>("Max").Content = full ? "\uE923" : "\uE922";
            };
            W.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(W).Handle;
                int dark = 1, square = 1, edge = 0x00423A33;
                DwmSetWindowAttribute(h, 20, ref dark, 4);
                DwmSetWindowAttribute(h, 33, ref square, 4);
                DwmSetWindowAttribute(h, 34, ref edge, 4);
            };
            Load();
            ShowUpdate();
            foreach (Happening h in engine.Log) log.Add(new LogLine(h));
            Refresh();
            if (!engine.S.Welcomed) Welcome();
        }

        void Click(string name, Action a) { Get<Button>(name).Click += delegate { a(); }; }
        void Switch(string name, Action<bool> a)
        {
            CheckBox c = Get<CheckBox>(name);
            RoutedEventHandler h = delegate { if (!loading) a(c.IsChecked == true); };
            c.Checked += h;
            c.Unchecked += h;
        }

        public void Load()
        {
            loading = true;
            Get<CheckBox>("Auto").IsChecked = engine.S.Auto;
            Get<CheckBox>("Notify").IsChecked = engine.S.Notify;
            Get<CheckBox>("Launchers").IsChecked = engine.S.Launchers;
            Get<CheckBox>("Boot").IsChecked = engine.Boot;
            Get<RadioButton>(engine.S.Pace.ToString()).IsChecked = true;
            loading = false;
        }

        void Welcome()
        {
            bool again = engine.S.Terms > 0; // accepted an older version of the terms
            Get<CheckBox>("AskBoot").IsChecked = !again || engine.Boot;
            Get<CheckBox>("AskLaunchers").IsChecked = engine.S.Launchers;
            Ask(again ? "The terms have changed" : "Idle apps hog your RAM. Ram them.",
                (again ? "Ram-Ming waits until you accept the new ones. The choices you made for your apps stay as they are." : "When RAM gets tight, Ram-Ming asks Windows to compress apps you are not using. They stay open, and may need a moment when you return.") +
                "\n\nIt closes an app by itself only if you allowed it.",
                "Accept and turn on", "Accept, keep it off", true, yes =>
                {
                    bool boot = Get<CheckBox>("AskBoot").IsChecked == true, launchers = Get<CheckBox>("AskLaunchers").IsChecked == true;
                    engine.Change(s => { s.Welcomed = true; s.Auto = yes; s.Launchers = launchers; });
                    if (yes) engine.Boot = boot;
                    Load();
                    Refresh();
                });
        }

        void Ask(string title, string text, string yes, string no, bool boot, Action<bool> then)
        {
            Text("AskTitle", title); Text("AskText", text); Text("AskYesText", yes); Text("AskNoText", no);
            Get<Image>("AskLogo").Visibility = boot ? Visibility.Visible : Visibility.Collapsed;
            Get<CheckBox>("AskBoot").Visibility = Get<CheckBox>("AskLaunchers").Visibility = boot ? Visibility.Visible : Visibility.Collapsed;
            Get<FrameworkElement>("AskLegal").Visibility = Get<Button>("AskQuit").Visibility = boot ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Ask").Visibility = Visibility.Visible;
            Get<Grid>("Main").IsEnabled = false;
            Get<Grid>("Main").Opacity = engine.S.Welcomed ? 1 : 0; // nothing has been counted yet
            answer = then;
            W.Dispatcher.BeginInvoke((Action)delegate { Get<Button>(boot ? "AskTerms" : "AskNo").Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
        }

        // ---- terms and privacy, readable at any time
        UIElement cameFrom;

        void Read(string name)
        {
            StackPanel page = Get<StackPanel>("ReadPage");
            page.Children.Clear();
            using (StreamReader r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))
                for (string line = r.ReadLine(); line != null; line = r.ReadLine())
                {
                    if (line == "") continue;
                    bool head = line.StartsWith("# "), point = line.StartsWith("- "), first = page.Children.Count == 0;
                    TextBlock t = new TextBlock { Text = head ? line.Substring(2) : point ? line.Substring(2) : line, TextWrapping = TextWrapping.Wrap, FontSize = first ? 26 : head ? 15 : 14, LineHeight = first ? 32 : 21, Margin = new Thickness(point ? 30 : 0, head && !first ? 16 : 0, 16, 4) };
                    if (first) { t.Style = (Style)W.FindResource("Head"); Text("ReadTitle", t.Text); }
                    else if (head) t.FontWeight = FontWeights.SemiBold;
                    if (point)
                    {
                        Grid row = new Grid(); // the dot stands alone, so that longer lines stay in one column
                        row.Children.Add(new TextBlock { Text = "\u2022", FontSize = 14, LineHeight = 21, Margin = new Thickness(14, 0, 0, 0) });
                        row.Children.Add(t);
                        page.Children.Add(row);
                    }
                    else page.Children.Add(t);
                }
            page.Children.RemoveAt(0); // the title stays above the page
            cameFrom = Keyboard.FocusedElement as UIElement;
            Get<ScrollViewer>("ReadScroll").ScrollToTop();
            Reading(true);
        }

        void Reading(bool on)
        {
            Get<Grid>("Read").Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Ask").IsEnabled = !on;
            Get<Grid>("Main").IsEnabled = !on && answer == null;
            UIElement to = on ? Get<ScrollViewer>("ReadScroll") : cameFrom;
            if (to != null) W.Dispatcher.BeginInvoke((Action)delegate { to.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
        }

        void Answer(bool yes)
        {
            Action<bool> a = answer;
            answer = null;
            Get<Grid>("Ask").Visibility = Visibility.Collapsed;
            Get<Grid>("Main").IsEnabled = true;
            if (a != null) a(yes);
            Get<Grid>("Main").Opacity = 1;
        }

        // ---- choices for one program
        void Menu(string key, UIElement at)
        {
            AppLine line = lines.FirstOrDefault(l => l.Key == key);
            if (line == null) return;
            Row r = line.Row;
            ContextMenu m = new ContextMenu { PlacementTarget = at ?? map, Placement = at == null ? PlacementMode.MousePoint : PlacementMode.Bottom, Style = (Style)W.FindResource(typeof(ContextMenu)) };
            foreach (Mode mode in new[] { Mode.Compress, Mode.Close, Mode.Never })
            {
                Mode mine = mode;
                if (r.Stays && mode == Mode.Close) continue;
                Action set = delegate { engine.Change(s => s.Modes[key] = mine); line.Row.Mode = mine; line.Set(line.Row); };
                Item(m, mode == Mode.Compress ? "Compress only" : mode == Mode.Close ? "May close, if compressing is not enough" : "Never touch", true, delegate
                {
                    if (mine != Mode.Close || r.Mode == Mode.Close) { set(); return; }
                    // the one choice that can cost something: say what, and take only a clear yes
                    Ask("Let Ram-Ming close " + r.Name + "?", "When RAM is tight, or you press RAM IT, " + r.Name + " is closed without asking you again if it sits idle with no open window. " + (r.Note == "" ? "" : r.Note + ". ") + "Anything unsaved in it may be lost.\n\nYou can change this at any time.", "Allow it", "Keep it open", false, yes => { if (yes) set(); });
                }).IsChecked = r.Mode == mode;
            }
            m.Items.Add(new Separator { Margin = new Thickness(0, 5, 0, 5), Background = Paint.Line });
            Item(m, "Compress now", r.CanCompress, delegate { engine.Compress(key); });
            Item(m, r.CanClose ? "Close now" : "Close now (not possible: " + (r.Why ?? "in use").ToLowerInvariant() + ")", r.CanClose, delegate
            {
                Ask("Close " + r.Name + "?", (r.Note == "" ? "" : r.Note + ". ") + (r.AtOnce ? "It is ended at once." : "It is asked to close normally, as when Windows shuts down. Anything unsaved in it may be lost."), "Close it", "Keep it", false, yes => { if (yes) CloseNow(r, false); });
            });
            m.IsOpen = true;
        }

        MenuItem Item(ContextMenu m, string text, bool on, Action a)
        {
            MenuItem i = new MenuItem { Header = text, IsEnabled = on, Style = (Style)W.FindResource(typeof(MenuItem)) };
            i.Click += delegate { a(); };
            m.Items.Add(i);
            return i;
        }

        void CloseNow(Row r, bool force)
        {
            engine.Close(r.Key, force, res =>
            {
                if (answer != null) return; // another question is open: never swap it under the mouse. Activity says what happened
                if (!force && (res == CloseResult.NoAnswer || res == CloseResult.StillOpen))
                    Ask(r.Name + " did not close", "Force it? Anything unsaved in it will be lost.", "Force it to close", "Leave it", false, yes => { if (yes) CloseNow(r, true); });
            });
        }

        public void ShowUpdate()
        {
            Updater u = engine.Updates;
            Text("UpdateText", u.Text);
            Button b = Get<Button>("Update");
            b.Visibility = u.Button == null ? Visibility.Collapsed : Visibility.Visible;
            b.IsEnabled = u.CanPress;
            Text("UpdateButton", u.Button ?? "");
            Get<RadioButton>("TabSet").Content = u.State == UpdateState.Ready ? "Settings: update ready" : "Settings";
        }

        // ---- what opens with Windows
        void Starting()
        {
            IList<Row> rows = engine.Last == null ? null : engine.Last.Rows;
            starts.Clear();
            // what you can switch comes first, the largest on top. The order stays while you look at it
            foreach (StartLine l in engine.Starting().Select(s => new StartLine(s, rows)).OrderBy(l => l.S.Why != null).ThenBy(l => !l.On).ThenByDescending(l => l.Back).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)) starts.Add(l);
            foreach (StartLine l in starts) { StartLine mine = l; W.Dispatcher.BeginInvoke((Action)delegate { mine.Draw(rows); }, System.Windows.Threading.DispatcherPriority.Background); }
            StartSum();
        }

        void StartSum()
        {
            int on = starts.Count(l => l.On);
            long back = starts.Where(l => l.Counts).GroupBy(l => l.S.Key).Sum(g => g.First().Back); // a program can be there twice
            Text("StartSum", on == 0 ? "Nothing opens by itself when you sign in." : (on == 1 ? "1 program opens" : on + " programs open") + " by " + (on == 1 ? "itself" : "themselves") + " when you sign in." + (back > 0 ? " What runs of them now holds about " + Fmt.Size(back) + "." : ""));
        }

        // ---- news from the guard
        public void Happened(Happening h)
        {
            log.Insert(0, new LogLine(h));
            while (log.Count > 100) log.RemoveAt(log.Count - 1);
            if (h.Kind == Kind.Compressed || h.Kind == Kind.Closed) map.Strike(h.Keys);
        }

        public void Refresh()
        {
            Get<TextBlock>("NoLog").Visibility = log.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Snapshot s = engine.Last;
            if (s == null) { Text("State", "Counting…"); Get<Button>("Ram").IsEnabled = false; return; }
            Text("Free", (s.Ram.Available / 1073741824.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            Text("Total", "of " + Fmt.Size(s.Ram.Total));
            string[] words = { "Plenty of room", "Enough room", "RAM is tight", "RAM is very tight" }, glyphs = { "\uE73E", "\uE73E", "\uE7BA", "\uE7BA" };
            Text("State", words[s.Plan.Level]);
            TextBlock g = Get<TextBlock>("StateGlyph");
            g.Text = glyphs[s.Plan.Level];
            g.Foreground = s.Plan.Level >= 2 ? Paint.Hot : Paint.Cold;
            Text("Next", engine.Busy ?? s.Next);
            int n = s.Rows.Count(r => r.CanCompress || (r.Mode == Mode.Close && r.CanClose));
            Get<Button>("Ram").IsEnabled = engine.Busy == null && n > 0;
            Text("RamWhat", engine.Busy != null ? "Working…" : n == 0 ? "Nothing idle to hit right now" : "Hit " + (n == 1 ? "1 idle app" : n + " idle apps") + " now");
            map.Show(s);
            hour.Show(engine.History.Concat(new[] { new Sample { At = DateTime.Now, Free = s.Ram.Available } }).ToList(), engine.Log, s.Ram.Total);

            if (Get<FrameworkElement>("PageStart").Visibility == Visibility.Visible) { foreach (StartLine l in starts) l.Count(s.Rows); StartSum(); }

            HashSet<string> live = new HashSet<string>(s.Rows.Select(r => r.Key));
            foreach (AppLine l in lines.Where(l => !live.Contains(l.Key)).ToList()) lines.Remove(l);
            bool still = Get<ItemsControl>("Apps").IsMouseOver; // lines do not move under your mouse
            for (int i = 0; i < s.Rows.Count; i++)
            {
                Row r = s.Rows[i];
                r.Mode = engine.S.Modes.ContainsKey(r.Key) ? engine.S.Modes[r.Key] : r.Mode; // you may have changed it while it was looking
                AppLine l = lines.FirstOrDefault(x => x.Key == r.Key);
                if (l == null) { lines.Insert(Math.Min(i, lines.Count), new AppLine(r)); continue; }
                l.Set(r);
                int at = lines.IndexOf(l);
                if (!still && at != i && i < lines.Count) lines.Move(at, i);
            }
        }
    }
}
