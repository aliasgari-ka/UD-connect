using System;
using System.Diagnostics;
using System.Net;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace UnlimitedDevConnect
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool elevated;
            using (var identity = WindowsIdentity.GetCurrent())
                elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            if (args.Length == 1 && elevated)
                return WindowsIntegration.RunMaintenance(args[0]);
            if (elevated)
            {
                MessageBox.Show("برای اجرای امن هسته، برنامه را از حساب عادی و بدون گزینهٔ اجرای مدیر باز کنید.",
                    "UD connect", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            string sid;
            using (var identity = WindowsIdentity.GetCurrent()) sid = identity.User.Value;
            using (var mutex = new Mutex(false, @"Global\UnlimitedDevConnect-" + sid))
            {
                if (args.Length != 0) return WatchProxy(args, mutex);
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                {
                    MessageBox.Show("برنامه از قبل باز است.", "UD connect", MessageBoxButtons.OK, MessageBoxIcon.Information,
                        MessageBoxDefaultButton.Button1, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
                    return 0;
                }
                try
                {
                    var application = new System.Windows.Application();
                    var window = new MainWindow();
                    window.ConfigureClockPreference(ProfileStore.LoadAutoClock, ProfileStore.SaveAutoClock);
                    application.Run(window);
                }
                finally { mutex.ReleaseMutex(); }
            }
            return 0;
        }

        private static int WatchProxy(string[] args, Mutex mutex)
        {
            int pid;
            if (args.Length != 2 || args[0] != "--watch-proxy" || !int.TryParse(args[1], out pid) || pid <= 0)
                return 1;
            try
            {
                using (var parent = Process.GetProcessById(pid)) parent.WaitForExit();
            }
            catch (ArgumentException) { /* Parent already exited. */ }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { return 1; }
            try { if (!mutex.WaitOne(0)) return 0; }
            catch (AbandonedMutexException) { }
            try { WindowsIntegration.RecoverProxy(); return 0; }
            catch { return 1; }
            finally { mutex.ReleaseMutex(); }
        }
    }
}

