// Tests. They close and compress ONLY fake programs that they started themselves.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RamMing
{
    /// <summary>A pretend computer, so hours of behaviour can be checked in a moment.</summary>
    sealed class Sim
    {
        public List<AppGroup> Apps = new List<AppGroup>();
        public List<string> Did = new List<string>();
        public List<Happening> Said = new List<Happening>();
        public DateTime T = new DateTime(2026, 1, 1);
        public double Hold;            // keeps free RAM at this share
        public long Free = 4L << 30;
        public bool Refill, Reopen, Gaming;
        public CloseResult Answer = CloseResult.Closed;
        public readonly Guard G = new Guard();

        public Sim(double hold)
        {
            Hold = hold;
            G.S = new Settings { Auto = true, Welcomed = true, Launchers = true };
            G.Scan = (m, n) => { m.Note(Apps, n); return Apps.ToList(); };
            G.Fullscreen = () => false;
            G.Gaming = () => Gaming;
            G.Ram = () => new RamState { Total = 8L << 30, Available = Hold > 0 ? (long)(Hold * (8L << 30)) : Free };
            G.Close = (a, f) => { Did.Add("close " + a.Key); if (Answer == CloseResult.Closed) { if (!Reopen) Apps.Remove(a); Free += a.Ram; } return Answer; };
            G.Compress = a => { Did.Add("compress " + a.Key); long was = a.Ram; if (!Refill) a.Procs[0].Ram = was / 20; Free += was * 3 / 8; return true; };
            G.Say = h => Said.Add(h);
        }

        public AppGroup Add(string key, long ramMb, bool launcher = false, bool window = false)
        {
            AppGroup g = new AppGroup { Id = new Identity { Key = key, Name = key, Launcher = launcher }, HasWindow = window };
            g.Procs.Add(new Proc { Pid = Apps.Count + 1, Ram = ramMb << 20, Reserved = ramMb << 21 });
            Apps.Add(g);
            return g;
        }

        public string Run(double minutes)
        {
            for (int i = 0; i < minutes * 6; i++) { G.Tick(T); T = T.AddSeconds(10); }
            return string.Join(", ", Did);
        }
    }

    static class Tests
    {
        static int bad, good;
        static void Ok(bool pass, string what)
        {
            lock (typeof(Tests)) { if (pass) good++; else bad++; Console.WriteLine((pass ? "OK    " : "FAIL  ") + what); }
        }

        static Proc P(string path, string company = "", string product = "", int pid = 0, int parent = 0, long created = 0)
        {
            return new Proc { Path = path, Name = Path.GetFileName(path), Company = company, Product = product, Session = 1, Pid = pid, Parent = parent, Created = created, Ram = 100 << 20, Reserved = 200 << 20 };
        }

        // ---- what each program is
        static void RulesTest()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (Proc p in new[] {
                P(win + @"\explorer.exe", "Microsoft Corporation"), P(win + @"\System32\svchost.exe"), P(""), P(win + @"\SystemApps\X\TextInputHost.exe"),
                P(@"C:\Program Files\Windows Defender\MsMpEng.exe", "Microsoft Corporation"), P(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4\MsMpEng.exe", "Microsoft Corporation"),
                P(@"C:\Program Files\NordVPN\NordVPN.exe", "nordvpn s.a.", "NordVPN"), P(@"C:\Program Files\NVIDIA Corporation\x\NVIDIA Notification.exe", "NVIDIA Corporation"),
                P(@"C:\Program Files\Common Files\Microsoft Shared\ClickToRun\AppVShNotify.exe", "Microsoft Corporation"),
                P(@"C:\Program Files\WindowsApps\Microsoft.SecHealthUI_1_x64__8\SecHealthUI.exe"), P(@"C:\Program Files\WindowsApps\MicrosoftWindows.Client.CBS_1_x64__c\X.exe"),
                P(@"D:\Steam\steamapps\common\Some Game\game.exe"), P(@"C:\Program Files\Epic Games\Fortnite\Fortnite.exe") })
                Ok(Rules.Identify(p).Lock != null, "locked: " + (p.Path == "" ? "(unknown path)" : p.Path));

            var want = new Dictionary<string, string> {
                { @"C:\Program Files\WindowsApps\OpenAI.Codex_26_x64__2\app\ChatGPT.exe", "chatgpt" }, { @"C:\Program Files\WindowsApps\OpenAI.CodexPrimaryRuntime.v26_1_x64__3\node.exe", "chatgpt" },
                { @"C:\Program Files (x86)\Steam\steam.exe", "steam" }, { @"C:\Program Files (x86)\Steam\bin\cef\cef.win64\steamwebhelper.exe", "steam" },
                { @"C:\Program Files\Epic Games\Launcher\Portal\EpicGamesLauncher.exe", "epic" }, { @"C:\Program Files (x86)\Epic Games\Epic Online Services\EpicOnlineServicesUserHelper.exe", "epic" },
                { @"C:\ProgramData\Wargaming.net\GameCenter\dlls\wgc_renderer_host.exe", "wargaming" }, { @"C:\Users\a\AppData\Local\Discord\app-1\Discord.exe", "discord" },
                { @"C:\Program Files\Microsoft OneDrive\26\FileCoAuth.exe", "onedrive" }, { @"C:\Program Files\WindowsApps\MicrosoftWindows.Client.WebExperience_5_x64__c\WidgetBoard.exe", "widgets" },
                { @"C:\Program Files\WindowsApps\MicrosoftWindows.CrossDevice_1_x64__c\CrossDeviceService.exe", "phone" }, { @"C:\Program Files\WindowsApps\Claude_2_x64__p\app\claude.exe", "claude" },
                { @"C:\Users\a\AppData\Local\Claude-Data\x\claude-code\2\claude.exe", "claude" }, { @"C:\Users\a\AppData\Local\Temp\claude\x\other.exe", @"dir:c:\users\a\appdata\local\temp\claude\x" },
                { @"D:\Steam\steam.exe", "steam" }, { @"D:\my\steam\other.exe", @"dir:d:\my\steam" } };
            foreach (var w in want) { Identity id = Rules.Identify(P(w.Key)); Ok(id.Key == w.Value && id.Lock == null, w.Value + " <- " + Path.GetFileName(w.Key)); }
            Ok(Rules.Identify(P(@"C:\Users\a\AppData\Local\Temp\one\a.exe")).Key != Rules.Identify(P(@"C:\Users\a\AppData\Local\Temp\two\b.exe")).Key, "unrelated programs in Temp stay apart");
            foreach (Proc p in new[] {
                P(@"C:\Program Files (x86)\EasyAntiCheat_EOS\EasyAntiCheat_EOS.exe", "Epic Games, Inc", "Easy Anti-Cheat"), P(@"C:\Program Files (x86)\Common Files\BattlEye\BEService.exe"),
                P(@"C:\Program Files\Riot Vanguard\vgtray.exe", "Riot Games, Inc.", "Riot Vanguard"), P(@"C:\Program Files\FACEIT AC\faceitclient.exe", "FACE IT LIMITED"),
                P(@"C:\Program Files (x86)\NVDA\nvda.exe", "NV Access", "NVDA"), P(@"C:\Program Files\Freedom Scientific\JAWS\2026\jfw.exe", "Freedom Scientific, Inc.", "JAWS") })
                Ok(Rules.Identify(p).Lock != null, "anti-cheat or for people who cannot see the screen, left alone: " + p.Name);
            Ok(Launch.Flags(new[] { "--demo", "--tray", "--settings", "x" }, true).SequenceEqual(new[] { "--tray" }) && Launch.Flags(new[] { "--demo" }, false).Length == 1, "a packaged copy ignores the switches for tests");
            Ok(Launch.TooPowerful(2) && !Launch.TooPowerful(1) && !Launch.TooPowerful(3) && !Launch.TooPowerful(Native.ElevationType()), "does not run as administrator, and knows that it is not one now");
            Ok(Rules.IsViewer("brave.exe") && Rules.IsViewer("VLC.exe") && !Rules.IsViewer("WorldOfTanks.exe") && !Rules.IsViewer(""), "a film in full screen is not a game");

            string wv = @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1\msedgewebview2.exe";
            var all = new List<Proc> {
                P(win + @"\SystemApps\X\SearchHost.exe", "", "", 10, 1, 1), P(wv, "Microsoft Corporation", "", 11, 10, 2), P(wv, "Microsoft Corporation", "", 12, 11, 3),
                P(@"C:\ProgramData\Wargaming.net\GameCenter\wgc.exe", "", "", 20, 1, 1), P(@"C:\Games\World_of_Tanks_EU\WorldOfTanks.exe", "", "", 21, 20, 5), P(@"C:\X\me.exe", "", "", 99, 1, 1) };
            List<AppGroup> gs = Rules.Group(all, 1, 99);
            Ok(gs.Single(g => g.Key == "shell").Procs.Count == 3 && !gs.Any(g => g.Key == "windows"), "the WebView2 of Windows search belongs to the search");
            Ok(gs.Single(g => g.Key == "wargaming").StartedOthers, "a launcher knows it started a game");
            Ok(!gs.Any(g => g.Procs.Any(p => p.Pid == 99)), "it does not see itself");
        }

        // ---- games from anywhere, and the parts of Windows that rest until you open them
        static void GamesTest(string dir)
        {
            foreach (string f in new[] { @"D:\SteamLibrary\steamapps\common\X\x.exe", @"C:\XboxGames\X\Content\x.exe", @"C:\GOG Games\X\x.exe", @"C:\Program Files (x86)\GOG Galaxy\Games\X\x.exe", @"C:\Program Files\EA Games\X\x.exe", @"C:\Program Files (x86)\Origin Games\X\x.exe",
                @"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games\X\x.exe", @"C:\Amazon Games\Library\X\x.exe", @"C:\Riot Games\VALORANT\live\x.exe", @"C:\Program Files\Rockstar Games\Grand Theft Auto V\GTA5.exe", @"C:\Program Files\Epic Games\X\x.exe" })
                Ok(Rules.Identify(P(f, "", "", 1, 0, 1)).Lock == "Running game", "a game by its place: " + f);
            foreach (string f in new[] { @"C:\Program Files (x86)\Steam\steam.exe", @"C:\Program Files (x86)\GOG Galaxy\GalaxyClient.exe", @"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe", @"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\upc.exe",
                @"C:\Riot Games\Riot Client\RiotClientServices.exe", @"C:\Program Files\Epic Games\UE_5.6\Engine\Binaries\Win64\UnrealEditor.exe", @"C:\Program Files\Rockstar Games\Launcher\Launcher.exe", @"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe" })
                Ok(Rules.Identify(P(f, "", "", 1, 0, 1)).Lock == null, "a launcher is not a game: " + f);
            Func<string, bool, Identity> I = (f, known) => { Proc x = P(f, "", "", 1, 0, 1); x.Game = known; return Rules.Identify(x); };
            Ok(I(@"E:\Games\World_of_Warships\bin\1\bin64\WorldOfWarships64.exe", true).Lock == "Running game", "a game that Windows knows, anywhere");
            Ok(I(@"C:\Program Files (x86)\Steam\steam.exe", true).Launcher && I(@"C:\ProgramData\Wargaming.net\GameCenter\wgc.exe", true).Launcher && I(@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", true).Lock == null, "a launcher or a browser stays what it is, even if Windows took it for a game");

            // what the folder and Windows' own list say
            string root = Path.Combine(dir, "games Δοκιμή"), keys = @"Software\Ram-Ming-test-games-" + Process.GetCurrentProcess().Id, real = Games.Keys;
            Func<string, string, string> Put = (exe, mark) => { foreach (string f in new[] { exe, mark }) if (f != null) { string full = Path.Combine(root, f); Directory.CreateDirectory(Path.GetDirectoryName(full)); File.WriteAllText(full, "x"); } return Path.Combine(root, exe); };
            try
            {
                string plain = Put(@"Tool\tool.exe", null), listed = Put(@"Old\game.exe", null);
                Games.Keys = keys; Games.Forget();
                Ok(!Games.Is(plain) && !Games.Is(listed) && !Games.Is(""), "an ordinary program is not a game");
                Ok(Games.Is(Put(@"Ships\bin\7\bin64\ships.exe", @"Ships\game_info.xml")) && Games.Is(Put(@"Blizz\_retail_\b.exe", @"Blizz\.build.info")) && Games.Is(Put(@"Xb\x.exe", @"Xb\MicrosoftGame.config")), "a game by the file at the top of its folder");
                Ok(Games.Is(Put(@"Uni\u.exe", @"Uni\UnityPlayer.dll")) && Games.Is(Put(@"St\s.exe", @"St\steam_api64.dll")) && Games.Is(Put(@"Un\Binaries\Win64\Un-Win64-Shipping.exe", null)), "a game by its engine or store");
                Ok(!Games.Is(Put(@"Battle.net\Battle.net.exe", @"Battle.net\.build.info")) && !Games.Is(@"\\no-such-pc\share\game-Shipping.exe") && !Games.Is(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\x-Shipping.exe"), "not the launcher of Blizzard, another computer or Windows");
                Ok(!Games.Is(Put(@"GOG Galaxy\GalaxyClient.exe", @"GOG Galaxy\Galaxy64.dll")) && !Games.Is(Put(@"Riot Client\r.exe", @"Riot Client\EOSSDK-Win64-Shipping.dll")), "nor another launcher, which carries the same files");
                Ok(!Games.Is(Put(@"UE\Engine\Binaries\Win64\UnrealEditor.exe", @"UE\Engine\Binaries\Win64\EOSSDK-Win64-Shipping.dll")), "making games is not playing them");
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keys + @"\a")) k.SetValue("MatchedExeFullPath", listed.ToUpperInvariant());
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keys + @"\b")) k.SetValue("Type", 1);
                Games.Forget();
                Ok(Games.Is(listed) && !Games.Is(plain), "a game because Windows has recognised it");
            }
            finally
            {
                Games.Keys = real; Games.Forget();
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(keys, false);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }

            Proc game = P(@"E:\Games\X\x.exe", "", "", 21, 20, 5); game.Game = true;
            List<AppGroup> gs = Rules.Group(new List<Proc> { P(@"C:\Tools\Other Launcher\l.exe", "", "", 20, 1, 1), game, P(@"C:\Tools\Else\e.exe", "", "", 30, 1, 1) }, 1, 99);
            Ok(gs.All(g => g.GameRunning) && Judge.NoClose(gs.Single(g => g.Procs[0].Pid == 20), false) == "It started the game that is running" && Judge.NoClose(gs.Single(g => g.Procs[0].Pid == 30), false) == null, "whatever started a game stays open while it runs, others do not matter");

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (string f in new[] { @"\SystemApps\Microsoft.Windows.Search_cw5n1h2txyewy\SearchApp.exe", @"\SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\SearchHost.exe", @"\SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe", @"\ImmersiveControlPanel\SystemSettings.exe" })
                Ok(Rules.Identify(P(win + f, "", "", 1, 0, 1)).Key == "shell", "rests until you open it: " + Path.GetFileName(f));
            foreach (string f in new[] { win + @"\explorer.exe", win + @"\System32\svchost.exe", win + @"\System32\dwm.exe", win + @"\System32\SearchApp.exe", win + @"\Temp\SearchApp.exe", win + @"\SystemApps\X\TextInputHost.exe", @"C:\Users\x\SystemApps\X\SearchApp.exe" })
                Ok(Rules.Identify(P(f, "", "", 1, 0, 1)).Key != "shell", "does not count as that: " + f);
            Identity shell = Rules.Identify(P(win + @"\SystemApps\X\SearchApp.exe", "", "", 1, 0, 1));
            AppGroup sh = new AppGroup { Id = shell, Procs = { new Proc { Pid = Process.GetCurrentProcess().Id, Ram = 200L << 20, Reserved = 300L << 20 } }, IdleSince = DateTime.UtcNow.AddHours(-1), HiddenSince = DateTime.UtcNow.AddHours(-1) };
            Settings s = new Settings { Launchers = true }; s.Modes["shell"] = Mode.Close;
            Ok(Judge.CanCompress(sh, s, new Memory(), DateTime.UtcNow, 5) && s.ModeOf(shell) == Mode.Compress, "idle parts of Windows are compressed");
            Ok(!Judge.CanClose(sh, s, new Memory(), DateTime.UtcNow, false, 0) && Closer.Close(sh, true) == CloseResult.Failed, "but never closed, not even by force or by a changed settings file");
            s.Modes["shell"] = Mode.Never;
            Ok(!Judge.CanCompress(sh, s, new Memory(), DateTime.UtcNow, 5), "and left alone if you say so");
        }

        // ---- the two languages
        static void LanguageTest(string dir)
        {
            Ok(L.T("Yes|Ναι") == "Yes" && L.T("same in both") == "same in both" && L.T("") == "" && L.T(null) == null && L.F("{0} of {1:0.0}|{0} από {1:0.0}", 1, 2.5) == "1 of 2.5", "English, and texts that are the same in both");
            string file = Path.Combine(dir, "language", "settings.txt");
            new Settings { Lang = "el" }.Save(file);
            Ok(Settings.Load(file).Lang == "el" && Settings.Load(file).Copy().Lang == "el" && new Settings().Lang == "auto", "the language is remembered, and follows Windows until you choose");
            File.WriteAllText(file, "lang=xx");
            Ok(Settings.Load(file).Lang == "auto", "a language it does not have is ignored");
            Directory.Delete(Path.GetDirectoryName(file), true);
            try
            {
                L.Choose("el");
                Ok(L.Greek && L.T("Yes|Ναι") == "Ναι" && Fmt.Size(1600L << 20) == "1,6 GB" && Fmt.Mb(1600L << 20) == "1.600 MB", "Greek, with Greek numbers: " + Fmt.Size(1600L << 20) + ", " + Fmt.Mb(1600L << 20));
                Ok(Fmt.Minutes(0) == "λιγότερο από 1 λεπτό" && Fmt.Minutes(1) == "1 λεπτό" && Fmt.Minutes(5) == "5 λεπτά" && Fmt.Minutes(200) == "3 ώρες", "one minute and more minutes");
                Sim s = new Sim(.2);
                s.Add("steam", 200, true);
                Snapshot shot = s.G.Tick(s.T);
                Ok(shot.Rows[0].Status == "Αδρανής εδώ και λιγότερο από 1 λεπτό, συμπιέζεται σε 5 λεπτά" && shot.Next == "Σε 5 λεπτά συμπιέζω: steam", "says in Greek what comes next: " + shot.Rows[0].Status + " / " + shot.Next);
                Func<string, bool> greek = t => t.Any(c => c >= '\u0370' && c <= '\u03FF');
                foreach (string f in new[] { @"C:\Program Files (x86)\Steam\steamapps\common\X\x.exe", @"C:\Program Files\NordVPN\NordVPN.exe", @"C:\Program Files\Realtek\x.exe", "" }) { Identity id = Rules.Identify(P(f)); Ok(greek(id.Lock ?? ""), "the reason in Greek: " + id.Name + ", " + id.Lock); }
                L.Choose("en");
                Ok(!L.Greek && Rules.Identify(P("")).Lock == "Part of Windows", "and back to English");
            }
            finally { L.Greek = false; }
        }

        // ---- putting it in place and taking it away, in a folder and a registry key of its own
        static void InstallTest(string dir)
        {
            string root = Path.Combine(dir, "place Δοκιμή & 100% (1)"), self = Path.Combine(dir, "Fake.exe");
            Installer t = Installer.Trial(root);
            t.Signal = "Local\\Ram-Ming-test-" + Guid.NewGuid().ToString("N"); // away from a real one, and from other tests
            t.Keys = @"Software\Ram-Ming-test-" + Process.GetCurrentProcess().Id;
            Func<string, MemoryStream> S = x => new MemoryStream(Encoding.UTF8.GetBytes(x));
            Func<string, string, object> R = (k, n) => { using (Microsoft.Win32.RegistryKey r = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(t.Keys + k)) return r == null ? null : r.GetValue(n); };
            Action<string> Run = v => { using (Microsoft.Win32.RegistryKey r = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(t.Keys + @"\Run")) if (v == null) r.DeleteValue("Ram-Ming", false); else r.SetValue("Ram-Ming", v); };
            try
            {
                Ok(t.Installed == null && !t.Running && t.Quit(0), "nothing installed, nothing running");
                t.Uninstall(true); t.Sweep(self);
                Ok(!Directory.Exists(root), "removing what is not there does no harm");
                t.Install(S("one"), S("licence"), self, "1.0.0", "https://github.com/a/b");
                Ok(File.ReadAllText(t.App) == "one" && File.ReadAllText(t.Licence) == "licence" && new FileInfo(t.Remover).Length == new FileInfo(self).Length && t.Installed == "1.0.0", "installs, also in a folder with an odd name");
                Ok(string.Equals(Shortcut.Target(t.Link), t.App, StringComparison.OrdinalIgnoreCase), "the Start menu entry opens it");
                Ok((string)R(@"\Uninstall\Ram-Ming", "UninstallString") == "\"" + t.Remover + "\" --uninstall" && (string)R(@"\Uninstall\Ram-Ming", "Publisher") == "ATLAS-XV", "Windows Settings can remove it");
                Ok(R(@"\Run", "Ram-Ming") == null, "does not start with Windows unless you asked for it");
                Run("\"C:\\old\\Ram-Ming.exe\" --tray");
                t.Install(S("two, longer"), S("licence"), self, "1.1.0", "");
                Ok(File.ReadAllText(t.App) == "two, longer" && t.Installed == "1.1.0" && Directory.GetFiles(t.Folder).Length == 3, "an update replaces it and leaves nothing extra");
                Ok((string)R(@"\Run", "Ram-Ming") == "\"" + t.App + "\" --tray", "who let another copy start with Windows gets this one");

                using (EventWaitHandle on = new EventWaitHandle(false, EventResetMode.AutoReset, t.Signal)) Ok(t.Running && !t.Quit(300), "notices one that does not stop");
                EventWaitHandle here = new EventWaitHandle(false, EventResetMode.AutoReset, t.Signal), leave = new EventWaitHandle(false, EventResetMode.AutoReset, t.Signal + "-quit");
                Task gone = Task.Run(delegate { leave.WaitOne(5000); here.Dispose(); });
                Ok(t.Quit(5000) && !t.Running, "asks a running one to stop, and waits for it");
                gone.Wait(); leave.Dispose();

                File.Copy(self, t.App, true);
                Process old = Process.Start(new ProcessStartInfo(t.App, "nowin") { UseShellExecute = false });
                Task end = Task.Run(delegate { Thread.Sleep(800); old.Kill(); });
                t.Install(S("two, longer"), S("licence"), self, "1.1.0", "");
                end.Wait();
                Ok(File.ReadAllText(t.App) == "two, longer" && Directory.GetFiles(t.Folder).Length == 3, "waits for the old program to end, and leaves nothing behind");

                using (new FileStream(t.App, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    bool failed = false;
                    try { t.Uninstall(true); } catch (IOException) { failed = true; }
                    Ok(failed && t.Installed == "1.1.0" && File.Exists(t.Link), "if the program cannot be deleted, all of it stays");
                }
                Directory.CreateDirectory(t.SettingsFolder);
                string mine = Path.Combine(t.SettingsFolder, "settings.txt"), other = Path.Combine(t.Folder, "my notes.txt");
                File.WriteAllText(mine, "x"); File.WriteAllText(other, "x");
                t.Uninstall(false); t.Sweep(self);
                Ok(!File.Exists(t.App) && !File.Exists(t.Link) && !File.Exists(t.Remover) && !File.Exists(t.Licence) && R(@"\Uninstall\Ram-Ming", "DisplayName") == null && R(@"\Run", "Ram-Ming") == null, "removes all it put there");
                Ok(File.Exists(mine) && File.Exists(other), "keeps your settings, and files that are not its own");
                File.Delete(other);
                Run("\"C:\\other\\Ram-Ming.exe\" --tray");
                t.Install(S("three"), S("licence"), self, "1.2.0", "");
                Run("\"C:\\other\\Ram-Ming.exe\" --tray");
                t.Uninstall(true); t.Sweep(self);
                Ok(!Directory.Exists(t.Folder) && !Directory.Exists(t.SettingsFolder), "with your yes the settings go too, and no empty folders stay");
                Ok((string)R(@"\Run", "Ram-Ming") == "\"C:\\other\\Ram-Ming.exe\" --tray", "leaves another copy that starts with Windows alone");
            }
            finally
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(t.Keys, false);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        // ---- what opens with Windows, in a folder and a registry key of its own
        static void StartupTest(string dir)
        {
            string root = Path.Combine(dir, "startup Δοκιμή (1)"), app = Path.Combine(root, "My App", "fake one.exe"), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string keys = @"Software\Ram-Ming-test-start-" + Process.GetCurrentProcess().Id, list = keys + @"\Explorer\StartupApproved\Run";
            Func<string, string[]> about = f => f.Contains("Shield") ? new[] { "NordVPN", "NordVPN" } : f.Contains("Lights") ? new[] { "Corsair", "Lights" } : new[] { "Me", "My App" };
            Starters t = new Starters { Keys = keys, Folder = Path.Combine(root, "Startup"), Shared = false, About = about };
            Func<string, Starter> S = n => t.Read().Single(s => s.Entry == n);
            Func<string, byte[]> Raw = n => { using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(list)) return k == null ? null : k.GetValue(n) as byte[]; };
            try
            {
                Ok(t.Read().Count == 0, "nothing opens with Windows: an empty list, no error");
                foreach (string f in new[] { app, Path.Combine(root, "Shield", "vpn.exe"), Path.Combine(root, "Lights", "rgb.exe") }) { Directory.CreateDirectory(Path.GetDirectoryName(f)); File.Copy(Path.Combine(dir, "Fake.exe"), f, true); }
                Directory.CreateDirectory(t.Folder);
                File.WriteAllText(Path.Combine(t.Folder, "desktop.ini"), "x");
                Shortcut.Write(Path.Combine(t.Folder, "Σύνδεσμος.lnk"), app, "x");
                Dictionary<string, string> run = new Dictionary<string, string> {
                    { "quoted", "\"" + app + "\" --hidden -x \"a b\"" }, { "bare", app + " --hidden" }, { "gone", "\"C:\\not here\\old.exe\" -a" }, { "shield", "\"" + Path.Combine(root, "Shield", "vpn.exe") + "\"" },
                    { "lights", "\"" + Path.Combine(root, "Lights", "rgb.exe") + "\"" }, { "helper", win + "\\System32\\rundll32.exe some.dll,Start" }, { "part", win + "\\System32\\taskhostw.exe" }, { "far", "\\\\no-such-pc\\share\\x.exe -a" }, { "Ram-Ming", "\"C:\\x\\Ram-Ming.exe\" --tray" }, { "empty", "" } };
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keys + @"\Run")) foreach (var r in run) k.SetValue(r.Key, r.Value);

                Stopwatch sw = Stopwatch.StartNew();
                Ok(string.Join(" ", t.Read().Select(s => s.Entry).OrderBy(s => s, StringComparer.Ordinal)) == "bare far gone helper lights part quoted shield Σύνδεσμος.lnk" && sw.ElapsedMilliseconds < 3000, "lists what opens with Windows, but not itself, and does not wait for another computer");
                Ok(S("quoted").File == app && S("bare").File == app && S("Σύνδεσμος.lnk").File == app, "finds the program in a command with or without quotation marks, and behind a shortcut");
                Ok(S("quoted").Name == "My App" && S("quoted").Key == S("Σύνδεσμος.lnk").Key && S("quoted").On && S("quoted").Why == null, "names it as the list of apps does, and lets you switch it");
                Ok(S("gone").Gone && !S("quoted").Gone && !S("far").Gone && S("gone").Why == null, "sees that a program is gone");
                Ok(S("shield").Why == "Security" && S("part").Why == "Part of Windows" && S("helper").Why == null && S("helper").Name == "helper", "no switch for security and Windows, but one for a program that Windows only carries");
                Ok(S("lights").Why == null && S("lights").Miss != "", "says what you go without when it is for your hardware");

                t.Switch(S("quoted"), false);
                byte[] off = Raw("quoted");
                Ok(!S("quoted").On && off.Length == 12 && off[0] == 3 && Math.Abs((DateTime.UtcNow - DateTime.FromFileTimeUtc(BitConverter.ToInt64(off, 4))).TotalMinutes) < 1, "switches off the way Windows does");
                Ok(S("bare").On && S("lights").On && Raw("bare") == null, "and only that one");
                t.Switch(S("quoted"), true);
                Ok(S("quoted").On && Raw("quoted").SequenceEqual(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }), "and on again, as if nothing happened");
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(list)) { k.SetValue("bare", new byte[] { 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }); k.SetValue("lights", "nonsense"); }
                t.Switch(S("bare"), false);
                Ok(Raw("bare")[0] == 7 && !S("bare").On && S("lights").On, "keeps what else Windows noted there, and is not upset by nonsense");
                t.Switch(S("Σύνδεσμος.lnk"), false);
                Ok(!S("Σύνδεσμος.lnk").On && File.Exists(Path.Combine(t.Folder, "Σύνδεσμος.lnk")), "a shortcut stays where it is, only switched off");
                bool refused = false;
                try { t.Switch(S("shield"), false); } catch (InvalidOperationException) { refused = true; }
                Ok(refused && Raw("shield") == null && S("shield").On, "security cannot be switched off from here, whatever asks for it");
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keys + @"\Run")) Ok(k.GetValueNames().Length == run.Count && run.All(r => (string)k.GetValue(r.Key) == r.Value), "never changes or deletes the command itself");
                Ok(new Starters { Keys = keys, Folder = t.Folder, Shared = false, About = about, NoSwitch = "elsewhere" }.Read().All(s => s.Why != null), "as a Store app it only shows them");
                List<Starter> real = new Starters().Read();
                Ok(real.Where(s => s.Why == null).All(s => s.Entry != "Ram-Ming" && s.List != "Run32"), "reads the list of this computer, " + real.Count + " programs, changing nothing");
            }
            finally
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(keys, false);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        // ---- hours of behaviour in the pretend computer
        static void PlanTest()
        {
            double[] free = { .6, .3, .2, .1 };
            foreach (Pace p in new[] { Pace.Gentle, Pace.Balanced, Pace.Eager })
            {
                List<Plan> l = free.Select(f => Plan.For(p, f)).ToList();
                Ok(Enumerable.Range(1, 3).All(i => l[i].CompressAfter <= l[i - 1].CompressAfter && l[i].CloseAfter <= l[i - 1].CloseAfter) && l.All(x => x.CloseAfter >= x.CompressAfter), p + ": the less room, the sooner it acts, and closing is always the later step");
            }
            foreach (double f in free)
                Ok(Plan.For(Pace.Eager, f).CompressAfter <= Plan.For(Pace.Balanced, f).CompressAfter && Plan.For(Pace.Balanced, f).CompressAfter <= Plan.For(Pace.Gentle, f).CompressAfter, "at " + f * 100 + "% free, eager is never slower than balanced or gentle");
        }

        static void AutomaticTest()
        {
            Sim s = new Sim(.6); s.Add("browser", 500, false, true); s.Add("steam", 200, true);
            Ok(s.Run(180) == "", "plenty of room: three hours, nothing touched");

            s = new Sim(.3); s.Add("browser", 500, false, true);
            Ok(s.Run(14.5) == "" && s.Run(1.5) == "compress browser", "30% free: an open but idle window is compressed after 15 min, by itself");
            s = new Sim(.2); s.Add("browser", 500, false, true);
            Ok(s.Run(4.5) == "" && s.Run(1.5) == "compress browser", "20% free: after 5 min");
            s = new Sim(.1); s.Add("browser", 500, false, true);
            Ok(s.Run(1.5) == "" && s.Run(1.5) == "compress browser", "10% free: after 2 min");

            s = new Sim(.1); s.Add("used", 500, false, true).Front = true; s.Add("music", 300).Audio = true; s.Add("download", 300).NetPerSec = 1e6; s.Add("render", 300).CpuShare = .2;
            Ok(s.Run(120) == "", "in use, playing, downloading or working: never touched");
            s = new Sim(.1); s.Add("mine", 500); s.G.S.Modes["mine"] = Mode.Never;
            Ok(s.Run(120) == "", "\"Leave alone\": never touched");
            s = new Sim(.1); s.Add("vpn", 500).Id.Lock = "Security";
            Ok(s.Run(120) == "", "locked programs: never touched");
            s = new Sim(.1); s.Add("crumbs", 10);
            Ok(s.Run(120) == "", "too small to matter: left alone");

            s = new Sim(.1); s.Add("steam", 200, true); s.Add("mail", 200);
            string did = s.Run(29);
            Ok(did.Contains("close steam") && !did.Contains("close mail"), "very tight: closes a forgotten game launcher, never an app you did not allow (" + did + ")");
            s = new Sim(.1); s.G.S.Launchers = false; s.Add("steam", 200, true); s.Add("mail", 200);
            Ok(!s.Run(240).Contains("close"), "game launchers not allowed: four hours of very tight RAM, nothing is closed");
            s.G.MakeRoom(s.T);
            Ok(!string.Join(", ", s.Did).Contains("close"), "and the big button closes nothing either");
            s = new Sim(.1); s.G.S.Launchers = false; s.Add("steam", 200, true); s.Add("epic", 200, true); s.G.S.Modes["steam"] = Mode.Close;
            did = s.Run(29);
            Ok(did.Contains("close steam") && !did.Contains("close epic"), "one launcher allowed by name: only that one is closed");
            s = new Sim(.1); s.Add("steam", 200, true); s.G.S.Modes["steam"] = Mode.Compress;
            Ok(!s.Run(120).Contains("close"), "launchers allowed, but not this one: it stays open");
            s = new Sim(.1); s.Add("steam", 200, true, true);
            Ok(!s.Run(120).Contains("close"), "an open window is never closed");
            s = new Sim(.1); s.Add("steam", 200, true).StartedOthers = true;
            Ok(!s.Run(120).Contains("close"), "a launcher that started a game is not closed");
            s = new Sim(.1); s.Add("steam", 200, true); s.Gaming = true;
            Ok(!s.Run(120).Contains("close"), "a launcher is not closed while something may be a full-screen game");
            s = new Sim(.1); s.Add("sync", 4); s.G.S.Modes["sync"] = Mode.Close;
            Ok(s.Run(120) == "", "allowed to close but frees almost nothing: stays open");
            s = new Sim(.1); AppGroup spin = s.Add("steam", 200, true); spin.CpuShare = .09;
            Ok(s.Run(12).Contains("close steam"), "a launcher spinning for no reason still counts as idle");

            s = new Sim(.1); s.Add("steam", 200, true); s.Run(1);
            Snapshot shot = s.G.Tick(s.T);
            Ok(shot.Rows[0].Status.Contains("compresses in") && shot.Next.StartsWith("Next: compress steam in"), "says beforehand what comes next: " + shot.Next);
            s.Run(3); shot = s.G.Tick(s.T);
            Ok(shot.Rows[0].Status.StartsWith("Compressed from 200 MB, closes in") && shot.Rows[0].Heat == 0 && shot.Next.StartsWith("Next: close steam in"), "and after compressing: " + shot.Rows[0].Status);

            // it measures: when compressing was enough, nothing closes
            s = new Sim(0) { Free = 1L << 30 }; s.Add("browser", 3000, false, true); s.Add("steam", 200, true);
            Ok(!s.Run(60).Contains("close"), "compressing made enough room, so nothing was closed (" + string.Join(", ", s.Did) + ")");
        }

        static void LearnTest()
        {
            Sim s = new Sim(.1); s.Add("quiet", 500, false, true);
            s.Run(28);
            Ok(s.Did.Count == 1, "the same idle program is not compressed over and over");
            s = new Sim(.1) { Refill = true }; s.Add("restless", 500, false, true);
            s.Run(240);
            Ok(s.Did.Count >= 2 && s.Did.Count <= 4, "a program that refills at once is left alone longer each time: " + s.Did.Count + " times in 4 hours instead of 8");

            s = new Sim(.1); AppGroup g = s.Add("editor", 500, false, true);
            s.Run(4); g.Front = true; g.Procs[0].Ram = 500 << 20; s.Run(1); g.Front = false; s.Run(4);
            Ok(s.Did.Count == 2, "used again and left again: compressed again");
            s = new Sim(.1); g = s.Add("editor", 500, false, true);
            s.Run(1.5); g.WasFront = true; s.Run(.17); g.WasFront = false; s.Run(1.5);
            Ok(s.Did.Count == 0, "a quick visit between two looks counts as use");

            s = new Sim(.1) { Reopen = true }; s.Add("steam", 200, true);
            s.Run(59);
            Ok(s.Did.Count(d => d == "close steam") == 2, "keeps reopening by itself: stops after two tries");
            s = new Sim(.1) { Answer = CloseResult.Refused }; s.Add("steam", 200, true);
            s.Run(60);
            Ok(s.Did.Count(d => d == "close steam") == 1 && s.Said.Any(h => h.Kind == Kind.Problem), "refused to close: not bothered again for an hour");
        }

        static void ButtonTest(string dir)
        {
            Sim s = new Sim(.6); s.G.S.Auto = false;
            s.Add("used", 500, false, true).Front = true; s.Add("browser", 500, false, true); s.Add("steam", 200, true); s.Add("mail", 100);
            Ok(s.Run(30) == "", "automatic off: nothing happens by itself");
            s.G.MakeRoom(s.T);
            Ok(string.Join(", ", s.Did) == "compress browser, compress mail, close steam", "\"Make room now\": compresses what is not in use, closes only what may close (" + string.Join(", ", s.Did) + ")");
            s.Did.Clear(); s.G.MakeRoom(s.T);
            Ok(s.Did.Count == 0 && s.Said.Last().Kind == Kind.Info, "pressing it again does nothing twice");
            s.Apps[1].HasWindow = true;
            Ok(s.G.CloseNow("browser", true, s.T) == CloseResult.Failed && s.Did.Count == 0, "opened in the meantime: not closed, not even by force");
            s = new Sim(.1); s.G.Dry = true; s.Add("steam", 200, true); s.Add("browser", 500);
            s.Run(60); s.G.MakeRoom(s.T); s.G.CloseNow("steam", true, s.T);
            Ok(s.Did.Count == 0 && s.Said.All(h => h.Title.StartsWith("Test:") || h.Kind == Kind.Info), "test mode: touches nothing");

            string f = Path.Combine(dir, "settings-test", "settings.txt");
            if (File.Exists(f)) File.Delete(f);
            Settings a = Settings.Load(f);
            Ok(!a.Auto && !a.Welcomed && a.ModeOf(new Identity { Key = "x" }) == Mode.Compress && a.ModeOf(new Identity { Key = "x", Launcher = true }) == Mode.Compress && !a.Launchers && a.AcceptedOn == "", "first run: off until you say yes, and nothing may be closed");
            a.Auto = a.Welcomed = a.Launchers = true; a.Pace = Pace.Eager; a.Notify = false; a.Modes["steam"] = Mode.Never; a.Modes["dir:κάτι = ελληνικό"] = Mode.Close;
            a.Save(f);
            Settings b = Settings.Load(f);
            Ok(b.Auto && b.Welcomed && b.Pace == Pace.Eager && !b.Notify && b.Modes.Count == 2 && b.Modes["steam"] == Mode.Never && b.Modes["dir:κάτι = ελληνικό"] == Mode.Close, "settings are remembered, also with odd names");
            Ok(b.Launchers && b.AcceptedOn == DateTime.Now.ToString("yyyy-MM-dd") && b.Copy().Launchers && b.Copy().AcceptedOn == b.AcceptedOn, "remembers the yes for launchers, and the day the terms were accepted");
            Ok(!File.Exists(f + ".new"), "saving leaves no half files behind");
            a.Notify = true; a.Save(f);
            Ok(Settings.Load(f).Notify, "saving over an older file works");
            File.WriteAllText(f, "auto=1\nwelcomed=1");
            b = Settings.Load(f);
            Ok(!b.Welcomed && !b.Auto, "nobody runs automatically without having accepted the terms");
            File.WriteAllText(f, "auto=1\nterms=" + (Settings.TermsNow - 1) + "\napp:steam=Close");
            b = Settings.Load(f);
            Ok(!b.Welcomed && !b.Auto && b.Terms > 0 && b.Modes["steam"] == Mode.Close && !b.Launchers, "accepted older terms: asks again, and keeps the choices for apps");
            File.WriteAllText(f, "auto=1\nterms=" + Settings.TermsNow);
            Ok(Settings.Load(f).Auto, "accepted these terms: keeps running");
            using (FileStream hold = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                new System.Threading.Thread(() => { System.Threading.Thread.Sleep(500); hold.Dispose(); }).Start();
                Ok(Settings.Load(f).Auto, "a file that is busy for a moment does not wipe the choices");
            }
            Ok(!Settings.Load(f + ".none").Welcomed, "no file yet: asks first");
            Ok(Rules.Identify(new Proc { Name = "x.exe", Path = "C:\\Program Files\\Zed\\x.exe", Product = "Ste\u202Eam\r\n is safe\u200B" }).Name == "Steam is safe", "invisible characters and line breaks are taken out of names");
            Proc odd = new Proc { Pid = 50, Session = 1, Name = "odd.exe", Path = "C:\\od|d\\<x>.exe" }, fine = new Proc { Pid = 51, Session = 1, Name = "fine.exe", Path = "C:\\Program Files\\Fine\\fine.exe" };
            List<AppGroup> both = Rules.Group(new[] { odd, fine }, 1, 9);
            Ok(both.Any(g => g.Procs.Contains(fine) && g.Id.Lock == null) && both.Any(g => g.Procs.Contains(odd) && g.Id.Lock != null), "a path that makes no sense is left alone and does not stop the rest");
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            Ok(Rules.Identify(new Proc { Name = "x.exe", Path = pf + "\\WindowsApps\\Microsoft.YourPhone_1_x64__8wekyb3d8bbwe\\x.exe" }).KillSafe && !Rules.Identify(new Proc { Name = "x.exe", Path = "C:\\Users\\me\\WindowsApps\\Microsoft.YourPhone_1\\x.exe" }).KillSafe, "a folder that only looks like a Windows package gets no special treatment");
            File.WriteAllText(f, "pace=99\nauto=1\napp:x=banana\n???\n");
            b = Settings.Load(f);
            Ok(b.Pace == Pace.Balanced && b.Modes.Count == 0 && !b.Auto, "a damaged settings file falls back to safe values");
        }

        static void UpdateTest()
        {
            Func<Updater, UpdateState> settle = u => { for (int i = 0; i < 200 && (u.State == UpdateState.Checking || u.State == UpdateState.Installing); i++) Thread.Sleep(10); return u.State; };
            int told = 0;
            Updater f = new Updater(false) { Look = () => { throw new Exception("must not look"); } };
            f.Check(false);
            Ok(f.State == UpdateState.Folder && f.Button == null, "from a folder: does not look for updates");
            f.Home = "https://github.com/ATLAS-XV/Ram-Ming";
            f.Check(true);
            Ok(f.Button == "Open page" && f.Page == "https://github.com/ATLAS-XV/Ram-Ming/releases" && f.State == UpdateState.Folder, "from GitHub: offers the page, still never looks by itself");
            Ok(new[] { null, "", "http://github.com/a/b", "https://github.com.evil.net/a/b", "https://github.com/a/b\nx", "https://github.com/a/b?x", "C:\\x.exe" }.All(h => { f.Home = h; return f.Page == null && f.Button == null; }), "opens nothing but a project page on GitHub");
            Updater a = new Updater(true) { Look = () => false, Found = () => told++ };
            a.Check(false);
            Ok(settle(a) == UpdateState.Latest, "nothing new: says so");
            a.Look = () => { throw new Exception("no internet"); };
            a.Check(true);
            Ok(settle(a) == UpdateState.Latest, "no internet during the daily look: stays quiet");
            a.Check(false);
            Ok(settle(a) == UpdateState.Failed && a.CanPress, "no internet when you press: says so, and you can try again");
            a.Look = () => true;
            a.Check(true);
            Ok(settle(a) == UpdateState.Ready && told == 1 && a.Button == "Install", "found by itself: tells you once, installs nothing");
            a.Check(true);
            Ok(a.State == UpdateState.Ready && told == 1, "does not tell you again every day");
            a.Install = (h, done) => done(false);
            a.Start(IntPtr.Zero);
            Ok(a.State == UpdateState.Ready, "cancelled: still offered");
            a.Install = (h, done) => { throw new Exception("x"); };
            a.Start(IntPtr.Zero);
            Ok(a.State == UpdateState.Failed, "could not install: says so, keeps running");
        }

        // ---- real closing and compressing of fake programs
        static readonly List<Process> mine = new List<Process>();

        static string Copy(string dir, string sub)
        {
            string d = Path.Combine(dir, "fakes", sub);
            Directory.CreateDirectory(d);
            string exe = Path.Combine(d, "fake.exe");
            File.Copy(Path.Combine(dir, "Fake.exe"), exe, true);
            return exe;
        }

        static void Start(string exe, string args) { mine.Add(Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false })); }

        /// <summary>The group of one fake, only if EVERY piece of it is our own file.</summary>
        static AppGroup Mine(List<AppGroup> all, string exe)
        {
            AppGroup g = all.FirstOrDefault(x => x.Procs.Any(p => p.Path.Equals(exe, StringComparison.OrdinalIgnoreCase)));
            if (g == null) throw new Exception("fake not found: " + exe);
            if (!g.Procs.All(p => p.Path.Equals(exe, StringComparison.OrdinalIgnoreCase))) throw new Exception("a foreign program is in the group, stopping");
            return g;
        }

        static void LiveTest(string dir)
        {
            string[] modes = { "polite", "zombie", "refuse", "hang", "nowin", "visible", "minimized", "stopexe", "sound", "quiet" };
            Dictionary<string, string> exe = modes.ToDictionary(m => m, m => Copy(dir, m));
            string game = Copy(dir, @"steamapps\common\Fake Game");
            try
            {
                foreach (string m in modes) Start(exe[m], m);
                Start(game, "nowin");
                Thread.Sleep(3500);
                Memory mem = new Memory();
                Scanner sc = new Scanner();
                List<AppGroup> all = sc.Scan(mem, DateTime.UtcNow);
                Ok(Mine(all, exe["visible"]).HasWindow && Mine(all, exe["minimized"]).HasWindow, "sees open and minimised windows");
                Ok(!Mine(all, exe["polite"]).HasWindow && !Mine(all, exe["zombie"]).HasWindow, "a hidden window does not count as open");
                Ok(Mine(all, exe["sound"]).Audio && !Mine(all, exe["polite"]).Audio, "sees who uses sound and who does not");
                Ok(Mine(all, exe["zombie"]).Procs.Count == 2, "keeps a program and its helper together");
                AppGroup gg = Mine(all, game);
                Ok(gg.Id.Lock != null && all.All(g => g.GameRunning), "notices a running game");
                Ok(Closer.Close(gg, true) == CloseResult.Failed && !Squeezer.Squeeze(gg) && Closer.Remaining(gg) == 1, "a game is neither closed nor compressed, not even by force");
                long ram = Mine(all, exe["polite"]).Ram;
                Ok(ram > 60L << 20 && ram < 90L << 20, "measures RAM correctly (60 MB plus the program): " + Fmt.Size(ram));

                AppGroup q = Mine(all, exe["quiet"]);
                Process qp = mine.First(p => q.Procs.Any(x => x.Pid == p.Id));
                bool did = Squeezer.Squeeze(q);
                Thread.Sleep(1000);
                AppGroup after = Mine(sc.Scan(mem, DateTime.UtcNow), exe["quiet"]);
                qp.Refresh();
                Ok(did && q.HasWindow && after.Ram < 15L << 20 && after.Reserved > 60L << 20, "really compresses a program with an open window: " + Fmt.Mb(q.Ram) + " to " + Fmt.Mb(after.Ram));
                Ok(!qp.HasExited && qp.Responding, "and it keeps working");

                AppGroup stop = Mine(all, exe["stopexe"]);
                stop.Id.StopExe = exe["stopexe"]; stop.Id.StopArgs = "-shutdown";
                var want = new Dictionary<string, CloseResult> { { "polite", CloseResult.Closed }, { "zombie", CloseResult.Closed }, { "refuse", CloseResult.Refused },
                    { "hang", CloseResult.NoAnswer }, { "nowin", CloseResult.StillOpen }, { "stopexe", CloseResult.Closed } };
                Parallel.ForEach(want, new ParallelOptions { MaxDegreeOfParallelism = 6 }, w =>
                {
                    AppGroup g = Mine(all, exe[w.Key]);
                    Stopwatch sw = Stopwatch.StartNew();
                    CloseResult r = Closer.Close(g, false);
                    int left = Closer.Remaining(g), expect = w.Value == CloseResult.Closed ? 0 : g.Procs.Count;
                    Ok(r == w.Value && left == expect, "closing " + w.Key + ": " + r + ", left " + left + ", " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s");
                });
                AppGroup no = Mine(all, exe["nowin"]);
                Ok(Closer.Close(no, true) == CloseResult.Closed && Closer.Remaining(no) == 0, "force closes what does not listen");
                AppGroup stale = Mine(all, exe["refuse"]);
                foreach (Proc p in stale.Procs) p.Created -= 1;
                Closer.Close(stale, true);
                Ok(!Squeezer.Squeeze(stale) && !mine.First(p => p.Id == stale.Procs[0].Pid).HasExited, "a number reused by another program: not touched");
            }
            finally
            {
                string root = Path.Combine(dir, "fakes") + "\\";
                foreach (Process p in Process.GetProcessesByName("fake"))
                    try { if (p.MainModule.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch (Exception) { }
            }
        }

        /// <summary>Reading only: what it sees on this computer and what looking costs.</summary>
        static void Look()
        {
            Memory m = new Memory();
            Scanner sc = new Scanner();
            sc.Scan(m, DateTime.UtcNow);
            Thread.Sleep(3000);
            Process me = Process.GetCurrentProcess();
            TimeSpan c0 = me.TotalProcessorTime;
            List<AppGroup> all = null;
            for (int i = 0; i < 10; i++) all = sc.Scan(m, DateTime.UtcNow);
            me.Refresh();
            RamState r = Native.Ram();
            Console.WriteLine("one look: {0:0} ms of processor; free {1} of {2}; compressed store {3}", (me.TotalProcessorTime - c0).TotalMilliseconds / 10, Fmt.Size(r.Available), Fmt.Size(r.Total), Fmt.Size(Native.CompressedStore));
            foreach (AppGroup g in all.OrderByDescending(g => g.Reserved).Where(g => g.Reserved > 15L << 20))
                Console.WriteLine("{0,-30} {1,8} {2,8} gain {3,8} x{4,-3} {5}", g.Name, Fmt.Size(g.Ram), Fmt.Size(g.Reserved), Fmt.Size(g.Gain), g.Procs.Count, g.Id.Lock != null ? "[locked] " + g.Id.Lock : Judge.NoClose(g, sc.Gaming) ?? "idle");
        }

        static int Main(string[] a)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            string dir = Path.GetDirectoryName(typeof(Tests).Assembly.Location);
            L.Greek = false; // the expected texts are in English, whatever Windows speaks
            if (a.Contains("look")) { Look(); return 0; }
            try
            {
                RulesTest(); GamesTest(dir); PlanTest(); AutomaticTest(); LearnTest(); ButtonTest(dir); UpdateTest(); LanguageTest(dir);
                InstallTest(dir);
                StartupTest(dir);
                if (!a.Contains("silent")) LiveTest(dir);
            }
            catch (Exception ex) { Ok(false, "stopped: " + ex); }
            Console.WriteLine("\n" + good + " right, " + bad + " wrong");
            return bad;
        }
    }
}
