using System;
using System.Threading;
using System.Windows.Forms;

namespace CmdOps;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Only one panel at a time. "Local\" = per Windows session.
        using var mutex = new Mutex(false, @"Local\CmdOps");
        if (!TryAcquire(mutex)) return;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Fail(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail(e.ExceptionObject as Exception);

        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        Lang.Set(PanelState.Load(baseDir).Language ?? Lang.FromWindows());
        Application.Run(new PanelForm(baseDir, Settings.Load(baseDir)));
        mutex.ReleaseMutex();
    }

    static bool TryAcquire(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; } // the previous run crashed; the mutex is ours now
    }

    static void Fail(Exception? ex)
    {
        MessageBox.Show("CmdOps error: " + ex?.Message, "CmdOps", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Environment.Exit(1);
    }
}
