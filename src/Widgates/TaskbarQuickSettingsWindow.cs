using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace Widgates
{
    internal sealed partial class TaskbarQuickSettingsWindow : Window
    {
        private readonly MaterialSurface material = new MaterialSurface();
        private readonly GlassBackdrop backdrop;
        private readonly Border surface;
        private readonly SystemVolume audio = new SystemVolume();
        private readonly List<Radio> radios = new List<Radio>();
        private readonly Button wifiTile, bluetoothTile, wifiDetailsButton, bluetoothDetailsButton, saverTile;
        private readonly Button hotspotTile, captionsTile;
        private readonly TextBlock wifiState, bluetoothState, saverState;
        private readonly TextBlock projectState, hotspotState, captionsState;
        private readonly TextBlock battery, volumeValue, brightnessValue;
        private readonly TextBlock volumeIcon;
        private readonly ScrollViewer tileScroll;
        private readonly Grid tiles;
        private readonly Grid overview;
        private readonly Grid details;
        private readonly Slider volume, brightness;
        private readonly DispatcherTimer edits;
        private readonly Func<TaskbarIslandWindow.SystemPowerStatus?> readPower;
        private readonly Func<Task<int?>> readBrightness;
        private readonly Func<int, Task<int?>> writeBrightness;
        private readonly Action<VolumeState> onVolumeChanged;
        private readonly Action<int?> onBrightnessChanged;
        private readonly Action openMixer;
        private VolumeState? reportedVolume;
        private WidgetSettings settings;
        private TaskbarPanelPlacement placement;
        private DateTime closedAtUtc;
        private bool adjusting, radioBusy, hotspotBusy, closed, writing, deactivated, networkSubscribed;
        private bool wifiOn, bluetoothOn, tileRefreshRunning, tileRefreshNeeded, draggingBrightness;
        private string connectedWifi;
        private ContextMenu activeMenu;
        private int generation, brightnessWheelRemainder;
        private int? pendingBrightness, pendingVolume, confirmedBrightness;

        internal bool RecentlyClosed { get { return (DateTime.UtcNow - closedAtUtc).TotalMilliseconds < 220; } }

        internal TaskbarQuickSettingsWindow(Func<TaskbarIslandWindow.SystemPowerStatus?> readPower, Action openMixer = null,
            Func<Task<int?>> readBrightness = null, Func<int, Task<int?>> writeBrightness = null,
            Action<VolumeState> onVolumeChanged = null, Func<bool> saveTileOrder = null,
            Action<int?> onBrightnessChanged = null)
        {
            this.readPower = readPower;
            this.readBrightness = readBrightness ?? TaskbarBrightness.ReadAsync;
            this.writeBrightness = writeBrightness ?? TaskbarBrightness.SetAsync;
            this.onVolumeChanged = onVolumeChanged;
            this.onBrightnessChanged = onBrightnessChanged;
            this.openMixer = openMixer;
            this.saveTileOrder = saveTileOrder;
            Title = "Morf Hızlı Ayarlar";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            PopupTheme.ApplyControls(Resources);
            PopupTheme.ApplyTooltips(Resources);
            var body = overview = new Grid { Background = Brushes.Transparent };
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            details = new Grid { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
            details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            details.RowDefinitions.Add(new RowDefinition());

            tiles = new Grid();
            wifiTile = Tile("Wi-Fi", "\uE701", () => ToggleOverviewRadioAsync(RadioKind.WiFi), out wifiState, WifiSettings);
            bluetoothTile = Tile("Bluetooth", "\uE702", () => ToggleOverviewRadioAsync(RadioKind.Bluetooth), out bluetoothState, BluetoothSettings);
            var airplaneTile = WindowsSettingTile("Uçak modu", "\uE709", "ms-settings:network-airplanemode");
            string energySettings = Environment.OSVersion.Version.Build >= 22000 ? "ms-settings:powersleep" : "ms-settings:batterysaver";
            saverTile = Tile("Enerji tasarrufu", "\uE83E",
                () => OpenWindowsSettingDetailsAsync("Enerji tasarrufu", "Enerji tasarrufu ayarlarını aç", energySettings,
                    () => string.IsNullOrEmpty(saverState.Text) ? "Durum okunamadı." : saverState.Text),
                out saverState, energySettings, opensDetails: true);
            var nightLightTile = WindowsSettingTile("Gece ışığı", "\uE706", "ms-settings:nightlight");
            var castTile = DisplayTile("Yayınla", "Ekran paylaşımı", "\uEC15", "Kablosuz ekran");
            var projectTile = Tile("Yansıt", "\uE7F4", () => OpenDetailsAsync("Ekran modu", ReadProjectDisplaysAsync, DisplaySettings),
                out projectState, DisplaySettings, opensDetails: true);
            hotspotTile = Tile("Mobil etkin nokta", "\uE88A", ToggleHotspotAsync, out hotspotState, "ms-settings:network-mobilehotspot");
            var nearShareTile = WindowsSettingTile("Yakın paylaşım", "\uE72D", "ms-settings:crossdevice");
            captionsTile = Tile("Canlı alt yazı", "\uE90A", ToggleLiveCaptionsAsync, out captionsState, "ms-settings:easeofaccess-closedcaptioning");
            TextBlock accessState;
            var accessTile = Tile("Erişilebilirlik", "\uE776", () => OpenDetailsAsync("Erişilebilirlik", ReadAccessibilityAsync, AccessibilitySettings),
                out accessState, AccessibilitySettings, opensDetails: true);

            AddTile("wifi", RadioTile(wifiTile, "Wi-Fi", () => OpenDetailsAsync("Wi-Fi", ReadWifiAsync, WifiSettings, RadioKind.WiFi), out wifiDetailsButton));
            AddTile("bluetooth", RadioTile(bluetoothTile, "Bluetooth",
                () => OpenDetailsAsync("Bluetooth", ReadBluetoothAsync, BluetoothSettings, RadioKind.Bluetooth), out bluetoothDetailsButton));
            AddTile("airplane", airplaneTile);
            AddTile("energy", saverTile);
            AddTile("night-light", nightLightTile);
            AddTile("cast", castTile);
            AddTile("project", projectTile);
            AddTile("hotspot", hotspotTile);
            AddTile("nearby-sharing", nearShareTile);
            AddTile("accessibility", accessTile);
            AddTile("captions", captionsTile);
            if (Environment.OSVersion.Version.Build >= 26100)
                AddTile("color-profile", WindowsSettingTile("Renk profili", "\uE790", DisplaySettings));

            tileScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = tiles };
            AutomationProperties.SetAutomationId(tileScroll, "MorfQuickTiles");
            AutomationProperties.SetAutomationId(tiles, "MorfQuickTileGrid");
            Grid.SetRow(tileScroll, 0);
            body.Children.Add(tileScroll);

            var sliders = new StackPanel { Margin = new Thickness(6, 8, 6, 6) };
            TextBlock brightnessIcon;
            var lightRow = SliderRow("Dahili ekran parlaklığı", "\uE706", out brightness, out brightnessValue, out brightnessIcon,
                null, DisplaySettings);
            var volumeRow = SliderRow("Sistem sesi", "\uE767", out volume, out volumeValue, out volumeIcon, ToggleMuteAsync, "ms-settings:sound",
                () => OpenDetailsAsync("Ses çıkışları", ReadAudioOutputsAsync, "ms-settings:sound"));
            lightRow.PreviewMouseWheel += (_, e) => AdjustBrightnessOnWheel(e);
            volumeRow.PreviewMouseWheel += (_, e) => AdjustOnWheel(volume, e, 2);
            sliders.Children.Add(lightRow);
            sliders.Children.Add(volumeRow);
            Grid.SetRow(sliders, 2);
            body.Children.Add(sliders);
            var divider = new Border { Height = 1, Background = ThemePalette.Stroke, Margin = new Thickness(6, 0, 6, 5) };
            Grid.SetRow(divider, 3);
            body.Children.Add(divider);
            battery = new TextBlock { Foreground = ThemePalette.Muted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 1), TextTrimming = TextTrimming.CharacterEllipsis };
            var footer = new DockPanel { Margin = new Thickness(2, 0, 2, 0) };
            AddTileOrdering(footer);
            footer.Children.Add(FooterButton("Windows Ayarları", "\uE713", "ms-settings:"));
            footer.Children.Add(FooterButton("Odak ayarları", "\uE708", "ms-settings:quiethours"));
            footer.Children.Add(battery);
            Grid.SetRow(footer, 4);
            body.Children.Add(footer);
            AddSettingsMenu(overview, "ms-settings:", "Windows Ayarları");
            overview.ContextMenu.Items.Add(SettingsMenuItem("Odak ayarları", "ms-settings:quiethours"));

            var content = new Grid { Margin = new Thickness(12) };
            content.Children.Add(overview);
            content.Children.Add(details);
            surface = new Border { CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), BorderThickness = new Thickness(1), ClipToBounds = true,
                Child = content };
            Content = surface;
            backdrop = GlassBackdrop.Attach(this, surface, () => !closed && IsVisible && ThemePalette.HasBackdrop);
            edits = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
            edits.Tick += (_, __) => { edits.Stop(); FlushEdits(); };
            volume.ValueChanged += (_, e) => QueueEdit(e.NewValue, true);
            brightness.ValueChanged += (_, e) => QueueEdit(e.NewValue, false);
            brightness.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, __) => draggingBrightness = true));
            brightness.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, __) =>
            {
                draggingBrightness = false;
                if (pendingBrightness.HasValue) FlushEdits();
            }));
            ThemePalette.SurfaceChanged += OnSurfaceChanged;
            SizeChanged += (_, __) => { if (IsVisible) PositionPanel(); };
            Activated += (_, __) => deactivated = false;
            Deactivated += (_, __) =>
            {
                deactivated = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(DismissAfterDeactivation));
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                if (editingTiles) SetTileEditing(false);
                else if (details.Visibility == Visibility.Visible) CloseDetails();
                else Dismiss();
                e.Handled = true;
            };
            Closed += (_, __) =>
            {
                closed = true;
                generation++;
                edits.Stop();
                CloseDetails();
                StopMonitoring();
                DetachRadios();
                ThemePalette.SurfaceChanged -= OnSurfaceChanged;
                backdrop.Dispose();
            };
        }

        internal void ApplySurface(WidgetSettings value)
        {
            settings = value;
            if (closed || settings == null) return;
            ApplyTileOrder(settings.TaskbarQuickTileOrder);
            material.Update(settings, SystemParameters.HighContrast);
            surface.Background = material.Background;
            surface.BorderBrush = material.Edge;
            backdrop.Refresh();
        }

        private void OnSurfaceChanged()
        {
            if (!closed && !Dispatcher.HasShutdownStarted && settings != null)
                ApplySurface(settings);
        }

        internal Task ToggleAt(TaskbarPanelPlacement anchor)
        {
            if (IsVisible) { Dismiss(); return Task.CompletedTask; }
            FitToAnchor(anchor);
            CloseDetails();
            tileScroll.ScrollToTop();
            wifiState.Text = bluetoothState.Text = "Okunuyor…";
            wifiOn = bluetoothOn = false;
            connectedWifi = null;
            SetTileActive(wifiTile, false);
            SetTileActive(bluetoothTile, false);
            wifiTile.IsEnabled = bluetoothTile.IsEnabled = false;
            wifiDetailsButton.IsEnabled = bluetoothDetailsButton.IsEnabled = !radioBusy;
            brightness.IsEnabled = volume.IsEnabled = false;
            confirmedBrightness = null;
            reportedVolume = null;
            brightnessValue.Text = volumeValue.Text = "—";
            UpdateVolumeIcon(0, false, false);
            UpdatePower();
            foreach (var label in new[] { projectState, hotspotState, captionsState })
                label.Text = "";
            SetTileActive(hotspotTile, false);
            SetTileActive(captionsTile, false);
            deactivated = false;
            PositionPanel();
            Show();
            PositionPanel();
            TaskbarPanelPlacement.RaiseTopmost(this);
            Activate();
            backdrop.Refresh(true);
            generation++;
            StartMonitoring();
            return LoadControls(generation);
        }

        private void FitToAnchor(TaskbarPanelPlacement anchor)
        {
            placement = anchor;
            placement.Fit(this, Math.Max(456, Math.Min(520, placement.WorkWidth * 0.42)), 432);
            overview.MaxHeight = Math.Max(1, MaxHeight - 26);
            details.MaxHeight = Math.Max(1, MaxHeight - 26);
            int columns = Math.Max(1, Math.Min(4, (int)((Width - 24) / 118)));
            if (tiles.ColumnDefinitions.Count != columns * 2) ArrangeTiles(columns);
        }

        internal void RepositionAt(TaskbarPanelPlacement anchor)
        {
            if (closed || !IsVisible) return;
            FitToAnchor(anchor);
            PositionPanel();
        }

        internal void Dismiss()
        {
            if (!IsVisible) return;
            edits.Stop();
            draggingBrightness = false;
            FlushEdits();
            generation++;
            closedAtUtc = DateTime.UtcNow;
            if (activeMenu != null)
            {
                activeMenu.IsOpen = false;
                activeMenu = null;
            }
            SetTileEditing(false);
            Hide();
            CloseDetails();
            StopMonitoring();
            DetachRadios();
            backdrop.Refresh();
        }

        private void DismissAfterDeactivation()
        {
            if (!closed && deactivated && !IsActive && activeMenu == null && !radioBusy && !hotspotBusy && !deviceAction)
                Dismiss();
        }

        internal void UpdatePower()
        {
            var power = readPower();
            bool hasBattery = power.HasValue && (power.Value.BatteryFlag & 128) == 0 && power.Value.BatteryLifePercent <= 100;
            bool saverOn = power.HasValue && power.Value.SystemStatusFlag == 1;
            saverState.Text = power.HasValue ? (saverOn ? "Açık" : "Kapalı") : "";
            SetTileActive(saverTile, saverOn);
            battery.Text = hasBattery ? "%" + power.Value.BatteryLifePercent + "  " + TaskbarIslandWindow.BatteryHint(power.Value)
                : (power.HasValue && power.Value.ACLineStatus == 1 ? "Prizde" : "");
        }

        private async Task RefreshQuickTilesAsync()
        {
            if (closed || !IsVisible) return;
            tileRefreshNeeded = true;
            if (tileRefreshRunning) return;
            tileRefreshRunning = true;
            try
            {
                while (tileRefreshNeeded && !closed && IsVisible)
                {
                    tileRefreshNeeded = false;
                    int revision = generation;
                    var state = await Task.Run(() => new
                    {
                        Project = ActiveDisplayTopologyLabel(),
                        Hotspot = ReadHotspotEnabled(),
                        Captions = IsLiveCaptionsRunning(),
                        Wifi = ReadConnectedWifi()
                    });
                    if (!Current(revision) || tileRefreshNeeded) continue;
                    projectState.Text = state.Project;
                    if (!hotspotBusy) SetTileState(hotspotTile, hotspotState, state.Hotspot);
                    if (captionsTile.IsEnabled) SetTileState(captionsTile, captionsState, state.Captions);
                    connectedWifi = state.Wifi;
                    UpdateRadios();
                }
            }
            finally { tileRefreshRunning = false; }
        }

        private static void SetTileState(Button tile, TextBlock label, bool? enabled)
        {
            label.Text = enabled.HasValue ? (enabled.Value ? "Açık" : "Kapalı") : "—";
            SetTileActive(tile, enabled == true);
        }

        private static string ReadConnectedWifi()
        {
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                return profile != null && profile.IsWlanConnectionProfile ? profile.WlanConnectionProfileDetails.GetConnectedSsid() : null;
            }
            catch (Exception) { return null; }
        }

        private void StartMonitoring()
        {
            try { NetworkInformation.NetworkStatusChanged += OnNetworkChanged; networkSubscribed = true; }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            StartVolumeMonitoring();
        }

        private void StopMonitoring()
        {
            if (networkSubscribed)
            {
                networkSubscribed = false;
                try { NetworkInformation.NetworkStatusChanged -= OnNetworkChanged; }
                catch (COMException) { }
            }
            StopVolumeMonitoring();
        }

        private void OnNetworkChanged(object sender)
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await RefreshQuickTilesAsync(); }
                catch (Exception) { }
            }));
        }

        internal async void OnDisplayChanged()
        {
            if (!IsVisible || closed) return;
            try
            {
                int revision = generation;
                await RefreshQuickTilesAsync();
                if (!Current(revision) || writing || pendingBrightness.HasValue) return;
                int edit = brightnessEdit;
                int? updated = await readBrightness();
                if (edit == brightnessEdit && !writing && !pendingBrightness.HasValue) ApplyBrightness(updated, revision);
            }
            catch (Exception) { }
        }

        private void ArrangeTiles(int columns)
        {
            tiles.ColumnDefinitions.Clear();
            tiles.RowDefinitions.Clear();
            for (int column = 0; column < columns * 2; column++) tiles.ColumnDefinitions.Add(new ColumnDefinition());
            for (int index = 0; index < tiles.Children.Count; index++)
            {
                int row = index / columns;
                if (tiles.RowDefinitions.Count <= row) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                int offset = Math.Max(0, columns - (tiles.Children.Count - row * columns));
                var tile = tiles.Children[index];
                Grid.SetRow(tile, row);
                Grid.SetColumn(tile, 2 * (index % columns) + offset);
                Grid.SetColumnSpan(tile, 2);
            }
        }

        private void PositionPanel()
        {
            if (placement == null) return;
            surface.Measure(new Size(Width, MaxHeight));
            placement.Position(this, Math.Min(MaxHeight, IsVisible && ActualHeight > 0 ? ActualHeight : surface.DesiredSize.Height));
            backdrop.Refresh(true);
        }

        private async Task LoadControls(int revision)
        {
            Task level = RefreshVolumeCoreAsync();
            Task<int?> light = readBrightness();
            Task<IReadOnlyList<Radio>> available = ReadRadios();
            Task tileState = RefreshQuickTilesAsync();
            int lightEdit = brightnessEdit;
            int? brightnessState = await light;
            if (lightEdit == brightnessEdit && !pendingBrightness.HasValue && !writing) ApplyBrightness(brightnessState, revision);
            var items = await available;
            if (!Current(revision)) return;
            DetachRadios();
            foreach (var radio in items)
            {
                try
                {
                    if (radio.Kind != RadioKind.WiFi && radio.Kind != RadioKind.Bluetooth) continue;
                    radio.StateChanged += OnRadioChanged;
                    radios.Add(radio);
                }
                catch (COMException) { }
            }
            UpdateRadios();
            await tileState;
            await level;
        }

        private bool Current(int revision) { return !closed && IsVisible && revision == generation; }

        private static async Task<IReadOnlyList<Radio>> ReadRadios()
        {
            try { return await Complete(Radio.GetRadiosAsync()); }
            catch { return new Radio[0]; }
        }

        private void OnRadioChanged(Radio sender, object args)
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => { if (!closed && IsVisible) UpdateRadios(); }));
        }

        private void DetachRadios()
        {
            foreach (var radio in radios)
                try { radio.StateChanged -= OnRadioChanged; } catch (COMException) { }
            radios.Clear();
        }

        private void UpdateRadios()
        {
            string wifi = RadioStatus(radios.Where(radio => radio.Kind == RadioKind.WiFi));
            string bluetooth = RadioStatus(radios.Where(radio => radio.Kind == RadioKind.Bluetooth));
            wifiOn = wifi == "Açık";
            bluetoothOn = bluetooth == "Açık";
            wifiState.Text = wifiOn && !string.IsNullOrWhiteSpace(connectedWifi) ? SafeDeviceName(connectedWifi) : wifi;
            bluetoothState.Text = bluetooth;
            wifiTile.IsEnabled = !radioBusy && wifi.Length > 0;
            bluetoothTile.IsEnabled = !radioBusy && bluetooth.Length > 0;
            wifiDetailsButton.IsEnabled = bluetoothDetailsButton.IsEnabled = !radioBusy;
            SetTileActive(wifiTile, wifiOn);
            SetTileActive(bluetoothTile, bluetoothOn);
            UpdateDetailRadio();
        }

        private static string RadioStatus(IEnumerable<Radio> items)
        {
            var states = items.Select(ReadRadioState).ToArray();
            return states.Contains(RadioState.On) ? "Açık" : (states.Contains(RadioState.Off) ? "Kapalı" : "");
        }

        private static RadioState ReadRadioState(Radio radio)
        {
            try { return radio.State; }
            catch (COMException) { return RadioState.Unknown; }
        }

        private async Task<bool?> ToggleRadioAsync(RadioKind kind)
        {
            if (radioBusy) return null;
            var candidates = radios.Where(item => item.Kind == kind && (ReadRadioState(item) == RadioState.On || ReadRadioState(item) == RadioState.Off)).ToArray();
            if (candidates.Length == 0) return null;
            int revision = generation;
            var access = RadioAccessStatus.Unspecified;
            bool turnedOn = false;
            radioBusy = true;
            wifiTile.IsEnabled = bluetoothTile.IsEnabled = false;
            wifiDetailsButton.IsEnabled = bluetoothDetailsButton.IsEnabled = false;
            try
            {
                access = await Complete(Radio.RequestAccessAsync(), 30000);
                if (!Current(revision)) return null;
                bool anyOn = candidates.Any(item => ReadRadioState(item) == RadioState.On);
                RadioState target = anyOn ? RadioState.Off : RadioState.On;
                turnedOn = target == RadioState.On;
                if (access == RadioAccessStatus.Allowed)
                {
                    foreach (var radio in candidates)
                    {
                        if (!Current(revision)) return null;
                        var result = await Complete(radio.SetStateAsync(target));
                        if (result != RadioAccessStatus.Allowed) access = result;
                    }
                }
                else access = RadioAccessStatus.Unspecified;
            }
            catch (Exception) { access = RadioAccessStatus.Unspecified; }
            finally
            {
                radioBusy = false;
                DismissAfterDeactivation();
                if (!closed && IsVisible) UpdateRadios();
            }
            if (!Current(revision)) return null;
            if (access == RadioAccessStatus.Allowed)
            {
                return turnedOn;
            }
            return null;
        }

        private async Task ToggleOverviewRadioAsync(RadioKind kind)
        {
            if (radioBusy || deviceAction || !IsVisible) return;
            int revision = generation;
            var label = kind == RadioKind.WiFi ? wifiState : bluetoothState;
            label.Text = "Bekleyin…";
            bool? changed = await ToggleRadioAsync(kind);
            if (Current(revision) && !changed.HasValue) label.Text = "Değiştirilemedi";
            else if (Current(revision) && kind == RadioKind.WiFi) await RefreshQuickTilesAsync();
        }

        private async Task ToggleHotspotAsync()
        {
            if (hotspotBusy || closed || !IsVisible) return;
            int revision = generation;
            hotspotBusy = true;
            hotspotTile.IsEnabled = false;
            hotspotState.Text = "Bekleyin…";
            bool fallback = false;
            try
            {
                var manager = await Task.Run(() =>
                {
                    var profile = NetworkInformation.GetInternetConnectionProfile();
                    return profile == null ? null : NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                });
                if (!Current(revision)) return;
                if (manager == null)
                {
                    hotspotState.Text = "İnternet bağlantısı gerekli";
                    return;
                }
                var state = manager.TetheringOperationalState;
                if (state != TetheringOperationalState.On && state != TetheringOperationalState.Off)
                {
                    hotspotState.Text = "Windows meşgul";
                    return;
                }
                bool isOn = state == TetheringOperationalState.On;
                hotspotState.Text = isOn ? "Kapatılıyor…" : "Açılıyor…";
                var result = await Complete(isOn ? manager.StopTetheringAsync() : manager.StartTetheringAsync(), 10000);
                if (!Current(revision)) return;
                if (result.Status == TetheringOperationStatus.Success)
                {
                    bool nowOn = manager.TetheringOperationalState == TetheringOperationalState.On;
                    hotspotState.Text = nowOn ? "Açık" : "Kapalı";
                    SetTileActive(hotspotTile, nowOn);
                    return;
                }
                fallback = true;
            }
            catch (Exception) { fallback = true; }
            finally
            {
                hotspotBusy = false;
                hotspotTile.IsEnabled = true;
                DismissAfterDeactivation();
            }
            if (fallback && Current(revision))
                hotspotState.Text = "Değiştirilemedi";
        }

        private async Task ToggleLiveCaptionsAsync()
        {
            if (closed || !IsVisible || !captionsTile.IsEnabled) return;
            int revision = generation;
            captionsTile.IsEnabled = false;
            captionsState.Text = "Bekleyin…";
            try
            {
                bool? running = await Task.Run(() => ToggleLiveCaptions());
                if (!Current(revision)) return;
                if (running.HasValue) SetTileState(captionsTile, captionsState, running);
                else captionsState.Text = "Kullanılamıyor";
            }
            finally { captionsTile.IsEnabled = true; }
        }

        private static bool? ToggleLiveCaptions()
        {
            string exe = Path.Combine(Environment.SystemDirectory, "LiveCaptions.exe");
            try
            {
                var running = Process.GetProcessesByName("LiveCaptions");
                try
                {
                    using (var current = Process.GetCurrentProcess())
                    foreach (var process in running)
                    {
                        try
                        {
                            if (process.SessionId != current.SessionId || process.MainModule == null
                                || !string.Equals(process.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                            return !process.CloseMainWindow() || !process.WaitForExit(800);
                        }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                }
                finally { foreach (var process in running) process.Dispose(); }
                if (File.Exists(exe) && TaskbarWindows.Launch(exe)) return true;
            }
            catch (Exception) { }
            return null;
        }

        private static bool? ReadHotspotEnabled()
        {
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                if (profile == null) return null;
                var manager = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                if (manager == null) return null;
                return manager.TetheringOperationalState == TetheringOperationalState.On;
            }
            catch (Exception) { return null; }
        }

        private static bool? IsLiveCaptionsRunning()
        {
            try
            {
                var processes = Process.GetProcessesByName("LiveCaptions");
                bool any = processes.Length > 0;
                foreach (var process in processes) process.Dispose();
                return any;
            }
            catch (Exception) { return null; }
        }

        private static async Task<T> Complete<T>(Windows.Foundation.IAsyncOperation<T> operation, int deadline = 5000,
            CancellationToken cancellation = default(CancellationToken))
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (value, state) =>
            {
                try { completion.TrySetResult(value.GetResults()); }
                catch (Exception error) { completion.TrySetException(error); }
            };
            using (cancellation.Register(() =>
            {
                completion.TrySetCanceled();
                try { operation.Cancel(); } catch (COMException) { }
            }))
                return await OperationDeadline.Run(completion.Task, operation.Cancel, deadline, "Windows işlemi zamanında yanıt vermedi.");
        }

        private void QueueEdit(double value, bool audioLevel)
        {
            if (adjusting || closed || !IsVisible) return;
            int level = (int)Math.Round(value);
            if (audioLevel)
            {
                volumeEdit++;
                pendingVolume = level;
                pendingVolumeEndpoint = volumeEndpointId;
                volumeValue.Text = "%" + level;
                UpdateVolumeIcon(level / 100f, level == 0, true);
            }
            else
            {
                brightnessEdit++;
                pendingBrightness = level;
                brightnessValue.Text = "%" + level;
                if (draggingBrightness) return;
            }
            edits.Stop();
            edits.Start();
        }

        private async void FlushEdits()
        {
            if (writing || closed) return;
            writing = true;
            try
            {
                while (!closed && (pendingVolume.HasValue || pendingBrightness.HasValue && !draggingBrightness))
                {
                    int revision = generation;
                    int? sound = pendingVolume, light = draggingBrightness ? null : pendingBrightness;
                    int soundEdit = volumeEdit, lightEdit = brightnessEdit;
                    string soundEndpoint = pendingVolumeEndpoint;
                    pendingVolume = null;
                    if (light.HasValue) pendingBrightness = null;
                    if (sound.HasValue)
                    {
                        volumeWrites++;
                        try
                        {
                            var state = await audio.SetLevelAsync(sound.Value / 100f, soundEndpoint);
                            if (soundEdit == volumeEdit)
                            {
                                if (Current(revision)) ApplyVolume(state, revision);
                                else ReportVolume(state);
                            }
                        }
                        finally { volumeWrites--; }
                        if (volumeRefreshNeeded || !Current(revision)) RefreshVolumeAsync();
                    }
                    if (light.HasValue && lightEdit == brightnessEdit)
                    {
                        var result = await writeBrightness(light.Value);
                        if (Current(revision) && result.HasValue) confirmedBrightness = result;
                        if (lightEdit == brightnessEdit)
                            ApplyBrightness(result ?? confirmedBrightness, revision, !result.HasValue);
                    }
                }
            }
            catch (Exception) { }
            finally { writing = false; }
        }

        private async Task ToggleMuteAsync()
        {
            if (!volume.IsEnabled) return;
            // Cancel any queued slider edit so the debounce timer cannot immediately unmute.
            pendingVolume = null;
            int revision = generation, edit = ++volumeEdit;
            volumeWrites++;
            try
            {
                var state = await audio.ToggleMuteAsync(volumeEndpointId);
                if (edit == volumeEdit)
                {
                    if (Current(revision)) ApplyVolume(state, revision);
                    else ReportVolume(state);
                }
            }
            finally { volumeWrites--; }
            if (volumeRefreshNeeded || !Current(revision)) RefreshVolumeAsync();
        }

        private void AdjustBrightnessOnWheel(MouseWheelEventArgs e)
        {
            if (!brightness.IsEnabled || e.Delta == 0) return;
            int next = TaskbarBrightness.StepWheel((int)Math.Round(brightness.Value), e.Delta, ref brightnessWheelRemainder);
            if ((int)Math.Round(brightness.Value) != next) brightness.Value = next;
            e.Handled = true;
        }

        private static void AdjustOnWheel(Slider slider, MouseWheelEventArgs e, double step)
        {
            if (!slider.IsEnabled || e.Delta == 0) return;
            slider.Value = WheelValue(slider.Value, e.Delta, step);
            e.Handled = true;
        }

        internal static double WheelValue(double value, int delta, double step)
        {
            return Math.Max(0, Math.Min(100, value + step * delta / 120.0));
        }

        private void ApplyVolume(VolumeState state, int revision)
        {
            if (!Current(revision)) return;
            adjusting = true;
            volumeEndpointId = state.EndpointId;
            volume.IsEnabled = state.Available;
            volume.Value = Math.Round(state.Level * 100);
            volumeValue.Text = state.Available ? (state.Muted ? "Sessiz" : "%" + volume.Value) : "—";
            UpdateVolumeIcon(state.Level, state.Muted, state.Available);
            adjusting = false;
            ReportVolume(state);
        }

        private void ReportVolume(VolumeState state)
        {
            if (onVolumeChanged == null || closed) return;
            if (reportedVolume.HasValue && reportedVolume.Value.Available == state.Available
                && reportedVolume.Value.Muted == state.Muted && Math.Abs(reportedVolume.Value.Level - state.Level) < 0.0001f) return;
            reportedVolume = state;
            onVolumeChanged(state);
        }

        private void UpdateVolumeIcon(float level, bool muted, bool available)
        {
            volumeIcon.Text = !available || muted || level <= 0.005f ? "\uE74F"
                : (level < 0.34f ? "\uE993" : (level < 0.67f ? "\uE994" : "\uE767"));
            volumeIcon.Foreground = available && !muted ? ThemePalette.Accent : ThemePalette.Muted;
        }

        internal void SyncBrightness(int? value)
        {
            if (closed || !IsVisible || draggingBrightness || pendingBrightness.HasValue) return;
            ApplyBrightnessCore(value, generation, false, false);
        }

        private void ApplyBrightness(int? value, int revision, bool failedWrite = false)
        {
            ApplyBrightnessCore(value, revision, failedWrite, true);
        }

        private void ApplyBrightnessCore(int? value, int revision, bool failedWrite, bool notifyExternal)
        {
            if (!Current(revision)) return;
            confirmedBrightness = value;
            adjusting = true;
            brightness.IsEnabled = value.HasValue;
            brightness.Value = value.GetValueOrDefault();
            brightnessValue.Text = value.HasValue ? "%" + value.Value : "—";
            brightness.ToolTip = failedWrite ? "Parlaklık değiştirilemedi. Yeniden deneyin."
                : (value.HasValue ? null : "Bu ekranda Windows dahili parlaklık denetimi desteklenmiyor.");
            adjusting = false;
            if (notifyExternal && onBrightnessChanged != null && !closed) onBrightnessChanged(value);
        }

        private void AddSettingsMenu(FrameworkElement target, string uri, string label = "Ayrıntılı ayarlar")
        {
            var menu = new ContextMenu();
            PopupTheme.ApplyMenu(menu);
            menu.Opened += (_, __) => activeMenu = menu;
            menu.Closed += (_, __) =>
            {
                if (activeMenu == menu) activeMenu = null;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(DismissAfterDeactivation));
            };
            menu.Items.Add(SettingsMenuItem(label, uri));
            target.ContextMenu = menu;
        }

        private MenuItem SettingsMenuItem(string label, string uri)
        {
            var item = new MenuItem { Header = label, CommandParameter = uri };
            item.Click += (_, __) => { if (TaskbarWindows.Launch((string)item.CommandParameter)) Dismiss(); };
            return item;
        }

        private static void SetTileActive(Button tile, bool active)
        {
            if (tile == null) return;
            tile.Background = active ? ThemePalette.AccentDark : ThemePalette.Card;
            tile.BorderBrush = active ? ThemePalette.Accent : ThemePalette.Stroke;
            tile.Tag = active;
            var body = tile.Content as StackPanel;
            if (body != null && body.Children.Count > 0)
            {
                var header = body.Children[0] as DockPanel;
                if (header != null)
                    ((TextBlock)header.Children[header.Children.Count - 1]).Foreground = active ? ThemePalette.Accent : ThemePalette.Text;
            }
        }

        private static Button QuickButton(string label, Action action, bool navigation = false, bool accentTile = false)
        {
            var button = SettingsWindow.Button(label, action, navigation: navigation, accentTile: accentTile);
            button.SetResourceReference(FocusVisualStyleProperty, "RoundedFocusVisual");
            return button;
        }

        private Button FooterButton(string label, string glyph, string uri)
        {
            var button = QuickButton(label, () => { if (TaskbarWindows.Launch(uri)) Dismiss(); }, navigation: true);
            button.Content = NeutralGlyph(glyph, 14);
            button.Width = 28; button.Height = 27; button.Padding = new Thickness(0);
            button.ToolTip = label;
            PopupTheme.DelayTooltip(button);
            AutomationProperties.SetName(button, label);
            DockPanel.SetDock(button, Dock.Right);
            return button;
        }

        private Grid RadioTile(Button toggle, string label, Func<Task> showDetails, out Button detailsButton)
        {
            var tile = new Grid { Margin = toggle.Margin };
            toggle.Margin = new Thickness(0);
            toggle.Padding = new Thickness(9, 6, 32, 6);
            AutomationProperties.SetName(toggle, label);
            AutomationProperties.SetHelpText(toggle, label + " aç veya kapat");
            tile.Children.Add(toggle);
            string detailLabel = label + " ayrıntıları";
            detailsButton = QuickButton(detailLabel, async () => { if (!editingTiles) await showDetails(); }, navigation: true);
            var chevron = Glyph("\uE76C", 11);
            chevron.Foreground = ThemePalette.Muted;
            detailsButton.Content = chevron;
            detailsButton.Padding = new Thickness(0);
            detailsButton.Width = 26;
            detailsButton.Height = 32;
            detailsButton.HorizontalAlignment = HorizontalAlignment.Right;
            detailsButton.VerticalAlignment = VerticalAlignment.Center;
            detailsButton.Margin = new Thickness(0, 0, 3, 0);
            detailsButton.ToolTip = detailLabel;
            PopupTheme.DelayTooltip(detailsButton);
            AutomationProperties.SetName(detailsButton, detailLabel);
            tile.Children.Add(detailsButton);
            return tile;
        }

        private Button Tile(string label, string glyph, Func<Task> action, out TextBlock status, string settingsUri, bool opensDetails = false)
        {
            var body = new StackPanel();
            var header = new DockPanel();
            if (opensDetails)
            {
                var arrow = Glyph("\uE76C", 10);
                arrow.Foreground = ThemePalette.Muted;
                arrow.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(arrow, Dock.Right);
                header.Children.Add(arrow);
            }
            var icon = Glyph(glyph, 19);
            icon.Foreground = ThemePalette.Text;
            header.Children.Add(icon);
            body.Children.Add(header);
            body.Children.Add(new TextBlock { Text = label, Foreground = ThemePalette.Text, FontSize = 12,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis });
            status = new TextBlock { Foreground = ThemePalette.Muted, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis };
            body.Children.Add(status);
            var button = QuickButton(label, async () => { if (!editingTiles) await action(); }, accentTile: true);
            button.Content = body;
            button.Background = ThemePalette.Card;
            button.BorderBrush = ThemePalette.Stroke;
            button.Margin = new Thickness(3);
            button.Padding = new Thickness(9, 6, 7, 6);
            button.MinHeight = 62;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(button, label);
            AddSettingsMenu(button, settingsUri);
            return button;
        }

        private DockPanel SliderRow(string label, string glyph, out Slider slider, out TextBlock value, out TextBlock iconGlyph,
            Func<Task> buttonAction, string settingsUri, Func<Task> details = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            iconGlyph = Glyph(glyph, 15);
            AddSettingsMenu(row, settingsUri);
            if (buttonAction != null)
            {
                var button = QuickButton(label, async () => await buttonAction(), navigation: true);
                button.Content = iconGlyph; button.ToolTip = label;
                button.Padding = new Thickness(0); button.Width = 28; button.Height = 27;
                AutomationProperties.SetName(button, label);
                AddSettingsMenu(button, settingsUri);
                DockPanel.SetDock(button, Dock.Left);
                row.Children.Add(button);
            }
            else
            {
                var icon = new Border { Width = 28, Height = 27, Child = iconGlyph,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                iconGlyph.HorizontalAlignment = HorizontalAlignment.Center;
                iconGlyph.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
            }
            if (details != null)
            {
                var output = QuickButton("Ses çıkışları", async () => await details(), navigation: true);
                output.Content = NeutralGlyph("\uE9E9", 13);
                output.Width = 27; output.Height = 27; output.Padding = new Thickness(0);
                output.ToolTip = "Ses çıkışları";
                PopupTheme.DelayTooltip(output);
                AutomationProperties.SetName(output, "Ses çıkışları");
                AddSettingsMenu(output, "ms-settings:sound");
                DockPanel.SetDock(output, Dock.Right);
                row.Children.Add(output);
            }
            else
            {
                var space = new Border { Width = 27, IsHitTestVisible = false };
                DockPanel.SetDock(space, Dock.Right);
                row.Children.Add(space);
            }
            value = new TextBlock { Width = 42, Foreground = ThemePalette.Muted, TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            slider = new Slider { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 5,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0), IsMoveToPointEnabled = true };
            AutomationProperties.SetName(slider, label);
            row.Children.Add(slider);
            return row;
        }

        internal static TextBlock SettingsGlyph() { return NeutralGlyph("\uE713", 15); }

        private static TextBlock NeutralGlyph(string glyph, double size)
        {
            return new TextBlock { Text = glyph, FontSize = size, Foreground = ThemePalette.Text,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };
        }

        private static TextBlock Glyph(string glyph, double size)
        {
            return new TextBlock { Text = glyph, FontSize = size, Foreground = ThemePalette.Accent,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };
        }
    }
}
