using System;
using System.Windows;
using System.Windows.Media;

namespace Widgates
{
    internal enum SurfaceStyle { Gradient, LiquidGlass }

    internal sealed class MaterialSurface
    {
        private string signature;
        internal Brush Background { get; private set; }
        internal Brush Edge { get; private set; }
        internal Brush BevelGlow { get; private set; }
        internal Brush Highlight { get; private set; }
        internal Brush InnerRim { get; private set; }
        internal Brush InsetBackground { get; private set; }
        internal Brush InsetEdge { get; private set; }
        internal Brush InsetHighlight { get; private set; }

        // 0 = Saydam (85%), 1 = Dengeli (50%), 2 = Hafif Renkli (15%)
        internal static int LevelOf(double transparency)
        {
            double t = WidgetSettings.ClampLiquidTransparency(transparency);
            return t >= 0.70 ? 0 : t >= 0.30 ? 1 : 2;
        }

        internal static double TransparencyForLevel(int level)
        {
            return level <= 0 ? 0.85 : level == 1 ? 0.50 : 0.15;
        }

        internal static bool UsesBackdrop(SurfaceStyle style)
        {
            return style == SurfaceStyle.LiquidGlass || style == SurfaceStyle.Gradient;
        }

        internal static bool IsTintable(SurfaceStyle style)
        {
            return style == SurfaceStyle.Gradient;
        }

        internal static float BlurForTransparency(double transparency)
        {
            double t = WidgetSettings.ClampLiquidTransparency(transparency);
            // Continuous curve anchored at Hafif Renkli (0.15 -> 1.00), Dengeli (0.50 -> 0.79), Saydam (0.85 -> 0.26).
            return (float)Piecewise(t,
                new[] { 0.00, 0.15, 0.50, 0.85, 1.00 },
                new[] { 1.00, 1.00, 0.79, 0.26, 0.10 });
        }

        internal static float BlurForSurface(SurfaceStyle style, double liquidTransparency, double opacity)
        {
            if (style == SurfaceStyle.LiquidGlass) return BlurForTransparency(liquidTransparency);
            double clamped = WidgetSettings.ClampOpacity(opacity);
            // Uniform frosted blur behind Gradyan surface (stays crisp across 45%-100% opacity).
            return (float)(0.92 - (clamped - 0.45) * 0.32);
        }

        internal static byte LiquidFillOpacity(int level, bool light)
        {
            return LiquidFillOpacityFor(TransparencyForLevel(level), light);
        }

        internal static byte LiquidFillOpacityFor(double transparency, bool light)
        {
            double t = WidgetSettings.ClampLiquidTransparency(transparency);
            double value = light
                ? Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 196.0, 172.0, 142.0, 56.0, 28.0 })
                : Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 194.0, 166.0, 118.0, 41.0, 22.0 });
            return (byte)Math.Max(0, Math.Min(255, Math.Round(value)));
        }

        internal static double Piecewise(double value, double[] xs, double[] ys)
        {
            if (value <= xs[0]) return ys[0];
            int last = xs.Length - 1;
            if (value >= xs[last]) return ys[last];
            for (int i = 0; i < last; i++)
            {
                if (value <= xs[i + 1])
                {
                    double span = xs[i + 1] - xs[i];
                    double factor = span <= 0.0001 ? 0 : (value - xs[i]) / span;
                    return ys[i] + (ys[i + 1] - ys[i]) * factor;
                }
            }
            return ys[last];
        }

        internal static readonly WidgetSettings FixedSettingsAppearance = new WidgetSettings
        {
            Style = SurfaceStyle.LiquidGlass,
            LiquidTransparency = TransparencyForLevel(2)
        };

        internal void Update(WidgetSettings settings, bool highContrast, double minimumOpacity = 0, Color? baseColorOverride = null, Color? strokeColorOverride = null)
        {
            Color baseColor = highContrast ? SystemColors.WindowColor : (baseColorOverride ?? ThemePalette.BaseSurfaceColor);
            Color strokeColor = highContrast ? SystemColors.WindowTextColor : (strokeColorOverride ?? ThemePalette.Stroke.Color);
            string tint = IsTintable(settings.Style) ? WidgetSettings.NormalizeGlassTint(settings.GlassTint) : "";
            bool noBackdrop = GlassBackdrop.IsUnavailable;
            string next = settings.Style + ":" + settings.Opacity + ":" + settings.LiquidTransparency + ":" + tint + ":" + highContrast + ":" + noBackdrop + ":" + baseColor + ":" + strokeColor + ":" + minimumOpacity
                + (highContrast ? SystemColors.WindowTextColor.ToString() : "");
            if (signature == next) return;
            signature = next;
            InsetBackground = null;
            InsetEdge = null;
            InsetHighlight = Brushes.Transparent;
            BevelGlow = Brushes.Transparent;
            InnerRim = Brushes.Transparent;
            if (highContrast)
            {
                Background = SystemColors.WindowBrush;
                Edge = SystemColors.WindowTextBrush;
                Highlight = Brushes.Transparent;
                InsetBackground = Background;
                InsetEdge = Edge;
                return;
            }
            double opacity = Math.Max(minimumOpacity, WidgetSettings.ClampOpacity(settings.Opacity));
            bool light = baseColor.R + baseColor.G + baseColor.B > 384;
            if (settings.Style == SurfaceStyle.LiquidGlass)
            {
                double transparency = WidgetSettings.ClampLiquidTransparency(settings.LiquidTransparency);
                // Continuous interpolation anchored at Hafif Renkli (0.15), Dengeli (0.50), Saydam (0.85).
                Color crystal = light
                    ? Mix(Color.FromRgb(248, 249, 252), Color.FromRgb(252, 253, 255), Math.Max(0, Math.Min(1, (transparency - 0.50) / 0.35)))
                    : Mix(Color.FromRgb(16, 16, 18), Color.FromRgb(8, 8, 10), Math.Max(0, Math.Min(1, (transparency - 0.50) / 0.35)));
                byte fillAlpha = LiquidFillOpacityFor(transparency, light);
                if (noBackdrop) fillAlpha = (byte)Math.Min(245, fillAlpha + 52);
                crystal.A = fillAlpha;
                Background = Freeze(new SolidColorBrush(crystal), 1);

                // Clean, uniform 1px optical hairline without any artificial white rim glare.
                Color hairline = light ? Color.FromArgb(46, 20, 24, 36) : Color.FromArgb(34, 255, 255, 255);
                var edge = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                edge.GradientStops.Add(new GradientStop(hairline, 0.0));
                edge.GradientStops.Add(new GradientStop(hairline, 1.0));
                Edge = Freeze(edge, 1);

                var lightFall = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                lightFall.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
                lightFall.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
                Highlight = Freeze(lightFall, 1);

                byte insetAlpha = (byte)Math.Round(light
                    ? Piecewise(transparency, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 122.0, 108.0, 74.0, 44.0, 30.0 })
                    : Piecewise(transparency, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 34.0, 28.0, 20.0, 14.0, 10.0 }));
                InsetBackground = Freeze(new SolidColorBrush(Color.FromArgb(insetAlpha, 255, 255, 255)), 1);

                Color insetHairline = light ? Color.FromArgb(36, 20, 24, 36) : Color.FromArgb(24, 255, 255, 255);
                var insetEdge = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                insetEdge.GradientStops.Add(new GradientStop(insetHairline, 0.0));
                insetEdge.GradientStops.Add(new GradientStop(insetHairline, 1.0));
                InsetEdge = Freeze(insetEdge, 1);
                return;
            }

            // "Gradyan": hardware-blurred uniform single-color frosted glass (no split transition).
            Color chosen = tint.Length == 0 ? baseColor : (Color)ColorConverter.ConvertFromString(tint);
            Color surfaceColor = tint.Length == 0
                ? (light ? Color.FromRgb(244, 245, 248) : Color.FromRgb(24, 24, 28))
                : Mix(baseColor, chosen, light ? 0.28 : 0.42);
            double effectiveOpacity = noBackdrop ? Math.Min(1.0, opacity + 0.14) : opacity;
            byte alpha = (byte)Math.Max(115, Math.Min(252, Math.Round(115 + (effectiveOpacity - 0.45) / 0.55 * 133)));
            surfaceColor.A = alpha;
            Background = Freeze(new SolidColorBrush(surfaceColor), 1);

            Color rimBase = light ? Color.FromRgb(22, 26, 38) : Color.FromRgb(255, 255, 255);
            Color rimColor = tint.Length == 0 ? rimBase : Mix(rimBase, chosen, light ? 0.22 : 0.30);
            rimColor.A = (byte)(light ? 52 : 42);
            Edge = Freeze(new SolidColorBrush(rimColor), 1);
            Highlight = Brushes.Transparent;

            Color cardFill = light ? Color.FromArgb(88, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255);
            InsetBackground = Freeze(new SolidColorBrush(cardFill), 1);
            InsetEdge = Freeze(new SolidColorBrush(light ? Color.FromArgb(38, 20, 24, 36) : Color.FromArgb(28, 255, 255, 255)), 1);
        }

        internal static Color Mix(Color start, Color end, double amount)
        {
            double clamped = Math.Max(0, Math.Min(1, amount));
            return Color.FromRgb((byte)Math.Round(start.R + (end.R - start.R) * clamped),
                (byte)Math.Round(start.G + (end.G - start.G) * clamped),
                (byte)Math.Round(start.B + (end.B - start.B) * clamped));
        }

        private static Brush Freeze(Brush brush, double opacity)
        {
            brush.Opacity = opacity;
            brush.Freeze();
            return brush;
        }
    }
}
