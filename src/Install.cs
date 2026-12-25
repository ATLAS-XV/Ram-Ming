// Puts Ram-Ming in its place and takes it away again. For one person only, so it needs no administrator.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace RamMing
{
    public sealed class Installer
    {
        public string Folder, Menu, SettingsFolder;  // the program, its entry in the Start menu, what it remembers
        public string Keys;                          // where in the registry, below "current user"
        public string Signal;                        // exists while Ram-Ming runs. With "-quit" behind it: asks it to stop

        public string App { get { return Path.Combine(Folder, "Ram-Ming.exe"); } }
        public string Remover { get { return Path.Combine(Folder, "Uninstall.exe"); } }
        public string Licence { get { return Path.Combine(Folder, "LICENSE.txt"); } }
        public string Link { get { return Path.Combine(Menu, "Ram-Ming.lnk"); } }
        string Entry { get { return Keys + @"\Uninstall\Ram-Ming"; } }

        public static Installer Real()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new Installer { Folder = Path.Combine(local, "Programs", "Ram-Ming"), Menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs), SettingsFolder = Path.Combine(local, "Ram-Ming"), Keys = @"Software\Microsoft\Windows\CurrentVersion", Signal = "Local\\Ram-Ming" };
        }

        /// <summary>For tests: everything below one folder and in a registry key of its own.</summary>
        public static Installer Trial(string folder)
        {
            return new Installer { Folder = Path.Combine(folder, "Program"), Menu = Path.Combine(folder, "Menu"), SettingsFolder = Path.Combine(folder, "Settings"), Keys = @"Software\Ram-Ming-test", Signal = "Local\\Ram-Ming-test" };
        }

        /// <summary>The installed version, or null.</summary>
        public string Installed
        {
            get
            {
                if (!File.Exists(App)) return null;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Entry)) return (k == null ? null : k.GetValue("DisplayVersion") as string) ?? "?";
            }
        }

        public bool Running
        {
            get
            {
                EventWaitHandle e;
                try { if (!EventWaitHandle.TryOpenExisting(Signal, out e)) return false; }
                catch (UnauthorizedAccessException) { return true; }
                e.Dispose();
                return true;
            }
        }

        /// <summary>Asks a running Ram-Ming to stop, wherever it was started from. False when it is still there.</summary>
        public bool Quit(int wait)
        {
            if (!Running) return true;
            EventWaitHandle e;
            try { if (EventWaitHandle.TryOpenExisting(Signal + "-quit", out e)) using (e) e.Set(); }
            catch (UnauthorizedAccessException) { return false; }
            for (int t = 0; t < wait; t += 100) { Thread.Sleep(100); if (!Running) return true; }
            return false;
        }

        /// <summary>Tries for a few seconds: the program may be on its way out, or an antivirus may be reading the file.</summary>
        static void Patiently(Action a)
        {
            for (int tries = 0; ; tries++)
            {
                try { a(); return; }
                catch (Exception ex) { if (tries == 20 || !(ex is IOException || ex is UnauthorizedAccessException)) throw; }
                Thread.Sleep(250);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileEx(string from, string to, uint how);

        /// <summary>Written whole under another name first, so that a power cut cannot leave half a program. Windows refuses the swap while the old one still runs.</summary>
        static void Put(string to, Action<Stream> write)
        {
            string fresh = to + ".new";
            using (FileStream s = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None)) write(s);
            try { Patiently(delegate { if (!MoveFileEx(fresh, to, 1 | 8)) throw new IOException(to + "\n" + new Win32Exception().Message); }); }
            catch (Exception) { File.Delete(fresh); throw; }
        }

        public void Install(Stream app, Stream licence, string self, string version, string page)
        {
            Directory.CreateDirectory(Folder);
            Put(App, app.CopyTo);
            Put(Licence, licence.CopyTo);
            using (FileStream me = new FileStream(self, FileMode.Open, FileAccess.Read, FileShare.Read)) Put(Remover, me.CopyTo);
            Directory.CreateDirectory(Menu);
            Shortcut.Write(Link, App, "Makes room in RAM");
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Entry))
            {
                k.SetValue("DisplayName", "Ram-Ming");
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", "ATLAS-XV");
                k.SetValue("DisplayIcon", App);
                k.SetValue("InstallLocation", Folder);
                k.SetValue("UninstallString", "\"" + Remover + "\" --uninstall");
                if (page != "") k.SetValue("URLInfoAbout", page);
                k.SetValue("EstimatedSize", (int)((new FileInfo(App).Length + new FileInfo(Remover).Length) / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            // whoever let another copy start with Windows wants this one to do it from now on. Nobody gets it without having asked
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Keys + @"\Run", true)) if (k != null && k.GetValue("Ram-Ming") is string) k.SetValue("Ram-Ming", "\"" + App + "\" --tray");
        }

        /// <summary>Takes away only what Install put there. The program goes first: if that fails, everything stays as it was.</summary>
        public void Uninstall(bool settingsToo)
        {
            if (Directory.Exists(Folder)) { Patiently(delegate { File.Delete(App); }); File.Delete(Licence); }
            if (Directory.Exists(Menu)) File.Delete(Link);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Keys + @"\Run", true))
            {
                string run = k == null ? null : k.GetValue("Ram-Ming") as string;
                if (run != null && run.StartsWith("\"" + App + "\"", StringComparison.OrdinalIgnoreCase)) k.DeleteValue("Ram-Ming", false);
            }
            Registry.CurrentUser.DeleteSubKeyTree(Entry, false);
            if (settingsToo && Directory.Exists(SettingsFolder))
            {
                string f = Path.Combine(SettingsFolder, "settings.txt");
                File.Delete(f);
                File.Delete(f + ".new");
                RemoveIfEmpty(SettingsFolder);
            }
        }

        static void RemoveIfEmpty(string folder) { if (Directory.GetFileSystemEntries(folder).Length == 0) Directory.Delete(folder); }

        /// <summary>The last file is the remover itself. Windows does not delete a running program, so its own command line does it a moment later.</summary>
        public void Sweep(string self)
        {
            if (!Directory.Exists(Folder)) return;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(Remover), StringComparison.OrdinalIgnoreCase)) { File.Delete(Remover); RemoveIfEmpty(Folder); return; }
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.System);
            ProcessStartInfo p = new ProcessStartInfo(Path.Combine(windows, "cmd.exe"), "/d /v:off /c \"for /l %i in (1,1,15) do @if exist \"%RAMMING%\\Uninstall.exe\" (\"" + Path.Combine(windows, "ping.exe") + "\" -n 2 127.0.0.1 >nul & del /f /q \"%RAMMING%\\Uninstall.exe\" 2>nul) & rmdir \"%RAMMING%\"\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = windows };
            p.EnvironmentVariables["RAMMING"] = Folder;
            using (Process.Start(p)) { }
        }

        public void Open(string args) { using (Process.Start(new ProcessStartInfo(App, args) { UseShellExecute = false, WorkingDirectory = Folder })) { } }
    }

    /// <summary>An entry in the Start menu, made by Windows itself so that any folder name works.</summary>
    static class Shortcut
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, uint flags);
            void GetIDList(out IntPtr id);
            void SetIDList(IntPtr id);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        public static void Write(string link, string target, string text)
        {
            object o = new ShellLink();
            try
            {
                IShellLink l = (IShellLink)o;
                l.SetPath(target);
                l.SetWorkingDirectory(Path.GetDirectoryName(target));
                l.SetDescription(text);
                ((IPersistFile)o).Save(link, true);
            }
            finally { Marshal.ReleaseComObject(o); }
        }

        public static string Target(string link)
        {
            object o = new ShellLink();
            try
            {
                ((IPersistFile)o).Load(link, 0);
                StringBuilder s = new StringBuilder(1024);
                ((IShellLink)o).GetPath(s, s.Capacity, IntPtr.Zero, 4); // 4: as written, without looking it up
                return s.ToString();
            }
            finally { Marshal.ReleaseComObject(o); }
        }
    }
}
