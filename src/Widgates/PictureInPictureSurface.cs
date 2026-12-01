using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace Widgates
{
    // DWM composites the browser's existing video surface. No frame readback,
    // second decoder, capture loop or browser-window style modification.
    internal sealed class PictureInPictureSurface : IDisposable
    {
        internal IntPtr Source { get; private set; }
        private readonly uint process;
        private RectI original, video;
        private IntPtr thumbnail;
        private bool moved, disposed;
        internal double Ratio { get { return (double)(video.Right - video.Left) / Math.Max(1, video.Bottom - video.Top); } }
        private PictureInPictureSurface(IntPtr source, uint pid, RectI bounds, RectI area)
        { Source = source; process = pid; original = bounds; video = area; }

        internal static string Marker(string session)
        {
            using (var hash = SHA256.Create()) return "morf-pip-" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(session))).Replace("-", "").ToLowerInvariant() + "-surface";
        }
        internal static async Task<PictureInPictureSurface> FindAsync(PipMessage message, Func<bool> current)
        {
            if (message == null || !message.NativePlayer || !message.Open || message.BrowserProcess == 0 || !PictureInPictureProtocol.ValidSession(message.Session)) return null;
            string marker = Marker(message.Session);
            for (int attempt = 0; attempt < 5 && current(); attempt++)
            {
                var match = await Task.Run(() => Find(message.BrowserProcess, marker, current));
                if (match != null) return current() ? match : null;
                if (attempt < 4) await Task.Delay(200);
            }
            return null;
        }
        private static PictureInPictureSurface Find(uint pid, string marker, Func<bool> current)
        {
            PictureInPictureSurface match = null;
            EnumWindows((window, ignored) =>
            {
                if (!current()) return false;
                if (!Candidate(window, pid)) return true;
                try
                {
                    var root = AutomationElement.FromHandle(window);
                    if (root == null) return true;
                    var element = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, marker));
                    if (element == null) return true;
                    RectI bounds; if (!GetWindowRect(window, out bounds)) return true;
                    var area = element.Current.BoundingRectangle;
                    // UIA uses physical pixels. Reject stale/emulated geometry rather
                    // than cropping a guessed title-bar height or another window.
                    if (area.IsEmpty || area.Width < 80 || area.Height < 45 || area.Left < bounds.Left || area.Top < bounds.Top
                        || area.Right > bounds.Right + 2 || area.Bottom > bounds.Bottom + 2) return true;
                    match = new PictureInPictureSurface(window, pid, bounds, new RectI {
                        Left = (int)Math.Round(area.Left - bounds.Left), Top = (int)Math.Round(area.Top - bounds.Top),
                        Right = (int)Math.Round(area.Right - bounds.Left), Bottom = (int)Math.Round(area.Bottom - bounds.Top) });
                    return false;
                }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }
                catch (COMException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (System.ComponentModel.Win32Exception) { }
                return true;
            }, IntPtr.Zero);
            return match;
        }
        internal void Attach(IntPtr destination)
        {
            if (disposed || !Candidate(Source, process)) throw new InvalidOperationException("Video window is unavailable.");
            int error = DwmRegisterThumbnail(destination, Source, out thumbnail);
            if (error < 0) Marshal.ThrowExceptionForHR(error);
            if (!Resize(destination)) throw new InvalidOperationException("Video composition is unavailable.");
            // Keep the real browser window alive and out of the pointer path. Its
            // original placement is restored on every normal detach/failure.
            var monitors = MonitorCatalog.All();
            if (monitors.Length == 0) throw new InvalidOperationException("Display placement is unavailable.");
            int x = (int)monitors.Min(monitor => monitor.Bounds.Left) - (original.Right - original.Left) - 64;
            int y = (int)monitors.Min(monitor => monitor.Bounds.Top) - (original.Bottom - original.Top) - 64;
            if (!SetWindowPos(Source, IntPtr.Zero, x, y, 0, 0, 0x15)) throw new InvalidOperationException("Video window could not be placed.");
            moved = true;
        }
        internal bool Resize(IntPtr destination)
        {
            if (disposed || thumbnail == IntPtr.Zero) return false;
            RectI bounds; if (!GetClientRect(destination, out bounds)) return false;
            int width = bounds.Right, height = bounds.Bottom;
            if (width <= 0 || height <= 0) return true; // No destination area while minimized or between layouts.
            int fittedWidth = Math.Min(width, (int)Math.Round(height * Ratio));
            int fittedHeight = Math.Min(height, (int)Math.Round(width / Ratio));
            bounds.Left = (width - fittedWidth) / 2; bounds.Top = (height - fittedHeight) / 2;
            bounds.Right = bounds.Left + fittedWidth; bounds.Bottom = bounds.Top + fittedHeight;
            var props = new ThumbnailProperties { Flags = 1 | 2 | 4 | 8 | 16, Destination = bounds, Source = video, Opacity = 255, Visible = true, ClientOnly = false };
            int error = DwmUpdateThumbnailProperties(thumbnail, ref props);
            return error >= 0;
        }
        internal void Dispose(bool restore)
        {
            if (disposed) return; disposed = true;
            if (thumbnail != IntPtr.Zero) { DwmUnregisterThumbnail(thumbnail); thumbnail = IntPtr.Zero; }
            if (restore && moved && Candidate(Source, process))
                SetWindowPos(Source, IntPtr.Zero, original.Left, original.Top, 0, 0, 0x15);
        }
        public void Dispose() { Dispose(true); }
        private static bool Candidate(IntPtr window, uint expected)
        { uint pid; return window != IntPtr.Zero && IsWindowVisible(window) && GetWindowThreadProcessId(window, out pid) != 0 && pid == expected && (GetWindowLong(window, -20) & 8) != 0; }
        [StructLayout(LayoutKind.Sequential)] private struct RectI { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct ThumbnailProperties {
            internal uint Flags; internal RectI Destination, Source; internal byte Opacity;
            [MarshalAs(UnmanagedType.Bool)] internal bool Visible;
            [MarshalAs(UnmanagedType.Bool)] internal bool ClientOnly;
        }
        private delegate bool WindowCallback(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RectI rect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out RectI rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
        [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties props);
        [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    }
}
