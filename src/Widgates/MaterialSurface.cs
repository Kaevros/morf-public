using System;
using System.Windows;
using System.Windows.Media;

namespace Widgates
{
    internal enum SurfaceStyle { Solid, SoftGlass, LiquidGlass, Glass }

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

        // 0 = Saydam (Clear), 1 = Dengeli (Balanced), 2 = Hafif Renkli (Tinted)
        internal static int LevelOf(double transparency)
        {
            double t = WidgetSettings.ClampLiquidTransparency(transparency);
            return t >= 0.70 ? 0 : t >= 0.30 ? 1 : 2;
        }

        internal static double TransparencyForLevel(int level)
        {
            return level <= 0 ? 0.85 : level == 1 ? 0.50 : 0.15;
        }

        internal static float BlurForTransparency(double transparency)
        {
            int level = LevelOf(transparency);
            return level == 0 ? 0.26f : level == 1 ? 0.79f : 1.0f;
        }

        internal static byte LiquidFillOpacity(int level, bool light)
        {
            return light ? (byte)(level == 0 ? 56 : level == 1 ? 142 : 172)
                : (byte)(level == 0 ? 41 : level == 1 ? 118 : 166);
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
            string next = settings.Style + ":" + settings.GlassStrength + ":" + settings.Opacity + ":" + settings.LiquidTransparency + ":" + tint + ":" + highContrast + ":" + baseColor + ":" + strokeColor + ":" + minimumOpacity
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
            double strength = WidgetSettings.ClampStrength(settings.GlassStrength);
            double opacity = Math.Max(minimumOpacity, WidgetSettings.ClampOpacity(settings.Opacity));
            bool liquid = settings.Style == SurfaceStyle.LiquidGlass;
            if (settings.Style == SurfaceStyle.Solid)
            {
                Background = Freeze(new SolidColorBrush(baseColor), opacity);
                Edge = Freeze(new SolidColorBrush(strokeColor), opacity);
                Highlight = Brushes.Transparent;
                return;
            }
            bool light = baseColor.R + baseColor.G + baseColor.B > 384;
            if (liquid)
            {
                double transparency = WidgetSettings.ClampLiquidTransparency(settings.LiquidTransparency);
                int level = LevelOf(transparency);
                // Calibrated to Apple Tahoe Liquid Glass: Saydam (clear 0.16), Dengeli (0.38), Hafif Renkli (regular 0.65).
                Color crystal = light
                    ? (level == 0 ? Color.FromRgb(252, 253, 255) : Color.FromRgb(248, 249, 252))
                    : (level == 0 ? Color.FromRgb(8, 8, 10) : Color.FromRgb(16, 16, 18));
                crystal.A = LiquidFillOpacity(level, light);
                Background = Freeze(new SolidColorBrush(crystal), 1);

                // Clean, uniform 1px optical hairline without any artificial white rim glare.
                Color hairline = light ? Color.FromArgb(46, 20, 24, 36) : Color.FromArgb(34, 255, 255, 255);
                var edge = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                edge.GradientStops.Add(new GradientStop(hairline, 0.0));
                edge.GradientStops.Add(new GradientStop(hairline, 1.0));
                Edge = Freeze(edge, 1);

                // Transparent gradient keeps the layer inert with zero white fog at the top edge.
                var lightFall = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                lightFall.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
                lightFall.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
                Highlight = Freeze(lightFall, 1);

                // Calm glass-on-glass inset surface (tracks the 3 levels cleanly).
                Color insetColor = light ? Color.FromRgb(255, 255, 255) : Color.FromRgb(255, 255, 255);
                insetColor.A = light
                    ? (byte)(level == 0 ? 44 : level == 1 ? 74 : 108)
                    : (byte)(level == 0 ? 14 : level == 1 ? 20 : 28);
                InsetBackground = Freeze(new SolidColorBrush(insetColor), 1);

                Color insetHairline = light ? Color.FromArgb(36, 20, 24, 36) : Color.FromArgb(24, 255, 255, 255);
                var insetEdge = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                insetEdge.GradientStops.Add(new GradientStop(insetHairline, 0.0));
                insetEdge.GradientStops.Add(new GradientStop(insetHairline, 1.0));
                InsetEdge = Freeze(insetEdge, 1);
            }
            else
            {
                bool soft = settings.Style == SurfaceStyle.SoftGlass;
                Color chosen = tint.Length == 0 ? baseColor : (Color)ColorConverter.ConvertFromString(tint);
                Color body = Mix(baseColor, chosen, light ? 0.13 : 0.25);
                Color top = Mix(body, Colors.White, light ? 0.31 : (soft ? 0.075 : 0.15));
                Color bottom = Mix(body, Colors.Black, light ? (soft ? 0.025 : 0.045) : 0.18);
                byte alpha = (byte)((soft ? 249 : 236) - (soft ? 31 : 61) * strength);
                top.A = (byte)Math.Min(255, alpha + 10);
                body.A = alpha;
                bottom.A = (byte)Math.Min(255, alpha + 5);
                var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                fill.GradientStops.Add(new GradientStop(top, 0));
                fill.GradientStops.Add(new GradientStop(body, soft ? 0.65 : 0.42));
                fill.GradientStops.Add(new GradientStop(bottom, 1));
                Background = Freeze(fill, opacity);
                Color rim = Mix(strokeColor, chosen, 0.24);
                Color upperRim = light ? Mix(rim, Colors.Black, 0.18) : Mix(rim, Colors.White, soft ? 0.25 : 0.42);
                upperRim.A = (byte)(soft ? 100 : 151);
                rim.A = (byte)(soft ? 75 : 105);
                Edge = Freeze(new LinearGradientBrush(upperRim, rim, 90), opacity);
                Highlight = Brushes.Transparent;
            }
        }

        internal static bool IsTintable(SurfaceStyle style) { return style == SurfaceStyle.Glass || style == SurfaceStyle.SoftGlass; }

        private static Color Mix(Color start, Color end, double amount)
        {
            return Color.FromRgb((byte)Math.Round(start.R + (end.R - start.R) * amount),
                (byte)Math.Round(start.G + (end.G - start.G) * amount),
                (byte)Math.Round(start.B + (end.B - start.B) * amount));
        }

        private static Brush Freeze(Brush brush, double opacity)
        {
            brush.Opacity = opacity;
            brush.Freeze();
            return brush;
        }
    }
}
