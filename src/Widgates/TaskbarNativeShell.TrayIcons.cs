using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Widgates
{
    internal static partial class TaskbarNativeShell
    {
        private static void CopyTrayIcons(IntPtr window, List<TrayAction> items)
        {
            NativeTrayRect region;
            if (!IsOverflowWindow(window) || !GetTrayWindowRect(window, out region)) return;
            int width = region.Right - region.Left, height = region.Bottom - region.Top;
            if (width < 8 || height < 8 || width > 2048 || height > 2048) return;
            int stride = width * 4;
            IntPtr graphics = CreateCompatibleDC(IntPtr.Zero);
            if (graphics == IntPtr.Zero) return;
            var info = new TrayBitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
            IntPtr bits;
            IntPtr bitmap = CreateDIBSection(graphics, ref info, 0, out bits, IntPtr.Zero, 0);
            IntPtr previous = IntPtr.Zero;
            try
            {
                if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) return;
                previous = SelectObject(graphics, bitmap);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return;
                // The composed XAML tray needs the full-window render flag. Only icon crops leave this buffer.
                if (!PrintWindow(window, graphics, 2)) return;
                var pixels = new byte[stride * height];
                Marshal.Copy(bits, pixels, 0, pixels.Length);
                foreach (var entry in items)
                    if (!entry.Bounds.IsEmpty)
                        entry.Item.Icon = CropTrayIcon(pixels, stride, height,
                            new Rect(entry.Bounds.X - region.Left, entry.Bounds.Y - region.Top, entry.Bounds.Width, entry.Bounds.Height));
            }
            finally
            {
                if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(graphics, previous);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                DeleteDC(graphics);
            }
        }

        internal static BitmapSource CropTrayIcon(byte[] surface, int stride, int height, Rect cell)
        {
            if (cell.IsEmpty || cell.Width < 8 || cell.Height < 8) return null;
            int size = (int)Math.Min(128, Math.Floor(Math.Min(cell.Width, cell.Height) * 0.66));
            int left = (int)Math.Round(cell.X + (cell.Width - size) / 2);
            int top = (int)Math.Round(cell.Y + (cell.Height - size) / 2);
            if (left < 0 || top < 0 || left + size >= stride / 4 || top + size >= height) return null;

            // The tray uses a flat tile surface. Sample the crop border and remove that color.
            int background = top * stride + left * 4;
            var icon = new byte[size * size * 4];
            int painted = 0;
            for (int row = 0; row < size; row++)
            {
                for (int column = 0; column < size; column++)
                {
                    int pixel = (top + row) * stride + (left + column) * 4;
                    int distance = Math.Max(Math.Abs(surface[pixel] - surface[background]),
                        Math.Max(Math.Abs(surface[pixel + 1] - surface[background + 1]), Math.Abs(surface[pixel + 2] - surface[background + 2])));
                    if (distance <= 12) continue;
                    int destination = (row * size + column) * 4;
                    icon[destination] = surface[pixel];
                    icon[destination + 1] = surface[pixel + 1];
                    icon[destination + 2] = surface[pixel + 2];
                    icon[destination + 3] = (byte)Math.Min(255, distance * 6);
                    painted++;
                }
            }
            if (painted < size || painted > size * size * 0.9) return null;
            var result = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, icon, size * 4);
            result.Freeze();
            return result;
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
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    }
}
