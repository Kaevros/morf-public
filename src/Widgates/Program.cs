using System;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Windows;

#if INBOX_PREVIEW
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
#endif

namespace Widgates
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (PictureInPictureHost.IsInvocation(args)) { Environment.ExitCode = PictureInPictureHost.Run(args); return; }
            if (args.Length > 0 && args[0] == NotificationBannerGuard.Argument) { Environment.ExitCode = NotificationBannerGuard.Run(args); return; }
            // Unknown/background invocations must never signal the visible capsule.
            if (args.Length != 0) { Environment.ExitCode = 2; return; }
            if (!PlatformSupport.IsSupported(Environment.OSVersion.Version))
            {
                MessageBox.Show("Morf için Windows 10 1809 (17763) veya daha yeni bir Windows sürümü gerekir.",
                    "Morf · Windows sürümü", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            RunWidget();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunWidget()
        {
            bool firstInstance;
            using (var instance = new Mutex(false, SingleInstanceActivation.MutexName, out firstInstance))
            {
                if (!firstInstance)
                {
                    if (!SingleInstanceActivation.TryActivate()) MessageBox.Show("Morf zaten çalışıyor. Panel kısayoluyla veya bildirim alanı simgesiyle açabilirsiniz.", "Morf");
                    return;
                }

                var settings = WidgetSettings.Load(WidgetSettings.DefaultPath);
                var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var window = new IslandWindow(settings, StopwatchState.DefaultPath);
                Action<string, Exception> logFault = (source, error) => LogUnhandled(source, error);
                EventHandler<System.Threading.Tasks.UnobservedTaskExceptionEventArgs> onUnobserved = (_, args) =>
                {
                    logFault("UnobservedTask", args.Exception);
                    args.SetObserved();
                };
                UnhandledExceptionEventHandler onDomainUnhandled = (_, args) =>
                {
                    logFault("AppDomain", args.ExceptionObject as Exception);
                    try { window.ShutdownTaskbarIsland(); } catch (Exception) { }
                    try { TaskbarAutoHideSession.RecoverCurrentProcess(); } catch (Exception) { }
                };
                System.Threading.Tasks.TaskScheduler.UnobservedTaskException += onUnobserved;
                AppDomain.CurrentDomain.UnhandledException += onDomainUnhandled;
                application.DispatcherUnhandledException += (_, args) =>
                {
                    logFault("Dispatcher", args.Exception);
                    try { window.ShutdownTaskbarIsland(); } catch (Exception) { }
                    try { TaskbarAutoHideSession.RecoverCurrentProcess(); } catch (Exception) { }
                };
                window.EnableShellServices();
                bool startupRead = false;
                window.ContentRendered += async (_, __) =>
                {
                    if (startupRead) return; startupRead = true;
                    try
                    {
                        bool previous = settings.StartWithWindows, configured = settings.StartupConfigured;
                        if (!await new StartupRegistration().InitializeAsync(settings)) window.ShowStartupFailure();
                        else if (previous != settings.StartWithWindows || configured != settings.StartupConfigured) settings.Save(WidgetSettings.DefaultPath);
                    }
                    catch (Exception error) { logFault("StartupInit", error); }
                };
                application.SessionEnding += (_, __) => window.AllowSessionExit();
                SingleInstanceActivation activation = null;
                try { activation = new SingleInstanceActivation(() => { if (!application.Dispatcher.HasShutdownStarted) application.Dispatcher.BeginInvoke(new Action(window.OpenFromShell)); }); }
                catch (Exception) { }
                try { application.Run(window); }
                finally
                {
                    System.Threading.Tasks.TaskScheduler.UnobservedTaskException -= onUnobserved;
                    AppDomain.CurrentDomain.UnhandledException -= onDomainUnhandled;
                    try { window.ShutdownTaskbarIsland(); } catch (Exception) { }
                    TaskbarAutoHideSession.RecoverCurrentProcess();
                    if (activation != null) activation.Dispose();
                }
            }
        }

        private static void LogUnhandled(string source, Exception error)
        {
            if (error == null) return;
            try
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Morf");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "crash.log");
                string entry = DateTime.UtcNow.ToString("O") + " [" + source + "] " + error.GetType().FullName + ": " + error.Message + "\r\n" + error.StackTrace + "\r\n---\r\n";
                if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 32768)
                    System.IO.File.WriteAllText(path, entry);
                else
                    System.IO.File.AppendAllText(path, entry);
            }
            catch (Exception) { }
        }
    }
}
