using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Widgates
{
    // Explicit native mode: opens only the test's own WPF windows and optionally
    // attaches to the isolated browser's exact marked fixture. No owner settings.
    internal static class NativePipChecks
    {
        private const string Token = "0123456789abcdef0123456789abcdef";
        internal static async Task RunAsync(string output, uint pid)
        {
            var message = new PipMessage { Type = "status", Session = Token, BrowserProcess = pid, NativePlayer = true, Open = true,
                Title = "Morf video fixture", CanSeek = true, Duration = 60, Position = 10, CanNext = true };
            PictureInPictureSurface source = pid == 0 ? null : await PictureInPictureSurface.FindAsync(message, () => true);
            if (pid != 0) Check(source != null, "The isolated browser's session-marked surface is identified with public UIA");
            IntPtr originalHandle = source == null ? IntPtr.Zero : source.Source;
            RectI original; GetWindowRect(originalHandle, out original);
            int commands = 0;
            var window = new PictureInPictureWindow(Token, source, (command, value) => { commands++; return Task.FromResult(true); });
            var other = new Window { Width = 200, Height = 100, Left = 850, Top = 80, Title = "Morf test outside area", ShowInTaskbar = false };
            try
            {
                window.Left = 60; window.Top = 60; window.Update(message, 10); window.Show(); window.Activate();
                await Task.Delay(350);
                Check(!window.ControlsVisible && !window.HidePending, "Native controls and their timer start idle and hidden");
                var surface = (Grid)window.Content;
                surface.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent });
                Check(!window.ControlsVisible && commands == 0, "Passing the mouse over video reveals no controls and sends no playback command");
                if (source != null) Capture(window, Path.Combine(output, "clean.png"));
                surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                await Task.Delay(150);
                Check(window.ControlsVisible && window.HidePending && commands == 0, "First video click reveals controls without pausing playback");
                if (source != null) Capture(window, Path.Combine(output, "controls.png"));
                surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                Check(!window.ControlsVisible && !window.HidePending && commands == 0, "Second video click hides controls without pausing playback");
                var rewind = (Button)typeof(PictureInPictureWindow).GetField("backward", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                window.Update(message, 15);
                Check((string)rewind.ToolTip == "15 saniye geri" && AutomationProperties.GetName(rewind) == (string)rewind.ToolTip,
                    "The seek tooltip and accessible name follow the configured interval");
                window.RevealControls();
                await Task.Delay(3100);
                Check(!window.ControlsVisible && !window.HidePending, "Controls automatically hide after three seconds and stop their timer");
                window.RevealControls(); await Task.Delay(1800); window.RestartHide(); await Task.Delay(1500);
                Check(window.ControlsVisible, "Interacting with controls extends their visibility");
                other.Show(); other.Activate(); await Task.Delay(150);
                Check(!window.ControlsVisible && !window.HidePending, "Focusing an outside test window hides the controls immediately");
                other.Close(); window.Activate(); window.RevealControls();
                var play = (Button)typeof(PictureInPictureWindow).GetField("play", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(commands == 1, "The explicit play button sends exactly one playback command");
                var handle = new WindowInteropHelper(window).Handle;
                MonitorCatalog.PlacePictureInPicture(window, handle, 9.0 / 16);
                RectI portrait;
                Check(GetWindowRect(handle, out portrait) && Math.Abs((portrait.Right - portrait.Left) - (portrait.Bottom - portrait.Top) * 9.0 / 16) <= 1
                    && Array.Exists(MonitorCatalog.All(), monitor => monitor.Work.Contains(new Rect(portrait.Left, portrait.Top, portrait.Right - portrait.Left, portrait.Bottom - portrait.Top))),
                    "A portrait PiP window fits within the monitor work area at its original aspect ratio");
                window.CloseSilently();
                RectI restored; GetWindowRect(originalHandle, out restored);
                if (source != null) Check(restored.Left == original.Left && restored.Top == original.Top, "Closing the native window restores the browser source placement");
                Check(!window.HidePending, "Closing removes the pending hide timer");
                Console.WriteLine(source == null ? "Native PiP: WPF without a browser source; programmatic input." : "Native PiP: actual WPF/DWM with a browser fixture; programmatic input.");
            }
            finally { window.CloseSilently(); other.Close(); if (source != null) source.Dispose(); }
        }
        private static void Capture(Window window, string path)
        {
            IntPtr awareness = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try
            {
                var hwnd = new WindowInteropHelper(window).Handle; DwmFlush(); RectI rect; GetWindowRect(hwnd, out rect);
                if (GetAncestor(WindowFromPoint(new PointI { X = (rect.Left + rect.Right) / 2, Y = (rect.Top + rect.Bottom) / 2 }), 2) != hwnd)
                    throw new InvalidOperationException("Own preview is occluded; capture refused.");
                // Capture only the verified test window. Include the separate control
                // popup, which is composed above the browser DWM thumbnail.
                IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, rect.Right - rect.Left, rect.Bottom - rect.Top);
                IntPtr old = SelectObject(memory, bitmap);
                try
                {
                    if (!BitBlt(memory, 0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top, screen, rect.Left, rect.Top, 0x40CC0020)) throw new InvalidOperationException("Own-window capture failed.");
                    var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                    using (var file = File.Create(path)) encoder.Save(file);
                }
                finally { SelectObject(memory, old); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(IntPtr.Zero, screen); }
            }
            finally { SetThreadDpiAwarenessContext(awareness); }
        }
        private static void Check(bool value, string text) { if (!value) throw new InvalidOperationException(text); Console.WriteLine("PASS " + text); }
        [StructLayout(LayoutKind.Sequential)] private struct RectI { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct PointI { internal int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RectI rect);
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(PointI point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sx, int sy, uint operation);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    }
}
