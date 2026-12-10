using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Widgates
{
    internal static partial class TaskbarNativeShell
    {
        private static void CopyTrayIcons(IntPtr window, List<TrayAction> items, CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested || !IsOverflowWindow(window)) return;
            var visible = items.FindAll(entry => IsTrayCellVisible(window, entry.Bounds));
            if (visible.Count == 0) return;
            Rect region;
            var pixels = CaptureTraySurface(window, out region);
            if (pixels == null) return;
            int width = (int)region.Width, height = (int)region.Height;
            foreach (var entry in visible)
            {
                if (cancellation.IsCancellationRequested) return;
                if (IsTrayCellVisible(window, entry.Bounds))
                    entry.Item.Icon = CropTrayIcon(pixels, width * 4, height,
                        new Rect(entry.Bounds.X - region.Left, entry.Bounds.Y - region.Top, entry.Bounds.Width, entry.Bounds.Height));
            }
        }

        internal static bool IsTrayCellVisible(IntPtr window, Rect cell)
        {
            if (window == IntPtr.Zero || cell.IsEmpty || cell.Width < 8 || cell.Height < 8) return false;
            for (int step = 1; step <= 3; step++)
            {
                if (!TrayOwnsPoint(window, cell.Left + cell.Width * step / 4, cell.Top + cell.Height * step / 4)
                    || !TrayOwnsPoint(window, cell.Left + cell.Width * step / 4, cell.Bottom - cell.Height * step / 4)) return false;
            }
            return true;
        }

        private static bool TrayOwnsPoint(IntPtr window, double x, double y)
        {
            return GetAncestor(WindowFromPoint(new TrayPoint { X = (int)x, Y = (int)y }), 2) == window;
        }

        internal static byte[] CaptureTraySurface(IntPtr window, out Rect bounds)
        {
            bounds = Rect.Empty;
            NativeTrayRect region;
            if (!IsWindowVisible(window) || !GetTrayWindowRect(window, out region)) return null;
            int width = region.Right - region.Left, height = region.Bottom - region.Top;
            if (width < 8 || height < 8 || width > 2048 || height > 2048) return null;
            // Explorer composes the XAML tray separately from the window print surface.
            var pixels = ReadComposedPixels(region.Left, region.Top, width, height);
            NativeTrayRect after;
            if (pixels == null || !IsWindowVisible(window) || !GetTrayWindowRect(window, out after) || !after.Equals(region)) return null;
            bounds = new Rect(region.Left, region.Top, width, height);
            return pixels;
        }

        private static byte[] ReadComposedPixels(int x, int y, int width, int height)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return null;
            IntPtr graphics = IntPtr.Zero, bitmap = IntPtr.Zero, previous = IntPtr.Zero;
            var info = new TrayBitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
            try
            {
                graphics = CreateCompatibleDC(screen);
                if (graphics == IntPtr.Zero) return null;
                IntPtr bits;
                bitmap = CreateDIBSection(graphics, ref info, 0, out bits, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) return null;
                previous = SelectObject(graphics, bitmap);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return null;
                if (!BitBlt(graphics, 0, 0, width, height, screen, x, y, 0x40CC0020) || !GdiFlush()) return null;
                var pixels = new byte[width * height * 4];
                Marshal.Copy(bits, pixels, 0, pixels.Length);
                return pixels;
            }
            finally
            {
                if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(graphics, previous);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                if (graphics != IntPtr.Zero) DeleteDC(graphics);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        internal static BitmapSource CropTrayIcon(byte[] surface, int stride, int height, Rect cell)
        {
            if (cell.IsEmpty || cell.Width < 8 || cell.Height < 8) return null;
            int size = (int)Math.Min(128, Math.Floor(Math.Min(cell.Width, cell.Height) * 0.76));
            int left = (int)Math.Round(cell.X + (cell.Width - size) / 2);
            int top = (int)Math.Round(cell.Y + (cell.Height - size) / 2);
            if (left < 0 || top < 0 || left + size > stride / 4 || top + size > height) return null;

            // Use the median of the corners so a highlight or a mark on one edge cannot tint the whole icon.
            int[] corners = { top * stride + left * 4, top * stride + (left + size - 1) * 4,
                (top + size - 1) * stride + left * 4, (top + size - 1) * stride + (left + size - 1) * 4 };
            var background = new byte[3];
            for (int channel = 0; channel < background.Length; channel++)
            {
                var values = Array.ConvertAll(corners, corner => surface[corner + channel]);
                Array.Sort(values);
                background[channel] = (byte)((values[1] + values[2]) / 2);
            }
            var icon = new byte[size * size * 4];
            int painted = 0;
            int firstColumn = size, firstRow = size, lastColumn = -1, lastRow = -1;
            int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
            for (int row = 0; row < size; row++)
            {
                for (int column = 0; column < size; column++)
                {
                    int pixel = (top + row) * stride + (left + column) * 4;
                    byte b = surface[pixel], g = surface[pixel + 1], r = surface[pixel + 2];
                    int distance = Math.Max(Math.Abs(b - background[0]),
                        Math.Max(Math.Abs(g - background[1]), Math.Abs(r - background[2])));
                    if (distance <= 10) continue;
                    int destination = (row * size + column) * 4;
                    icon[destination] = b;
                    icon[destination + 1] = g;
                    icon[destination + 2] = r;
                    icon[destination + 3] = (byte)Math.Min(255, distance * 6);
                    if (r < minR) minR = r; if (r > maxR) maxR = r;
                    if (g < minG) minG = g; if (g > maxG) maxG = g;
                    if (b < minB) minB = b; if (b > maxB) maxB = b;
                    firstColumn = Math.Min(firstColumn, column);
                    firstRow = Math.Min(firstRow, row);
                    lastColumn = Math.Max(lastColumn, column);
                    lastRow = Math.Max(lastRow, row);
                    painted++;
                }
            }
            int spread = Math.Max(maxR - minR, Math.Max(maxG - minG, maxB - minB));
            if (painted < size / 2 || (painted > size * size * 0.96 && spread < 10)) return null;
            int inkWidth = lastColumn - firstColumn + 1, inkHeight = lastRow - firstRow + 1;
            int padding = Math.Max(1, size / 18);
            int canvas = Math.Max(size * 2 / 3, Math.Max(inkWidth, inkHeight)) + 2 * padding;
            var centered = new byte[canvas * canvas * 4];
            int offset = (canvas * ((canvas - inkHeight) / 2) + (canvas - inkWidth) / 2) * 4;
            for (int row = 0; row < inkHeight; row++)
                Buffer.BlockCopy(icon, ((firstRow + row) * size + firstColumn) * 4,
                    centered, offset + row * canvas * 4, inkWidth * 4);
            var result = BitmapSource.Create(canvas, canvas, 96, 96, PixelFormats.Bgra32, null, centered, canvas * 4);
            result.Freeze();
            return result;
        }

        // Keep the desktop visually unchanged during the user-requested tray read. The
        // click-through cover is excluded from the composed pixels used to read Explorer.
        internal sealed class TrayCaptureCover : IDisposable
        {
            private readonly HwndSource source;

            private TrayCaptureCover(HwndSource source) { this.source = source; }

            internal static TrayCaptureCover TryShow(Rect region)
            {
                if (Environment.OSVersion.Version.Build < 19041 || region.IsEmpty) return null;
                int x = (int)region.Left, y = (int)region.Top, width = (int)region.Width, height = (int)region.Height;
                if (width < 1 || height < 1 || (long)width * height > 24000000) return null;
                TrayCaptureCover cover = null;
                try
                {
                    var pixels = ReadComposedPixels(x, y, width, height);
                    if (pixels == null) return null;
                    var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
                    image.Freeze();
                    var parameters = new HwndSourceParameters("Morf tray capture")
                    {
                        PositionX = x, PositionY = y, Width = width, Height = height,
                        WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                        ExtendedWindowStyle = 0x080000a8, // NOACTIVATE, TOOLWINDOW, TRANSPARENT, TOPMOST
                        UsesPerPixelOpacity = true
                    };
                    var source = new HwndSource(parameters);
                    cover = new TrayCaptureCover(source);
                    if (!SetWindowDisplayAffinity(source.Handle, 0x11)) // WDA_EXCLUDEFROMCAPTURE
                    {
                        cover.Dispose();
                        return null;
                    }
                    source.RootVisual = new Image { Source = image, Stretch = Stretch.Fill, IsHitTestVisible = false };
                    if (cover.Raise()) return cover;
                    cover.Dispose();
                    return null;
                }
                catch (System.ComponentModel.Win32Exception) { if (cover != null) cover.Dispose(); return null; }
                catch (COMException) { if (cover != null) cover.Dispose(); return null; }
                catch (InvalidOperationException) { if (cover != null) cover.Dispose(); return null; }
            }

            internal bool Raise()
            {
                return SetTrayWindowPos(source.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0253);
            }

            internal async Task PresentAsync()
            {
                await source.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                DwmFlush();
            }

            public void Dispose() { source.Dispose(); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrayBitmapInfo
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, Bits;
            internal uint Compression, ImageSize;
            internal int XPelsPerMeter, YPelsPerMeter;
            internal uint ColorsUsed, ColorsImportant;
        }

        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr compatible);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref TrayBitmapInfo info, uint colorUse, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int left, int top, uint operation);
        [DllImport("gdi32.dll")] private static extern bool GdiFlush();
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    }
}
