// What changes when Ram-Ming is installed from the Microsoft Store: starting with Windows goes through Windows' own switch.
// These methods are only called inside a package, so the Windows libraries behind them are not even loaded otherwise.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Services.Store;

namespace RamMing
{
    static class Pack
    {
        const string Task = "RamMing"; // the same name as in AppxManifest.xml

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int len, StringBuilder name);

        public static readonly bool On = Inside();
        static bool Inside() { int n = 0; return GetCurrentPackageFullName(ref n, null) == 122; } // 122: there is a name, but no room given for it

        static T Wait<T>(IAsyncOperation<T> op, int seconds)
        {
            for (int i = 0; op.Status == AsyncStatus.Started && i < seconds * 200; i++) Thread.Sleep(5);
            if (op.Status == AsyncStatus.Started) throw new TimeoutException(L.T("Windows did not answer|Τα Windows δεν απάντησαν"));
            return op.GetResults();
        }

        /// <summary>Asks Windows from a thread of its own, so that the window's thread can never block the answer.</summary>
        static T Aside<T>(Func<T> f)
        {
            T result = default(T);
            Exception bad = null;
            Thread t = new Thread(() => { try { result = f(); } catch (Exception e) { bad = e; } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            t.Join();
            if (bad != null) throw new InvalidOperationException(bad.Message, bad);
            return result;
        }

        /// <summary>True when Windows started us at sign-in, so no window should open.</summary>
        public static bool StartedByWindows()
        {
            IActivatedEventArgs a = AppInstance.GetActivatedEventArgs();
            return a != null && a.Kind == ActivationKind.StartupTask;
        }

        // ---- new versions, from the Microsoft Store
        [ComImport, Guid("3E68D4BD-7135-4D10-8018-9FB6D9F33FA1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithWindow { void Initialize(IntPtr window); }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int RegisterApplicationRestart(string arguments, int flags);
        static IReadOnlyList<StorePackageUpdate> found;

        /// <summary>After a new version is installed, Windows starts us again, hidden. Not after a crash, a hang or a restart of the computer.</summary>
        public static void ComeBackAfterUpdate() { RegisterApplicationRestart("--tray", 1 | 2 | 8); }

        public static bool LookForUpdate()
        {
            found = Wait(StoreContext.GetDefault().GetAppAndOptionalStorePackageUpdatesAsync(), 60);
            return found.Count > 0;
        }

        /// <summary>Windows shows its own question and progress over our window.</summary>
        public static void InstallUpdate(IntPtr window, Action<bool> done)
        {
            StoreContext c = StoreContext.GetDefault();
            ((IInitializeWithWindow)(object)c).Initialize(window);
            IAsyncOperationWithProgress<StorePackageUpdateResult, StorePackageUpdateStatus> op = c.RequestDownloadAndInstallStorePackageUpdatesAsync(found);
            op.Completed = (o, status) => done(status == AsyncStatus.Completed && o.GetResults().OverallState == StorePackageUpdateState.Completed);
        }

        static bool IsOn(StartupTaskState s) { return s == StartupTaskState.Enabled || s == StartupTaskState.EnabledByPolicy; }

        public static bool Boot { get { return Aside(() => IsOn(Wait(StartupTask.GetAsync(Task), 3).State)); } }

        /// <summary>False when Windows does not allow the change, because you or an administrator switched it off there.</summary>
        public static bool SetBoot(bool on)
        {
            return Aside(() =>
            {
                StartupTask t = Wait(StartupTask.GetAsync(Task), 3);
                if (on) return IsOn(t.State) || IsOn(Wait(t.RequestEnableAsync(), 10));
                t.Disable();
                return !IsOn(t.State);
            });
        }
    }
}
