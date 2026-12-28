// What opens by itself when you sign in to Windows, and the switch for it.
// The switch is Windows' own, the one that Task Manager shows: nothing is deleted, and it can be turned back here or there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RamMing
{
    public sealed class Starter
    {
        public string Name, File = "";
        public string Key;       // the program it belongs to, as in the list of apps. Null when that is unknown
        public string Why;       // the reason it has no switch here, or null
        public string Miss = ""; // what you go without while it is off
        public bool On = true, Gone; // Gone: the file is no longer there
        public string Entry, List;   // its name for Windows, and in which of Windows' lists the switch is
    }

    public sealed class Starters
    {
        public const string Everyone = "Set for everyone on this PC|Ισχύει για όλους σε αυτό το PC";

        // Tests give these a place of their own.
        public string Keys = @"Software\Microsoft\Windows\CurrentVersion";
        public string Folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        public bool Shared = true;       // also look at what is set for everyone
        public string NoSwitch;          // when nothing can be switched from here: the reason
        public Func<string, string[]> About = Native.About; // maker and product of a file

        // These run something else, so their own name and maker say nothing.
        static readonly Regex Host = new Regex(@"^(rundll32|regsvr32|cmd|conhost|powershell|pwsh|wscript|cscript|mshta|explorer|msiexec)\.exe$", RegexOptions.IgnoreCase);
        static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

        public List<Starter> Read()
        {
            List<Starter> all = new List<Starter>();
            Commands(all, Registry.CurrentUser, Registry.CurrentUser, Keys, "Run", null);
            Links(all, Registry.CurrentUser, Folder, null);
            if (Shared)
            {
                using (RegistryKey pc = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey old = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                {
                    Commands(all, pc, pc, Keys, "Run", Everyone);
                    Commands(all, old, pc, Keys, "Run32", Everyone);
                    Links(all, pc, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Everyone);
                }
            }
            return all;
        }

        void Commands(List<Starter> all, RegistryKey from, RegistryKey switches, string keys, string list, string why)
        {
            using (RegistryKey k = from.OpenSubKey(keys + @"\Run"))
            {
                if (k == null) return;
                foreach (string entry in k.GetValueNames())
                {
                    string command = k.GetValue(entry) as string;
                    if (entry == "" || entry == "Ram-Ming" || string.IsNullOrWhiteSpace(command)) continue; // for itself Ram-Ming has a switch in Settings
                    all.Add(Make(entry, entry, Target(command), list, switches, why));
                }
            }
        }

        void Links(List<Starter> all, RegistryKey switches, string folder, string why)
        {
            if (folder == "" || !Directory.Exists(folder)) return;
            foreach (string f in Directory.GetFiles(folder))
            {
                string entry = Path.GetFileName(f), to = f;
                if (entry.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    try { to = Environment.ExpandEnvironmentVariables(Shortcut.Target(f)); }
                    catch (Exception) { to = ""; } // a link that Windows cannot read either: its name is enough
                }
                all.Add(Make(entry, Path.GetFileNameWithoutExtension(f), to, "StartupFolder", switches, why));
            }
        }

        Starter Make(string entry, string plain, string file, string list, RegistryKey switches, string why)
        {
            Starter s = new Starter { Entry = entry, List = list, Name = plain, File = file, On = IsOn(switches, list, entry) };
            bool near = file.Length > 2 && file[1] == ':'; // a file on another computer is not looked up: that can take a minute
            s.Gone = near && !File.Exists(file);
            string name = near ? Path.GetFileName(file) : "";
            if (near && !(Host.IsMatch(name) && file.StartsWith(Windows, StringComparison.OrdinalIgnoreCase)))
            {
                string[] a = s.Gone ? new[] { "", "" } : About(file);
                Identity id = Rules.Identify(new Proc { Name = name, Path = file, Company = a[0], Product = a[1] });
                if (id.Key == "windows" || id.Keep != null) s.Why = id.Lock ?? id.Keep;
                else
                {
                    s.Key = id.Key;
                    if (!s.Gone) s.Name = id.Name;
                    // Security and accessibility stay on. Software for hardware may go, but you should know what it did
                    if (id.Key.StartsWith("safe:")) s.Why = id.Lock;
                    s.Miss = Without(id);
                }
            }
            s.Why = s.Why ?? L.T(why ?? NoSwitch);
            return s;
        }

        static string Without(Identity id)
        {
            if (id.Launcher) return L.T("no game updates until you open it|δεν ενημερώνονται τα παιχνίδια");
            if (id.Key == "discord") return L.T("no messages or calls until you open it|δεν έρχονται μηνύματα και κλήσεις");
            if (id.Key == "onedrive" || id.Key == "protondrive") return L.T("your files do not sync until you open it|δεν συγχρονίζονται τα αρχεία σου");
            if (id.Key.StartsWith("hw:")) return L.T("your devices may lose their settings until you open it|οι συσκευές σου ίσως χάσουν τις ρυθμίσεις τους");
            return "";
        }

        /// <summary>The program in a command. Without quotation marks Windows tries ever longer pieces, up to each space.</summary>
        public static string Target(string command)
        {
            string c = Environment.ExpandEnvironmentVariables(command).Trim();
            if (c.StartsWith("\"")) { int end = c.IndexOf('"', 1); return end < 0 ? c.Substring(1) : c.Substring(1, end - 1); }
            if (c.StartsWith("\\\\")) return c;
            for (int i = c.IndexOf(' '); i > 0; i = c.IndexOf(' ', i + 1))
            {
                string p = c.Substring(0, i);
                if (File.Exists(p)) return p;
                if (File.Exists(p + ".exe")) return p + ".exe";
            }
            int exe = c.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase);
            return exe < 0 ? c : c.Substring(0, exe + 4);
        }

        string Place(string list) { return Keys + @"\Explorer\StartupApproved\" + list; }

        /// <summary>Windows keeps twelve bytes for each: an odd first one means off, and the last eight say since when. Nothing there means on.</summary>
        bool IsOn(RegistryKey hive, string list, string entry)
        {
            using (RegistryKey k = hive.OpenSubKey(Place(list)))
            {
                byte[] b = k == null ? null : k.GetValue(entry) as byte[];
                return b == null || b.Length == 0 || (b[0] & 1) == 0;
            }
        }

        /// <summary>From the next sign-in on. What runs now keeps running.</summary>
        public void Switch(Starter s, bool on)
        {
            if (s.Why != null) throw new InvalidOperationException(s.Why);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Place(s.List)))
            {
                byte[] b = k.GetValue(s.Entry) as byte[];
                if (b == null || b.Length < 12) b = new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
                b[0] = (byte)(on ? b[0] & ~1 : b[0] | 1);
                Array.Copy(BitConverter.GetBytes(on ? 0L : DateTime.UtcNow.ToFileTimeUtc()), 0, b, 4, 8);
                k.SetValue(s.Entry, b, RegistryValueKind.Binary);
            }
            s.On = IsOn(Registry.CurrentUser, s.List, s.Entry);
        }
    }
}
