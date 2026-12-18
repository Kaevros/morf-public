using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace Widgates
{
    internal static class DesktopAndSurfaceChecks
    {
        internal static async Task RunAsync(string output)
        {
            Check(!PlatformSupport.IsSupported(new Version(10, 0, 10240))
                && PlatformSupport.IsSupported(new Version(10, 0, 17763))
                && PlatformSupport.IsSupported(new Version(10, 0, 19045))
                && PlatformSupport.IsSupported(new Version(10, 0, 22000))
                && PlatformSupport.IsSupported(new Version(10, 0, 26100)),
                "Platform gate accepts Windows 10 1809+ and Windows 11, excluding older media API baselines");
            var preferences = new WidgetSettings { Style = SurfaceStyle.LiquidGlass, GlassStrength = 0.8, LiquidTransparency = 0.75,
                FollowDesktops = false, Opacity = 0.7, GlassTint = "#5078ba", TaskbarReserveSpace = true, WindowsTaskbarHiddenStatus = true };
            string path = Path.Combine(output, "glass.settings");
            Check(preferences.Save(path), "Glass and desktop preferences can be saved");
            var restored = WidgetSettings.Load(path);
            Check(restored.WindowsTaskbarHiddenStatus && !restored.TaskbarIsland, "The independent Windows summary preference survives reload");
            Check(restored.Style == SurfaceStyle.LiquidGlass && restored.GlassStrength == 0.8 && restored.LiquidTransparency == 0.75
                && !restored.FollowDesktops && restored.GlassTint == "#5078BA" && restored.TaskbarReserveSpace,
                "Independent Liquid Glass transparency and existing preferences survive reload");
            File.WriteAllText(path, "HideWhenIdle=False\nOpacity=0.75");
            restored = WidgetSettings.Load(path);
            Check(!restored.WindowsTaskbarHiddenStatus, "Older preferences leave the Windows summary off");
            Check(restored.Style == SurfaceStyle.LiquidGlass && restored.FollowDesktops && !restored.HideWhenIdle
                && Math.Abs(restored.LiquidTransparency - 0.50) < 0.001 && !restored.TaskbarReserveSpace,
                "Older settings retain their choices and receive safe material/desktop defaults");
            File.WriteAllText(path, "Style=Solid\nOpacity=0.80");
            Check(WidgetSettings.Load(path).Style == SurfaceStyle.Gradient,
                "Legacy Solid settings migrate to the blurred Gradyan surface");
            File.WriteAllText(path, "Style=SoftGlass\nGlassTint=");
            Check(WidgetSettings.Load(path).Style == SurfaceStyle.LiquidGlass,
                "Legacy untinted SoftGlass settings migrate to Liquid Glass");
            File.WriteAllText(path, "Style=Glass\nGlassTint=#5078BA");
            var migratedGlass = WidgetSettings.Load(path);
            Check(migratedGlass.Style == SurfaceStyle.Gradient && migratedGlass.GlassTint == "#5078BA",
                "Legacy tinted Glass settings migrate to Gradyan preserving their color");
            var material = new MaterialSurface();
            material.Update(preferences, false);
            var background = material.Background;
            material.Update(preferences, false);
            Check(ReferenceEquals(background, material.Background) && background.IsFrozen,
                "Unchanged material reuses frozen brushes without rebuilding visual effects");
            Check(material.Edge is LinearGradientBrush && material.Edge.IsFrozen
                && material.Highlight is LinearGradientBrush && material.Highlight.IsFrozen
                && material.InsetEdge is LinearGradientBrush && material.InsetEdge.IsFrozen,
                "Liquid Glass uses cached optical edge, highlight and inset brushes without an animation clock");
            var previousStyle = ThemePalette.ActiveSurfaceStyle;
            double previousLiquid = ThemePalette.ActiveLiquidTransparency;
            double previousOpacity = ThemePalette.ActiveOpacity;
            string previousTint = ThemePalette.ActiveGlassTint;
            try
            {
                ThemePalette.ApplySurface(SurfaceStyle.LiquidGlass, MaterialSurface.TransparencyForLevel(0));
                float clearBlur = ThemePalette.LiquidBlurIntensity;
                byte clearPopup = ThemePalette.PopupSurface.Color.A;
                Check(clearPopup == MaterialSurface.LiquidFillOpacity(0, ThemePalette.IsLight),
                    "The clear Liquid Glass level synchronizes window and popup opacity");
                ThemePalette.ApplySurface(SurfaceStyle.LiquidGlass, MaterialSurface.TransparencyForLevel(1));
                float balancedBlur = ThemePalette.LiquidBlurIntensity;
                byte balancedPopup = ThemePalette.PopupSurface.Color.A;
                ThemePalette.ApplySurface(SurfaceStyle.LiquidGlass, 0.32);
                byte customPopup = ThemePalette.PopupSurface.Color.A;
                ThemePalette.ApplySurface(SurfaceStyle.LiquidGlass, MaterialSurface.TransparencyForLevel(2));
                float tintedBlur = ThemePalette.LiquidBlurIntensity;
                byte tintedPopup = ThemePalette.PopupSurface.Color.A;
                Check(ThemePalette.IsLiquidGlass && ThemePalette.HasBackdrop
                    && clearBlur > 0 && clearBlur < balancedBlur && balancedBlur > 0.7 && balancedBlur < tintedBlur && tintedBlur >= 0.99f
                    && clearPopup < balancedPopup && balancedPopup < customPopup && customPopup < tintedPopup && tintedPopup < 255,
                    "Liquid Glass provides continuous translucent interpolation from Saydam through custom percentages to Hafif Renkli");
                ThemePalette.ApplySurface(SurfaceStyle.Gradient, 0.50, 0.72, "#5078BA");
                Check(!ThemePalette.IsLiquidGlass && ThemePalette.HasBackdrop && ThemePalette.BackdropBlurIntensity > 0.5f
                    && ThemePalette.PopupSurface.Color.A < 255 && ThemePalette.PopupCard.Color.A < 255,
                    "Gradyan provides a single uniform color with live backdrop blur across windows and popups");
            }
            finally { ThemePalette.ApplySurface(previousStyle, previousLiquid, previousOpacity, previousTint); }
            byte previousAlpha = ((SolidColorBrush)material.Background).Color.A;
            preferences.LiquidTransparency = 0.25;
            material.Update(preferences, false);
            Check(((SolidColorBrush)material.Background).Color.A > previousAlpha,
                "Liquid Glass transparency changes the glass fill independently of text");
            byte liquidAlpha = ((SolidColorBrush)material.Background).Color.A;
            preferences.Opacity = 0.45; preferences.GlassStrength = 0;
            material.Update(preferences, false);
            Check(((SolidColorBrush)material.Background).Color.A == liquidAlpha && material.Background.Opacity == 1,
                "Other surface opacity cannot alter Liquid Glass transparency");
            preferences.Style = SurfaceStyle.Gradient;
            preferences.GlassTint = "";
            material.Update(preferences, false);
            var neutralGradyan = (SolidColorBrush)material.Background;
            Check(neutralGradyan.IsFrozen && neutralGradyan.Color.A < 255 && ReferenceEquals(material.Highlight, Brushes.Transparent),
                "Gradyan uses a single uniform translucent SolidColorBrush without multi-stop gradients");
            preferences.Opacity = 0.90;
            material.Update(preferences, false);
            Check(((SolidColorBrush)material.Background).Color.A > neutralGradyan.Color.A,
                "Gradyan opacity adjusts fill alpha independently of text");
            preferences.GlassTint = "#BA6786";
            material.Update(preferences, false);
            var tintedGradyan = (SolidColorBrush)material.Background;
            Check(tintedGradyan.IsFrozen && tintedGradyan.Color != neutralGradyan.Color,
                "Selecting a uniform Gradyan color updates its single-tone fill cleanly");
            material.Update(preferences, true);
            Check(material.Background.Opacity == 1 && ((SolidColorBrush)material.Background).Color.A == 255
                && ReferenceEquals(material.Highlight, Brushes.Transparent),
                "High contrast removes glass highlights and forces opaque system colors");
            preferences.Style = SurfaceStyle.LiquidGlass;
            material.Update(preferences, false);
            Brush liquidBackground = material.Background;
            preferences.GlassTint = "#52846C";
            material.Update(preferences, false);
            Check(ReferenceEquals(liquidBackground, material.Background), "Tint neither recolors nor rebuilds Liquid Glass");

            var owner = new IntPtr(10);
            var foreground = new IntPtr(20);
            var fake = new FakeDesktop();
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            var link = new VirtualDesktopLink(() => fake);
            var result = await link.RefreshAsync(owner, foreground, true);
            Check(result.Available && result.OnCurrentDesktop && fake.QueryThread != uiThread,
                "Desktop queries execute off the UI dispatcher");
            Check(fake.MoveCount == 0, "Current desktop checks do not move a window unnecessarily");
            fake = new FakeDesktop { Current = false };
            result = await new VirtualDesktopLink(() => fake).RefreshAsync(owner, foreground, true);
            Check(result.Transition && result.OnCurrentDesktop && fake.MovedWindow == owner && fake.MoveCount == 1,
                "Desktop following moves only this widget and preserves its window identity");
            fake = new FakeDesktop { Current = false };
            result = await new VirtualDesktopLink(() => fake).RefreshAsync(owner, foreground, false);
            Check(!result.OnCurrentDesktop && fake.MoveCount == 0 && fake.ProbeCount == 0,
                "Disabling desktop following leaves the widget on its existing desktop");
            fake = new FakeDesktop { Current = false, EmptyForegroundId = true };
            result = await new VirtualDesktopLink(() => fake).RefreshAsync(owner, foreground, true);
            Check(result.OnCurrentDesktop && fake.ProbeCount == 1,
                "An empty desktop can use a non-activating current-desktop probe");
            fake = new FakeDesktop { Current = false, DenyMove = true };
            result = await new VirtualDesktopLink(() => fake).RefreshAsync(owner, foreground, true);
            Check(result.Available && !result.OnCurrentDesktop, "A denied desktop move remains a recoverable hidden state");
            result = await new VirtualDesktopLink(() => { throw new COMException("Shell unavailable"); }).RefreshAsync(owner, foreground, true);
            Check(!result.Available, "Unavailable desktop COM access does not crash the widget");
        }

        private static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
        }

        private sealed class FakeDesktop : IDesktopBridge
        {
            internal bool Current = true, DenyMove, EmptyForegroundId;
            internal int MoveCount, ProbeCount, QueryThread;
            internal IntPtr MovedWindow;
            public bool IsCurrent(IntPtr window, out bool current)
            {
                QueryThread = Thread.CurrentThread.ManagedThreadId;
                current = window == new IntPtr(10) ? Current : true;
                return true;
            }
            public bool DesktopId(IntPtr window, out Guid id) { id = EmptyForegroundId ? Guid.Empty : new Guid("00000000-0000-0000-0000-000000000001"); return true; }
            public bool Move(IntPtr window, Guid desktop) { MoveCount++; MovedWindow = window; Current = !DenyMove; return !DenyMove; }
            public Guid ProbeCurrentDesktop() { ProbeCount++; return new Guid("00000000-0000-0000-0000-000000000001"); }
            public void Dispose() { }
        }
    }
}
