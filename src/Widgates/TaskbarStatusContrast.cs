using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace Widgates
{
    internal static class TaskbarStatusContrast
    {
        private const double ContrastMidpoint = 0.1791288;
        private const double DeadBand = 0.022;

        internal static double?[] Read(Rect bounds)
        {
            var result = new double?[3];
            int width = (int)Math.Round(bounds.Width), height = (int)Math.Round(bounds.Height);
            if (width < 8 || height < 8 || width > 1024 || height > 256) return result;
            var screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return result;
            IntPtr buffer = IntPtr.Zero, bitmap = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                buffer = CreateCompatibleDC(screen);
                if (buffer == IntPtr.Zero) return result;
                bitmap = CreateCompatibleBitmap(screen, width, height);
                if (bitmap == IntPtr.Zero) return result;
                previous = SelectObject(buffer, bitmap);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return result;
                if (!BitBlt(buffer, 0, 0, width, height, screen, (int)Math.Round(bounds.Left), (int)Math.Round(bounds.Top), 0x00CC0020)) return result;

                var samples = new double[30];
                for (int part = 0; part < result.Length; part++)
                {
                    int count = 0;
                    // Sample beside the ink at its vertical level. Screen copies can include layered windows.
                    double near = part == 0 ? 0.086 : 0.144;
                    double step = part == 0 ? 0.017 : 0.007;
                    for (int row = -2; row <= 2; row++)
                    {
                        int y = (int)(height * (0.5 + row * 0.09));
                        for (int side = -1; side <= 1; side += 2)
                        {
                            for (int column = 0; column < 3; column++)
                            {
                                int x = (int)(width * ((part + 0.5) / 3 + side * (near + column * step)));
                                uint rgb = GetPixel(buffer, x, y);
                                if (rgb == uint.MaxValue) continue;
                                samples[count++] = 0.2126 * Linear(rgb & 255) + 0.7152 * Linear((rgb >> 8) & 255)
                                    + 0.0722 * Linear((rgb >> 16) & 255);
                            }
                        }
                    }
                    if (count == 0) continue;
                    // The median rejects nearby letters and narrow rules without averaging black text into a light surface.
                    Array.Sort(samples, 0, count);
                    result[part] = samples[count / 2];
                }
                return result;
            }
            catch (Exception) { return result; }
            finally
            {
                if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(buffer, previous);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                if (buffer != IntPtr.Zero) DeleteDC(buffer);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        internal static bool UseDarkInk(double? luminance, bool? previous, bool lightTheme)
        {
            if (!luminance.HasValue) return previous ?? lightTheme;
            double threshold = ContrastMidpoint;
            if (previous.HasValue) threshold += previous.Value ? -DeadBand : DeadBand;
            return luminance.Value >= threshold;
        }

        private static double Linear(uint channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int left, int top, uint operation);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    }
}
