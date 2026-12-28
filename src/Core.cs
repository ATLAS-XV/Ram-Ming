// The rules: what each program is, when it counts as idle, and what may be done to it.
// Never touches Windows itself, so it can be tested on its own.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace RamMing
{
    /// <summary>Two languages. Each text stands in the code as "English|Greek", side by side, so that neither is forgotten.</summary>
    public static class L
    {
        public static volatile bool Greek;
        static readonly CultureInfo El = CultureInfo.GetCultureInfo("el-GR"), En = CultureInfo.InvariantCulture;
        public static CultureInfo Culture { get { return Greek ? El : En; } }
        public static string T(string both)
        {
            int i = both == null ? -1 : both.IndexOf('|');
            return i < 0 ? both : Greek ? both.Substring(i + 1) : both.Substring(0, i);
        }
        public static string F(string both, params object[] a) { return string.Format(Culture, T(both), a); }
        /// <summary>auto follows Windows: its language, or else the region it is set to.</summary>
        public static void Choose(string setting)
        {
            Greek = setting == "el" || (setting != "en" && new[] { CultureInfo.InstalledUICulture, CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture }.Any(c => c.TwoLetterISOLanguageName == "el"));
        }
    }

    public sealed class Proc
    {
        public int Pid, Parent, Session;
        public string Name = "", Path = "", Company = "", Product = "";
        public long Created, Ram, Reserved, Cpu, Io, Net = -1; // Net: -1 when Windows will not say
        public bool Game; // Windows has it in its list of games, or its folder says so
    }

    /// <summary>What a program is.</summary>
    public sealed class Identity
    {
        public string Key, Name, Note = "", Lock; // Lock: the reason to leave it alone completely
        public string Keep; // the reason it is never closed, though it may be compressed
        public bool Launcher, KillSafe;
        public string StopExe, StopArgs;
    }

    /// <summary>What the user allows for a program.</summary>
    public enum Mode { Close, Compress, Never }

    /// <summary>All the pieces of one program together, e.g. the 15 processes of a browser.</summary>
    public sealed class AppGroup
    {
        public Identity Id;
        public List<Proc> Procs = new List<Proc>();
        public bool HasWindow, Front, WasFront, Audio, StartedOthers, StartedGame, GameRunning;
        public double CpuShare, NetPerSec;
        public DateTime IdleSince;   // last time it was in front or doing something
        public DateTime HiddenSince; // same, but an open window also counts as use
        public DateTime LastFront;

        public string Key { get { return Id.Key; } }
        public string Name { get { return Id.Name; } }
        public long Ram { get { return Procs.Sum(p => p.Ram); } }
        public long Reserved { get { return Procs.Sum(p => p.Reserved); } }

        /// <summary>
        /// Roughly what closing frees: everything in RAM, plus the part Windows keeps compressed.
        /// About a third is a cautious guess; compressed data measured at half its size, and some of it is on disk.
        /// </summary>
        public long Gain { get { return Freed(Ram, Reserved); } }
        public static long Freed(long ram, long reserved) { return ram + Math.Max(0, reserved - ram) * 3 / 10; }

        /// <summary>The program's own first process, for its icon.</summary>
        public string MainPath
        {
            get
            {
                HashSet<int> mine = new HashSet<int>(Procs.Select(p => p.Pid));
                Proc top = Procs.Where(p => !mine.Contains(p.Parent)).OrderByDescending(p => p.Reserved).FirstOrDefault() ?? Procs.First();
                return top.Path;
            }
        }
    }

    public static class Rules
    {
        static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant() + "\\";
        static readonly string Packages = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).ToLowerInvariant() + "\\windowsapps\\";
        static readonly Regex Hardware = new Regex(@"nvidia|intel|realtek|advanced micro|\bamd\b|mediatek|asus|micro-star|\bmsi\b|lenovo|hewlett|\bhp\b|\bdell\b|acer|synaptics|\belan\b|logitech|razer|corsair|dolby|nahimic|qualcomm", RegexOptions.IgnoreCase);
        static readonly Regex Security = new Regex(@"nordvpn|nordsec|nord security|protonvpn|proton vpn|expressvpn|surfshark|mullvad|wireguard|openvpn|defender|malwarebytes|\beset\b|kaspersky|bitdefender|avast|\bavg\b|norton|mcafee|sophos|f-secure|withsecure|trend micro|webroot|panda security|comodo|g data|avira|crowdstrike|cisco|tailscale|zerotier|fortinet|forticlient|globalprotect|palo alto|sentinelone|cylance|\bvpn\b|bitwarden|keepass|1password|proton pass|lastpass|dashlane|keeper security|roboform|enpass|authenticator", RegexOptions.IgnoreCase);
        // Touching anti-cheat can cost someone their game account, and a screen reader that stops leaves its user alone.
        static readonly Regex Care = new Regex(@"anti-?\s?cheat|battleye|\bbeservice|\bvanguard\b|\bvgtray|faceit|punkbuster|xigncode|nprotect|\bnvda\b|nv access|freedom scientific|\bjaws\b|zoomtext|vispero|dolphin computer access|tobii", RegexOptions.IgnoreCase);
        static readonly Regex Viewer = new Regex(@"^(brave|chrome|msedge|firefox|opera|vivaldi|vlc|mpc-hc64|mpc-be64|potplayermini64|netflix|microsoft\.media\.player)\.exe$", RegexOptions.IgnoreCase);
        static readonly string[] Vendors = { "common files", "microsoft", "google", "programs", "packages", "epic games", "electronic arts", "ubisoft" };

        static Identity Make(string key, string name, string note) { return new Identity { Key = key, Name = name, Note = L.T(note) }; }
        static Identity Launcher(string key, string name) { return new Identity { Key = key, Name = name, Note = L.T("Game downloads stop too|Σταματούν και οι λήψεις παιχνιδιών"), Launcher = true }; }
        static Identity Locked(string key, string name, string why) { return new Identity { Key = key, Name = name, Lock = L.T(why) }; }
        static Identity System() { return Locked("windows", "Windows", "Part of Windows|Κομμάτι των Windows"); }
        static Identity Playing(Proc p, string path) { return Locked("game:" + global::System.IO.Path.GetDirectoryName(path), Best(p, L.T("Game|Παιχνίδι")), "Running game|Παιχνίδι που τρέχει"); }

        // The parts of Windows that wait, unseen, until you open them. Only Windows can put programs in these folders, so the name is not a trick.
        static readonly Regex Resting = new Regex(@"^(systemapps\\[^\\]+\\(searchapp|searchhost|searchui|startmenuexperiencehost|shellexperiencehost)|immersivecontrolpanel\\systemsettings)\.exe$", RegexOptions.IgnoreCase);

        /// <summary>A browser or video player: full screen means a film, not a game.</summary>
        public static bool IsViewer(string name) { return Viewer.IsMatch(name); }

        // Where the launchers put games. The second kind holds the launcher too, which is not a game.
        static readonly string[] Libraries = { "\\steamapps\\common\\", "\\xboxgames\\", "\\gog games\\", "\\gog galaxy\\games\\", "\\ea games\\", "\\origin games\\", "\\ubisoft game launcher\\games\\", "\\amazon games\\library\\" };
        static readonly string[][] Mixed = { new[] { "\\epic games\\", "launcher\\", "epic online services\\", "directxredist\\", "ue_" }, new[] { "\\riot games\\", "riot client\\" }, new[] { "\\rockstar games\\", "launcher\\", "social club\\" } };

        /// <summary>By its place alone. A game anywhere else is known by what Windows and its folder say: see Proc.Game.</summary>
        public static bool IsGame(string path)
        {
            string p = path.ToLowerInvariant();
            if (Libraries.Any(l => p.Contains(l))) return true;
            foreach (string[] m in Mixed)
            {
                int i = p.IndexOf(m[0], StringComparison.Ordinal);
                if (i >= 0) return !m.Skip(1).Any(not => p.Substring(i + m[0].Length).StartsWith(not));
            }
            return false;
        }

        public static Identity Identify(Proc p)
        {
            string path = (p.Path ?? "").ToLowerInvariant();
            if (path.StartsWith(Win) && Resting.IsMatch(path.Substring(Win.Length))) return new Identity { Key = "shell", Name = L.T("Start menu and search|Μενού Έναρξης και αναζήτηση"), Keep = L.T("Part of Windows|Κομμάτι των Windows") };
            if (path == "" || path.StartsWith(Win)) return System();
            if (IsGame(path)) return Playing(p, path);
            if (Security.IsMatch(p.Company + " " + p.Product + " " + p.Name)) return Locked("safe:" + Folder(path), Best(p, p.Name), "Security|Ασφάλεια");
            if (Care.IsMatch(p.Company + " " + p.Product + " " + p.Name)) return Locked("safe:" + Folder(path), Best(p, p.Name), "Must keep running|Πρέπει να τρέχει συνέχεια");
            if (path.Contains("\\windows defender")) return System();

            int w = path.IndexOf("\\windowsapps\\", StringComparison.Ordinal);
            if (w >= 0)
            {
                string pkg = path.Substring(w + 13).Split('\\')[0].Split('_')[0];
                bool real = path.StartsWith(Packages); // only Windows can put programs there, so the name is not a trick
                if (pkg.StartsWith("openai.")) return Make("chatgpt", "ChatGPT", "Not if you left it working on something|Όχι αν την άφησες να δουλεύει κάτι");
                if (pkg == "claude") return Make("claude", "Claude", "It may be working on something for you|Μπορεί να δουλεύει κάτι για σένα");
                if (pkg == "microsoftwindows.client.webexperience" || pkg == "microsoft.widgetsplatformruntime" || pkg == "microsoft.startexperiencesapp")
                {
                    Identity id = Make("widgets", "Microsoft Widgets", "News and weather on the taskbar|Νέα και καιρός στη γραμμή εργασιών");
                    id.KillSafe = real;
                    return id;
                }
                if (pkg == "microsoftwindows.crossdevice" || pkg == "microsoft.yourphone")
                {
                    Identity id = Make("phone", "Phone Link", "Phone notifications stop|Σταματούν οι ειδοποιήσεις του κινητού");
                    id.KillSafe = real;
                    return id;
                }
                if (pkg.StartsWith("microsoftwindows.") || pkg.StartsWith("microsoft.windows") || pkg.StartsWith("microsoft.sechealth")) return System();
                if (p.Game && !IsViewer(p.Name)) return Playing(p, path);
                return Make("pkg:" + pkg, Best(p, pkg), "");
            }
            if (path.EndsWith("\\claude.exe") || path.Contains("\\appdata\\local\\claude")) return Make("claude", "Claude", "It may be working on something for you|Μπορεί να δουλεύει κάτι για σένα");
            if (path.Contains("\\steam\\steam") || path.Contains("\\steam\\bin\\"))
            {
                Identity id = Launcher("steam", "Steam");
                if (path.EndsWith("\\steam.exe")) { id.StopExe = p.Path; id.StopArgs = "-shutdown"; }
                return id;
            }
            if (path.Contains("\\epic games\\")) return Launcher("epic", "Epic Games");
            if (path.Contains("\\wargaming.net\\gamecenter\\")) return Launcher("wargaming", "Wargaming Game Center");
            if (path.Contains("\\appdata\\local\\discord")) return Make("discord", "Discord", "Messages and calls stop arriving|Δεν έρχονται μηνύματα και κλήσεις");
            if (path.Contains("\\microsoft onedrive\\") || path.Contains("\\microsoft\\onedrive\\"))
            {
                Identity id = Make("onedrive", "OneDrive", "Your files stop syncing|Τα αρχεία σου δεν συγχρονίζονται");
                if (path.EndsWith("\\onedrive.exe")) { id.StopExe = p.Path; id.StopArgs = "/shutdown"; }
                return id;
            }
            if (path.Contains("\\proton\\drive\\")) return Make("protondrive", "Proton Drive", "Your files stop syncing|Τα αρχεία σου δεν συγχρονίζονται");
            if (path.Contains("\\clicktorun\\")) return System();
            if (p.Game && !IsViewer(p.Name)) return Playing(p, path); // after the launchers: they carry the same files
            if (Hardware.IsMatch(p.Company) || Hardware.IsMatch(Folder(path))) return Locked("hw:" + Folder(path), Best(p, p.Name), "Runs your hardware|Χρειάζεται για το υλικό σου");
            return Make("dir:" + Folder(path), Best(p, p.Name), "");
        }

        /// <summary>Without line breaks and invisible characters, which could make a name look like something else in a question.</summary>
        static string Plain(string s)
        {
            return new string((s ?? "").Where(c => { UnicodeCategory u = char.GetUnicodeCategory(c); return u != UnicodeCategory.Control && u != UnicodeCategory.Format && u != UnicodeCategory.LineSeparator && u != UnicodeCategory.ParagraphSeparator; }).ToArray()).Trim();
        }

        static string Best(Proc p, string fallback)
        {
            string s = Plain(p.Product);
            fallback = Plain(fallback);
            if (s.Length < 2 || s.Length > 40 || s.IndexOf("Operating System", StringComparison.OrdinalIgnoreCase) >= 0) s = fallback;
            return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s;
        }

        /// <summary>The install folder: the first part after Program Files, AppData and so on.</summary>
        public static string Folder(string path)
        {
            string p = path.ToLowerInvariant();
            foreach (string root in new[] { "\\program files (x86)\\", "\\program files\\", "\\appdata\\local\\programs\\", "\\appdata\\local\\", "\\appdata\\roaming\\", "\\programdata\\" })
            {
                int i = p.IndexOf(root, StringComparison.Ordinal);
                if (i < 0) continue;
                string[] seg = p.Substring(i + root.Length).Split('\\');
                if (seg.Length == 1 || seg[0] == "temp") break; // a shared folder: every program on its own
                return Vendors.Contains(seg[0]) && seg.Length > 2 ? seg[0] + "\\" + seg[1] : seg[0];
            }
            return global::System.IO.Path.GetDirectoryName(p) ?? p;
        }

        /// <summary>Collects processes into programs. A WebView2 belongs to whoever opened it.</summary>
        public static List<AppGroup> Group(IList<Proc> all, int mySession, int myPid)
        {
            Dictionary<int, Proc> byPid = new Dictionary<int, Proc>();
            foreach (Proc p in all) byPid[p.Pid] = p;
            Dictionary<int, Identity> ids = new Dictionary<int, Identity>();
            foreach (Proc p in all)
            {
                Proc owner = p;
                for (int hop = 0; hop < 8 && owner.Name.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase); hop++)
                {
                    Proc up;
                    if (!byPid.TryGetValue(owner.Parent, out up) || up.Created > owner.Created) break;
                    owner = up;
                }
                Identity id;
                try { id = p.Session != mySession ? System() : Identify(owner); }
                catch (ArgumentException) { id = System(); } // a path that makes no sense: leave it alone, and do not stop looking at the others
                if (owner != p) id.StopExe = null;
                ids[p.Pid] = id;
            }
            Dictionary<string, AppGroup> groups = new Dictionary<string, AppGroup>();
            foreach (Proc p in all.OrderByDescending(x => x.Reserved))
            {
                if (p.Pid == myPid || p.Pid == 0) continue;
                Identity id = ids[p.Pid];
                AppGroup g;
                if (!groups.TryGetValue(id.Key, out g)) groups[id.Key] = g = new AppGroup { Id = id };
                if (id.StopExe != null) { g.Id.StopExe = id.StopExe; g.Id.StopArgs = id.StopArgs; }
                g.Procs.Add(p);
            }
            foreach (Proc p in all)
            {
                Proc up;
                if (p.Pid == 0 || p.Pid == myPid || !byPid.TryGetValue(p.Parent, out up) || up.Created > p.Created) continue;
                string mine = ids[p.Pid].Key, theirs = ids[up.Pid].Key;
                if (mine == theirs || mine == "windows" || !groups.ContainsKey(theirs)) continue;
                groups[theirs].StartedOthers = true;
                if (mine.StartsWith("game:")) groups[theirs].StartedGame = true;
            }
            bool game = ids.Values.Any(i => i.Key.StartsWith("game:"));
            foreach (AppGroup g in groups.Values) g.GameRunning = game;
            return groups.Values.ToList();
        }
    }

    /// <summary>What may be asked of Ram-Ming when it starts.</summary>
    public static class Launch
    {
        /// <summary>A copy installed as a Windows package listens only to --tray. The others are for tests.</summary>
        public static string[] Flags(string[] args, bool packaged) { return packaged ? args.Where(a => a == "--tray").ToArray() : args; }
        /// <summary>Started with "Run as administrator" (2 in Windows' own list). It could then end programs of others, and it never needs to.</summary>
        public static bool TooPowerful(int elevationType) { return elevationType == 2; }
    }

    public enum Pace { Gentle, Balanced, Eager }

    /// <summary>How long something must be idle before we act. Shorter as free RAM shrinks.</summary>
    public struct Plan
    {
        public int Level; // 0 roomy .. 3 very tight
        public double CompressAfter, CloseAfter; // minutes

        const double No = double.PositiveInfinity;
        //                                      roomy          fine           tight          very tight
        static readonly double[,] Compress = { { No,            No,            15,            5 },
                                               { No,            15,            5,             2 },
                                               { 10,            5,             2,             1 } };
        static readonly double[,] CloseIt = {  { No,            No,            No,            30 },
                                               { No,            No,            30,            10 },
                                               { No,            30,            10,            5 } };

        public static Plan For(Pace pace, double free)
        {
            int l = free >= 0.40 ? 0 : free >= 0.25 ? 1 : free >= 0.15 ? 2 : 3;
            return new Plan { Level = l, CompressAfter = Compress[(int)pace, l], CloseAfter = CloseIt[(int)pace, l] };
        }
    }

    public sealed class Settings
    {
        public Dictionary<string, Mode> Modes = new Dictionary<string, Mode>();
        public Pace Pace = Pace.Balanced;
        public bool Auto, Notify = true; // Auto stays off until the user accepts the terms and says yes
        /// <summary>Raise this when terms.txt changes in substance: everyone is asked again before anything happens.</summary>
        public const int TermsNow = 5;
        public int Terms; // the version that was accepted, 0 for none
        public string AcceptedOn = ""; // the day, as 2026-12-25
        public bool Welcomed { get { return Terms >= TermsNow; } set { Terms = value ? TermsNow : 0; AcceptedOn = value ? DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : ""; } }
        public bool Launchers; // forgotten game launchers may be closed: only after a yes
        public string Lang = "auto"; // or en, or el

        /// <summary>Nothing is closed by itself unless the user allowed it: for this app, or for game launchers as a group.</summary>
        public Mode ModeOf(Identity id)
        {
            Mode m;
            return Modes.TryGetValue(id.Key, out m) && !(m == Mode.Close && id.Keep != null) ? m : id.Launcher && Launchers ? Mode.Close : Mode.Compress;
        }

        public Settings Copy()
        {
            return new Settings { Modes = new Dictionary<string, Mode>(Modes), Pace = Pace, Auto = Auto, Notify = Notify, Launchers = Launchers, Lang = Lang, Terms = Terms, AcceptedOn = AcceptedOn };
        }

        public static Settings Load(string file)
        {
            Settings s = new Settings();
            try
            {
                string[] lines = null;
                for (int tries = 0; lines == null && File.Exists(file); tries++)
                {
                    // a backup or antivirus may be holding the file for a moment. Giving up means forgetting every choice
                    try { lines = File.ReadAllLines(file); }
                    catch (IOException) { if (tries == 20) throw; Thread.Sleep(100); }
                }
                foreach (string line in lines ?? new string[0])
                {
                    int i = line.LastIndexOf('=');
                    if (i < 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    Mode m;
                    Pace p;
                    if (k.StartsWith("app:") && Enum.TryParse(v, true, out m) && Enum.IsDefined(typeof(Mode), m)) s.Modes[k.Substring(4)] = m;
                    if (k == "pace" && Enum.TryParse(v, true, out p) && Enum.IsDefined(typeof(Pace), p)) s.Pace = p;
                    if (k == "auto") s.Auto = v == "1";
                    if (k == "notify") s.Notify = v == "1";
                    if (k == "launchers") s.Launchers = v == "1";
                    if (k == "lang" && (v == "en" || v == "el" || v == "auto")) s.Lang = v;
                    if (k == "terms") int.TryParse(v, out s.Terms);
                    if (k == "accepted") s.AcceptedOn = v;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!s.Welcomed) s.Auto = false;
            return s;
        }

        public void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string fresh = file + ".new"; // written whole first, so that a power cut cannot leave half a file
            File.WriteAllLines(fresh, new[] { "pace=" + Pace, "auto=" + (Auto ? 1 : 0), "notify=" + (Notify ? 1 : 0), "launchers=" + (Launchers ? 1 : 0), "lang=" + Lang, "terms=" + Terms, "accepted=" + AcceptedOn }
                .Concat(Modes.OrderBy(m => m.Key).Select(m => "app:" + m.Key + "=" + m.Value)));
            if (File.Exists(file)) File.Replace(fresh, file, null); else File.Move(fresh, file);
        }
    }

    /// <summary>Remembers when things were used, compressed, closed, or refused.</summary>
    public sealed class Memory
    {
        sealed class Press { public DateTime At; public long Before; public bool Judged; public int Bounces; }

        readonly Dictionary<string, DateTime> idle = new Dictionary<string, DateTime>(), hidden = new Dictionary<string, DateTime>(), front = new Dictionary<string, DateTime>(), failed = new Dictionary<string, DateTime>();
        readonly Dictionary<string, Press> pressed = new Dictionary<string, Press>();
        readonly Dictionary<string, List<DateTime>> closed = new Dictionary<string, List<DateTime>>();

        static DateTime Since(Dictionary<string, DateTime> d, string key, DateTime now)
        {
            DateTime t;
            if (!d.TryGetValue(key, out t)) d[key] = t = now; // first time we see it: count from now
            return t;
        }

        /// <summary>Notes what each program is doing now and fills in how long it has been idle.</summary>
        public void Note(IList<AppGroup> groups, DateTime now)
        {
            foreach (AppGroup g in groups)
            {
                bool used = g.Front || g.WasFront; // WasFront: a quick visit between two looks
                if (used) front[g.Key] = now;
                if (used || Judge.Working(g) != null) idle[g.Key] = now;
                if (used || g.HasWindow || Judge.Working(g) != null) hidden[g.Key] = now;
                g.IdleSince = Since(idle, g.Key, now);
                g.HiddenSince = Since(hidden, g.Key, now);
                DateTime f;
                g.LastFront = front.TryGetValue(g.Key, out f) ? f : DateTime.MinValue;

                // Did the last compression hold? If the memory came straight back, leave the program alone for longer.
                Press p;
                if (pressed.TryGetValue(g.Key, out p) && !p.Judged && now - p.At >= TimeSpan.FromMinutes(2))
                {
                    p.Judged = true;
                    p.Bounces = g.LastFront <= p.At && g.Ram > p.Before * 0.6 ? Math.Min(3, p.Bounces + 1) : 0;
                }
            }
            HashSet<string> live = new HashSet<string>(groups.Select(g => g.Key));
            foreach (Dictionary<string, DateTime> d in new[] { idle, hidden, front })
                foreach (string k in d.Keys.Where(k => !live.Contains(k)).ToList()) d.Remove(k);
            foreach (string k in pressed.Keys.Where(k => !live.Contains(k)).ToList()) pressed.Remove(k);
        }

        public void Compressed(AppGroup g, long before, DateTime now)
        {
            Press old;
            int bounces = pressed.TryGetValue(g.Key, out old) && g.LastFront <= old.At ? old.Bounces : 0;
            pressed[g.Key] = new Press { At = now, Before = before, Bounces = bounces };
        }

        /// <summary>Compressed a while ago and not used since. Again and again would only slow things down.</summary>
        public bool StillCompressed(AppGroup g, DateTime now)
        {
            Press p;
            return pressed.TryGetValue(g.Key, out p) && g.LastFront <= p.At && now - p.At < TimeSpan.FromMinutes(30 * (1 << p.Bounces));
        }

        /// <summary>Its size before a compression that is still holding, or 0.</summary>
        public long Was(AppGroup g, DateTime now)
        {
            return StillCompressed(g, now) && g.Ram < pressed[g.Key].Before * 0.6 ? pressed[g.Key].Before : 0;
        }

        public void Closed(string key, DateTime now)
        {
            if (!closed.ContainsKey(key)) closed[key] = new List<DateTime>();
            closed[key].Add(now);
        }
        public void Failed(string key, DateTime now) { failed[key] = now; }
        public bool KeepsComingBack(string key, DateTime now) { return closed.ContainsKey(key) && closed[key].Count(t => now - t < TimeSpan.FromHours(1)) >= 2; }
        public bool RecentlyFailed(string key, DateTime now)
        {
            DateTime t;
            return failed.TryGetValue(key, out t) && now - t < TimeSpan.FromHours(1);
        }
    }

    public static class Judge
    {
        const double BusyNet = 300 * 1024;   // bytes a second
        const double IdleCpu = 0.03;         // share of the whole processor
        const double LauncherCpu = 0.12;     // launchers spin for no reason; one whole core is real work
        public const long WorthCompress = 40L << 20, WorthClose = 40L << 20, WorthShowing = 20L << 20;

        /// <summary>What it is busy with in the background, or null when idle.</summary>
        public static string Working(AppGroup g)
        {
            if (g.Audio) return L.T("Using sound|Χρησιμοποιεί ήχο");
            if (g.NetPerSec > BusyNet) return L.T("Downloading or uploading|Κατεβάζει ή ανεβάζει");
            if (g.CpuShare > (g.Id.Launcher ? LauncherCpu : IdleCpu)) return L.T("Working in the background|Δουλεύει στο παρασκήνιο");
            return null;
        }

        /// <summary>Why it must not be closed even when asked to, or null.</summary>
        public static string NoClose(AppGroup g, bool gaming)
        {
            if (g.Id.Lock != null || g.Id.Keep != null) return g.Id.Lock ?? g.Id.Keep;
            if (g.Front) return L.T("In use|Σε χρήση");
            if (g.HasWindow) return L.T("Has an open window|Έχει ανοιχτό παράθυρο");
            if (g.StartedGame) return L.T("It started the game that is running|Άνοιξε το παιχνίδι που τρέχει"); // some games end with it
            if (g.Id.Launcher && (g.StartedOthers || g.GameRunning || gaming)) return L.T("A game may be running|Ίσως τρέχει παιχνίδι");
            return Working(g);
        }

        /// <summary>Compressing loses nothing, so open windows are fine. What you are using is not: it would refill at once and stutter.</summary>
        public static bool CanCompress(AppGroup g, Settings s, Memory m, DateTime now, double after)
        {
            return g.Id.Lock == null && !g.Front && Working(g) == null && s.ModeOf(g.Id) != Mode.Never
                && g.Ram >= WorthCompress && !m.StillCompressed(g, now) && (now - g.IdleSince).TotalMinutes >= after;
        }

        public static bool CanClose(AppGroup g, Settings s, Memory m, DateTime now, bool gaming, double after)
        {
            return s.ModeOf(g.Id) == Mode.Close && NoClose(g, gaming) == null && g.Gain >= WorthClose
                && !m.KeepsComingBack(g.Key, now) && !m.RecentlyFailed(g.Key, now) && (now - g.HiddenSince).TotalMinutes >= after;
        }

        /// <summary>One short line about what the program is doing and what happens next.</summary>
        public static string Status(AppGroup g, Settings s, Memory m, DateTime now, bool gaming, Plan plan)
        {
            if (g.Front) return L.T("In use|Σε χρήση");
            string working = Working(g);
            if (working != null) return working;
            Mode mode = s.ModeOf(g.Id);
            string idle = L.F("Idle for {0}|Αδρανής εδώ και {0}", Fmt.Minutes(Math.Floor((now - g.IdleSince).TotalMinutes)));
            if (mode == Mode.Never) return idle + L.T(", left alone|, δεν την αγγίζω");
            long was = m.Was(g, now);
            string head = was > 0 ? L.F("Compressed from {0}|Συμπιεσμένη, ήταν {0}", Fmt.Size(was)) : idle;
            if (!s.Auto) return head;
            if (mode == Mode.Close && NoClose(g, gaming) == null && m.KeepsComingBack(g.Key, now)) return L.T("Keeps reopening, so I leave it for now|Ξανανοίγει συνέχεια, οπότε την αφήνω προς το παρόν");
            if (mode == Mode.Close && NoClose(g, gaming) == null && m.RecentlyFailed(g.Key, now)) return L.T("Would not close, so I leave it for now|Δεν έκλεισε, οπότε την αφήνω προς το παρόν");
            bool close;
            double soon = Soon(g, s, m, now, gaming, plan, out close);
            return double.IsInfinity(soon) ? head : head + L.T(close ? ", closes |, κλείνει " : ", compresses |, συμπιέζεται ") + In(soon);
        }

        /// <summary>Minutes until something happens to it by itself, infinity for never. Compressing goes first when both are due.</summary>
        public static double Soon(AppGroup g, Settings s, Memory m, DateTime now, bool gaming, Plan plan, out bool close)
        {
            double c = CanCompress(g, s, m, now, 0) ? Math.Max(0, plan.CompressAfter - (now - g.IdleSince).TotalMinutes) : double.PositiveInfinity;
            double x = CanClose(g, s, m, now, gaming, 0) ? Math.Max(0, plan.CloseAfter - (now - g.HiddenSince).TotalMinutes) : double.PositiveInfinity;
            close = x < c;
            return Math.Min(c, x);
        }

        static string In(double minutes) { return minutes <= 0 ? L.T("next|αμέσως μετά") : L.F("in {0}|σε {0}", Fmt.Minutes(Math.Ceiling(minutes))); }
    }

    public static class Fmt
    {
        public static string Size(long bytes)
        {
            double mb = bytes / 1048576.0;
            return mb >= 1000 ? (mb / 1024).ToString("0.0", L.Culture) + " GB" : Math.Round(mb).ToString("0", L.Culture) + " MB";
        }
        /// <summary>Always MB, so small differences show.</summary>
        public static string Mb(long bytes) { return (bytes >> 20).ToString("#,0", L.Culture) + " MB"; }
        public static string Minutes(double m) { return m < 1 ? L.T("less than a minute|λιγότερο από 1 λεπτό") : m < 120 ? L.F(m < 1.5 ? "{0:0} min|{0:0} λεπτό" : "{0:0} min|{0:0} λεπτά", m) : L.F("{0:0} hours|{0:0} ώρες", Math.Floor(m / 60)); }
    }
}
