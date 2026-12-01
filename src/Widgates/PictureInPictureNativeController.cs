using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class PictureInPictureNativeController : IDisposable
    {
        private readonly Dispatcher dispatcher;
        private readonly Func<string, string, double, Task<bool>> send;
        private readonly WinEvent callback;
        private PictureInPictureWindow window;
        private PipMessage latest;
        private string session, failedSession;
        private int generation, seconds;
        private IntPtr hook, source;
        private bool disposed;
        internal string Failure { get; private set; }
        internal event Action FailureChanged;
        internal PictureInPictureNativeController(Dispatcher ui, Func<string, string, double, Task<bool>> command)
        { dispatcher = ui; send = command; callback = OnDestroyed; }

        internal void Track(PipMessage message, bool enabled, int seekSeconds)
        {
            if (disposed) return;
            latest = message; seconds = seekSeconds;
            if (!enabled || message == null || message.Session != failedSession) { Failure = null; failedSession = null; }
            string token = enabled && message != null && message.NativePlayer && message.Open ? message.Session : null;
            if (session == token)
            {
                if (window != null) { window.Update(message, seconds); if (message.Focus) window.Activate(); }
                return;
            }
            Stop(); session = token;
            if (token != null) OpenAsync(message, generation);
        }
        private async void OpenAsync(PipMessage message, int version)
        {
            PictureInPictureSurface surface = null;
            try
            {
                surface = await PictureInPictureSurface.FindAsync(message, () => !disposed && version == generation);
                if (disposed || version != generation) { if (surface != null) surface.Dispose(); return; }
                if (surface == null) throw new InvalidOperationException("Video surface unavailable.");
                source = surface.Source;
                hook = SetWinEventHook(0x8001, 0x8001, IntPtr.Zero, callback, message.BrowserProcess, 0, 0);
                if (hook == IntPtr.Zero) throw new InvalidOperationException("Video events unavailable.");
                var player = new PictureInPictureWindow(message.Session, surface, (action, value) => send(message.Session, action, value));
                window = player;
                player.Closed += (_, __) => { if (ReferenceEquals(window, player)) { window = null; Unhook(); } };
                player.Update(latest, seconds);
                player.Show();
            }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is COMException || error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception)) throw;
                if (surface != null) surface.Dispose();
                if (version != generation || disposed) return;
                var failed = window; window = null; if (failed != null) failed.CloseSilently(); Unhook();
                failedSession = message.Session;
                Failure = "Yerel video penceresi açılamadı. Tarayıcı denetimleri kullanılabilir.";
                if (FailureChanged != null) FailureChanged();
            }
            if (version == generation && !disposed && window == null) await send(message.Session, "native-fallback", 0);
        }
        internal bool Focus(string token)
        { if (window == null || session != token) return false; window.Activate(); return true; }
        private void OnDestroyed(IntPtr eventHook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (eventHook != hook || hwnd != source || obj != 0 || child != 0) return;
            int version = generation;
            if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(new Action(() => { if (version == generation) Stop(); }));
        }
        private void Unhook() { if (hook != IntPtr.Zero) UnhookWinEvent(hook); hook = source = IntPtr.Zero; }
        private void Stop()
        { generation++; Unhook(); var old = window; window = null; if (old != null) old.CloseSilently(); }
        public void Dispose() { if (disposed) return; disposed = true; Stop(); }
        private delegate void WinEvent(IntPtr hook, uint type, IntPtr window, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    }
}
