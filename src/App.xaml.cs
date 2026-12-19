using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using ShopDesk.Core;

namespace ShopDesk
{
    public partial class App : Application
    {
        private Mutex _single;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _single = new Mutex(true, @"Local\ShopDesk.SingleInstance", out bool first);
            if (!first)
            {
                // Already open in this Windows account: just bring that window forward.
                NativeBringToFront();
                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnUiError;
            AppDomain.CurrentDomain.UnhandledException += (s, a) => Log.Error("Unhandled", a.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, a) => { Log.Error("Task", a.Exception); a.SetObserved(); };

            try
            {
                Paths.Ensure();
                Db.Init();
            }
            catch (Exception ex)
            {
                Log.Error("Startup", ex);
                MessageBox.Show(AppInfo.Name + " തുടങ്ങാൻ കഴിഞ്ഞില്ല.\n\n" + ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            Log.Info("Started " + typeof(App).Assembly.GetName().Version);
            var w = new MainWindow();
            MainWindow = w;
            w.Show();
        }

        private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Error("UI", e.Exception);
            e.Handled = true;
            try { Ui.Info("ക്ഷമിക്കണം, ഒരു പ്രശ്നം ഉണ്ടായി", "ഒരു തകരാർ സംഭവിച്ചു. വീണ്ടും ശ്രമിക്കുക.\n\n" + e.Exception.Message); } catch { }
        }

        private static void NativeBringToFront()
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("ShopDesk"))
                {
                    if (p.Id == Environment.ProcessId || p.SessionId != System.Diagnostics.Process.GetCurrentProcess().SessionId) continue;
                    var h = p.MainWindowHandle;
                    if (h != IntPtr.Zero) { ShowWindow(h, 9); SetForegroundWindow(h); }
                }
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);

        protected override void OnExit(ExitEventArgs e)
        {
            try { _single?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
