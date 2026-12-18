using System;
using System.IO;
using System.ComponentModel;
using System.Security;
using System.Windows;
using System.Windows.Media;
using System.Windows.Data;
using Microsoft.Win32;

namespace Widgates
{
    internal enum ThemePreference { System, Light, Dark }

    internal sealed class UiPalette
    {
        internal readonly SolidColorBrush Surface = Create();
        internal readonly SolidColorBrush Text = Create();
        internal readonly SolidColorBrush Muted = Create();
        internal readonly SolidColorBrush Accent = Create();
        internal readonly SolidColorBrush AccentInk = Create();
        internal readonly SolidColorBrush AccentDark = Create();
        internal readonly SolidColorBrush AccentHover = Create();
        internal readonly SolidColorBrush Stroke = Create();
        internal readonly SolidColorBrush StrokeHover = Create();
        internal readonly SolidColorBrush ControlTrack = Create();
        internal readonly SolidColorBrush ControlBorder = Create();
        internal readonly SolidColorBrush ToggleKnob = Create();
        internal readonly SolidColorBrush ToggleKnobBorder = Create();
        internal readonly SolidColorBrush Card = Create();
        internal readonly SolidColorBrush Shelf = Create();
        internal readonly SolidColorBrush Button = Create();
        internal readonly SolidColorBrush Hover = Create();
        internal readonly SolidColorBrush Pressed = Create();
        internal readonly SolidColorBrush PlaySurface = Create();
        internal readonly SolidColorBrush PlayInk = Create();
        internal readonly SolidColorBrush Danger = Create();
        internal readonly SolidColorBrush DangerHover = Create();
        internal readonly SolidColorBrush DangerInk = Create();
        internal readonly SolidColorBrush PopupSurface = Create();
        internal readonly SolidColorBrush TooltipSurface = Create();
        internal readonly SolidColorBrush PopupCard = Create();

        private readonly SolidColorBrush glassTop = Create();
        private readonly SolidColorBrush glassBottom = Create();
        private readonly SolidColorBrush rimTop = Create();
        private readonly SolidColorBrush rimBottom = Create();

        private readonly SolidColorBrush edgeStop0 = Create();
        private readonly SolidColorBrush edgeStop1 = Create();
        private readonly SolidColorBrush edgeStop2 = Create();

        private readonly SolidColorBrush sheenStop0 = Create();
        private readonly SolidColorBrush sheenStop1 = Create();

        private readonly SolidColorBrush popupEdgeTop = Create();
        private readonly SolidColorBrush popupEdgeMid = Create();
        private readonly SolidColorBrush popupEdgeBottom = Create();

        internal readonly Brush Glass;
        internal readonly Brush GlassEdge;
        internal readonly Brush LiquidEdge;
        internal readonly Brush LiquidBevel = Brushes.Transparent;
        internal readonly Brush LiquidSheen;
        internal readonly Brush LiquidInnerRim = Brushes.Transparent;
        internal readonly Brush PopupBorder;

        internal bool IsLight { get; private set; }
        internal Color BaseSurfaceColor { get; private set; }
        internal Color AccentColor { get; private set; }
        internal bool IsLiquidGlass { get; private set; }
        internal bool HasBackdrop { get; private set; }
        internal float LiquidBlurIntensity { get; private set; }
        internal float BackdropBlurIntensity { get { return LiquidBlurIntensity; } }

        internal UiPalette()
        {
            Glass = Gradient(glassTop, glassBottom);
            GlassEdge = Gradient(rimTop, rimBottom);
            LiquidEdge = MultiGradient(new Point(0, 0), new Point(1, 1),
                new[] { edgeStop0, edgeStop1, edgeStop2 },
                new[] { 0.0, 0.48, 1.0 });
            LiquidSheen = MultiGradient(new Point(0, 0), new Point(0, 1),
                new[] { sheenStop0, sheenStop1 },
                new[] { 0.0, 0.25 });
            PopupBorder = MultiGradient(new Point(0, 0), new Point(1, 1),
                new[] { popupEdgeTop, popupEdgeMid, popupEdgeBottom },
                new[] { 0.0, 0.50, 1.0 });
        }

        internal void Apply(bool light, SurfaceStyle style, double liquidTransparency, bool highContrast, double opacity = 0.85, string glassTint = "")
        {
            if (highContrast)
            {
                IsLight = false;
                IsLiquidGlass = false;
                HasBackdrop = false;
                LiquidBlurIntensity = 0f;
                BaseSurfaceColor = SystemColors.WindowColor;
                AccentColor = SystemColors.HighlightColor;
                foreach (var brush in new[] { Surface, Card, Shelf, Button, PopupSurface, TooltipSurface, PopupCard }) Set(brush, SystemColors.WindowColor);
                foreach (var brush in new[] { Text, Muted }) Set(brush, SystemColors.WindowTextColor);
                foreach (var brush in new[] { Accent, StrokeHover, Stroke, ControlTrack, ControlBorder, popupEdgeTop, popupEdgeMid, popupEdgeBottom }) Set(brush, SystemColors.HighlightColor);
                Set(AccentInk, SystemColors.HighlightTextColor);
                Set(ToggleKnob, SystemColors.HighlightTextColor);
                Set(ToggleKnobBorder, SystemColors.WindowTextColor);
                foreach (var brush in new[] { AccentDark, AccentHover, Hover, Pressed }) Set(brush, SystemColors.ControlColor);
                foreach (var brush in new[] { glassTop, glassBottom, PlayInk }) Set(brush, SystemColors.WindowColor);
                foreach (var brush in new[] { rimTop, rimBottom, PlaySurface }) Set(brush, SystemColors.WindowTextColor);
                foreach (var brush in new[] { edgeStop0, edgeStop1, edgeStop2 }) Set(brush, SystemColors.WindowTextColor);
                foreach (var brush in new[] { sheenStop0, sheenStop1 }) Set(brush, Colors.Transparent);
                Set(Danger, SystemColors.HighlightColor); Set(DangerHover, SystemColors.ControlColor); Set(DangerInk, SystemColors.HighlightTextColor);
                return;
            }

            bool liquid = style == SurfaceStyle.LiquidGlass;
            bool backdrop = MaterialSurface.UsesBackdrop(style);
            IsLight = light;
            IsLiquidGlass = liquid;
            HasBackdrop = backdrop;
            LiquidBlurIntensity = backdrop ? MaterialSurface.BlurForSurface(style, liquidTransparency, opacity) : 0f;
            BaseSurfaceColor = light ? Color.FromRgb(0xF3, 0xF3, 0xF5) : Color.FromRgb(0x24, 0x24, 0x26);
            Set(Surface, BaseSurfaceColor);

            if (liquid)
            {
                double t = WidgetSettings.ClampLiquidTransparency(liquidTransparency);
                byte popupAlpha = (byte)Math.Round(light
                    ? MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 212.0, 196.0, 163.0, 56.0, 32.0 })
                    : MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 198.0, 178.0, 149.0, 41.0, 26.0 }));
                byte cardAlpha = (byte)Math.Round(light
                    ? MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 150.0, 132.0, 96.0, 64.0, 44.0 })
                    : MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 34.0, 28.0, 20.0, 14.0, 10.0 }));
                byte shelfAlpha = (byte)Math.Round(light
                    ? MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 120.0, 104.0, 74.0, 48.0, 34.0 })
                    : MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 88.0, 76.0, 58.0, 42.0, 32.0 }));
                byte buttonAlpha = (byte)Math.Round(light
                    ? MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 156.0, 138.0, 104.0, 72.0, 52.0 })
                    : MaterialSurface.Piecewise(t, new[] { 0.00, 0.15, 0.50, 0.85, 1.00 }, new[] { 42.0, 36.0, 26.0, 18.0, 14.0 }));

                Set(Text, light ? 0x111318 : 0xFFFFFF);
                Set(Muted, light ? Color.FromArgb(198, 36, 40, 50) : Color.FromArgb(208, 224, 228, 236));
                Set(Accent, light ? 0x0A84FF : 0x5E9BFF);
                AccentColor = Accent.Color;
                Set(AccentInk, light ? 0xFFFFFF : 0x0E131F);
                Set(AccentDark, light ? Color.FromArgb(46, 10, 132, 255) : Color.FromArgb(58, 94, 155, 255));
                Set(AccentHover, light ? 0x262830 : 0xECEEF2);
                Set(Stroke, light ? Color.FromArgb(34, 18, 22, 32) : Color.FromArgb(36, 255, 255, 255));
                Set(StrokeHover, light ? Color.FromArgb(66, 18, 22, 32) : Color.FromArgb(72, 255, 255, 255));
                Set(ControlTrack, light ? Color.FromArgb(82, 18, 22, 32) : Color.FromArgb(92, 255, 255, 255));
                Set(ControlBorder, light ? Color.FromArgb(60, 18, 22, 32) : Color.FromArgb(64, 255, 255, 255));
                Set(Card, Color.FromArgb(cardAlpha, 255, 255, 255));
                Set(Shelf, light ? Color.FromArgb(shelfAlpha, 232, 236, 244) : Color.FromArgb(shelfAlpha, 0, 0, 0));
                Set(Button, Color.FromArgb(buttonAlpha, 255, 255, 255));
                Set(Hover, light ? Color.FromArgb((byte)Math.Min(210, buttonAlpha + 40), 255, 255, 255) : Color.FromArgb((byte)Math.Min(96, buttonAlpha + 26), 255, 255, 255));
                Set(Pressed, light ? Color.FromArgb((byte)Math.Min(235, buttonAlpha + 68), 255, 255, 255) : Color.FromArgb((byte)Math.Min(128, buttonAlpha + 44), 255, 255, 255));
                Set(PlaySurface, light ? Color.FromArgb(236, 22, 24, 30) : Color.FromArgb(245, 255, 255, 255));
                Set(PlayInk, light ? 0xFFFFFF : 0x16181E);
                Set(PopupSurface, light ? Color.FromArgb(popupAlpha, 246, 247, 250) : Color.FromArgb(popupAlpha, 26, 26, 30));
                Set(TooltipSurface, light ? Color.FromArgb(242, 248, 249, 252) : Color.FromArgb(236, 24, 24, 30));
                Set(PopupCard, light ? Color.FromArgb(popupAlpha, 248, 249, 252) : Color.FromArgb(popupAlpha, 28, 28, 32));
            }
            else
            {
                string normTint = WidgetSettings.NormalizeGlassTint(glassTint);
                Color tintBase = normTint.Length == 0
                    ? (light ? Color.FromRgb(244, 245, 248) : Color.FromRgb(26, 26, 30))
                    : MaterialSurface.Mix(BaseSurfaceColor, (Color)ColorConverter.ConvertFromString(normTint), light ? 0.28 : 0.42);
                double clampedOpacity = WidgetSettings.ClampOpacity(opacity);
                byte popupAlpha = (byte)Math.Max(140, Math.Min(250, Math.Round(140 + (clampedOpacity - 0.45) / 0.55 * 108)));

                Set(Text, light ? 0x14161C : 0xFFFFFF);
                Set(Muted, light ? Color.FromArgb(204, 42, 46, 56) : Color.FromArgb(212, 224, 228, 236));
                Set(Accent, light ? 0x0A84FF : 0x5E9BFF);
                AccentColor = Accent.Color;
                Set(AccentInk, light ? 0xFFFFFF : 0x0E131F);
                Set(AccentDark, light ? Color.FromArgb(48, 10, 132, 255) : Color.FromArgb(62, 94, 155, 255));
                Set(AccentHover, light ? 0x262830 : 0xECEEF2);
                Set(Stroke, light ? Color.FromArgb(44, 18, 22, 32) : Color.FromArgb(42, 255, 255, 255));
                Set(StrokeHover, light ? Color.FromArgb(76, 18, 22, 32) : Color.FromArgb(78, 255, 255, 255));
                Set(ControlTrack, light ? Color.FromArgb(88, 18, 22, 32) : Color.FromArgb(96, 255, 255, 255));
                Set(ControlBorder, light ? Color.FromArgb(66, 18, 22, 32) : Color.FromArgb(68, 255, 255, 255));
                Set(Card, light ? Color.FromArgb(128, 255, 255, 255) : Color.FromArgb(28, 255, 255, 255));
                Set(Shelf, light ? Color.FromArgb(92, 232, 236, 244) : Color.FromArgb(72, 0, 0, 0));
                Set(Button, light ? Color.FromArgb(136, 255, 255, 255) : Color.FromArgb(36, 255, 255, 255));
                Set(Hover, light ? Color.FromArgb(186, 255, 255, 255) : Color.FromArgb(62, 255, 255, 255));
                Set(Pressed, light ? Color.FromArgb(220, 255, 255, 255) : Color.FromArgb(90, 255, 255, 255));
                Set(PlaySurface, light ? Color.FromArgb(240, 22, 24, 30) : Color.FromArgb(245, 255, 255, 255));
                Set(PlayInk, light ? 0xFFFFFF : 0x16181E);
                Set(PopupSurface, Color.FromArgb(popupAlpha, tintBase.R, tintBase.G, tintBase.B));
                Set(TooltipSurface, Color.FromArgb(242, tintBase.R, tintBase.G, tintBase.B));
                Set(PopupCard, Color.FromArgb(popupAlpha, tintBase.R, tintBase.G, tintBase.B));
            }

            Set(ToggleKnob, 0xFFFFFF);
            Set(ToggleKnobBorder, light ? Color.FromArgb(68, 18, 22, 32) : Colors.Transparent);
            Set(Danger, light ? 0xB42332 : 0xB93240);
            Set(DangerHover, light ? 0x941D2A : 0x9D2935);
            Set(DangerInk, 0xFFFFFF);

            Set(glassTop, Color.FromArgb(248, (byte)(light ? 252 : 52), (byte)(light ? 252 : 52), (byte)(light ? 254 : 56)));
            Set(glassBottom, Color.FromArgb(240, (byte)(light ? 234 : 29), (byte)(light ? 234 : 29), (byte)(light ? 240 : 32)));
            Set(rimTop, Color.FromArgb((byte)(light ? 204 : 96), 255, 255, 255));
            Set(rimBottom, Color.FromArgb((byte)(light ? 130 : 54), 255, 255, 255));

            // Understated, razor-clean 1px specular hairline
            Set(edgeStop0, Color.FromArgb((byte)(light ? 204 : 88), 255, 255, 255));
            Set(edgeStop1, light ? Color.FromArgb(42, 20, 24, 36) : Color.FromArgb(24, 255, 255, 255));
            Set(edgeStop2, Color.FromArgb((byte)(light ? 148 : 58), 255, 255, 255));

            Set(sheenStop0, Color.FromArgb((byte)(light ? 24 : 10), 255, 255, 255));
            Set(sheenStop1, Colors.Transparent);

            if (backdrop)
            {
                Set(popupEdgeTop, Color.FromArgb((byte)(light ? 175 : 64), 255, 255, 255));
                Set(popupEdgeMid, light ? Color.FromArgb(34, 20, 24, 36) : Color.FromArgb(20, 255, 255, 255));
                Set(popupEdgeBottom, Color.FromArgb((byte)(light ? 128 : 42), 255, 255, 255));
            }
            else
            {
                Color strokeColor = Stroke.Color;
                Set(popupEdgeTop, strokeColor);
                Set(popupEdgeMid, strokeColor);
                Set(popupEdgeBottom, strokeColor);
            }
        }

        private static Brush Gradient(SolidColorBrush top, SolidColorBrush bottom)
        {
            return MultiGradient(new Point(0, 0), new Point(0.25, 1), new[] { top, bottom }, new[] { 0.0, 1.0 });
        }

        private static Brush MultiGradient(Point start, Point end, SolidColorBrush[] sources, double[] offsets)
        {
            var gradient = new LinearGradientBrush { StartPoint = start, EndPoint = end };
            for (int i = 0; i < sources.Length; i++)
            {
                var stop = new GradientStop { Offset = offsets[i] };
                BindingOperations.SetBinding(stop, GradientStop.ColorProperty, new Binding("Color") { Source = sources[i] });
                gradient.GradientStops.Add(stop);
            }
            return gradient;
        }

        private static void Set(SolidColorBrush brush, int rgb)
        {
            Set(brush, Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }

        private static void Set(SolidColorBrush brush, Color color)
        {
            ((PaletteColor)BindingOperations.GetBinding(brush, SolidColorBrush.ColorProperty).Source).Value = color;
        }

        private static SolidColorBrush Create()
        {
            // A bound brush stays live when WPF seals a control template or style.
            var brush = new SolidColorBrush();
            BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty,
                new Binding("Value") { Source = new PaletteColor() });
            return brush;
        }

        private sealed class PaletteColor : INotifyPropertyChanged
        {
            private Color value;
            public Color Value
            {
                get { return value; }
                set
                {
                    if (this.value == value) return;
                    this.value = value;
                    if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Value"));
                }
            }
            public event PropertyChangedEventHandler PropertyChanged;
        }
    }

    internal static class ThemePalette
    {
        internal static readonly UiPalette Global = new UiPalette();
        // Settings window keeps its own fixed Dark Liquid Glass · Hafif Renkli palette (respecting HighContrast).
        internal static readonly UiPalette Settings = new UiPalette();

        internal static readonly SolidColorBrush Surface = Global.Surface;
        internal static readonly SolidColorBrush Text = Global.Text;
        internal static readonly SolidColorBrush Muted = Global.Muted;
        internal static readonly SolidColorBrush Accent = Global.Accent;
        internal static readonly SolidColorBrush AccentInk = Global.AccentInk;
        internal static readonly SolidColorBrush AccentDark = Global.AccentDark;
        internal static readonly SolidColorBrush AccentHover = Global.AccentHover;
        internal static readonly SolidColorBrush Stroke = Global.Stroke;
        internal static readonly SolidColorBrush StrokeHover = Global.StrokeHover;
        internal static readonly SolidColorBrush ControlTrack = Global.ControlTrack;
        internal static readonly SolidColorBrush ControlBorder = Global.ControlBorder;
        internal static readonly SolidColorBrush ToggleKnob = Global.ToggleKnob;
        internal static readonly SolidColorBrush ToggleKnobBorder = Global.ToggleKnobBorder;
        internal static readonly SolidColorBrush Card = Global.Card;
        internal static readonly SolidColorBrush Shelf = Global.Shelf;
        internal static readonly SolidColorBrush Button = Global.Button;
        internal static readonly SolidColorBrush Hover = Global.Hover;
        internal static readonly SolidColorBrush Pressed = Global.Pressed;
        internal static readonly SolidColorBrush PlaySurface = Global.PlaySurface;
        internal static readonly SolidColorBrush PlayInk = Global.PlayInk;
        internal static readonly SolidColorBrush Danger = Global.Danger;
        internal static readonly SolidColorBrush DangerHover = Global.DangerHover;
        internal static readonly SolidColorBrush DangerInk = Global.DangerInk;
        internal static readonly SolidColorBrush PopupSurface = Global.PopupSurface;
        internal static readonly SolidColorBrush TooltipSurface = Global.TooltipSurface;
        internal static readonly SolidColorBrush PopupCard = Global.PopupCard;

        internal static readonly Brush Glass = Global.Glass;
        internal static readonly Brush GlassEdge = Global.GlassEdge;
        internal static readonly Brush LiquidEdge = Global.LiquidEdge;
        internal static readonly Brush LiquidBevel = Global.LiquidBevel;
        internal static readonly Brush LiquidSheen = Global.LiquidSheen;
        internal static readonly Brush LiquidInnerRim = Global.LiquidInnerRim;
        internal static readonly Brush PopupBorder = Global.PopupBorder;

        internal static ThemePreference Preference { get; private set; }
        internal static bool IsLight { get { return Global.IsLight; } }
        internal static Color BaseSurfaceColor { get { return Global.BaseSurfaceColor; } }
        internal static Color AccentColor { get { return Global.AccentColor; } }
        internal static SurfaceStyle ActiveSurfaceStyle { get; private set; }
        internal static double ActiveLiquidTransparency { get; private set; }
        internal static double ActiveOpacity { get; private set; }
        internal static string ActiveGlassTint { get; private set; }
        internal static bool IsLiquidGlass { get { return Global.IsLiquidGlass; } }
        internal static bool HasBackdrop { get { return Global.HasBackdrop; } }
        internal static float LiquidBlurIntensity { get { return Global.LiquidBlurIntensity; } }
        internal static float BackdropBlurIntensity { get { return Global.BackdropBlurIntensity; } }
        internal static event Action SurfaceChanged;

        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Morf", "theme.txt");

        static ThemePalette()
        {
            ActiveSurfaceStyle = SurfaceStyle.LiquidGlass;
            ActiveLiquidTransparency = 0.50;
            ActiveOpacity = 0.85;
            ActiveGlassTint = "";
            try
            {
                string stored = AtomicTextFile.Read(SettingsPath, 64, value => { ThemePreference parsed; return Enum.TryParse(value.Trim(), out parsed) && Enum.IsDefined(typeof(ThemePreference), parsed); });
                if (stored != null)
                {
                    using (var reader = new StringReader(stored))
                    {
                        var buffer = new char[65];
                        int count = reader.ReadBlock(buffer, 0, buffer.Length);
                        ThemePreference saved;
                        if (count <= 64 && Enum.TryParse(new string(buffer, 0, count).Trim(), out saved)
                            && Enum.IsDefined(typeof(ThemePreference), saved))
                            Preference = saved;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            Refresh();
        }

        internal static bool Select(ThemePreference preference)
        {
            Preference = preference;
            Refresh();
            NotifySurfaceChanged();
            try
            {
                return AtomicTextFile.Write(SettingsPath, preference.ToString());
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }

        internal static void ApplySurface(SurfaceStyle style, double liquidTransparency, double opacity = 0.85, string glassTint = "")
        {
            double clamped = WidgetSettings.ClampLiquidTransparency(liquidTransparency);
            double clampedOpacity = WidgetSettings.ClampOpacity(opacity);
            string normalizedTint = WidgetSettings.NormalizeGlassTint(glassTint);
            bool changed = ActiveSurfaceStyle != style
                || Math.Abs(ActiveLiquidTransparency - clamped) > 0.001
                || Math.Abs(ActiveOpacity - clampedOpacity) > 0.001
                || !string.Equals(ActiveGlassTint ?? "", normalizedTint, StringComparison.OrdinalIgnoreCase);
            ActiveSurfaceStyle = style;
            ActiveLiquidTransparency = clamped;
            ActiveOpacity = clampedOpacity;
            ActiveGlassTint = normalizedTint;
            Refresh();
            if (changed) NotifySurfaceChanged();
        }

        internal static void NotifySurfaceChanged()
        {
            var handler = SurfaceChanged;
            if (handler != null) handler();
        }

        internal static void Refresh()
        {
            bool highContrast = SystemParameters.HighContrast;
            Settings.Apply(false, SurfaceStyle.LiquidGlass, MaterialSurface.TransparencyForLevel(2), highContrast);

            bool light = Preference == ThemePreference.Light;
            if (!highContrast && Preference == ThemePreference.System)
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                        light = key == null || Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) != 0;
                }
                catch (SecurityException) { light = true; }
                catch (UnauthorizedAccessException) { light = true; }
                catch (IOException) { light = true; }
            }
            Global.Apply(light, ActiveSurfaceStyle, ActiveLiquidTransparency, highContrast, ActiveOpacity, ActiveGlassTint);
        }
    }
}
