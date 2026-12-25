// A fake program for the tests. Each mode behaves like one type of real program.
// It ends by itself after 3 minutes, so that none is ever forgotten.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

class Fake : Form
{
    readonly string mode;
    static byte[] ballast;
    static System.Threading.Timer keep;

    Fake(string mode)
    {
        this.mode = mode;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(20, 20);
        Size = new Size(200, 90);
        Text = "Test";
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x11)
        {
            if (mode == "hang") Thread.Sleep(60000);
            m.Result = mode == "refuse" ? IntPtr.Zero : new IntPtr(1);
            return;
        }
        if (m.Msg == 0x16)
        {
            // zombie: agrees but stays open, as some programs do
            if (m.WParam != IntPtr.Zero && mode != "zombie") Environment.Exit(0);
            return;
        }
        base.WndProc(ref m);
    }

    [STAThread]
    static void Main(string[] a)
    {
        string mode = a.Length > 0 ? a[0] : "polite";
        string signal = "RamMingFake" + Process.GetCurrentProcess().MainModule.FileName.GetHashCode();
        if (mode == "-shutdown")
        {
            EventWaitHandle s;
            if (EventWaitHandle.TryOpenExisting(signal, out s)) s.Set();
            return;
        }
        new System.Threading.Timer(delegate { Environment.Exit(0); }, null, 180000, -1);
        ballast = new byte[60 << 20];
        for (int i = 0; i < ballast.Length; i++) ballast[i] = (byte)(i * 7 >> 5);
        // Touched all the time, otherwise Windows pushes it out when RAM is full, and the measurement changes.
        if (mode != "quiet") keep = new System.Threading.Timer(delegate { for (int i = 0; i < ballast.Length; i += 4096) ballast[i]++; }, null, 0, 100);
        if (mode == "zombie" || mode == "launcher")
        {
            // a helper without a window, as Discord and Steam have
            string exe = a.Length > 1 ? a[1] : Application.ExecutablePath;
            Process.Start(new ProcessStartInfo(exe, "nowin") { UseShellExecute = false });
        }
        if (mode == "sound")
        {
            // Plays pure silence: Windows sees it as sound, but there is nothing to hear.
            System.IO.MemoryStream m = new System.IO.MemoryStream();
            System.IO.BinaryWriter w = new System.IO.BinaryWriter(m);
            int n = 44100 * 2 * 2;
            w.Write(0x46464952); w.Write(36 + n); w.Write(0x45564157); w.Write(0x20746D66); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16);
            w.Write(0x61746164); w.Write(n); w.Write(new byte[n]);
            m.Position = 0;
            new System.Media.SoundPlayer(m).PlayLooping();
            mode = "nowin";
        }
        if (mode == "nowin") { Thread.Sleep(-1); return; }
        if (mode == "stopexe")
        {
            using (EventWaitHandle s = new EventWaitHandle(false, EventResetMode.AutoReset, signal)) s.WaitOne();
            return;
        }
        Fake f = new Fake(mode);
        if (mode == "visible" || mode == "minimized" || mode == "quiet")
        {
            if (mode == "minimized") { f.ShowInTaskbar = true; f.WindowState = FormWindowState.Minimized; }
            Application.Run(f);
            return;
        }
        IntPtr hidden = f.Handle; // there is a window, but it is not visible
        Application.Run();
    }
}
