using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.Networking.Connectivity;

namespace Widgates
{
    internal sealed partial class TaskbarIslandWindow : Window
    {
        private const int SlotWidth = 36, IslandHeight = 40;
        private static readonly SolidColorBrush BatteryLowBrush = FrozenBrush(220, 106, 105);
        private static readonly SolidColorBrush BatterySaverBrush = FrozenBrush(195, 151, 81);
        private static readonly SolidColorBrush BatteryChargingBrush = FrozenBrush(107, 173, 141);
        private readonly MaterialSurface material = new MaterialSurface();
        private readonly Border surface;
        private readonly StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button start, searchButton, taskViewButton, more, trayOverflowButton, quickSettingsButton, clockButton, showDesktop;
        private readonly System.Windows.Shapes.Path[] wifiBars;
        private readonly FrameworkElement wifiGlyph, ethernetGlyph, disconnectedGlyph;
        private readonly Border networkAnchor, volumeAnchor, brightnessAnchor;
        private readonly ToolTip networkTooltip = new ToolTip(), volumeTooltip = new ToolTip(), brightnessTooltip = new ToolTip();
        private readonly TextBlock volumeGlyph, brightnessGlyph;
        private readonly SystemVolume systemVolume = new SystemVolume();
        private int? currentBrightness, pendingBrightnessTarget;
        private int brightnessWheelRemainder;
        private bool writingBrightness;
        private readonly StackPanel batteryPanel;
        private readonly Border batteryFill, batteryShell, batteryCap;
        private readonly TextBlock batteryText, clockTime, clockDate;
        private readonly ToolTip batteryTooltip = new ToolTip();
        private readonly System.Windows.Shapes.Path batteryCharging;
        private readonly Border rightDivider;
        private readonly GlassBackdrop backdrop;
        private readonly DispatcherTimer refresh, clockTimer, noticeTimer;
        private readonly Dictionary<string, AppSlot> slots = new Dictionary<string, AppSlot>(StringComparer.OrdinalIgnoreCase);
        private readonly List<TaskbarPinItem> pins = new List<TaskbarPinItem>();
        private readonly List<AppSlot> displayOrder = new List<AppSlot>();
        private readonly Action openSettings, openMixer, finishTrayReveal, onSystemVolumeChanged;
        private readonly Func<bool, bool, bool, bool> setReplacement;
        private readonly Func<IntPtr> revealTray;
        private readonly TaskbarStartMenuWindow startMenu;
        private readonly TaskbarCalendarWindow calendar;
        private readonly TaskbarQuickSettingsWindow quickSettings;
        private readonly TaskbarStartKeyHook startKeyHook;
        private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        private readonly uint appBarCallback = RegisterWindowMessage("MorfTaskbarAppBar");
        private readonly TaskbarAppBar appBar = new TaskbarAppBar();
        private TaskbarWindows tracker;
        private HwndSource source;
        private ContextMenu menu;
        private ToolTip actionNotice;
        private TaskbarTrayWindow trayPanel;
        private CancellationTokenSource trayRequest;
        private WidgetSettings currentSettings;
        private bool fullscreen, shellFullscreen;
        private int desktopToggle, lastDisplayCount = 1;
        private bool showingDesktop;
        private bool readingNetwork, networkPending, watchingNetworkStatus;
        private bool InFullscreen { get { return fullscreen || shellFullscreen; } }
        internal bool ReplacementActive { get { return replacementActive; } }
        private string layoutSignature = "";
        private string monitorDevice;
        private bool geometryDirty = true;
        private bool shellRecreated;
        private bool reserveSpace;
        private bool replacementActive;
        private bool cloaked;
        private int nativeTaskbarTop;
        private bool closed;
        private int shownApps;
        private DisplayMonitor monitor;
        private IntPtr lastActiveWindow;
        private DateTime taskViewRequestedAt;

        internal TaskbarIslandWindow(Action openSettings, Action openMixer, Func<bool, bool, bool, bool> setReplacement,
            Func<IntPtr> revealTray, Action finishTrayReveal, IEnumerable<TaskbarPinItem> initialPins = null,
            AppNotificationListener notifications = null, Func<AppMessage, Task<string>> openNotification = null,
            Action onSystemVolumeChanged = null, Func<bool> saveQuickTileOrder = null)
        {
            this.openSettings = openSettings;
            this.openMixer = openMixer;
            this.setReplacement = setReplacement;
            this.revealTray = revealTray;
            this.finishTrayReveal = finishTrayReveal;
            this.onSystemVolumeChanged = onSystemVolumeChanged;

            Title = "Morf Görev Adası";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            Height = IslandHeight;
            Width = 240;

            PopupTheme.ApplyTooltips(Resources);
            KeyboardNavigation.SetTabNavigation(row, KeyboardNavigationMode.Cycle);
            row.Resources[typeof(Button)] = MakeButtonStyle();

            pins.AddRange(initialPins ?? TaskbarPins.Load());
            startMenu = new TaskbarStartMenuWindow(() => new List<TaskbarPinItem>(pins), TogglePin, openSettings);
            calendar = new TaskbarCalendarWindow(notifications, openNotification);
            quickSettings = new TaskbarQuickSettingsWindow(ReadPower, openMixer, onVolumeChanged: HandleQuickSettingsVolumeChanged,
                saveTileOrder: saveQuickTileOrder, onBrightnessChanged: HandleQuickSettingsBrightnessChanged);
            startKeyHook = new TaskbarStartKeyHook(Dispatcher, ToggleStartFromWinKey, ShouldInterceptStartKey);
            InitializeAutoHide();

            // 1. Start button (real Windows 11 Start Menu by default, or Morf Start Menu)
            start = IconButton("Başlat", StartGlyph(), 34);
            AutomationProperties.SetAutomationId(start, "MorfTaskbarStart");
            start.Click += (_, __) =>
            {
                CloseMenu();
                quickSettings.Dismiss();
                calendar.Dismiss();
                if (UseNativeFlyouts)
                {
                    startMenu.Dismiss();
                    if (!TaskbarNativeShell.OpenStartMenu()) ShowActionNotice(start, "Windows Başlat menüsü açılamadı.");
                    return;
                }
                if (startMenu.RecentlyClosed || monitor == null) return;
                startMenu.ToggleAt(CenteredPanelPlacement(), false);
            };
            start.MouseRightButtonUp += (_, e) => { ShowStartContextMenu(); e.Handled = true; };

            // 2. Search button (Windows 11 Search Win+S by default, or Morf Start Menu search)
            searchButton = IconButton("Ara", StrokeGlyph("M 6.5,1 A 5.5,5.5 0 1 0 6.5,12 A 5.5,5.5 0 1 0 6.5,1 Z M 10.6,10.6 L 14,14", 13.5), 30);
            searchButton.Click += (_, __) =>
            {
                CloseMenu();
                quickSettings.Dismiss();
                calendar.Dismiss();
                if (UseNativeFlyouts)
                {
                    startMenu.Dismiss();
                    if (!TaskbarNativeShell.OpenSearch()) ShowActionNotice(searchButton, "Windows Arama açılamadı.");
                    return;
                }
                if (startMenu.RecentlyClosed || monitor == null) return;
                startMenu.ToggleAt(CenteredPanelPlacement(), true);
            };

            // 3. Task View button (Windows 11 Task View / Virtual Desktops Win+Tab)
            taskViewButton = IconButton("Görev Görünümü", TaskViewGlyph(), 32);
            taskViewButton.Click += (_, __) =>
            {
                CloseMenu();
                quickSettings.Dismiss();
                startMenu.Dismiss();
                calendar.Dismiss();
                taskViewRequestedAt = DateTime.UtcNow;
                if (!TaskbarNativeShell.OpenTaskView())
                {
                    taskViewRequestedAt = DateTime.MinValue;
                    ShowActionNotice(taskViewButton, "Görev Görünümü açılamadı.");
                }
            };

            more = IconButton("Diğer uygulamalar", Glyph("M 0,2.5 A 1.4,1.4 0 1 0 2.8,2.5 A 1.4,1.4 0 1 0 0,2.5 M 5.6,2.5 A 1.4,1.4 0 1 0 8.4,2.5 A 1.4,1.4 0 1 0 5.6,2.5 M 11.2,2.5 A 1.4,1.4 0 1 0 14,2.5 A 1.4,1.4 0 1 0 11.2,2.5", 14), 28);
            more.Click += (_, __) => ShowOverflowMenu();

            // 4. Hidden notification-area applications.
            trayOverflowButton = IconButton("Gizli simgeleri göster", StrokeGlyph("M 2,9 L 6.5,4.5 L 11,9", 11), 24);
            trayOverflowButton.Click += (_, __) =>
            {
                bool wasOpen = trayPanel != null && (trayPanel.IsVisible || trayPanel.RecentlyClosed);
                if (!wasOpen && trayRequest != null) return;
                DismissPanels();
                if (wasOpen) return;
                OpenTrayOverflow();
            };

            // 5. Network, volume and battery keep the quick settings entry point available.
            wifiGlyph = TaskbarStatusWindow.CreateWifiGlyph(out wifiBars);
            ethernetGlyph = StrokeGlyph("M 2,2 H 12 V 8 H 2 Z M 7,8 V 11 M 4,11 H 10", 13);
            disconnectedGlyph = new TextBlock { Text = "\uEB63", FontSize = 13, Foreground = ThemePalette.Muted,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center };
            var networkGlyphs = new Grid { Width = 15, VerticalAlignment = VerticalAlignment.Center };
            networkGlyphs.Children.Add(wifiGlyph);
            networkGlyphs.Children.Add(ethernetGlyph);
            networkGlyphs.Children.Add(disconnectedGlyph);
            networkAnchor = new Border { Background = Brushes.Transparent, Padding = new Thickness(0, 0, 5, 0),
                Child = networkGlyphs, ToolTip = networkTooltip };
            PlaceTooltip(networkTooltip, networkAnchor, row);
            ApplyNetwork(default(TaskbarNetwork));
            networkAnchor.MouseEnter += (_, __) => UpdateNetworkGlyph();
            volumeGlyph = new TextBlock
            {
                Text = "\uE767", FontSize = 12.5, Foreground = ThemePalette.Text, Opacity = 0.9,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                VerticalAlignment = VerticalAlignment.Center
            };
            volumeAnchor = new Border { Background = Brushes.Transparent, Padding = new Thickness(2, 0, 2, 0),
                Child = volumeGlyph, ToolTip = volumeTooltip };
            volumeTooltip.Content = "Ses düzeyi okunuyor…";
            PlaceTooltip(volumeTooltip, volumeAnchor, row);
            ToolTipService.SetShowDuration(volumeAnchor, 60000);
            volumeAnchor.ToolTipOpening += (_, __) => RefreshVolumeGlyphAsync();
            volumeAnchor.MouseLeave += (_, __) => volumeTooltip.IsOpen = false;
            brightnessGlyph = new TextBlock
            {
                Text = "\uE706", FontSize = 12.5, Foreground = ThemePalette.Text, Opacity = 0.9,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                VerticalAlignment = VerticalAlignment.Center
            };
            brightnessAnchor = new Border { Background = Brushes.Transparent, Padding = new Thickness(4, 0, 2, 0),
                Child = brightnessGlyph, ToolTip = brightnessTooltip, Visibility = Visibility.Collapsed };
            brightnessTooltip.Content = "Parlaklık okunuyor…";
            AutomationProperties.SetName(brightnessAnchor, "Ekran parlaklığı");
            PlaceTooltip(brightnessTooltip, brightnessAnchor, row);
            ToolTipService.SetShowDuration(brightnessAnchor, 60000);
            brightnessAnchor.ToolTipOpening += (_, __) => RefreshBrightnessGlyphAsync();
            brightnessAnchor.MouseLeave += (_, __) => brightnessTooltip.IsOpen = false;
            batteryFill = new Border { Width = 0, CornerRadius = new CornerRadius(2), Opacity = 0.22, HorizontalAlignment = HorizontalAlignment.Left };
            var batteryContent = new Grid();
            batteryContent.Children.Add(batteryFill);
            batteryText = new TextBlock { FontSize = 8.5, FontWeight = FontWeights.SemiBold, Foreground = ThemePalette.Text,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
            Typography.SetNumeralAlignment(batteryText, FontNumeralAlignment.Tabular);
            batteryCharging = Glyph("M 4,0 L 0,5 H 3 L 2,9 L 7,3 H 4 Z", 5);
            batteryCharging.Margin = new Thickness(2, 0, 0, 0);
            batteryCharging.Visibility = Visibility.Collapsed;
            var batteryLabels = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            batteryLabels.Children.Add(batteryText);
            batteryLabels.Children.Add(batteryCharging);
            batteryContent.Children.Add(batteryLabels);
            batteryShell = new Border
            {
                Width = 28, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1),
                BorderBrush = ThemePalette.Muted, Padding = new Thickness(1, 0, 1, 0), Child = batteryContent, VerticalAlignment = VerticalAlignment.Center
            };
            batteryCap = new Border { Width = 2, Height = 5, CornerRadius = new CornerRadius(0, 1, 1, 0), Background = ThemePalette.Muted,
                Margin = new Thickness(1, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            batteryPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
            batteryPanel.Children.Add(batteryShell);
            batteryPanel.Children.Add(batteryCap);
            batteryPanel.ToolTip = batteryTooltip;
            PlaceTooltip(batteryTooltip, batteryPanel, row);
            batteryPanel.ToolTipOpening += async (_, __) =>
            {
                try
                {
                    var power = ReadPower();
                    if (!power.HasValue) return;
                    batteryTooltip.Content = BatteryHint(power.Value);
                    if (power.Value.ACLineStatus != 1 || (power.Value.BatteryFlag & 8) == 0 || power.Value.BatteryLifePercent >= 100) return;
                    int? minutes = await Task.Run(() => ReadChargeEstimate());
                    if (minutes.HasValue && batteryTooltip.IsOpen && !closed)
                    {
                        var current = ReadPower();
                        if (current.HasValue && current.Value.ACLineStatus == 1 && (current.Value.BatteryFlag & 8) != 0)
                            batteryTooltip.Content = "Doluma yaklaşık " + FormatBatteryDuration(minutes.Value);
                    }
                }
                catch (Exception) { }
            };

            var quickStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
            quickStack.Children.Add(networkAnchor);
            quickStack.Children.Add(volumeAnchor);
            quickStack.Children.Add(brightnessAnchor);
            quickStack.Children.Add(batteryPanel);

            quickSettingsButton = new Button
            {
                Height = 36, VerticalAlignment = VerticalAlignment.Center, Content = quickStack, Cursor = Cursors.Hand
            };
            AutomationProperties.SetName(quickSettingsButton, "Hızlı Ayarlar");
            volumeAnchor.PreviewMouseWheel += async (_, e) =>
            {
                if (closed || e.Delta == 0) return;
                e.Handled = true;
                try
                {
                    var state = await systemVolume.AdjustAsync(e.Delta);
                    if (closed) return;
                    ApplyVolumeGlyph(state);
                    if (volumeAnchor.IsMouseOver && IsVisible && !InFullscreen) volumeTooltip.IsOpen = true;
                    if (quickSettings.IsVisible) quickSettings.RefreshVolumeAsync();
                    if (onSystemVolumeChanged != null) onSystemVolumeChanged();
                }
                catch (Exception) { }
            };
            brightnessAnchor.PreviewMouseWheel += (_, e) =>
            {
                if (closed || e.Delta == 0 || !currentBrightness.HasValue) return;
                e.Handled = true;
                int next = TaskbarBrightness.StepWheel(currentBrightness.Value, e.Delta, ref brightnessWheelRemainder);
                if (next == currentBrightness.Value)
                {
                    if (brightnessAnchor.IsMouseOver && IsVisible && !InFullscreen) brightnessTooltip.IsOpen = true;
                    return;
                }
                currentBrightness = next;
                ApplyBrightnessGlyph(next);
                if (brightnessAnchor.IsMouseOver && IsVisible && !InFullscreen) brightnessTooltip.IsOpen = true;
                if (quickSettings.IsVisible) quickSettings.SyncBrightness(next);
                QueueBrightnessWrite(next);
            };
            quickSettingsButton.Click += async (_, __) =>
            {
                CloseMenu();
                startMenu.Dismiss();
                calendar.Dismiss();
                if (UseNativeFlyouts)
                {
                    quickSettings.Dismiss();
                    if (!TaskbarNativeShell.OpenQuickSettings()) ShowActionNotice(quickSettingsButton, "Windows Hızlı Ayarlar açılamadı.");
                    return;
                }
                if (quickSettings.RecentlyClosed || monitor == null) return;
                await quickSettings.ToggleAt(new TaskbarPanelPlacement(monitor, surface, true));
            };
            quickSettingsButton.MouseRightButtonUp += (_, e) => { ShowQuickSettingsContextMenu(); e.Handled = true; };

            // 6. Clock, Date & Notification Center button (real Windows 11 Win+N or Morf Calendar)
            clockTime = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = ThemePalette.Text, HorizontalAlignment = HorizontalAlignment.Center };
            Typography.SetNumeralAlignment(clockTime, FontNumeralAlignment.Tabular);
            clockDate = new TextBlock { FontSize = 9.5, Foreground = ThemePalette.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) };
            Typography.SetNumeralAlignment(clockDate, FontNumeralAlignment.Tabular);
            var clockTextStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            clockTextStack.Children.Add(clockTime);
            clockTextStack.Children.Add(clockDate);

            var clockStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
            clockStack.Children.Add(clockTextStack);

            clockButton = new Button
            {
                Height = 36, MinWidth = 66, VerticalAlignment = VerticalAlignment.Center, Content = clockStack, Cursor = Cursors.Hand,
            };
            clockButton.ToolTip = PlaceTooltip(new ToolTip { Content = "Bildirimler ve Takvim" }, clockButton, row);
            AutomationProperties.SetName(clockButton, "Bildirimler ve Takvim");
            clockButton.Click += (_, __) =>
            {
                CloseMenu();
                quickSettings.Dismiss();
                startMenu.Dismiss();
                if (UseNativeFlyouts)
                {
                    calendar.Dismiss();
                    if (!TaskbarNativeShell.OpenNotificationCenter()) ShowActionNotice(clockButton, "Windows Bildirim Merkezi açılamadı.");
                    return;
                }
                if (calendar.RecentlyClosed || monitor == null) return;
                calendar.ToggleAt(new TaskbarPanelPlacement(monitor, surface, true));
            };
            clockButton.MouseRightButtonUp += (_, e) => { ShowClockContextMenu(); e.Handled = true; };
            showDesktop = IconButton("Masaüstünü göster", new Border { Width = 4, Height = 18, CornerRadius = new CornerRadius(2),
                Background = ThemePalette.Stroke, VerticalAlignment = VerticalAlignment.Center }, 14);
            showDesktop.Click += async (_, __) =>
            {
                DismissPanels();
                int action = ++desktopToggle;
                showingDesktop = true;
                if (TaskbarNativeShell.ToggleDesktop())
                {
                    await Dispatcher.InvokeAsync(RestoreAfterShowDesktop, DispatcherPriority.ApplicationIdle);
                    await Task.Delay(180);
                    if (closed || desktopToggle != action) return;
                    RestoreAfterShowDesktop();
                }
                else ShowActionNotice(showDesktop, "Masaüstü gösterilemedi.");
                showingDesktop = false;
                RefreshGeometry();
            };

            rightDivider = new Border { Width = 1, Height = 18, Margin = new Thickness(5, 0, 4, 0), Background = ThemePalette.Stroke, Opacity = 0.7, IsHitTestVisible = false };

            row.Margin = new Thickness(3, 0, 3, 0);
            surface = new Border { CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), BorderThickness = new Thickness(1), ClipToBounds = true, Child = row };
            surface.MouseRightButtonUp += (_, e) =>
            {
                if (trayRequest == null) ShowSettingsMenu(start);
                e.Handled = true;
            };
            Deactivated += (_, __) => Keyboard.ClearFocus();
            PreviewKeyDown += OnMenuKey;
            Content = surface;
            backdrop = GlassBackdrop.Attach(this, surface, () => !closed && IsVisible && !InFullscreen && ThemePalette.HasBackdrop);

            refresh = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(55) };
            refresh.Tick += (_, __) => { refresh.Stop(); Refresh(); };
            clockTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            clockTimer.Tick += (_, __) => { clockTimer.Stop(); UpdateClockAndStatus(); };
            noticeTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
            noticeTimer.Tick += (_, __) => CloseActionNotice();
            InitializePreviews();

            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
            try
            {
                NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
                watchingNetworkStatus = true;
            }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            ThemePalette.SurfaceChanged += OnPaletteSurfaceChanged;
            Closed += (_, __) =>
            {
                closed = true;
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
                NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
                if (watchingNetworkStatus)
                {
                    try { NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged; }
                    catch (COMException) { }
                    catch (UnauthorizedAccessException) { }
                }
                ThemePalette.SurfaceChanged -= OnPaletteSurfaceChanged;
                clockTimer.Stop();
                startKeyHook.Dispose();
                appBar.Release();
                StopAutoHide();
                if (revealEdge != null) revealEdge.Close();
                if (statusPeek != null) statusPeek.Close();
                CancelTrayRequest();
                CloseActionNotice();
                CloseMenu();
                if (previewWindow != null) previewWindow.Close();
                startMenu.Close();
                calendar.Close();
                quickSettings.Close();
                if (trayPanel != null) trayPanel.Close();
                StopTracking();
                backdrop.Dispose();
                if (source != null && !source.IsDisposed) source.RemoveHook(WindowMessage);
            };
        }

        private bool UseNativeFlyouts { get { return currentSettings != null && currentSettings.TaskbarUseNativeFlyouts; } }
        private bool ShowSearch { get { return currentSettings == null || currentSettings.TaskbarShowSearch; } }
        private bool ShowTaskView { get { return currentSettings == null || currentSettings.TaskbarShowTaskView; } }
        private bool ShowTrayOverflow { get { return currentSettings == null || currentSettings.TaskbarShowTrayOverflow; } }
        private bool ShowQuickSettings { get { return currentSettings == null || currentSettings.TaskbarShowQuickSettings; } }
        private bool ShowClock { get { return currentSettings == null || currentSettings.TaskbarShowClock; } }

        internal void ApplySurface(WidgetSettings settings)
        {
            currentSettings = settings;
            if (settings == null || closed) return;
            if (reserveSpace != settings.TaskbarReserveSpace)
            {
                reserveSpace = settings.TaskbarReserveSpace;
                geometryDirty = true;
            }
            if (!string.Equals(monitorDevice, settings.MonitorDevice, StringComparison.OrdinalIgnoreCase))
            {
                monitorDevice = settings.MonitorDevice;
                geometryDirty = true;
            }
            material.Update(settings, SystemParameters.HighContrast);
            surface.Background = material.Background;
            surface.BorderBrush = material.Edge;
            backdrop.Refresh();
            startMenu.ApplySurface(settings);
            calendar.ApplySurface(settings);
            quickSettings.ApplySurface(settings);
            if (trayPanel != null) trayPanel.ApplySurface(settings);
            if (UseNativeFlyouts)
            {
                startMenu.Dismiss();
                calendar.Dismiss();
                quickSettings.Dismiss();
            }
            UpdateStartKeyHook();
            if (tracker != null)
            {
                if (ShowClock)
                {
                    if (!clockTimer.IsEnabled) UpdateClockAndStatus();
                }
                else clockTimer.Stop();
                Refresh();
            }
        }

        internal bool SyncPinsFromWindows()
        {
            if (closed) return false;
            var merged = TaskbarPins.SyncFromWindows(pins);
            if (merged == null) return false;
            pins.Clear();
            pins.AddRange(merged);
            slots.Clear();
            displayOrder.Clear();
            layoutSignature = "";
            Refresh();
            return true;
        }

        internal void SetAvailable(bool available, bool fullscreen = false)
        {
            bool previouslyFullscreen = InFullscreen;
            this.fullscreen = fullscreen;
            if (available == (tracker != null))
            {
                if (available && !fullscreen && shellFullscreen)
                    ReconcileShellFullscreen();
                if (available && previouslyFullscreen != InFullscreen) ApplyFullscreenVisibility();
                return;
            }
            if (!available)
            {
                StopAutoHide();
                CancelTrayRequest();
                appBar.Release();
                shellFullscreen = false;
                setReplacement(false, false, false);
                replacementActive = false;
                Topmost = false;
                Height = IslandHeight;
                CloseMenu();
                CloseActionNotice();
                startMenu.Dismiss();
                calendar.Dismiss();
                quickSettings.Dismiss();
                clockTimer.Stop();
                StopTracking();
                UpdateStartKeyHook();
                Hide();
                backdrop.Refresh();
                return;
            }
            if (source == null)
            {
                source = HwndSource.FromHwnd(new WindowInteropHelper(this).EnsureHandle());
                source.AddHook(WindowMessage);
                const int exStyle = -20, toolWindow = 0x80;
                SetWindowLong(source.Handle, exStyle, GetWindowLong(source.Handle, exStyle) | toolWindow);
            }
            geometryDirty = true;
            tracker = new TaskbarWindows(QueueRefresh, () => { if (statusPeek != null) statusPeek.RefreshContrast(); });
            UpdateClockAndStatus();
            RefreshVolumeGlyphAsync();
            RefreshBrightnessGlyphAsync();
            startMenu.PrewarmAsync();
            Refresh(false);
            RefreshGeometry();
            Refresh();
            UpdateStartKeyHook();
            backdrop.Refresh(true);
        }

        private bool ShouldInterceptStartKey()
        {
            return !closed && tracker != null && !InFullscreen && !cloaked && !UseNativeFlyouts;
        }

        private void UpdateStartKeyHook()
        {
            startKeyHook.SetEnabled(ShouldInterceptStartKey());
        }

        private void ToggleStartFromWinKey()
        {
            if (!ShouldInterceptStartKey() || monitor == null) return;
            CloseMenu();
            quickSettings.Dismiss();
            calendar.Dismiss();
            if (trayPanel != null) trayPanel.Dismiss();
            if (startMenu.IsVisible)
            {
                startMenu.Dismiss();
                return;
            }
            if (startMenu.RecentlyClosed) return;
            if (!IsVisible)
            {
                revealedFromEdge = true;
                UpdateAutoHide();
                if (IsVisible) UpdateLayout();
            }
            startMenu.ToggleAt(CenteredPanelPlacement(), false);
        }

        private void ApplyFullscreenVisibility()
        {
            if (tracker == null || closed) return;
            if (InFullscreen)
            {
                StopAutoHide();
                DismissPanels();
                CloseActionNotice();
                clockTimer.Stop();
                Topmost = false;
                Hide();
            }
            else
            {
                Topmost = replacementActive;
            }
            UpdateAppBarReservation();
            UpdateStartKeyHook();
            if (!InFullscreen) PlaceIsland();
            UpdateAutoHide();
            backdrop.Refresh(true);
        }

        private void ReconcileShellFullscreen()
        {
            if (!shellFullscreen) return;
            IntPtr fg = TaskbarNativeShell.ForegroundWindow;
            if (fg == IntPtr.Zero)
            {
                shellFullscreen = false;
                return;
            }
            if (TaskbarWindows.IsOwnProcess(fg)) return;
            var name = new System.Text.StringBuilder(64);
            GetClassName(fg, name, name.Capacity);
            if (DesktopPlacement.IsShellOverlayWindow(name.ToString(), GameDetection.ProcessName(fg)))
            {
                shellFullscreen = false;
                return;
            }
            if (monitor != null && lastDisplayCount > 1 && MonitorFromWindow(fg, 2) != monitor.Handle)
            {
                shellFullscreen = false;
                return;
            }
            if (monitor != null && !DesktopPlacement.IsWindowFullscreenOnMonitor(fg, monitor))
                shellFullscreen = false;
        }

        internal void OnDesktopChanged()
        {
            if (closed || tracker == null) return;
            DismissPanels();
            backdrop.ReassertDesktop();
            QueueRefresh();
        }

        internal void NotifySystemVolumeChanged()
        {
            if (closed) return;
            RefreshVolumeGlyphAsync();
            if (quickSettings.IsVisible) quickSettings.RefreshVolumeAsync();
        }

        private void HandleQuickSettingsVolumeChanged(VolumeState state)
        {
            if (closed) return;
            ApplyVolumeGlyph(state);
            if (onSystemVolumeChanged != null) onSystemVolumeChanged();
        }

        private async void RefreshVolumeGlyphAsync()
        {
            if (closed) return;
            try
            {
                var state = await systemVolume.ReadAsync();
                if (!closed) ApplyVolumeGlyph(state);
            }
            catch (Exception) { }
        }

        private void ApplyVolumeGlyph(VolumeState state)
        {
            volumeTooltip.Content = FormatVolumeHint(state);
            if (!state.Available)
            {
                volumeGlyph.Text = "\uE74F";
                volumeGlyph.Opacity = 0.4;
                return;
            }
            volumeGlyph.Opacity = state.Muted ? 0.45 : 0.9;
            volumeGlyph.Text = state.Muted || state.Level <= 0.005f ? "\uE74F"
                : (state.Level < 0.34f ? "\uE993" : (state.Level < 0.67f ? "\uE994" : "\uE767"));
        }

        internal static string FormatVolumeHint(VolumeState state)
        {
            if (!state.Available) return "Ses çıkışı kullanılamıyor";
            string level = "Ses %" + Math.Round(state.Level * 100).ToString(CultureInfo.InvariantCulture);
            return state.Muted ? level + " · Sessiz" : level;
        }

        private void HandleQuickSettingsBrightnessChanged(int? level)
        {
            if (closed || writingBrightness || pendingBrightnessTarget.HasValue) return;
            ApplyBrightnessGlyph(level);
        }

        private async void RefreshBrightnessGlyphAsync()
        {
            if (closed || writingBrightness || pendingBrightnessTarget.HasValue) return;
            try
            {
                int? level = await TaskbarBrightness.ReadAsync();
                if (!closed && !writingBrightness && !pendingBrightnessTarget.HasValue) ApplyBrightnessGlyph(level);
            }
            catch (Exception) { }
        }

        private void ApplyBrightnessGlyph(int? level)
        {
            currentBrightness = level;
            bool visible = level.HasValue;
            bool wasVisible = brightnessAnchor.Visibility == Visibility.Visible;
            brightnessAnchor.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            brightnessTooltip.Content = FormatBrightnessHint(level);
            AutomationProperties.SetName(brightnessAnchor, FormatBrightnessHint(level));
            if (visible != wasVisible) QueueRefresh();
        }

        internal static string FormatBrightnessHint(int? level)
        {
            return level.HasValue
                ? "Parlaklık %" + Math.Max(0, Math.Min(100, level.Value)).ToString(CultureInfo.InvariantCulture)
                : "Ekran parlaklığı kullanılamıyor";
        }

        private void QueueBrightnessWrite(int target)
        {
            pendingBrightnessTarget = target;
            if (!writingBrightness) WriteBrightnessLoopAsync();
        }

        private async void WriteBrightnessLoopAsync()
        {
            if (writingBrightness || closed) return;
            writingBrightness = true;
            try
            {
                while (!closed && pendingBrightnessTarget.HasValue)
                {
                    int target = pendingBrightnessTarget.Value;
                    pendingBrightnessTarget = null;
                    int? confirmed = await TaskbarBrightness.SetAsync(target);
                    if (closed) return;
                    if (!pendingBrightnessTarget.HasValue)
                    {
                        if (confirmed.HasValue)
                        {
                            ApplyBrightnessGlyph(confirmed);
                            if (quickSettings.IsVisible) quickSettings.SyncBrightness(confirmed);
                        }
                        else
                        {
                            int? actual = await TaskbarBrightness.ReadAsync();
                            if (!closed && !pendingBrightnessTarget.HasValue)
                            {
                                ApplyBrightnessGlyph(actual);
                                if (quickSettings.IsVisible) quickSettings.SyncBrightness(actual);
                            }
                        }
                    }
                }
            }
            catch (Exception) { }
            finally { writingBrightness = false; }
        }

        private void RestoreAfterShowDesktop()
        {
            if (closed || tracker == null || InFullscreen) return;
            if (WindowState == WindowState.Minimized || !IsWindowVisible(source.Handle) || TaskbarWindows.IsCloaked(source.Handle))
                ShowWindow(source.Handle, 4); // SW_SHOWNOACTIVATE restores a minimized window without focus.
            if (!IsVisible) Show();
            if (replacementActive)
                SetWindowPos(source.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
            backdrop.Refresh(true);
        }

        internal void RefreshNotifications() { calendar.RefreshNotifications(); }

        private async void OpenTrayOverflow()
        {
            if (monitor == null || trayRequest != null || InFullscreen || !IsVisible) return;
            IntPtr externalBefore = lastActiveWindow;
            bool wasRevealed = foregroundOverlaps || revealedFromEdge;
            trayOverflowButton.Opacity = 0.65;
            try
            {
                await RunTrayRequest(async token =>
                {
                    var items = await TaskbarNativeShell.ReadTrayIconsAsync(revealTray, finishTrayReveal, token);
                    if (token.IsCancellationRequested || !IsVisible || InFullscreen || closed || monitor == null) return;
                    if (!trayOverflowButton.IsLoaded || !trayOverflowButton.IsVisible || PresentationSource.FromVisual(trayOverflowButton) == null) return;
                    if (wasRevealed) revealedFromEdge = true;
                    if (trayPanel == null)
                    {
                        trayPanel = new TaskbarTrayWindow();
                        trayPanel.IsVisibleChanged += (_, __) => ScheduleEdgeHide();
                    }
                    if (currentSettings != null) trayPanel.ApplySurface(currentSettings);
                    trayPanel.ShowAt(new TaskbarPanelPlacement(monitor, trayOverflowButton, false, centered: true), items, InvokeTrayItem, OpenTrayItemContext, externalBefore);
                });
            }
            catch (Exception) { }
            finally { if (!closed) trayOverflowButton.Opacity = 1; }
        }

        private async void InvokeTrayItem(TaskbarNativeShell.TrayItem item)
        {
            if (trayRequest != null) return;
            trayPanel.Dismiss();
            try
            {
                await RunTrayRequest(async token =>
                {
                    if (!await TaskbarNativeShell.InvokeTrayIconAsync(item, revealTray, finishTrayReveal, token) && !token.IsCancellationRequested)
                        ShowActionNotice(trayOverflowButton, "Bu simge Windows üzerinden açılamadı.");
                });
            }
            catch (Exception) { }
        }

        private async void OpenTrayItemContext(TaskbarNativeShell.TrayItem item, Point anchor)
        {
            if (trayRequest != null) return;
            bool opened = false;
            trayPanel.BeginNativeContext();
            try
            {
                await RunTrayRequest(async token =>
                {
                    opened = await TaskbarNativeShell.OpenTrayContextAsync(item, anchor, revealTray, finishTrayReveal, token);
                    if (!opened && !token.IsCancellationRequested)
                        ShowActionNotice(trayOverflowButton, "Uygulamanın simge menüsü açılamadı.");
                });
            }
            catch (Exception) { }
            finally { if (!closed) trayPanel.EndNativeContext(opened); }
        }

        private async Task RunTrayRequest(Func<CancellationToken, Task> action)
        {
            using (var request = new CancellationTokenSource())
            {
                trayRequest = request;
                try { await action(request.Token); }
                catch (Exception) { }
                finally
                {
                    trayRequest = null;
                    if (!closed && replacementActive && IsVisible && source != null)
                        SetWindowPos(source.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
                    ScheduleEdgeHide();
                }
            }
        }

        private void CancelTrayRequest()
        {
            var active = trayRequest;
            if (active == null) return;
            try { active.Cancel(); } catch (ObjectDisposedException) { }
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            OnNetworkAddressChanged(sender, e);
        }

        private void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            if (!closed && !Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(UpdateNetworkGlyph));
        }

        private void OnNetworkStatusChanged(object sender)
        {
            OnNetworkAddressChanged(sender, EventArgs.Empty);
        }

        private void OnPaletteSurfaceChanged()
        {
            if (!closed && !Dispatcher.HasShutdownStarted && currentSettings != null)
                ApplySurface(currentSettings);
        }

        private void StopTracking()
        {
            ClosePreview();
            volumeTooltip.IsOpen = false;
            brightnessTooltip.IsOpen = false;
            refresh.Stop();
            if (tracker == null) return;
            tracker.Dispose();
            tracker = null;
        }

        private void QueueRefresh()
        {
            if (tracker != null && !closed) refresh.Start();
        }

        private void UpdateClockAndStatus()
        {
            if (closed || tracker == null) return;
            DateTime now = DateTime.Now;
            clockTime.Text = now.ToString("HH:mm", CultureInfo.CurrentCulture);
            clockDate.Text = now.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture);
            UpdateBattery();
            UpdateNetworkGlyph();
            if (InFullscreen || !ShowClock || !IsVisible) return;
            int msUntilNextMinute = Math.Max(500, (60 - now.Second) * 1000 - now.Millisecond + 100);
            clockTimer.Interval = TimeSpan.FromMilliseconds(msUntilNextMinute);
            clockTimer.Start();
        }

        private async void UpdateNetworkGlyph()
        {
            if (closed || tracker == null) return;
            if (readingNetwork) { networkPending = true; return; }
            readingNetwork = true;
            try
            {
                do
                {
                    networkPending = false;
                    var currentTracker = tracker;
                    var state = await Task.Run(() => TaskbarNetwork.Read());
                    if (!closed && tracker == currentTracker && !networkPending) ApplyNetwork(state);
                }
                while (networkPending && !closed && tracker != null);
            }
            catch (Exception) { }
            finally { readingNetwork = false; }
        }

        private void ApplyNetwork(TaskbarNetwork state)
        {
            TaskbarStatusWindow.ApplyNetworkGlyphs(state, wifiBars, wifiGlyph, ethernetGlyph, disconnectedGlyph);
            networkTooltip.Content = state.Hint;
            AutomationProperties.SetName(networkAnchor, state.Hint);
        }

        internal static SystemPowerStatus? ReadPower()
        {
            SystemPowerStatus status;
            return GetSystemPowerStatus(out status) ? status : (SystemPowerStatus?)null;
        }

        private void UpdateBattery()
        {
            SystemPowerStatus status;
            bool visible = GetSystemPowerStatus(out status) && (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
            bool wasVisible = batteryPanel.Visibility == Visibility.Visible;
            if (!visible)
            {
                batteryPanel.Visibility = Visibility.Collapsed;
                if (wasVisible) QueueRefresh();
                return;
            }
            int pct = status.BatteryLifePercent;
            batteryPanel.Visibility = Visibility.Visible;
            bool charging = status.ACLineStatus == 1;
            bool saver = status.SystemStatusFlag == 1;
            batteryText.Text = pct.ToString(CultureInfo.InvariantCulture);
            batteryCharging.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
            batteryFill.Width = Math.Round((batteryShell.Width - 4) * pct / 100.0);
            var ink = SystemParameters.HighContrast ? ThemePalette.Text
                : (pct <= 20 ? BatteryLowBrush
                : (saver ? BatterySaverBrush
                : (charging ? BatteryChargingBrush : ThemePalette.Muted)));
            batteryFill.Background = batteryShell.BorderBrush = batteryCap.Background = batteryCharging.Fill = ink;
            if (!batteryTooltip.IsOpen) batteryTooltip.Content = BatteryHint(status);
            if (!wasVisible) QueueRefresh();
        }

        private void Refresh(bool updateReplacement = true)
        {
            if (tracker == null || closed) return;
            bool currentlyCloaked = source != null && TaskbarWindows.IsCloaked(source.Handle);
            if (currentlyCloaked && (showingDesktop || KeepTaskbarDuringTaskView())) currentlyCloaked = false;
            if (cloaked != currentlyCloaked)
            {
                cloaked = currentlyCloaked;
                geometryDirty = true;
                UpdateStartKeyHook();
            }
            bool reposition = geometryDirty;
            if (geometryDirty)
            {
                var displays = MonitorCatalog.All();
                lastDisplayCount = displays.Length;
                monitor = MonitorCatalog.Resolve(monitorDevice, displays);
                geometryDirty = false;
                if (updateReplacement)
                {
                    bool freeWorkArea = displays.Length == 1;
                    var height = !cloaked && monitor != null && monitor.Primary && TaskbarAutoHideSession.TryGetBottomTaskbarTop(out nativeTaskbarTop)
                        ? (freeWorkArea ? IslandHeight : ReservedHeight(monitor, nativeTaskbarTop)) : 0;
                    if (height == 0 || shellRecreated) CancelTrayRequest();
                    bool wasReplacing = replacementActive;
                    replacementActive = setReplacement(height > 0, shellRecreated, freeWorkArea);
                    if (replacementActive || (reserveSpace && !cloaked && monitor != null))
                        appBar.Subscribe(source.Handle, appBarCallback, shellRecreated);
                    else
                    {
                        appBar.Release();
                        shellFullscreen = false;
                    }
                    shellRecreated = false;
                    Height = replacementActive ? height : IslandHeight;
                    UpdateAppBarReservation();
                    if (wasReplacing != replacementActive) ApplyFullscreenVisibility();
                }
            }

            if (shellFullscreen && !fullscreen)
            {
                bool wasFullscreen = InFullscreen;
                ReconcileShellFullscreen();
                if (wasFullscreen != InFullscreen) ApplyFullscreenVisibility();
            }

            IntPtr active = TaskbarWindows.ActiveWindow;
            var runningEntries = tracker.Read();
            if (runningEntries.Any(entry => entry.Handle == active)) lastActiveWindow = active;
            else if (!TaskbarWindows.IsOwnProcess(TaskbarNativeShell.ForegroundWindow)) lastActiveWindow = IntPtr.Zero;
            var runningByKey = new Dictionary<string, List<TaskbarEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in runningEntries)
            {
                string key = MatchPinKey(entry) ?? entry.Application;
                List<TaskbarEntry> bucket;
                if (!runningByKey.TryGetValue(key, out bucket))
                {
                    bucket = new List<TaskbarEntry>();
                    runningByKey[key] = bucket;
                }
                bucket.Add(entry);
            }

            var nextOrder = new List<AppSlot>();
            var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var pin in pins)
            {
                if (!usedKeys.Add(pin.Key)) continue;
                var slot = GetOrCreateSlot(pin.Key, pin);
                slot.Pin = pin;
                List<TaskbarEntry> wins;
                slot.Windows = runningByKey.TryGetValue(pin.Key, out wins) ? wins.ToArray() : new TaskbarEntry[0];
                UpdateSlotVisuals(slot, active);
                nextOrder.Add(slot);
            }

            foreach (var existing in displayOrder)
            {
                if (existing.Pin != null || !runningByKey.ContainsKey(existing.Key) || !usedKeys.Add(existing.Key)) continue;
                existing.Windows = runningByKey[existing.Key].ToArray();
                UpdateSlotVisuals(existing, active);
                nextOrder.Add(existing);
            }
            foreach (var pair in runningByKey)
            {
                if (!usedKeys.Add(pair.Key)) continue;
                var slot = GetOrCreateSlot(pair.Key, null);
                slot.Pin = null;
                slot.Windows = pair.Value.ToArray();
                UpdateSlotVisuals(slot, active);
                nextOrder.Add(slot);
            }

            foreach (string stale in slots.Keys.Where(k => !usedKeys.Contains(k)).ToArray())
                slots.Remove(stale);

            bool orderChanged = nextOrder.Count != displayOrder.Count;
            if (!orderChanged)
            {
                for (int i = 0; i < nextOrder.Count; i++)
                    if (!ReferenceEquals(nextOrder[i], displayOrder[i])) { orderChanged = true; break; }
            }
            displayOrder.Clear();
            displayOrder.AddRange(nextOrder);

            string nextSignature = ShowSearch + ":" + ShowTaskView + ":" + ShowTrayOverflow + ":" + ShowQuickSettings + ":" + ShowClock;
            bool chromeChanged = !string.Equals(layoutSignature, nextSignature, StringComparison.Ordinal);
            layoutSignature = nextSignature;

            bool hasRightTray = ShowTrayOverflow || ShowQuickSettings || ShowClock;
            double maxIslandDip = monitor == null ? 960 : Math.Max(0, monitor.Work.Width / monitor.Scale - 24);
            double fixedChromeDip = 8 + 34 + showDesktop.Width
                + (ShowSearch ? 30 : 0)
                + (ShowTaskView ? 32 : 0)
                + (hasRightTray ? 10 : 0)
                + (ShowTrayOverflow ? 24 : 0)
                + (ShowQuickSettings ? (batteryPanel.Visibility == Visibility.Visible ? 77 : 45)
                    + (brightnessAnchor.Visibility == Visibility.Visible ? 20 : 0) : 0)
                + (ShowClock ? 72 : 0);
            int capacity = Math.Max(0, Math.Min(20, (int)((maxIslandDip - fixedChromeDip) / SlotWidth)));
            int shown = displayOrder.Count <= capacity ? displayOrder.Count : Math.Max(0, capacity - 1);

            if (orderChanged || chromeChanged || shown != shownApps || row.Children.Count == 0)
            {
                var focused = Keyboard.FocusedElement as Button;
                row.Children.Clear();
                row.Children.Add(start);
                if (ShowSearch) row.Children.Add(searchButton);
                if (ShowTaskView) row.Children.Add(taskViewButton);
                for (int i = 0; i < shown; i++)
                {
                    var slot = displayOrder[i];
                    row.Children.Add(slot.Button);
                    if (!slot.IconLoaded) LoadSlotIconAsync(slot);
                }
                if (displayOrder.Count > shown) row.Children.Add(more);
                if (hasRightTray) row.Children.Add(rightDivider);
                if (ShowTrayOverflow) row.Children.Add(trayOverflowButton);
                if (ShowQuickSettings) row.Children.Add(quickSettingsButton);
                if (ShowClock) row.Children.Add(clockButton);
                row.Children.Add(showDesktop);
                if (focused != null && row.Children.Contains(focused)) focused.Focus();
                shownApps = shown;
                reposition = true;
            }
            if (reposition)
            {
                double buttonHeight = Math.Min(36, Height - 2);
                foreach (var button in row.Children.OfType<Button>()) button.Height = buttonHeight;
                for (int i = 0; i < shownApps; i++) ((FrameworkElement)displayOrder[i].Button.Content).Height = buttonHeight;
                PlaceIsland();
                if (monitor != null && surface.IsVisible)
                {
                    if (quickSettings.IsVisible) quickSettings.RepositionAt(new TaskbarPanelPlacement(monitor, surface, true));
                    if (startMenu.IsVisible) startMenu.RepositionAt(CenteredPanelPlacement());
                    if (calendar.IsVisible) calendar.RepositionAt(new TaskbarPanelPlacement(monitor, surface, true));
                    if (trayPanel != null && trayPanel.IsVisible && trayOverflowButton.IsVisible)
                        trayPanel.RepositionAt(new TaskbarPanelPlacement(monitor, trayOverflowButton, false, centered: true));
                }
            }
            ReconcilePreview(reposition);
            UpdateAutoHide();
        }

        internal bool KeepTaskbarDuringTaskView()
        {
            return replacementActive && (DateTime.UtcNow - taskViewRequestedAt < TimeSpan.FromMilliseconds(650)
                || TaskbarNativeShell.IsTaskViewWindow(TaskbarNativeShell.ForegroundWindow));
        }

        private string MatchPinKey(TaskbarEntry entry)
        {
            foreach (var pin in pins)
            {
                if (string.Equals(pin.Key, entry.Application, StringComparison.OrdinalIgnoreCase)) return pin.Key;
                if (!string.IsNullOrEmpty(entry.ExecutablePath) && !string.IsNullOrEmpty(pin.ExecutablePath)
                    && string.Equals(pin.ExecutablePath, entry.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                    return pin.Key;
            }
            return null;
        }

        private AppSlot GetOrCreateSlot(string key, TaskbarPinItem pin)
        {
            AppSlot slot;
            if (slots.TryGetValue(key, out slot)) return slot;

            var marker = new Border
            {
                Height = 2.5, Width = 0, CornerRadius = new CornerRadius(1.25),
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2), Visibility = Visibility.Collapsed
            };
            var fallback = StrokeGlyph("M 2,2 H 14 Q 15,2 15,3 V 11 Q 15,12 14,12 H 2 Q 1,12 1,11 V 3 Q 1,2 2,2 Z", 17);
            var image = new Image
            {
                Width = 22, Height = 22, Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2)
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            // Keep icon and indicator on one continuous center axis at fractional DPI.
            var host = new Grid { Width = SlotWidth, Height = 36, UseLayoutRounding = false, SnapsToDevicePixels = false };
            host.Children.Add(fallback);
            host.Children.Add(image);
            host.Children.Add(marker);

            var button = IconButton("", host, SlotWidth);
            slot = new AppSlot { Key = key, Pin = pin, Button = button, Image = image, Fallback = fallback, Marker = marker, Windows = new TaskbarEntry[0] };
            button.Click += (_, __) => OnSlotClick(slot);
            button.MouseRightButtonUp += (_, e) => { ShowSlotContextMenu(slot); e.Handled = true; };
            button.MouseEnter += (_, __) => PreviewEntered(slot);
            button.MouseLeave += (_, __) => PreviewLeft(slot);
            button.MouseUp += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle) return;
                e.Handled = true;
                OpenNewInstance(slot);
            };
            slots[key] = slot;
            return slot;
        }

        private void OpenNewInstance(AppSlot slot)
        {
            DismissPanels();
            string launchPath = ResolveSlotLaunchPath(slot);
            string exePath = slot.Pin != null ? slot.Pin.ExecutablePath : null;
            if (string.IsNullOrWhiteSpace(launchPath)) return;
            if (!TaskbarNativeShell.LaunchApp(launchPath, exePath))
                ShowActionNotice(slot.Button, "Uygulama açılamadı.");
        }

        private string ResolveSlotLaunchPath(AppSlot slot)
        {
            if (slot.Pin != null && !string.IsNullOrWhiteSpace(slot.Pin.LaunchPath)) return slot.Pin.LaunchPath;
            if (!string.IsNullOrWhiteSpace(slot.Key) && slot.Key.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
                return "shell:AppsFolder\\" + slot.Key.Substring(4);
            return slot.Windows.Length > 0 ? slot.Windows[0].ExecutablePath : null;
        }

        private string ResolveSlotFriendlyName(AppSlot slot, string launchPath)
        {
            if (slot.Pin != null && !string.IsNullOrWhiteSpace(slot.Pin.Name)) return slot.Pin.Name;
            string fromCatalog = startMenu.ResolveFriendlyName(slot.Key);
            if (!string.IsNullOrWhiteSpace(fromCatalog)) return fromCatalog;
            if (launchPath != null && !launchPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                return System.IO.Path.GetFileNameWithoutExtension(launchPath);
            return slot.Windows.Length > 0 && !string.IsNullOrWhiteSpace(slot.Windows[0].Title)
                ? slot.Windows[0].Title : slot.Key;
        }

        private void UpdateSlotVisuals(AppSlot slot, IntPtr active)
        {
            bool running = slot.Windows.Length > 0;
            bool isActive = running && slot.Windows.Any(w => w.Handle == active);
            string name = slot.Pin != null ? slot.Pin.Name : (running ? slot.Windows[0].Title : System.IO.Path.GetFileNameWithoutExtension(slot.Key));
            string tooltip = running
                ? (slot.Windows.Length > 1 ? name + " · " + slot.Windows.Length + " pencere" : slot.Windows[0].Title)
                : name;
            if (running) slot.Button.ToolTip = null;
            else
            {
                var hint = slot.Button.ToolTip as ToolTip ?? PlaceTooltip(new ToolTip(), slot.Button, row);
                hint.Content = name;
                slot.Button.ToolTip = hint;
            }
            if (!string.Equals(AutomationProperties.GetName(slot.Button), tooltip, StringComparison.Ordinal))
                AutomationProperties.SetName(slot.Button, tooltip);
            slot.Marker.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            slot.Marker.Width = isActive ? 10 : 4;
            slot.Marker.Background = isActive ? ThemePalette.Accent : ThemePalette.Muted;
            slot.IsActive = isActive;
            if (running && !slot.IconLoaded)
            {
                if (!slot.WasRunning) slot.IconAttempts = 0;
                LoadSlotIconAsync(slot);
            }
            slot.WasRunning = running;
        }

        private async void LoadSlotIconAsync(AppSlot slot)
        {
            if (slot.IconLoaded || slot.IconLoading || slot.IconAttempts >= 3) return;
            slot.IconLoading = true;
            slot.IconAttempts++;
            try
            {
                var entry = slot.Windows.Length > 0 ? slot.Windows[0] : null;
                var pin = slot.Pin;
                BitmapSource icon = await Task.Run(() =>
                {
                    BitmapSource found = null;
                    if (pin != null) found = TaskbarWindows.ReadFileIcon(pin.LaunchPath) ?? TaskbarWindows.ReadFileIcon(pin.ExecutablePath);
                    if (found == null && entry != null) found = TaskbarWindows.ReadIcon(entry);
                    return found;
                });
                if (closed || icon == null) return;
                slot.IconLoaded = true;
                slot.Image.Source = icon;
                slot.Image.Visibility = Visibility.Visible;
                slot.Fallback.Visibility = Visibility.Collapsed;
            }
            catch (Exception) { }
            finally { slot.IconLoading = false; }
        }

        private void OnSlotClick(AppSlot slot)
        {
            if (slot.Windows.Length > 1)
            {
                bool alreadyShowingThis = previewWindow != null && previewWindow.IsVisible && visiblePreview == slot;
                if (!alreadyShowingThis) DismissPanels();
                else
                {
                    startMenu.Dismiss();
                    calendar.Dismiss();
                    quickSettings.Dismiss();
                    if (trayPanel != null) trayPanel.Dismiss();
                    if (menu != null) { menu.IsOpen = false; menu = null; }
                }
                OpenPinnedPreview(slot);
                return;
            }
            DismissPanels();
            if (slot.Windows.Length == 0)
            {
                if (slot.Pin != null) OpenPin(slot.Pin, slot.Button);
                return;
            }
            if (!TaskbarWindows.ToggleOrActivate(slot.Windows[0], lastActiveWindow))
                ShowActionNotice(slot.Button, "Windows bu pencereye geçemedi.");
            QueueRefresh();
        }

        private void DismissPanels()
        {
            CloseMenu();
            startMenu.Dismiss();
            calendar.Dismiss();
            quickSettings.Dismiss();
        }

        private void OpenPin(TaskbarPinItem pin, Button anchor)
        {
            if (!TaskbarNativeShell.LaunchApp(pin.LaunchPath, pin.ExecutablePath))
                ShowActionNotice(anchor, "Uygulama açılamadı. Kısayol artık kullanılabilir olmayabilir.");
        }

        private void ShowOverflowMenu()
        {
            startMenu.Dismiss();
            calendar.Dismiss();
            quickSettings.Dismiss();
            var items = new List<MenuItem>();
            foreach (var slot in displayOrder.Skip(shownApps))
            {
                if (slot.Pin == null)
                {
                    items.AddRange(WindowItems(slot.Windows, more));
                    continue;
                }
                var pin = slot.Pin;
                var item = new MenuItem { Header = new TextBlock { Text = pin.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 290 } };
                if (slot.Windows.Length > 0) foreach (var windowItem in WindowItems(slot.Windows, more)) item.Items.Add(windowItem);
                else item.Click += (_, __) => OpenPin(pin, more);
                items.Add(item);
            }
            ShowMenu(more, items);
        }

        private void ShowSlotContextMenu(AppSlot slot)
        {
            startMenu.Dismiss();
            calendar.Dismiss();
            quickSettings.Dismiss();
            var items = new List<Control>();
            if (slot.Windows.Length > 1)
            {
                foreach (var winItem in WindowItems(slot.Windows, slot.Button)) items.Add(winItem);
                items.Add(new Separator());
            }
            else if (slot.Windows.Length == 1)
            {
                var single = slot.Windows[0];
                var focusItem = new MenuItem { Header = single.Minimized ? "Geri yükle" : "Öne getir" };
                focusItem.Click += (_, __) => ActivateWindow(single, slot.Button);
                items.Add(focusItem);
                if (!single.Minimized)
                {
                    var minItem = new MenuItem { Header = "Küçült" };
                    minItem.Click += (_, __) => TaskbarWindows.Minimize(single);
                    items.Add(minItem);
                }
            }

            string launchPath = ResolveSlotLaunchPath(slot);
            bool validLaunch = !string.IsNullOrEmpty(launchPath) && (launchPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || File.Exists(launchPath));
            if (validLaunch)
            {
                var openNew = new MenuItem { Header = slot.Windows.Length > 0 ? "Yeni pencere aç" : "Aç" };
                openNew.Click += (_, __) =>
                {
                    if (!TaskbarNativeShell.LaunchApp(launchPath, slot.Pin != null ? slot.Pin.ExecutablePath : null))
                        ShowActionNotice(slot.Button, "Uygulama açılamadı.");
                };
                items.Add(openNew);

                var targetPin = slot.Pin ?? new TaskbarPinItem
                {
                    Key = slot.Key,
                    Name = ResolveSlotFriendlyName(slot, launchPath),
                    LaunchPath = launchPath,
                    ExecutablePath = launchPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                        ? (slot.Windows.Length > 0 ? slot.Windows[0].ExecutablePath : launchPath)
                        : launchPath
                };
                bool isPinned = slot.Pin != null;
                var pinItem = new MenuItem { Header = isPinned ? "Görev Adası'ndan kaldır" : "Görev Adası'na sabitle" };
                pinItem.Click += (_, __) => TogglePin(targetPin, slot.Button);
                items.Add(pinItem);

                bool isStartPinned = startMenu.IsStartPinned(targetPin);
                var startPinItem = new MenuItem { Header = isStartPinned ? "Başlat'tan kaldır" : "Başlat'a sabitle" };
                startPinItem.Click += (_, __) => startMenu.ToggleStartPin(targetPin);
                items.Add(startPinItem);
            }

            if (slot.Windows.Length > 0)
            {
                items.Add(new Separator());
                var closeAll = new MenuItem { Header = slot.Windows.Length > 1 ? "Tüm pencereleri kapat" : "Pencereyi kapat" };
                var snapshot = slot.Windows.ToArray();
                closeAll.Click += (_, __) => { foreach (var w in snapshot) TaskbarWindows.CloseWindow(w); };
                items.Add(closeAll);
                var tasks = snapshot.Where(TaskbarWindows.CanEndTask).GroupBy(entry => entry.ProcessId)
                    .Select(group => group.First()).ToArray();
                if (tasks.Length == 1) items.Add(EndTaskItem(tasks[0], slot.Button, "Görevi sonlandır"));
                else if (tasks.Length > 1)
                {
                    var end = new MenuItem { Header = "Görevi sonlandır" };
                    foreach (var task in tasks) end.Items.Add(EndTaskItem(task, slot.Button, task.Title));
                    items.Add(end);
                }
            }
            ShowControlMenu(slot.Button, items, false);
        }

        private MenuItem EndTaskItem(TaskbarEntry entry, Button anchor, string title)
        {
            var item = new MenuItem { Header = title, Foreground = ThemePalette.Danger };
            item.Click += (_, __) =>
            {
                if (!TaskbarWindows.EndTask(entry))
                    ShowActionNotice(anchor, "Görev sonlandırılamadı. Pencere kapanmış veya Windows erişimi kısıtlamış olabilir.");
                QueueRefresh();
            };
            return item;
        }

        private void TogglePin(TaskbarPinItem item)
        {
            TogglePin(item, start);
        }

        private void TogglePin(TaskbarPinItem item, Button anchor)
        {
            var updated = new List<TaskbarPinItem>(pins);
            int idx = updated.FindIndex(p => TaskbarPins.SamePin(p, item));
            if (idx >= 0) updated.RemoveAt(idx);
            else updated.Add(item);
            if (!TaskbarPins.Save(updated))
            {
                ShowActionNotice(anchor, "Sabit uygulamalar kaydedilemedi.");
                return;
            }
            pins.Clear();
            pins.AddRange(updated);
            Refresh();
        }

        private void ShowQuickSettingsContextMenu()
        {
            startMenu.Dismiss();
            calendar.Dismiss();
            quickSettings.Dismiss();
            var items = new List<Control>();
            var mixer = new MenuItem { Header = "Morf Ses Karıştırıcısı" };
            mixer.Click += (_, __) => { if (openMixer != null) openMixer(); };
            items.Add(mixer);
            var soundSettings = new MenuItem { Header = "Windows Ses Ayarları" };
            soundSettings.Click += (_, __) => TaskbarWindows.Launch("ms-settings:sound");
            items.Add(soundSettings);
            var netSettings = new MenuItem { Header = "Ağ ve İnternet Ayarları" };
            netSettings.Click += (_, __) => TaskbarWindows.Launch("ms-settings:network");
            items.Add(netSettings);
            items.Add(new Separator());
            var morfSettings = new MenuItem { Header = "Morf Ayarları" };
            morfSettings.Click += (_, __) => openSettings();
            items.Add(morfSettings);
            ShowControlMenu(quickSettingsButton, items);
        }

        private void ShowClockContextMenu()
        {
            startMenu.Dismiss();
            calendar.Dismiss();
            quickSettings.Dismiss();
            var items = new List<Control>();
            var dateSettings = new MenuItem { Header = "Tarih ve saat ayarları" };
            dateSettings.Click += (_, __) => TaskbarWindows.Launch("ms-settings:dateandtime");
            items.Add(dateSettings);
            var notifSettings = new MenuItem { Header = "Bildirim ayarları" };
            notifSettings.Click += (_, __) => TaskbarWindows.Launch("ms-settings:notifications");
            items.Add(notifSettings);
            items.Add(new Separator());
            var morfSettings = new MenuItem { Header = "Morf Ayarları" };
            morfSettings.Click += (_, __) => openSettings();
            items.Add(morfSettings);
            ShowControlMenu(clockButton, items);
        }

        private void ShowStartContextMenu()
        {
            DismissPanels();
            ShowControlMenu(start, StartContextItems(), false);
        }

        internal IEnumerable<Control> StartContextItems()
        {
            yield return StartCommand("Yüklü uygulamalar", "ms-settings:appsfeatures");
            yield return StartCommand("Windows Mobilite Merkezi", "mblctr.exe");
            yield return StartCommand("Güç seçenekleri", "ms-settings:powersleep");
            yield return StartCommand("Olay Görüntüleyicisi", "eventvwr.msc");
            yield return StartCommand("Sistem", "ms-settings:about");
            yield return StartCommand("Aygıt Yöneticisi", "devmgmt.msc");
            yield return StartCommand("Ağ bağlantıları", "ms-settings:network-status");
            yield return StartCommand("Disk Yönetimi", "diskmgmt.msc");
            yield return StartCommand("Bilgisayar Yönetimi", "compmgmt.msc");
            yield return StartAction("Terminal", () => TaskbarWindows.Launch("wt.exe") || TaskbarWindows.Launch("powershell.exe"));
            yield return StartAction("Terminal (Yönetici)", () =>
                TaskbarWindows.Launch("wt.exe", verb: "runas") || TaskbarWindows.Launch("powershell.exe", verb: "runas"));
            yield return new Separator();
            yield return StartCommand("Görev Yöneticisi", "taskmgr.exe");
            yield return StartCommand("Windows Ayarları", "ms-settings:");
            yield return StartCommand("Dosya Gezgini", "explorer.exe");
            yield return StartAction("Ara", () =>
            {
                if (UseNativeFlyouts) return TaskbarNativeShell.OpenSearch();
                if (monitor == null) return false;
                startMenu.ToggleAt(CenteredPanelPlacement(), true);
                return true;
            });
            yield return StartAction("Çalıştır", TaskbarNativeShell.OpenRunDialog);
            yield return new Separator();
            var power = new MenuItem { Header = "Bilgisayarı veya oturumu kapat" };
            var capabilities = TaskbarPower.Read();
            power.Items.Add(StartPowerAction("Oturumu kapat", () => TaskbarPower.Shutdown("/l")));
            if (capabilities.Sleep) power.Items.Add(StartPowerAction("Uyku", TaskbarPower.Sleep));
            if (capabilities.Hibernate) power.Items.Add(StartPowerAction("Hazırda beklet", TaskbarPower.Hibernate));
            if (capabilities.Power)
            {
                power.Items.Add(StartPowerAction("Kapat", TaskbarPower.PowerOff));
                power.Items.Add(StartPowerAction("Yeniden başlat", TaskbarPower.Restart));
            }
            yield return power;
            yield return StartAction("Masaüstü", () =>
            {
                showDesktop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return true;
            });
        }

        private MenuItem StartCommand(string label, string command)
        {
            return StartAction(label, () => TaskbarWindows.Launch(command));
        }

        private MenuItem StartAction(string label, Func<bool> invoke)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, __) =>
            {
                if (!invoke()) ShowActionNotice(start, label + " açılamadı.");
            };
            return item;
        }

        private MenuItem StartPowerAction(string label, Func<bool> invoke)
        {
            var item = new MenuItem { Header = label };
            item.Click += async (_, __) =>
            {
                try
                {
                    if (!await Task.Run(invoke)) ShowActionNotice(start, label + " işlemi tamamlanamadı.");
                }
                catch (Exception) { ShowActionNotice(start, label + " işlemi tamamlanamadı."); }
            };
            return item;
        }

        private void ShowSettingsMenu(Button anchor)
        {
            startMenu.Dismiss();
            calendar.Dismiss();
            quickSettings.Dismiss();
            var items = new List<Control>();
            var sync = new MenuItem { Header = "Windows sabit uygulamalarını içe aktar" };
            sync.Click += (_, __) =>
            {
                if (!SyncPinsFromWindows()) ShowActionNotice(anchor, "Sabit uygulamalar kaydedilemedi.");
            };
            items.Add(sync);
            items.Add(new Separator());
            var item = new MenuItem { Header = "Morf Ayarları" };
            item.Click += (_, __) => openSettings();
            items.Add(item);
            ShowControlMenu(anchor, items);
        }

        private IEnumerable<MenuItem> WindowItems(IEnumerable<TaskbarEntry> entries, Button anchor)
        {
            foreach (var entry in entries)
            {
                string title = entry.Title + (entry.Minimized ? " · Küçültülmüş" : (entry.Handle == lastActiveWindow ? " · Etkin" : ""));
                var item = new MenuItem
                {
                    Header = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 },
                    ToolTip = title
                };
                AutomationProperties.SetName(item, title);
                var captured = entry;
                item.Click += (_, __) => ActivateWindow(captured, anchor);
                yield return item;
            }
        }

        private void ActivateWindow(TaskbarEntry entry, Button anchor)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!closed && !TaskbarWindows.Activate(entry))
                    ShowActionNotice(anchor, "Windows bu pencereye geçemedi.");
            }));
        }

        private void ShowMenu(Button anchor, IEnumerable<MenuItem> items)
        {
            ShowControlMenu(anchor, items.Cast<Control>(), false);
        }

        private void ShowControlMenu(Button anchor, IEnumerable<Control> items, bool includeSystemActions = true)
        {
            CloseMenu();
            var popup = CreateControlMenu(anchor, items, includeSystemActions);
            if (popup.Items.Count == 0) return;
            popup.Closed += (_, __) => { if (menu == popup) menu = null; ScheduleEdgeHide(); };
            menu = popup;
            popup.IsOpen = true;
        }

        internal ContextMenu CreateControlMenu(Button anchor, IEnumerable<Control> items, bool includeSystemActions)
        {
            var popup = new ContextMenu
            {
                PlacementTarget = anchor, Placement = PlacementMode.Custom, MinWidth = 178, MaxWidth = 310,
                MaxHeight = monitor == null ? 460 : Math.Min(460, monitor.Bounds.Height / monitor.Scale / 2)
            };
            popup.CustomPopupPlacementCallback = (size, target, offset) => new[]
            {
                new CustomPopupPlacement(new Point((target.Width - size.Width) / 2, -size.Height - 7), PopupPrimaryAxis.Horizontal)
            };
            PopupTheme.ApplyMenu(popup, true);
            if (includeSystemActions)
            {
                var taskManager = new MenuItem { Header = "Görev Yöneticisi" };
                taskManager.Click += (_, __) => OpenSystemTool("taskmgr.exe", anchor, "Görev Yöneticisi açılamadı.");
                popup.Items.Add(taskManager);
                var taskbarSettings = new MenuItem { Header = "Görev çubuğu ayarları" };
                taskbarSettings.Click += (_, __) => OpenSystemTool("ms-settings:taskbar", anchor, "Windows görev çubuğu ayarları açılamadı.");
                popup.Items.Add(taskbarSettings);
                popup.Items.Add(new Separator { Style = (Style)popup.Resources[typeof(Separator)] });
            }
            foreach (var item in items)
            {
                var separator = item as Separator;
                if (separator != null) separator.Style = (Style)popup.Resources[typeof(Separator)];
                popup.Items.Add(item);
            }
            return popup;
        }

        private void CloseMenu()
        {
            ClosePreview();
            CancelTrayRequest();
            volumeTooltip.IsOpen = false;
            brightnessTooltip.IsOpen = false;
            if (trayPanel != null) trayPanel.Dismiss();
            if (menu != null) menu.IsOpen = false;
            menu = null;
        }

        private void OpenSystemTool(string target, Button anchor, string failure)
        {
            if (!TaskbarWindows.Launch(target)) ShowActionNotice(anchor, failure);
        }

        private void OnMenuKey(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key.Apps && (key != Key.F10 || Keyboard.Modifiers != ModifierKeys.Shift)) return;
            var button = Keyboard.FocusedElement as Button;
            if (button == start) ShowStartContextMenu();
            else if (button == clockButton) ShowClockContextMenu();
            else if (button == quickSettingsButton) ShowQuickSettingsContextMenu();
            else
            {
                var slot = displayOrder.FirstOrDefault(item => item.Button == button);
                if (slot != null) ShowSlotContextMenu(slot);
                else ShowSettingsMenu(button ?? start);
            }
            e.Handled = true;
        }

        private void ShowActionNotice(Button anchor, string text)
        {
            if (!IsVisible || closed) return;
            CloseActionNotice();
            actionNotice = PlaceTooltip(new ToolTip { Content = text, StaysOpen = true }, anchor, row);
            actionNotice.IsOpen = true;
            noticeTimer.Start();
        }

        private void CloseActionNotice()
        {
            noticeTimer.Stop();
            if (actionNotice != null) actionNotice.IsOpen = false;
            actionNotice = null;
        }

        private void PlaceIsland()
        {
            if (monitor == null || source == null) return;
            row.Measure(new Size(double.PositiveInfinity, IslandHeight));
            double desired = Math.Ceiling(row.DesiredSize.Width + 2);
            double maxDip = Math.Max(1, monitor.Work.Width / monitor.Scale - 24);
            desired = Math.Min(desired, maxDip);
            double scale = monitor.Scale;
            int width = (int)Math.Round(desired * scale);
            int height = (int)Math.Round(Height * scale);
            int x = (int)Math.Round(monitor.Work.Left + (monitor.Work.Width - width) / 2.0);
            int y = appBar.Bottom.HasValue ? appBar.Bottom.Value - height : BottomAlignedTop(monitor, replacementActive, height);
            barPixels = new Rect(x, y, width, height);
            Width = desired;
            Left = x / scale;
            Top = y / scale;
            SetWindowPos(source.Handle, replacementActive && !InFullscreen ? new IntPtr(-1) : IntPtr.Zero, x, y, width, height,
                replacementActive && !InFullscreen ? 0x0010u : 0x0014u);
            backdrop.Refresh(true);
        }

        private TaskbarPanelPlacement CenteredPanelPlacement()
        {
            return new TaskbarPanelPlacement(monitor, surface, trailing: false, centered: true);
        }

        internal static int BottomAlignedTop(DisplayMonitor monitor, bool replacing, int height)
        {
            return (int)Math.Round((replacing ? monitor.Bounds.Bottom : monitor.Work.Bottom) - height);
        }

        private void UpdateAppBarReservation()
        {
            if (source == null || monitor == null) return;
            appBar.UpdateReservation(source.Handle, appBarCallback, monitor.Bounds, (int)Math.Round(Height * monitor.Scale),
                reserveSpace && !InFullscreen && !cloaked);
        }

        internal static double ReservedHeight(DisplayMonitor display, double taskbarTop)
        {
            if (display == null || !display.Primary || display.Scale <= 0
                || Math.Abs(display.Work.Bottom - taskbarTop) > 2) return 0;
            double available = (display.Bounds.Bottom - taskbarTop) / display.Scale;
            return available < 28 ? 0 : Math.Min(IslandHeight, available);
        }

        private IntPtr WindowMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            bool minimized = message == 0x0005 && wparam.ToInt32() == 1; // WM_SIZE / SIZE_MINIMIZED
            bool ownerHidden = message == 0x0018 && wparam == IntPtr.Zero && lparam.ToInt64() == 1; // WM_SHOWWINDOW / SW_PARENTCLOSING
            if ((minimized || ownerHidden) && replacementActive && !InFullscreen)
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(RestoreAfterShowDesktop));
            if (appBarCallback != 0 && (uint)message == appBarCallback && (replacementActive || reserveSpace))
            {
                if (wparam.ToInt32() == 1) RefreshGeometry(); // ABN_POSCHANGED
                if (wparam.ToInt32() == 2) // ABN_FULLSCREENAPP
                {
                    bool previouslyFullscreen = InFullscreen;
                    IntPtr fg = TaskbarNativeShell.ForegroundWindow;
                    bool entering = lparam != IntPtr.Zero;
                    if (entering && (trayRequest != null || TaskbarWindows.IsOwnProcess(fg)))
                        return IntPtr.Zero;
                    bool onThisMonitor = monitor != null && (lastDisplayCount <= 1 || fg == IntPtr.Zero
                        || MonitorFromWindow(fg, 2) == monitor.Handle);
                    bool verified = !entering || (fg != IntPtr.Zero && monitor != null && DesktopPlacement.IsWindowFullscreenOnMonitor(fg, monitor));
                    shellFullscreen = entering && onThisMonitor && verified;
                    if (previouslyFullscreen != InFullscreen)
                        Dispatcher.BeginInvoke(new Action(ApplyFullscreenVisibility));
                }
            }
            if (message == 0x001A || message == 0x007E || message == 0x02E0)
                RefreshGeometry();
            if (message == 0x007E) // WM_DISPLAYCHANGE
            {
                RefreshBrightnessGlyphAsync();
                if (quickSettings.IsVisible) quickSettings.OnDisplayChanged();
            }
            if (message == 0x001E && ShowClock) // WM_TIMECHANGE
            {
                clockTimer.Stop();
                UpdateClockAndStatus();
            }
            if (message == 0x0218) // WM_POWERBROADCAST
            {
                UpdateBattery();
                if (quickSettings.IsVisible) quickSettings.UpdatePower();
            }
            if (taskbarCreated != 0 && message == taskbarCreated)
            {
                shellRecreated = true;
                RefreshGeometry();
            }
            return IntPtr.Zero;
        }

        internal void RefreshGeometry()
        {
            geometryDirty = true;
            QueueRefresh();
        }

        private static Button IconButton(string label, FrameworkElement glyph, double width)
        {
            var button = new Button
            {
                Width = width, Height = 36, VerticalAlignment = VerticalAlignment.Center,
                Content = glyph, Cursor = Cursors.Hand
            };
            if (!string.IsNullOrEmpty(label))
                button.ToolTip = PlaceTooltip(new ToolTip { Content = label }, button);
            AutomationProperties.SetName(button, label);
            return button;
        }

        internal static ToolTip PlaceTooltip(ToolTip tooltip, FrameworkElement element, FrameworkElement bar = null)
        {
            tooltip.PlacementTarget = element;
            tooltip.Placement = PlacementMode.Custom;
            tooltip.CustomPopupPlacementCallback = (size, anchor, offset) =>
            {
                double top = 0;
                if (bar != null && element.IsDescendantOf(bar))
                {
                    try { top = bar.TranslatePoint(new Point(), element).Y; }
                    catch (InvalidOperationException) { top = 0; }
                }
                return new[] { new CustomPopupPlacement(new Point((anchor.Width - size.Width) / 2, top - size.Height - 8), PopupPrimaryAxis.Horizontal) };
            };
            return tooltip;
        }

        private static FrameworkElement StartGlyph()
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 H7 V7 H0 Z M9,0 H16 V7 H9 Z M0,9 H7 V16 H0 Z M9,9 H16 V16 H9 Z"),
                Width = 16, Height = 16, Stretch = Stretch.Uniform, Fill = ThemePalette.Accent
            };
        }

        private static FrameworkElement TaskViewGlyph()
        {
            var host = new Grid { Width = 15, Height = 14 };
            host.Children.Add(new Border
            {
                Width = 10, Height = 9, CornerRadius = new CornerRadius(2),
                BorderBrush = ThemePalette.Muted, BorderThickness = new Thickness(1.3),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom
            });
            host.Children.Add(new Border
            {
                Width = 10, Height = 9, CornerRadius = new CornerRadius(2),
                Background = ThemePalette.Surface, BorderBrush = ThemePalette.Text, BorderThickness = new Thickness(1.4),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
            });
            return host;
        }

        private static System.Windows.Shapes.Path Glyph(string geometry, double width)
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(geometry), Fill = ThemePalette.Text, Width = width,
                Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        internal static System.Windows.Shapes.Path StrokeGlyph(string geometry, double width)
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(geometry), Stroke = ThemePalette.Text, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Width = width, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static Style MakeButtonStyle()
        {
            var template = new ControlTemplate(typeof(Button));
            var cell = new FrameworkElementFactory(typeof(Border), "Cell");
            cell.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            cell.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            cell.SetValue(Border.BorderThicknessProperty, new Thickness(0));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter), "ContentHost");
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            cell.AppendChild(presenter);
            template.VisualTree = cell;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemePalette.Hover, "Cell"));
            template.Triggers.Add(hover);

            var down = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            down.Setters.Add(new Setter(UIElement.OpacityProperty, 0.72, "ContentHost"));
            template.Triggers.Add(down);

            // Use FocusVisualStyle instead of IsKeyboardFocused trigger so mouse clicks never leave a blue frame.
            var focusTemplate = new ControlTemplate();
            var focusRect = new FrameworkElementFactory(typeof(Border));
            focusRect.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            focusRect.SetValue(Border.BorderBrushProperty, ThemePalette.Accent);
            focusRect.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            focusRect.SetValue(FrameworkElement.MarginProperty, new Thickness(1, 2, 1, 2));
            focusRect.SetValue(UIElement.IsHitTestVisibleProperty, false);
            focusTemplate.VisualTree = focusRect;
            var focusStyle = new Style();
            focusStyle.Setters.Add(new Setter(Control.TemplateProperty, focusTemplate));

            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, focusStyle));
            return style;
        }

        private static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private sealed class AppSlot
        {
            internal string Key;
            internal TaskbarPinItem Pin;
            internal TaskbarEntry[] Windows;
            internal Button Button;
            internal Border Marker;
            internal Image Image;
            internal FrameworkElement Fallback;
            internal bool IconLoaded, IconLoading, IsActive, WasRunning;
            internal int IconAttempts;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SystemPowerStatus
        {
            internal byte ACLineStatus;
            internal byte BatteryFlag;
            internal byte BatteryLifePercent;
            internal byte SystemStatusFlag;
            internal int BatteryLifeTime;
            internal int BatteryFullLifeTime;
        }

        internal static string BatteryHint(SystemPowerStatus status)
        {
            if (status.ACLineStatus == 1) return "Prizde";
            if (status.ACLineStatus != 0) return "Pil durumu bilinmiyor";
            if (status.BatteryLifeTime < 0) return "Pilde";
            return FormatBatteryDuration(status.BatteryLifeTime / 60);
        }

        private static int? ReadChargeEstimate()
        {
            try
            {
                var report = Windows.Devices.Power.Battery.AggregateBattery.GetReport();
                if (report == null) return null;
                return ChargeMinutes(report.FullChargeCapacityInMilliwattHours, report.RemainingCapacityInMilliwattHours,
                    report.ChargeRateInMilliwatts);
            }
            catch (Exception) { return null; }
        }

        internal static int? ChargeMinutes(int? full, int? remaining, int? rate)
        {
            if (!full.HasValue || !remaining.HasValue || !rate.HasValue || remaining < 0 || full <= remaining || rate <= 0) return null;
            return (int)Math.Min(int.MaxValue, Math.Ceiling(60.0 * (full.Value - remaining.Value) / rate.Value));
        }

        private static string FormatBatteryDuration(int minutes)
        {
            if (minutes == 0) return "1 dakikadan az kaldı";
            int hours = minutes / 60;
            return hours > 0 ? hours + " sa " + (minutes % 60) + " dk kaldı" : minutes + " dk kaldı";
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int capacity);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string message);
    }
}
