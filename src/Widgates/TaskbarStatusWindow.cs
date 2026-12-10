using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.Networking.Connectivity;

namespace Widgates
{
    internal sealed class TaskbarStatusWindow : Window
    {
        private readonly Grid statusSurface, statusConnection, statusBattery, statusWireless;
        private readonly ColumnDefinition batteryColumn;
        private readonly TextBlock statusClock;
        private readonly Path statusPower, statusEthernet, statusOffline;
        private readonly Path[] statusWifiBars;
        private readonly SolidColorBrush[] statusInks;
        private readonly DropShadowEffect[] statusShadows;
        private readonly bool?[] darkInk = new bool?[3];
        private readonly DispatcherTimer clock = new DispatcherTimer(DispatcherPriority.Background);
        private readonly Func<Task<TaskbarNetwork>> readNetwork;
        private HwndSource hwndSource;
        private Rect pixels = Rect.Empty;
        private string statusPowerText;
        private bool statusPluggedIn;
        private TaskbarNetwork statusNetwork;
        private bool wanted, closed, watchingNetwork, readingNetwork, networkPending, readingStatusContrast, statusContrastPending;
        internal bool Active { get { return wanted && IsVisible; } }

        internal TaskbarStatusWindow(Func<Task<TaskbarNetwork>> readNetwork = null)
        {
            this.readNetwork = readNetwork ?? (() => Task.Run(() => TaskbarNetwork.Read()));
            statusInks = new[] { new SolidColorBrush(), new SolidColorBrush(), new SolidColorBrush() };
            statusWireless = CreateWifiGlyph(out statusWifiBars, statusInks[0]);
            statusEthernet = TaskbarIslandWindow.StrokeGlyph("M 2,2 H 12 V 8 H 2 Z M 7,8 V 11 M 4,11 H 10", 13);
            statusOffline = TaskbarIslandWindow.StrokeGlyph("M 2,4 Q 6,1 10,4 M 4,7 Q 6,5.5 8,7 M 6,10 H 6.2 M 2,11 L 11,2", 13);
            statusEthernet.Stroke = statusOffline.Stroke = statusInks[0];
            statusConnection = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            statusConnection.Children.Add(statusWireless);
            statusConnection.Children.Add(statusEthernet);
            statusConnection.Children.Add(statusOffline);

            statusClock = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = statusInks[1],
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Typography.SetNumeralAlignment(statusClock, FontNumeralAlignment.Tabular);
            statusPower = new Path { Fill = statusInks[2] };
            var batteryOutline = new Path { Data = Geometry.Parse("M 4,2 H 22 Q 24,2 24,4 V 12 Q 24,14 22,14 H 4 Q 2,14 2,12 V 4 Q 2,2 4,2 Z M 26,6 V 10"),
                Stroke = statusInks[2], StrokeThickness = 1, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            statusBattery = new Grid { Width = 28, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            statusBattery.Children.Add(batteryOutline);
            statusBattery.Children.Add(statusPower);

            var parts = new FrameworkElement[] { statusConnection, statusClock, statusBattery };
            statusShadows = new DropShadowEffect[parts.Length];
            for (int index = 0; index < parts.Length; index++)
            {
                statusShadows[index] = new DropShadowEffect { BlurRadius = 2, Direction = 270, ShadowDepth = 0.65, Opacity = 0.60 };
                parts[index].Effect = statusShadows[index];
            }
            statusSurface = new Grid { Opacity = 0 };
            statusSurface.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statusSurface.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            batteryColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            statusSurface.ColumnDefinitions.Add(batteryColumn);
            Grid.SetColumn(statusClock, 1);
            Grid.SetColumn(statusBattery, 2);
            foreach (var part in parts) statusSurface.Children.Add(part);
            ApplyHiddenStatusColors(null);
            Title = "Morf Görev Çubuğu Özeti";
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Focusable = false;
            Background = Brushes.Transparent;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Content = statusSurface;
            IsHitTestVisible = false;
            UseLayoutRounding = true;
            ThemePalette.SurfaceChanged += OnSurfaceChanged;
            SourceInitialized += (_, __) =>
            {
                hwndSource = (HwndSource)PresentationSource.FromVisual(this);
                const int exStyle = -20;
                SetWindowLong(hwndSource.Handle, exStyle, GetWindowLong(hwndSource.Handle, exStyle) | 0x080000A0);
                hwndSource.AddHook(WindowMessage);
            };
            clock.Tick += (_, __) =>
            {
                clock.Stop();
                if (!Active) return;
                RefreshClock();
                ReadNetwork();
                RefreshContrast();
            };
            Closed += (_, __) =>
            {
                closed = true;
                wanted = false;
                clock.Stop();
                StopWatchingNetwork();
                ThemePalette.SurfaceChanged -= OnSurfaceChanged;
                if (hwndSource != null) { hwndSource.RemoveHook(WindowMessage); hwndSource = null; }
            };
        }

        internal void Present(Rect anchor, double scale)
        {
            if (closed || anchor.IsEmpty || scale <= 0) return;
            double width = Math.Min(anchor.Width, 118 * scale), height = 24 * scale;
            var bounds = new Rect(anchor.Left + (anchor.Width - width) / 2, anchor.Bottom - height - 4 * scale, width, height);
            bool entering = !wanted;
            wanted = true;
            if (!IsVisible || bounds != pixels)
            {
                Width = bounds.Width / scale;
                Height = bounds.Height / scale;
                Left = bounds.Left / scale;
                Top = bounds.Top / scale;
                if (!IsVisible) Show();
                SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), (int)Math.Round(bounds.Left), (int)Math.Round(bounds.Top),
                    (int)Math.Round(bounds.Width), (int)Math.Round(bounds.Height), 0x0010);
                pixels = bounds;
            }
            if (entering)
            {
                RefreshClock();
                StartWatchingNetwork();
                ReadNetwork();
                FadeHiddenStatus(true);
            }
            RefreshContrast();
        }

        internal void Dismiss(bool animate = false)
        {
            bool wasWanted = wanted;
            wanted = false;
            clock.Stop();
            StopWatchingNetwork();
            if (IsVisible && (wasWanted || !animate)) FadeHiddenStatus(false, animate);
        }

        private void RefreshClock()
        {
            RefreshHiddenStatus();
            var now = DateTime.Now;
            clock.Interval = TimeSpan.FromMilliseconds(Math.Max(500, (60 - now.Second) * 1000 - now.Millisecond + 100));
            clock.Start();
        }

        private void StartWatchingNetwork()
        {
            try { NetworkInformation.NetworkStatusChanged += OnNetworkChanged; watchingNetwork = true; }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void StopWatchingNetwork()
        {
            if (!watchingNetwork) return;
            watchingNetwork = false;
            try { NetworkInformation.NetworkStatusChanged -= OnNetworkChanged; }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void OnNetworkChanged(object sender)
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(ReadNetwork));
        }

        private async void ReadNetwork()
        {
            if (closed || !Active) return;
            if (readingNetwork) { networkPending = true; return; }
            readingNetwork = true;
            try
            {
                do
                {
                    networkPending = false;
                    var state = await readNetwork();
                    if (!closed && Active && !networkPending) SetNetwork(state);
                }
                while (!closed && Active && networkPending);
            }
            finally { readingNetwork = false; }
        }

        private void SetNetwork(TaskbarNetwork state)
        {
            statusNetwork = state;
            RefreshHiddenStatus();
        }

        private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (Active && (message == 0x0218 || message == 0x001E))
            {
                clock.Stop();
                RefreshClock();
            }
            return IntPtr.Zero;
        }

        internal async void RefreshContrast()
        {
            if (!Active || pixels.IsEmpty) return;
            if (readingStatusContrast) { statusContrastPending = true; return; }
            readingStatusContrast = true;
            try
            {
                do
                {
                    statusContrastPending = false;
                    var bounds = pixels;
                    var foreground = TaskbarNativeShell.ForegroundWindow;
                    double?[] luminance = SystemParameters.HighContrast ? null
                        : await Task.Run(() => TaskbarStatusContrast.Read(bounds));
                    if (!closed && Active && bounds == pixels && foreground == TaskbarNativeShell.ForegroundWindow)
                        ApplyHiddenStatusColors(luminance);
                }
                while (!closed && Active && statusContrastPending);
            }
            finally { readingStatusContrast = false; }
        }

        private void OnSurfaceChanged()
        {
            if (closed || Dispatcher.HasShutdownStarted) return;
            ApplyHiddenStatusColors(null);
            if (Active) RefreshContrast();
        }

        private void ApplyHiddenStatusColors(double?[] luminance)
        {
            bool highContrast = SystemParameters.HighContrast;
            for (int index = 0; index < statusInks.Length; index++)
            {
                double? sample = luminance == null ? null : luminance[index];
                bool useDark = TaskbarStatusContrast.UseDarkInk(sample, darkInk[index], ThemePalette.IsLight);
                if (sample.HasValue) darkInk[index] = useDark;
                statusInks[index].Color = highContrast ? SystemColors.WindowTextColor : useDark ? Colors.Black : Colors.White;
                statusShadows[index].Color = highContrast ? SystemColors.WindowColor : useDark ? Colors.White : Colors.Black;
            }
        }

        internal static Grid CreateWifiGlyph(out Path[] bars, Brush ink = null)
        {
            var glyph = new Grid { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
            string[] shapes = { "M 6.4,10.5 H 6.6", "M 4.6,8.4 Q 6.5,6.7 8.4,8.4",
                "M 2.7,6.4 Q 6.5,3.1 10.3,6.4", "M 1,4.3 Q 6.5,-0.3 12,4.3" };
            bars = new Path[shapes.Length];
            for (int index = 0; index < shapes.Length; index++)
            {
                bars[index] = new Path { Data = Geometry.Parse(shapes[index]), Stroke = ink ?? ThemePalette.Text,
                    StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                glyph.Children.Add(bars[index]);
            }
            return glyph;
        }

        internal static void ApplyNetworkGlyphs(TaskbarNetwork state, Path[] bars,
            FrameworkElement wireless, FrameworkElement ethernet, FrameworkElement offline)
        {
            wireless.Visibility = state.Wifi ? Visibility.Visible : Visibility.Collapsed;
            ethernet.Visibility = state.Ethernet ? Visibility.Visible : Visibility.Collapsed;
            offline.Visibility = !state.Wifi && !state.Ethernet ? Visibility.Visible : Visibility.Collapsed;
            for (int index = 0; index < bars.Length; index++)
                bars[index].Opacity = index < state.Bars.GetValueOrDefault() ? 1 : 0.25;
        }

        private void RefreshHiddenStatus()
        {

            statusClock.Text = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.CurrentCulture);
            ApplyNetworkGlyphs(statusNetwork, statusWifiBars, statusWireless, statusEthernet, statusOffline);
            var power = TaskbarIslandWindow.ReadPower();
            bool hasBattery = power.HasValue && (power.Value.BatteryFlag & 128) == 0 && power.Value.BatteryLifePercent <= 100;
            UpdateHiddenBatteryNumber(hasBattery ? power.Value.BatteryLifePercent.ToString(CultureInfo.CurrentCulture) : "",
                hasBattery && power.Value.ACLineStatus == 1);
            statusBattery.Visibility = hasBattery ? Visibility.Visible : Visibility.Collapsed;
            batteryColumn.Width = hasBattery ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            AutomationProperties.SetName(statusConnection, statusNetwork.Hint);
        }

        private void UpdateHiddenBatteryNumber(string number, bool pluggedIn)
        {
            if (number == statusPowerText && pluggedIn == statusPluggedIn) return;
            statusPowerText = number;
            statusPluggedIn = pluggedIn;
            AutomationProperties.SetName(statusBattery, "Pil %" + number + (pluggedIn ? ", prizde" : ""));
            if (number.Length == 0) { statusPower.Data = null; return; }

            var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var text = new FormattedText(number, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 9,
                statusPower.Fill, VisualTreeHelper.GetDpi(statusBattery).PixelsPerDip);
            var geometry = text.BuildGeometry(new Point());
            var ink = geometry.Bounds;
            const double boltWidth = 4.5, boltGap = 1.5;
            double left = 13 - (ink.Width + (pluggedIn ? boltWidth + boltGap : 0)) / 2;
            var centered = new GeometryGroup { Transform = new TranslateTransform(left - ink.Left, 8 - ink.Top - ink.Height / 2) };
            centered.Children.Add(geometry);
            var label = new GeometryGroup();
            label.Children.Add(centered);
            if (pluggedIn)
            {
                var bolt = new GeometryGroup { Transform = new TranslateTransform(left + ink.Width + boltGap, 5) };
                bolt.Children.Add(Geometry.Parse("M 2.5,0 L 0,3.4 H 1.9 L 1.2,6 L 4.5,2.1 H 2.8 Z"));
                label.Children.Add(bolt);
            }
            label.Freeze();
            statusPower.Data = label;
        }

        private void FadeHiddenStatus(bool showing, bool animate = true)
        {
            double from = statusSurface.Opacity;
            double target = showing ? 1 : 0;
            statusSurface.BeginAnimation(OpacityProperty, null);
            statusSurface.Opacity = target;
            if (!animate || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast || Math.Abs(from - target) < 0.01)
            {
                if (!showing) Hide();
                return;
            }
            var fade = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(140)) { FillBehavior = FillBehavior.Stop };
            if (!showing) fade.Completed += (_, __) => { if (!wanted && !closed && IsVisible) Hide(); };
            statusSurface.BeginAnimation(OpacityProperty, fade);
        }
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
