using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Widgates
{
    internal static class ArtworkAccent
    {
        internal static Color? Extract(ImageSource image, bool lightTheme)
        {
            var source = image as BitmapSource;
            if (source == null || source.PixelWidth <= 0 || source.PixelHeight <= 0) return null;
            try
            {
                BitmapSource readable = source.Format == PixelFormats.Bgra32
                    ? source
                    : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int width = readable.PixelWidth;
                int height = readable.PixelHeight;
                int stride = width * 4;
                var pixels = new byte[stride * height];
                readable.CopyPixels(pixels, stride, 0);

                int stepX = Math.Max(1, width / 14);
                int stepY = Math.Max(1, height / 14);
                double[] bucketWeight = new double[12];
                double[] bucketR = new double[12];
                double[] bucketG = new double[12];
                double[] bucketB = new double[12];

                for (int y = stepY / 2; y < height; y += stepY)
                {
                    int row = y * stride;
                    for (int x = stepX / 2; x < width; x += stepX)
                    {
                        int offset = row + x * 4;
                        if (pixels[offset + 3] < 128) continue;
                        double b = pixels[offset] / 255.0;
                        double g = pixels[offset + 1] / 255.0;
                        double r = pixels[offset + 2] / 255.0;
                        double h, s, l;
                        RgbToHsl(r, g, b, out h, out s, out l);
                        if (s < 0.22 || l < 0.12 || l > 0.90) continue;
                        double lScore = 1.0 - Math.Abs(l - 0.52) * 1.4;
                        if (lScore < 0.15) lScore = 0.15;
                        double weight = s * s * lScore;
                        int bucket = ((int)(h / 30.0)) % 12;
                        if (bucket < 0) bucket += 12;
                        bucketWeight[bucket] += weight;
                        bucketR[bucket] += r * weight;
                        bucketG[bucket] += g * weight;
                        bucketB[bucket] += b * weight;
                    }
                }

                int best = -1;
                double bestWeight = 0;
                for (int i = 0; i < 12; i++)
                {
                    if (bucketWeight[i] > bestWeight)
                    {
                        bestWeight = bucketWeight[i];
                        best = i;
                    }
                }
                if (best < 0 || bestWeight < 0.25) return null;

                double avgR = bucketR[best] / bestWeight;
                double avgG = bucketG[best] / bestWeight;
                double avgB = bucketB[best] / bestWeight;
                double outH, outS, outL;
                RgbToHsl(avgR, avgG, avgB, out outH, out outS, out outL);
                outS = Math.Max(lightTheme ? 0.62 : 0.65, Math.Min(0.92, outS * 1.15));
                outL = lightTheme
                    ? Math.Max(0.38, Math.Min(0.50, outL))
                    : Math.Max(0.62, Math.Min(0.74, outL < 0.58 ? 0.66 : outL));
                return HslToColor(outH, outS, outL);
            }
            catch
            {
                return null;
            }
        }

        private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
        {
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2.0;
            double d = max - min;
            if (d < 0.0001)
            {
                h = 0;
                s = 0;
                return;
            }
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == r) h = ((g - b) / d + (g < b ? 6.0 : 0.0)) * 60.0;
            else if (max == g) h = ((b - r) / d + 2.0) * 60.0;
            else h = ((r - g) / d + 4.0) * 60.0;
        }

        private static Color HslToColor(double h, double s, double l)
        {
            double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = l - c / 2.0;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromRgb(
                (byte)Math.Round(Math.Max(0, Math.Min(255, (r + m) * 255.0))),
                (byte)Math.Round(Math.Max(0, Math.Min(255, (g + m) * 255.0))),
                (byte)Math.Round(Math.Max(0, Math.Min(255, (b + m) * 255.0))));
        }
    }

    // Three-bar audio activity visualizer for the collapsed island.
    // Samples the current output meter only while the visualizer is visible and playing.
    internal sealed class CompactEqualizer : StackPanel
    {
        private readonly Border[] bars = new Border[3];
        private readonly double[] staticHeights = { 8.5, 13.0, 6.0 };
        private bool playing, motionAllowed, lightweight;
        private CancellationTokenSource meterRun;
        internal bool Running { get { return meterRun != null; } }

        internal CompactEqualizer()
        {
            Orientation = Orientation.Horizontal;
            Height = 14;
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Right;
            IsHitTestVisible = false;
            for (int i = 0; i < bars.Length; i++)
            {
                bars[i] = new Border
                {
                    Width = 3,
                    Height = 3,
                    CornerRadius = new CornerRadius(1.5),
                    Background = ThemePalette.Accent,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0)
                };
                Children.Add(bars[i]);
            }
            IsVisibleChanged += (_, __) => Refresh();
            Unloaded += (_, __) => Stop();
        }

        internal void SetBrush(Brush brush)
        {
            Brush target = brush ?? ThemePalette.Accent;
            for (int i = 0; i < bars.Length; i++) bars[i].Background = target;
        }

        internal void SetState(bool isPlaying, bool allowMotion, bool light = false)
        {
            bool changed = playing != isPlaying || motionAllowed != allowMotion || lightweight != light;
            if (lightweight != light) Stop();
            playing = isPlaying;
            motionAllowed = allowMotion;
            lightweight = light;
            if (changed || (playing && allowMotion && IsVisible && !Running) || ((!playing || !allowMotion || !IsVisible) && Running))
                Refresh();
        }

        private void Refresh()
        {
            if (!IsVisible)
            {
                Stop();
                return;
            }
            if (!playing)
            {
                Stop();
                Opacity = 0.45;
                for (int i = 0; i < bars.Length; i++) bars[i].Height = 3.0;
                return;
            }
            Opacity = 1.0;
            if (!motionAllowed || !SystemParameters.ClientAreaAnimation)
            {
                Stop();
                for (int i = 0; i < bars.Length; i++) bars[i].Height = staticHeights[i];
                return;
            }
            if (Running) return;
            var request = new CancellationTokenSource();
            meterRun = request;
            SampleAsync(request, lightweight ? 100 : 45);
        }

        private async void SampleAsync(CancellationTokenSource request, int interval)
        {
            try
            {
                await Task.Run(() =>
                {
                    double slow = 0, fast = 0;
                    int posted = 0;
                    var token = request.Token;
                    while (!token.IsCancellationRequested)
                    {
                        try
                        {
                            using (var meter = new WindowsVolumeEndpoint(readPeak: true))
                            {
                                // Occasionally reopen while playing so a default-device switch follows the output.
                                for (int i = 0; i < 4000 / interval && !token.IsCancellationRequested; i++)
                                {
                                    double current = NormalizePeak(meter.ReadPeak());
                                    fast += (current - fast) * (current > fast ? 0.72 : 0.45);
                                    slow += (current - slow) * 0.31;
                                    if (Interlocked.Exchange(ref posted, 1) == 0 && !Dispatcher.HasShutdownStarted)
                                    {
                                        double medium = fast, average = slow;
                                        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                                        {
                                            Interlocked.Exchange(ref posted, 0);
                                            if (!ReferenceEquals(meterRun, request)) return;
                                            bars[0].Height = 3 + medium * 8;
                                            bars[1].Height = 3 + current * 11;
                                            bars[2].Height = 3 + average * 9;
                                        }));
                                    }
                                    if (token.WaitHandle.WaitOne(interval)) return;
                                }
                            }
                        }
                        catch (COMException) { if (token.WaitHandle.WaitOne(1000)) return; }
                        catch (UnauthorizedAccessException) { return; }
                        catch (System.Security.SecurityException) { return; }
                        catch (InvalidCastException) { return; }
                    }
                });
            }
            finally
            {
                if (ReferenceEquals(meterRun, request)) meterRun = null;
                request.Dispose();
            }
        }

        internal static double NormalizePeak(float peak)
        {
            return float.IsNaN(peak) ? 0 : Math.Pow(Math.Max(0, Math.Min(1, peak)), 0.55);
        }

        internal void Stop()
        {
            var previous = meterRun;
            meterRun = null;
            if (previous != null) previous.Cancel();
        }
    }
}
