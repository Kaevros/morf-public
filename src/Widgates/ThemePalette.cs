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

    internal static class ThemePalette
    {
        internal static readonly SolidColorBrush Surface = Create();
        internal static readonly SolidColorBrush Text = Create();
        internal static readonly SolidColorBrush Muted = Create();
        internal static readonly SolidColorBrush Accent = Create();
        internal static readonly SolidColorBrush AccentDark = Create();
        internal static readonly SolidColorBrush AccentHover = Create();
        internal static readonly SolidColorBrush Stroke = Create();
        internal static readonly SolidColorBrush StrokeHover = Create();
        internal static readonly SolidColorBrush Card = Create();
        internal static readonly SolidColorBrush Shelf = Create();
        internal static readonly SolidColorBrush Button = Create();
        internal static readonly SolidColorBrush Hover = Create();
        internal static readonly SolidColorBrush Pressed = Create();
        internal static readonly SolidColorBrush PlaySurface = Create();
        internal static readonly SolidColorBrush PlayInk = Create();
        internal static readonly SolidColorBrush Danger = Create();
        internal static readonly SolidColorBrush DangerHover = Create();
        internal static readonly SolidColorBrush DangerInk = Create();
        internal static readonly SolidColorBrush PopupSurface = Create();
        internal static readonly SolidColorBrush PopupCard = Create();

        private static readonly SolidColorBrush GlassTop = Create();
        private static readonly SolidColorBrush GlassBottom = Create();
        private static readonly SolidColorBrush RimTop = Create();
        private static readonly SolidColorBrush RimBottom = Create();

        private static readonly SolidColorBrush EdgeStop0 = Create();
        private static readonly SolidColorBrush EdgeStop1 = Create();
        private static readonly SolidColorBrush EdgeStop2 = Create();

        private static readonly SolidColorBrush SheenStop0 = Create();
        private static readonly SolidColorBrush SheenStop1 = Create();

        private static readonly SolidColorBrush PopupEdgeTop = Create();
        private static readonly SolidColorBrush PopupEdgeMid = Create();
        private static readonly SolidColorBrush PopupEdgeBottom = Create();

        internal static readonly Brush Glass = Gradient(GlassTop, GlassBottom);
        internal static readonly Brush GlassEdge = Gradient(RimTop, RimBottom);
        internal static readonly Brush LiquidEdge = MultiGradient(new Point(0, 0), new Point(1, 1),
            new[] { EdgeStop0, EdgeStop1, EdgeStop2 },
            new[] { 0.0, 0.48, 1.0 });
        internal static readonly Brush LiquidBevel = Brushes.Transparent;
        internal static readonly Brush LiquidSheen = MultiGradient(new Point(0, 0), new Point(0, 1),
            new[] { SheenStop0, SheenStop1 },
            new[] { 0.0, 0.25 });
        internal static readonly Brush LiquidInnerRim = Brushes.Transparent;
        internal static readonly Brush PopupBorder = MultiGradient(new Point(0, 0), new Point(1, 1),
            new[] { PopupEdgeTop, PopupEdgeMid, PopupEdgeBottom },
            new[] { 0.0, 0.50, 1.0 });

        internal static ThemePreference Preference { get; private set; }
        internal static bool IsLight { get; private set; }
        internal static Color BaseSurfaceColor { get; private set; }
        internal static SurfaceStyle ActiveSurfaceStyle { get; private set; }
        internal static double ActiveLiquidTransparency { get; private set; }
        internal static bool IsLiquidGlass { get { return ActiveSurfaceStyle == SurfaceStyle.LiquidGlass && !SystemParameters.HighContrast; } }
        internal static float LiquidBlurIntensity
        {
            get
            {
                if (!IsLiquidGlass) return 0f;
                return MaterialSurface.BlurForTransparency(ActiveLiquidTransparency);
            }
        }
        internal static event Action SurfaceChanged;

        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Morf", "theme.txt");

        static ThemePalette()
        {
            ActiveSurfaceStyle = SurfaceStyle.SoftGlass;
            ActiveLiquidTransparency = 0.50;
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

        internal static void ApplySurface(SurfaceStyle style, double liquidTransparency)
        {
            double clamped = WidgetSettings.ClampLiquidTransparency(liquidTransparency);
            bool changed = ActiveSurfaceStyle != style || Math.Abs(ActiveLiquidTransparency - clamped) > 0.001;
            ActiveSurfaceStyle = style;
            ActiveLiquidTransparency = clamped;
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
            if (SystemParameters.HighContrast)
            {
                IsLight = false;
                BaseSurfaceColor = SystemColors.WindowColor;
                foreach (var brush in new[] { Surface, Card, Shelf, Button, PopupSurface, PopupCard }) Set(brush, SystemColors.WindowColor);
                foreach (var brush in new[] { Text, Muted }) Set(brush, SystemColors.WindowTextColor);
                foreach (var brush in new[] { Accent, StrokeHover, Stroke, PopupEdgeTop, PopupEdgeMid, PopupEdgeBottom }) Set(brush, SystemColors.HighlightColor);
                foreach (var brush in new[] { AccentDark, AccentHover, Hover, Pressed }) Set(brush, SystemColors.ControlColor);
                foreach (var brush in new[] { GlassTop, GlassBottom, PlayInk }) Set(brush, SystemColors.WindowColor);
                foreach (var brush in new[] { RimTop, RimBottom, PlaySurface }) Set(brush, SystemColors.WindowTextColor);
                foreach (var brush in new[] { EdgeStop0, EdgeStop1, EdgeStop2 }) Set(brush, SystemColors.WindowTextColor);
                foreach (var brush in new[] { SheenStop0, SheenStop1 }) Set(brush, Colors.Transparent);
                Set(Danger, SystemColors.HighlightColor); Set(DangerHover, SystemColors.ControlColor); Set(DangerInk, SystemColors.HighlightTextColor);
                return;
            }
            bool light = Preference == ThemePreference.Light;
            if (Preference == ThemePreference.System)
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
            IsLight = light;
            bool liquid = ActiveSurfaceStyle == SurfaceStyle.LiquidGlass;
            BaseSurfaceColor = light ? Color.FromRgb(0xF3, 0xF3, 0xF5) : Color.FromRgb(0x24, 0x24, 0x26);
            Set(Surface, BaseSurfaceColor);

            if (liquid)
            {
                int level = MaterialSurface.LevelOf(ActiveLiquidTransparency);
                byte popupAlpha = level == 0 ? MaterialSurface.LiquidFillOpacity(level, light)
                    : (light ? (byte)(level == 1 ? 163 : 196) : (byte)(level == 1 ? 149 : 178));
                byte cardAlpha = light
                    ? (byte)(level == 0 ? 64 : level == 1 ? 96 : 132)
                    : (byte)(level == 0 ? 14 : level == 1 ? 20 : 28);
                byte shelfAlpha = light
                    ? (byte)(level == 0 ? 48 : level == 1 ? 74 : 104)
                    : (byte)(level == 0 ? 42 : level == 1 ? 58 : 76);
                byte buttonAlpha = light
                    ? (byte)(level == 0 ? 72 : level == 1 ? 104 : 138)
                    : (byte)(level == 0 ? 18 : level == 1 ? 26 : 36);

                Set(Text, light ? 0x111318 : 0xFFFFFF);
                Set(Muted, light ? Color.FromArgb(198, 36, 40, 50) : Color.FromArgb(208, 224, 228, 236));
                Set(Accent, light ? 0x0A84FF : 0x5E9BFF);
                Set(AccentDark, light ? Color.FromArgb(46, 10, 132, 255) : Color.FromArgb(58, 94, 155, 255));
                Set(AccentHover, light ? 0x262830 : 0xECEEF2);
                Set(Stroke, light ? Color.FromArgb(34, 18, 22, 32) : Color.FromArgb(36, 255, 255, 255));
                Set(StrokeHover, light ? Color.FromArgb(66, 18, 22, 32) : Color.FromArgb(72, 255, 255, 255));
                Set(Card, light ? Color.FromArgb(cardAlpha, 255, 255, 255) : Color.FromArgb(cardAlpha, 255, 255, 255));
                Set(Shelf, light ? Color.FromArgb(shelfAlpha, 232, 236, 244) : Color.FromArgb(shelfAlpha, 0, 0, 0));
                Set(Button, light ? Color.FromArgb(buttonAlpha, 255, 255, 255) : Color.FromArgb(buttonAlpha, 255, 255, 255));
                Set(Hover, light ? Color.FromArgb((byte)Math.Min(210, buttonAlpha + 40), 255, 255, 255) : Color.FromArgb((byte)Math.Min(96, buttonAlpha + 26), 255, 255, 255));
                Set(Pressed, light ? Color.FromArgb((byte)Math.Min(235, buttonAlpha + 68), 255, 255, 255) : Color.FromArgb((byte)Math.Min(128, buttonAlpha + 44), 255, 255, 255));
                Set(PlaySurface, light ? Color.FromArgb(236, 22, 24, 30) : Color.FromArgb(245, 255, 255, 255));
                Set(PlayInk, light ? 0xFFFFFF : 0x16181E);
                Set(PopupSurface, light ? Color.FromArgb(popupAlpha, 246, 247, 250) : Color.FromArgb(popupAlpha, 26, 26, 30));
                Set(PopupCard, light ? Color.FromArgb(popupAlpha, 248, 249, 252) : Color.FromArgb(popupAlpha, 28, 28, 32));
            }
            else
            {
                Set(Text, light ? 0x202024 : 0xF5F5F7);
                Set(Muted, light ? 0x66666D : 0xAEAEB5);
                Set(Accent, light ? 0x5856D6 : 0xA5A3FF);
                Set(AccentDark, light ? 0xEBEAFF : 0x35334F);
                Set(AccentHover, light ? 0x424246 : 0xD7D7DC);
                Set(Stroke, light ? 0xD4D4DA : 0x48484D);
                Set(StrokeHover, light ? 0xA9A9B0 : 0x6E6E76);
                Set(Card, light ? 0xFFFFFF : 0x303034);
                Set(Shelf, light ? 0xE8E8ED : 0x202023);
                Set(Button, light ? 0xE4E4E9 : 0x3A3A40);
                Set(Hover, light ? 0xDADAE2 : 0x46464E);
                Set(Pressed, light ? 0xCACAD4 : 0x51515B);
                Set(PlaySurface, light ? 0x262629 : 0xF5F5F7);
                Set(PlayInk, light ? 0xFFFFFF : 0x232326);
                Set(PopupSurface, BaseSurfaceColor);
                Set(PopupCard, light ? 0xFFFFFF : 0x303034);
            }

            Set(Danger, light ? 0xB42332 : 0xB93240);
            Set(DangerHover, light ? 0x941D2A : 0x9D2935);
            Set(DangerInk, 0xFFFFFF);

            Set(GlassTop, Color.FromArgb(248, (byte)(light ? 252 : 52), (byte)(light ? 252 : 52), (byte)(light ? 254 : 56)));
            Set(GlassBottom, Color.FromArgb(240, (byte)(light ? 234 : 29), (byte)(light ? 234 : 29), (byte)(light ? 240 : 32)));
            Set(RimTop, Color.FromArgb((byte)(light ? 204 : 96), 255, 255, 255));
            Set(RimBottom, Color.FromArgb((byte)(light ? 130 : 54), 255, 255, 255));

            // Understated, razor-clean 1px iOS 26 specular hairline
            Set(EdgeStop0, Color.FromArgb((byte)(light ? 204 : 88), 255, 255, 255));
            Set(EdgeStop1, light ? Color.FromArgb(42, 20, 24, 36) : Color.FromArgb(24, 255, 255, 255));
            Set(EdgeStop2, Color.FromArgb((byte)(light ? 148 : 58), 255, 255, 255));

            Set(SheenStop0, Color.FromArgb((byte)(light ? 24 : 10), 255, 255, 255));
            Set(SheenStop1, Colors.Transparent);

            if (liquid)
            {
                Set(PopupEdgeTop, Color.FromArgb((byte)(light ? 175 : 64), 255, 255, 255));
                Set(PopupEdgeMid, light ? Color.FromArgb(34, 20, 24, 36) : Color.FromArgb(20, 255, 255, 255));
                Set(PopupEdgeBottom, Color.FromArgb((byte)(light ? 128 : 42), 255, 255, 255));
            }
            else
            {
                Color strokeColor = Stroke.Color;
                Set(PopupEdgeTop, strokeColor);
                Set(PopupEdgeMid, strokeColor);
                Set(PopupEdgeBottom, strokeColor);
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
}
