using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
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
        private readonly Button wifiTile, bluetoothTile, airplaneTile, saverTile, nightLightTile;
        private readonly Button hotspotTile, nearShareTile, captionsTile;
        private readonly TextBlock wifiState, bluetoothState, airplaneState, saverState, nightLightState;
        private readonly TextBlock projectState, hotspotState, nearShareState, captionsState;
        private readonly TextBlock battery, volumeValue, brightnessValue;
        private readonly TextBlock volumeIcon;
        private readonly Border mediaCard;
        private readonly TextBlock mediaSource, mediaTitle, mediaArtist;
        private readonly Image mediaArtwork;
        private readonly Button previous, play, next;
        private readonly ScrollViewer tileScroll;
        private readonly Grid tiles;
        private readonly bool showOutputButton;
        private readonly StackPanel overview, details;
        private readonly MediaController media;
        private readonly Slider volume, brightness;
        private readonly DispatcherTimer edits;
        private readonly Func<TaskbarIslandWindow.SystemPowerStatus?> readPower;
        private readonly Func<Task<int?>> readBrightness;
        private readonly Func<int, Task<int?>> writeBrightness;
        private readonly Action onVolumeChanged;
        private WidgetSettings settings;
        private TaskbarPanelPlacement placement;
        private DateTime closedAtUtc;
        private bool adjusting, radioBusy, hotspotBusy, closed, writing;
        private int generation;
        private int? pendingBrightness, pendingVolume, confirmedBrightness;

        internal bool RecentlyClosed { get { return (DateTime.UtcNow - closedAtUtc).TotalMilliseconds < 220; } }

        internal TaskbarQuickSettingsWindow(Func<TaskbarIslandWindow.SystemPowerStatus?> readPower, Action openMixer = null,
            MediaController media = null, Func<Task<int?>> readBrightness = null, Func<int, Task<int?>> writeBrightness = null,
            Action onVolumeChanged = null)
        {
            this.readPower = readPower;
            this.media = media;
            this.readBrightness = readBrightness ?? TaskbarBrightness.ReadAsync;
            this.writeBrightness = writeBrightness ?? TaskbarBrightness.SetAsync;
            this.onVolumeChanged = onVolumeChanged;
            Title = "Morf Hızlı Ayarlar";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            PopupTheme.ApplyControls(Resources);
            PopupTheme.ApplyTooltips(Resources);
            var body = overview = new StackPanel();
            details = new StackPanel { Visibility = Visibility.Collapsed };
            var mediaBody = new StackPanel { Margin = new Thickness(10) };
            var mediaHeader = new DockPanel();
            mediaArtwork = new Image { Width = 46, Height = 46, Margin = new Thickness(10, 0, 0, 0), Stretch = Stretch.UniformToFill };
            DockPanel.SetDock(mediaArtwork, Dock.Right);
            mediaHeader.Children.Add(mediaArtwork);
            var mediaLabels = new StackPanel();
            mediaSource = MediaText(10, ThemePalette.Muted);
            mediaTitle = MediaText(13, ThemePalette.Text);
            mediaArtist = MediaText(11, ThemePalette.Muted);
            mediaLabels.Children.Add(mediaSource);
            mediaLabels.Children.Add(mediaTitle);
            mediaLabels.Children.Add(mediaArtist);
            mediaHeader.Children.Add(mediaLabels);
            mediaBody.Children.Add(mediaHeader);
            var playback = new UniformGrid { Columns = 3, Width = 130, Margin = new Thickness(0, 7, 0, 0) };
            previous = MediaButton("Önceki", "\uE892", "previous");
            play = MediaButton("Oynat veya duraklat", "\uE768", "play");
            next = MediaButton("Sonraki", "\uE893", "next");
            playback.Children.Add(previous); playback.Children.Add(play); playback.Children.Add(next);
            mediaBody.Children.Add(playback);
            mediaCard = new Border { Background = ThemePalette.Card, BorderBrush = ThemePalette.Stroke, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Margin = new Thickness(4, 0, 4, 8), Child = mediaBody, Visibility = Visibility.Collapsed };
            body.Children.Add(mediaCard);

            tiles = new Grid();
            showOutputButton = openMixer != null;
            wifiTile = Tile("Wi-Fi", "\uE701", () => OpenDetailsAsync("Wi-Fi bağlantıları", ReadWifiAsync, RadioKind.WiFi), out wifiState);
            bluetoothTile = Tile("Bluetooth", "\uE702", () => OpenDetailsAsync("Bluetooth cihazları", ReadBluetoothAsync, RadioKind.Bluetooth), out bluetoothState);
            airplaneTile = Tile("Uçak modu", "\uE709", () => OpenSettings("ms-settings:network-airplanemode"), out airplaneState);
            saverTile = Tile("Enerji tasarrufu", "\uE83E",
                () => OpenSettings(Environment.OSVersion.Version.Build >= 22000 ? "ms-settings:powersleep" : "ms-settings:batterysaver"), out saverState);
            nightLightTile = Tile("Gece ışığı", "\uE706", () => OpenSettings("ms-settings:nightlight"), out nightLightState);
            var castTile = DisplayTile("Yayınla", "Ekran paylaşımı", "\uEC15", "Kablosuz ekran");
            var projectTile = Tile("Yansıt", "\uE7F4", () => OpenDetailsAsync("Ekran modu", ReadProjectDisplaysAsync), out projectState);
            hotspotTile = Tile("Mobil etkin alan", "\uE88A", ToggleHotspotAsync, out hotspotState);
            nearShareTile = Tile("Yakın paylaşım", "\uE72D", () => OpenSettings("ms-settings:crossdevice"), out nearShareState);
            captionsTile = Tile("Canlı alt yazı", "\uE90A", ToggleLiveCaptionsAsync, out captionsState);
            TextBlock accessState;
            var accessTile = Tile("Erişilebilirlik", "\uE776", () => OpenDetailsAsync("Erişilebilirlik", ReadAccessibilityAsync), out accessState);
            accessState.Text = "Araçlar";

            tiles.Children.Add(wifiTile);
            tiles.Children.Add(bluetoothTile);
            tiles.Children.Add(airplaneTile);
            tiles.Children.Add(saverTile);
            tiles.Children.Add(nightLightTile);
            tiles.Children.Add(castTile);
            tiles.Children.Add(projectTile);
            tiles.Children.Add(hotspotTile);
            tiles.Children.Add(nearShareTile);
            tiles.Children.Add(accessTile);
            tiles.Children.Add(captionsTile);
            if (Environment.OSVersion.Version.Build >= 26100)
            {
                TextBlock profileState;
                tiles.Children.Add(Tile("Renk profili", "\uE790",
                    () => OpenDetailsAsync("Renk profili", ReadColorProfileAsync), out profileState));
                profileState.Text = "Ekran renkleri";
            }

            tileScroll = new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            AutomationProperties.SetAutomationId(tileScroll, "MorfQuickTiles");
            body.Children.Add(tileScroll);

            var sliders = new StackPanel { Margin = new Thickness(6, 12, 6, 8) };
            TextBlock brightnessIcon;
            var lightRow = SliderRow("Dahili ekran parlaklığı", "\uE706", out brightness, out brightnessValue, out brightnessIcon,
                () => { if (brightness.IsEnabled) brightness.Focus(); return Task.CompletedTask; });
            var volumeRow = SliderRow("Sistem sesi", "\uE767", out volume, out volumeValue, out volumeIcon, ToggleMuteAsync, openMixer);
            lightRow.PreviewMouseWheel += (_, e) => AdjustOnWheel(brightness, e, 5);
            volumeRow.PreviewMouseWheel += (_, e) => AdjustOnWheel(volume, e, 2);
            sliders.Children.Add(lightRow);
            sliders.Children.Add(volumeRow);
            body.Children.Add(sliders);
            body.Children.Add(new Border { Height = 1, Background = ThemePalette.Stroke, Margin = new Thickness(6, 0, 6, 8) });
            var footer = new DockPanel { Margin = new Thickness(6, 0, 6, 0) };
            var settingsButton = SettingsWindow.Button("Windows Ayarları", async () => await OpenSettings("ms-settings:"));
            settingsButton.Content = SettingsGlyph();
            settingsButton.Width = 32; settingsButton.Height = 28;
            settingsButton.Padding = new Thickness(0); settingsButton.ToolTip = "Windows Ayarları";
            AutomationProperties.SetName(settingsButton, "Windows Ayarları");
            DockPanel.SetDock(settingsButton, Dock.Right);
            footer.Children.Add(settingsButton);
            var focus = SettingsWindow.Button("Odak", async () => await OpenSettings("ms-settings:quiethours"), navigation: true);
            focus.Content = Glyph("\uE708", 14);
            focus.Width = 29; focus.Height = 28; focus.Padding = new Thickness(0);
            focus.ToolTip = "Odak ve Rahatsız Etmeyin";
            AutomationProperties.SetName(focus, "Odak");
            DockPanel.SetDock(focus, Dock.Right);
            footer.Children.Add(focus);
            battery = new TextBlock { Foreground = ThemePalette.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            footer.Children.Add(battery);
            body.Children.Add(footer);

            var content = new Grid { Margin = new Thickness(12) };
            content.Children.Add(overview);
            content.Children.Add(details);
            surface = new Border { CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), BorderThickness = new Thickness(1), ClipToBounds = true,
                Child = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            Content = surface;
            backdrop = GlassBackdrop.Attach(this, surface, () => !closed && IsVisible && ThemePalette.IsLiquidGlass);
            edits = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(145) };
            edits.Tick += (_, __) => { edits.Stop(); FlushEdits(); };
            volume.ValueChanged += (_, e) => QueueEdit(e.NewValue, true);
            brightness.ValueChanged += (_, e) => QueueEdit(e.NewValue, false);
            ThemePalette.SurfaceChanged += OnSurfaceChanged;
            SizeChanged += (_, __) => { if (IsVisible) PositionPanel(); };
            Deactivated += (_, __) => { if (!radioBusy && !hotspotBusy && !deviceAction) Dismiss(); };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                if (details.Visibility == Visibility.Visible) CloseDetails();
                else Dismiss();
                e.Handled = true;
            };
            Closed += (_, __) =>
            {
                closed = true;
                generation++;
                edits.Stop();
                DetachRadios();
                if (this.media != null) this.media.Changed -= UpdateMedia;
                ThemePalette.SurfaceChanged -= OnSurfaceChanged;
                backdrop.Dispose();
            };
        }

        internal void ApplySurface(WidgetSettings value)
        {
            settings = value;
            if (closed || settings == null) return;
            material.Update(settings, SystemParameters.HighContrast);
            surface.Background = material.Background;
            surface.BorderBrush = material.Edge;
            backdrop.Refresh();
        }

        private void OnSurfaceChanged() { ApplySurface(settings); }

        internal Task ToggleAt(TaskbarPanelPlacement anchor)
        {
            if (IsVisible) { Dismiss(); return Task.CompletedTask; }
            placement = anchor;
            placement.Fit(this, Math.Max(456, Math.Min(552, placement.WorkWidth * 0.42)), 650);
            ArrangeTiles(Math.Max(1, Math.Min(4, (int)((Width - 24) / 108))));
            CloseDetails();
            tileScroll.ScrollToTop();
            UpdateMedia();
            wifiState.Text = bluetoothState.Text = "Okunuyor…";
            SetTileActive(wifiTile, false);
            SetTileActive(bluetoothTile, false);
            brightness.IsEnabled = volume.IsEnabled = false;
            confirmedBrightness = null;
            brightnessValue.Text = volumeValue.Text = "—";
            UpdatePower();
            UpdateQuickTileStates();
            PositionPanel();
            Show();
            if (media != null)
            {
                media.Changed -= UpdateMedia;
                media.Changed += UpdateMedia;
            }
            PositionPanel();
            Activate();
            backdrop.Refresh(true);
            return LoadControls(++generation);
        }

        internal void Dismiss()
        {
            if (!IsVisible) return;
            edits.Stop();
            FlushEdits();
            generation++;
            CloseDetails();
            if (media != null) media.Changed -= UpdateMedia;
            DetachRadios();
            closedAtUtc = DateTime.UtcNow;
            Hide();
            backdrop.Refresh();
        }

        internal void UpdatePower()
        {
            var power = readPower();
            bool hasBattery = power.HasValue && (power.Value.BatteryFlag & 128) == 0 && power.Value.BatteryLifePercent <= 100;
            bool saverOn = power.HasValue && power.Value.SystemStatusFlag == 1;
            saverState.Text = power.HasValue ? (saverOn ? "Açık" : "Kapalı") : "Ayarlar";
            SetTileActive(saverTile, saverOn);
            battery.Text = hasBattery ? "%" + power.Value.BatteryLifePercent + (power.Value.ACLineStatus == 1 ? "  Prizde" : "  Pilde")
                : (power.HasValue && power.Value.ACLineStatus == 1 ? "Prizde" : "");
        }

        internal async void RefreshVolumeAsync()
        {
            if (closed || !IsVisible || pendingVolume.HasValue) return;
            int revision = generation;
            var state = await audio.ReadAsync();
            if (!pendingVolume.HasValue) ApplyVolume(state, revision);
        }

        private void UpdateQuickTileStates()
        {
            bool? airplane = ReadAirplaneMode();
            airplaneState.Text = airplane.HasValue ? (airplane.Value ? "Açık" : "Kapalı") : "Ayarlar";
            SetTileActive(airplaneTile, airplane == true);

            bool? nightLight = ReadNightLightEnabled();
            nightLightState.Text = nightLight.HasValue ? (nightLight.Value ? "Açık" : "Kapalı") : "Ayarlar";
            SetTileActive(nightLightTile, nightLight == true);

            projectState.Text = ActiveDisplayTopologyLabel();

            bool? hotspot = ReadHotspotEnabled();
            hotspotState.Text = hotspot.HasValue ? (hotspot.Value ? "Açık" : "Kapalı") : "Ayarlar";
            SetTileActive(hotspotTile, hotspot == true);

            int? nearShare = ReadNearSharePolicy();
            nearShareState.Text = nearShare == 1 ? "Cihazlarım" : (nearShare == 2 ? "Herkes" : (nearShare == 0 ? "Kapalı" : "Ayarlar"));
            SetTileActive(nearShareTile, nearShare.HasValue && nearShare.Value > 0);

            bool captionsOn = IsLiveCaptionsRunning();
            captionsState.Text = captionsOn ? "Açık" : "Kapalı";
            SetTileActive(captionsTile, captionsOn);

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
            double availableForTiles = MaxHeight - (mediaCard.Visibility == Visibility.Visible ? 240 : 143);
            tileScroll.MaxHeight = Math.Max(80, availableForTiles);
            surface.Measure(new Size(Width, MaxHeight));
            placement.Position(this, Math.Min(MaxHeight, IsVisible && ActualHeight > 0 ? ActualHeight : surface.DesiredSize.Height));
        }

        private async Task LoadControls(int revision)
        {
            Task<VolumeState> level = audio.ReadAsync();
            Task<int?> light = readBrightness();
            Task<IReadOnlyList<Radio>> available = ReadRadios();
            ApplyVolume(await level, revision);
            ApplyBrightness(await light, revision);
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
            wifiState.Text = RadioStatus(radios.Where(radio => radio.Kind == RadioKind.WiFi));
            bluetoothState.Text = RadioStatus(radios.Where(radio => radio.Kind == RadioKind.Bluetooth));
            SetTileActive(wifiTile, wifiState.Text == "Açık");
            SetTileActive(bluetoothTile, bluetoothState.Text == "Açık");
            UpdateDetailRadio();
        }

        private static string RadioStatus(IEnumerable<Radio> items)
        {
            var states = items.Select(ReadRadioState).ToArray();
            return states.Contains(RadioState.On) ? "Açık" : (states.Contains(RadioState.Off) ? "Kapalı" : "Windows ayarları");
        }

        private static RadioState ReadRadioState(Radio radio)
        {
            try { return radio.State; }
            catch (COMException) { return RadioState.Unknown; }
        }

        private async Task<bool> ToggleRadioAsync(RadioKind kind)
        {
            if (radioBusy) return false;
            var candidates = radios.Where(item => item.Kind == kind && (ReadRadioState(item) == RadioState.On || ReadRadioState(item) == RadioState.Off)).ToArray();
            if (candidates.Length == 0)
            {
                await OpenSettings(kind == RadioKind.WiFi ? "ms-settings:network-wifi" : "ms-settings:bluetooth");
                return false;
            }
            int revision = generation;
            var access = RadioAccessStatus.Unspecified;
            bool turnedOn = false;
            radioBusy = true;
            try
            {
                access = await Complete(Radio.RequestAccessAsync(), 30000);
                if (!Current(revision)) return false;
                bool anyOn = candidates.Any(item => ReadRadioState(item) == RadioState.On);
                RadioState target = anyOn ? RadioState.Off : RadioState.On;
                turnedOn = target == RadioState.On;
                if (access == RadioAccessStatus.Allowed)
                {
                    foreach (var radio in candidates)
                    {
                        var result = await Complete(radio.SetStateAsync(target));
                        if (result != RadioAccessStatus.Allowed) access = result;
                    }
                }
                else access = RadioAccessStatus.Unspecified;
            }
            catch (Exception) { access = RadioAccessStatus.Unspecified; }
            finally { radioBusy = false; }
            if (!Current(revision)) return false;
            if (access == RadioAccessStatus.Allowed)
            {
                UpdateRadios();
                return turnedOn;
            }
            await OpenSettings(kind == RadioKind.WiFi ? "ms-settings:network-wifi" : "ms-settings:bluetooth");
            return false;
        }

        private async Task ToggleHotspotAsync()
        {
            if (hotspotBusy || closed) return;
            int revision = generation;
            hotspotBusy = true;
            bool fallback = false;
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                if (profile == null)
                {
                    fallback = true;
                    return;
                }
                var manager = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                if (manager == null)
                {
                    fallback = true;
                    return;
                }
                bool isOn = manager.TetheringOperationalState == TetheringOperationalState.On
                    || manager.TetheringOperationalState == TetheringOperationalState.InTransition;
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
            finally { hotspotBusy = false; }
            if (fallback && Current(revision))
                await OpenSettings("ms-settings:network-mobilehotspot");
        }

        private Task ToggleLiveCaptionsAsync()
        {
            if (closed) return Task.CompletedTask;
            try
            {
                var running = Process.GetProcessesByName("LiveCaptions");
                if (running.Length > 0)
                {
                    bool closedAny = false;
                    foreach (var process in running)
                    {
                        using (process)
                        {
                            try { if (process.CloseMainWindow()) closedAny = true; }
                            catch (InvalidOperationException) { }
                            catch (System.ComponentModel.Win32Exception) { }
                        }
                    }
                    captionsState.Text = closedAny ? "Kapalı" : "Açık";
                    SetTileActive(captionsTile, !closedAny);
                    return Task.CompletedTask;
                }
                string exe = Path.Combine(Environment.SystemDirectory, "LiveCaptions.exe");
                if (File.Exists(exe) && TaskbarWindows.Launch(exe))
                {
                    captionsState.Text = "Açık";
                    SetTileActive(captionsTile, true);
                    return Task.CompletedTask;
                }
            }
            catch (Exception) { }
            return OpenSettings("ms-settings:easeofaccess-closedcaptioning");
        }

        private static bool? ReadAirplaneMode()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState"))
                {
                    object value = key == null ? null : key.GetValue("");
                    return value is int ? (bool?)((int)value == 1) : null;
                }
            }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        private static bool? ReadNightLightEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate"))
                {
                    var data = key == null ? null : key.GetValue("Data") as byte[];
                    if (data == null || data.Length < 25) return null;
                    // Windows CloudStore Night Light state encodes 0x15 when active (2 bytes longer) vs 0x13 when inactive.
                    return data[18] == 0x15 ? (bool?)true : (data[18] == 0x13 ? (bool?)false : null);
                }
            }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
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

        private static int? ReadNearSharePolicy()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CDP"))
                {
                    object value = key == null ? null : key.GetValue("NearShareChannelUserAuthzPolicy");
                    return value is int ? (int?)((int)value) : null;
                }
            }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        private static bool IsLiveCaptionsRunning()
        {
            try
            {
                var processes = Process.GetProcessesByName("LiveCaptions");
                bool any = processes.Length > 0;
                foreach (var process in processes) process.Dispose();
                return any;
            }
            catch (Exception) { return false; }
        }

        private static Task<T> Complete<T>(Windows.Foundation.IAsyncOperation<T> operation, int deadline = 5000)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (value, state) =>
            {
                try { completion.TrySetResult(value.GetResults()); }
                catch (Exception error) { completion.TrySetException(error); }
            };
            return OperationDeadline.Run(completion.Task, operation.Cancel, deadline);
        }

        private void QueueEdit(double value, bool audioLevel)
        {
            if (adjusting || closed || !IsVisible) return;
            int level = (int)Math.Round(value);
            if (audioLevel) { pendingVolume = level; volumeValue.Text = "%" + level; }
            else { pendingBrightness = level; brightnessValue.Text = "%" + level; }
            edits.Stop();
            edits.Start();
        }

        private async void FlushEdits()
        {
            if (writing || closed) return;
            writing = true;
            try
            {
                while (!closed && (pendingVolume.HasValue || pendingBrightness.HasValue))
                {
                    int revision = generation;
                    int? sound = pendingVolume, light = pendingBrightness;
                    pendingVolume = pendingBrightness = null;
                    if (sound.HasValue)
                    {
                        var state = await audio.SetLevelAsync(sound.Value / 100f);
                        if (!pendingVolume.HasValue) ApplyVolume(state, revision);
                        if (onVolumeChanged != null) onVolumeChanged();
                    }
                    if (light.HasValue)
                    {
                        var result = await writeBrightness(light.Value);
                        if (Current(revision) && result.HasValue) confirmedBrightness = result;
                        if (!pendingBrightness.HasValue)
                            ApplyBrightness(result ?? confirmedBrightness, revision, !result.HasValue);
                    }
                }
            }
            finally { writing = false; }
        }

        private async Task ToggleMuteAsync()
        {
            if (!volume.IsEnabled) return;
            // Cancel any queued slider edit so the debounce timer cannot immediately unmute.
            pendingVolume = null;
            int revision = generation;
            var state = await audio.ToggleMuteAsync();
            ApplyVolume(state, revision);
            if (onVolumeChanged != null) onVolumeChanged();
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
            volume.IsEnabled = state.Available;
            volume.Value = Math.Round(state.Level * 100);
            volumeValue.Text = state.Available ? (state.Muted ? "Sessiz" : "%" + volume.Value) : "—";
            volumeIcon.Text = !state.Available || state.Muted || state.Level <= 0.005f ? "\uE74F"
                : (state.Level < 0.34f ? "\uE993" : (state.Level < 0.67f ? "\uE994" : "\uE767"));
            volumeIcon.Foreground = state.Available && !state.Muted ? ThemePalette.Accent : ThemePalette.Muted;
            adjusting = false;
        }

        private void ApplyBrightness(int? value, int revision, bool failedWrite = false)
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
        }

        private Task OpenSettings(string uri)
        {
            if (TaskbarWindows.Launch(uri)) Dismiss();
            return Task.CompletedTask;
        }

        private Button MediaButton(string label, string glyph, string command)
        {
            var button = SettingsWindow.Button(label, async () => { if (media != null) await media.CommandAsync(command); }, navigation: true);
            button.Content = Glyph(glyph, 13);
            button.Padding = new Thickness(7, 4, 7, 4);
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
            return button;
        }

        private void UpdateMedia()
        {
            if (closed) return;
            bool wasVisible = mediaCard.Visibility == Visibility.Visible;
            bool hasMedia = media != null && media.Active != null && !string.IsNullOrWhiteSpace(media.Title);
            mediaCard.Visibility = hasMedia ? Visibility.Visible : Visibility.Collapsed;
            if (hasMedia)
            {
                mediaSource.Text = MediaSourceNames.Friendly(media.Active.SourceAppUserModelId);
                mediaTitle.Text = media.Title;
                mediaArtist.Text = media.Artist;
                mediaArtwork.Source = media.Thumbnail;
                mediaArtwork.Visibility = media.Thumbnail == null ? Visibility.Collapsed : Visibility.Visible;
                var controls = media.Playback == null ? null : media.Playback.Controls;
                previous.IsEnabled = !media.Busy && controls != null && controls.IsPreviousEnabled;
                next.IsEnabled = !media.Busy && controls != null && controls.IsNextEnabled;
                play.IsEnabled = !media.Busy && controls != null && (controls.IsPlayPauseToggleEnabled
                    || (media.IsPlaying ? controls.IsPauseEnabled : controls.IsPlayEnabled));
                ((TextBlock)play.Content).Text = media.IsPlaying ? "\uE769" : "\uE768";
            }
            if (IsVisible && wasVisible != hasMedia) PositionPanel();
        }

        private static TextBlock MediaText(double size, Brush color)
        {
            return new TextBlock { FontSize = size, Foreground = color, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        private static void SetTileActive(Button tile, bool active)
        {
            if (tile == null) return;
            tile.Background = active ? ThemePalette.AccentDark : ThemePalette.Card;
            tile.BorderBrush = active ? ThemePalette.Accent : ThemePalette.Stroke;
        }

        private static Button Tile(string label, string glyph, Func<Task> action, out TextBlock status)
        {
            var body = new StackPanel();
            body.Children.Add(Glyph(glyph, 19));
            body.Children.Add(new TextBlock { Text = label, Foreground = ThemePalette.Text, FontSize = 12,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis });
            status = new TextBlock { Foreground = ThemePalette.Muted, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis };
            body.Children.Add(status);
            var button = SettingsWindow.Button(label, async () => await action());
            button.Content = body;
            button.Background = ThemePalette.Card;
            button.BorderBrush = ThemePalette.Stroke;
            button.Margin = new Thickness(3);
            button.Padding = new Thickness(9, 6, 7, 6);
            button.MinHeight = 62;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(button, label);
            return button;
        }

        private DockPanel SliderRow(string label, string glyph, out Slider slider, out TextBlock value, out TextBlock iconGlyph,
            Func<Task> buttonAction, Action details = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            iconGlyph = Glyph(glyph, 15);
            var button = SettingsWindow.Button(label, async () => await buttonAction(), navigation: true);
            button.Content = iconGlyph; button.ToolTip = label;
            button.Padding = new Thickness(0); button.Width = 28; button.Height = 27;
            AutomationProperties.SetName(button, label);
            DockPanel.SetDock(button, Dock.Left);
            row.Children.Add(button);
            if (details != null)
            {
                var output = SettingsWindow.Button("Ses çıkışları", () => { Dismiss(); details(); }, navigation: true);
                output.Content = Glyph("\uE9E9", 13);
                output.Width = 27; output.Height = 27; output.Padding = new Thickness(0);
                output.ToolTip = "Morf Ses Karıştırıcısı ve çıkışlar";
                AutomationProperties.SetName(output, "Ses çıkışları");
                DockPanel.SetDock(output, Dock.Right);
                row.Children.Add(output);
            }
            else if (showOutputButton)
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

        internal static TextBlock SettingsGlyph() { return Glyph("\uE713", 15); }

        private static TextBlock Glyph(string glyph, double size)
        {
            return new TextBlock { Text = glyph, FontSize = size, Foreground = ThemePalette.Accent,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };
        }
    }
}
