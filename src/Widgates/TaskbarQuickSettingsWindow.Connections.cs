using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Widgates
{
    internal sealed partial class TaskbarQuickSettingsWindow
    {
        private StackPanel deviceRows;
        private TextBlock detailStatus;
        private Control detailEntry;
        private CheckBox detailRadioToggle;
        private TextBlock detailRadioLabel;
        private RadioKind? detailRadio;
        private int detailRevision;
        private bool deviceAction;
        private const string IsDeviceConnected = "System.Devices.Aep.IsConnected";
        private const uint QdcDatabaseCurrent = 0x00000004;

        private Task OpenDetailsAsync(string title, Func<int, Task> read, RadioKind? radio = null)
        {
            detailEntry = System.Windows.Input.Keyboard.FocusedElement as Control;
            details.Children.Clear();
            var back = SettingsWindow.Button("‹", CloseDetails, navigation: true);
            back.MinWidth = 28;
            AutomationProperties.SetName(back, "Hızlı Ayarlar'a dön");
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(back, Dock.Left);
            header.Children.Add(back);
            if (radio.HasValue)
            {
                detailRadio = radio;
                var toggle = detailRadioToggle = new CheckBox { Width = 40, Height = 24, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 2, 0) };
                detailRadioLabel = new TextBlock { Foreground = ThemePalette.Muted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                UpdateDetailRadio();
                toggle.Click += async (_, __) =>
                {
                    if (deviceAction || radioBusy)
                    {
                        UpdateDetailRadio();
                        return;
                    }
                    int request = detailRevision;
                    toggle.IsEnabled = false;
                    bool turnedOn = false;
                    try { turnedOn = await ToggleRadioAsync(radio.Value); }
                    finally { toggle.IsEnabled = true; }
                    UpdateDetailRadio();
                    if (!CurrentDetails(request)) return;
                    if (turnedOn && radio.Value == RadioKind.WiFi)
                    {
                        detailStatus.Text = "Wi-Fi açılıyor…";
                        await Task.Delay(900);
                    }
                    if (CurrentDetails(request)) await RefreshDetailsAsync(read);
                };
                AutomationProperties.SetName(toggle, (radio == RadioKind.WiFi ? "Wi-Fi" : "Bluetooth") + " aç veya kapat");
                var switchRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
                switchRow.Children.Add(detailRadioLabel);
                switchRow.Children.Add(toggle);
                DockPanel.SetDock(switchRow, Dock.Right);
                header.Children.Add(switchRow);
            }
            header.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = ThemePalette.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0),
                TextTrimming = TextTrimming.CharacterEllipsis });
            details.Children.Add(header);
            detailStatus = new TextBlock { Foreground = ThemePalette.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 7) };
            AutomationProperties.SetLiveSetting(detailStatus, AutomationLiveSetting.Polite);
            details.Children.Add(detailStatus);
            deviceRows = new StackPanel();
            details.Children.Add(deviceRows);
            if (radio.HasValue)
            {
                var refreshDevices = SettingsWindow.Button("Yenile", async () => await RefreshDetailsAsync(read), navigation: true);
                refreshDevices.HorizontalAlignment = HorizontalAlignment.Right;
                details.Children.Add(refreshDevices);
            }
            overview.Visibility = Visibility.Collapsed;
            details.Visibility = Visibility.Visible;
            back.Focus();
            return RefreshDetailsAsync(read);
        }

        private void CloseDetails()
        {
            detailRevision++;
            detailRadioToggle = null;
            detailRadioLabel = null;
            detailRadio = null;
            details.Visibility = Visibility.Collapsed;
            details.Children.Clear();
            overview.Visibility = Visibility.Visible;
            if (IsVisible)
            {
                UpdateQuickTileStates();
                PositionPanel();
                if (detailEntry != null && detailEntry.IsVisible) detailEntry.Focus();
            }
            detailEntry = null;
        }

        private void UpdateDetailRadio()
        {
            if (detailRadioToggle == null) return;
            string state = detailRadio == RadioKind.WiFi ? wifiState.Text : bluetoothState.Text;
            detailRadioToggle.IsChecked = state == "Açık";
            detailRadioLabel.Text = state == "Açık" || state == "Kapalı" ? state : "Aç / kapat";
        }

        private bool CurrentDetails(int revision)
        {
            return !closed && IsVisible && details.Visibility == Visibility.Visible && detailRevision == revision;
        }

        private async Task RefreshDetailsAsync(Func<int, Task> read)
        {
            if (deviceAction) return;
            int revision = ++detailRevision;
            deviceRows.Children.Clear();
            detailStatus.Text = "Aranıyor…";
            try { await read(revision); }
            catch (Win32Exception error)
            {
                if (!CurrentDetails(revision)) return;
                detailStatus.Text = error.NativeErrorCode == 5 ? "Windows erişimi kapalı. Wi-Fi listesi için konum izni gerekiyor."
                    : "Windows bağlantı bilgilerini okuyamadı. Yeniden deneyin.";
                AddWifiFallback();
            }
            catch (Exception error)
            {
                if (!IsDeviceError(error)) throw;
                if (!CurrentDetails(revision)) return;
                detailStatus.Text = "Cihaz bilgileri alınamadı. Erişimi kontrol edip yeniden deneyin.";
                if (read == ReadBluetoothAsync) AddBluetoothFallback();
            }
        }

        private async Task ReadWifiAsync(int revision)
        {
            if (RadioIsOff(RadioKind.WiFi))
            {
                detailStatus.Text = "Wi-Fi kapalı.";
                AddWifiFallback();
                return;
            }
            var networks = await Task.Run(() => TaskbarWifi.ReadAsync(true));
            if (!CurrentDetails(revision)) return;
            detailStatus.Text = networks.Count == 0 ? "Yakında Wi-Fi ağı bulunamadı." : "";
            foreach (var network in networks)
            {
                string state = network.IsConnected ? "Bağlı · Kesmek için tıkla"
                    : (network.Saved ? "Kayıtlı" : (network.NeedsPassword ? "Güvenli ağ" : "Açık ağ"));
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 3) };
                var button = DeviceButton(SafeDeviceName(network.Name), state + " · %" + network.Data.Signal, () =>
                    network.IsConnected || !network.NeedsPassword
                        ? ChangeWifiAsync(network, null, revision)
                        : AskWifiPasswordAsync(row, network, revision));
                if (network.IsConnected)
                {
                    button.Background = ThemePalette.AccentDark;
                    button.BorderBrush = ThemePalette.Accent;
                }
                button.IsEnabled = network.IsConnected || network.CanConnect;
                if (!button.IsEnabled) button.ToolTip = "Bu ağın güvenlik türü Windows Wi-Fi Ayarları gerektiriyor.";
                row.Children.Add(button);
                deviceRows.Children.Add(row);
            }
            AddWifiFallback();
        }

        private void AddWifiFallback()
        {
            AddSettingsLinkButton("Windows Wi-Fi Ayarları", "ms-settings:network-wifi");
        }

        private Task AskWifiPasswordAsync(StackPanel row, TaskbarWifi.Network network, int revision)
        {
            if (deviceAction || !CurrentDetails(revision)) return Task.CompletedTask;
            if (row.Children.Count > 1) { row.Children.RemoveAt(1); return Task.CompletedTask; }
            var password = new PasswordBox { Margin = new Thickness(4, 5, 4, 5), MaxLength = 63, MinHeight = 25 };
            AutomationProperties.SetName(password, "Wi-Fi parolası");
            Func<Task> connect = async () =>
            {
                if (deviceAction) return;
                string value = password.Password;
                if (value.Length < 8) { detailStatus.Text = "Parola en az 8 karakter olmalı."; return; }
                password.Clear();
                await ChangeWifiAsync(network, value, revision);
            };
            password.KeyDown += async (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                e.Handled = true;
                await connect();
            };
            var entry = new DockPanel();
            var confirm = SettingsWindow.Button("Bağlan", async () => await connect());
            DockPanel.SetDock(confirm, Dock.Right);
            entry.Children.Add(confirm);
            entry.Children.Add(password);
            row.Children.Add(entry);
            password.Focus();
            return Task.CompletedTask;
        }

        private async Task ChangeWifiAsync(TaskbarWifi.Network network, string password, int revision)
        {
            string success = network.IsConnected ? "Bağlantı kesildi." : "Bağlandı.";
            await RunDeviceActionAsync(revision, success, "Ağa bağlanılamadı. Parolayı ve sinyali kontrol edin.", async () =>
            {
                if (!network.IsConnected) return await Task.Run(() => TaskbarWifi.ConnectAsync(network, password));
                await Task.Run(() => TaskbarWifi.Disconnect(network));
                return true;
            }, ReadWifiAsync);
        }

        private async Task ReadBluetoothAsync(int revision)
        {
            if (RadioIsOff(RadioKind.Bluetooth))
            {
                detailStatus.Text = "Bluetooth kapalı.";
                AddBluetoothFallback();
                return;
            }
            var properties = new[] { IsDeviceConnected, "System.Devices.ContainerId" };
            var pairedFilters = new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) };
            var pairedGroups = await Task.WhenAll(pairedFilters.Select(filter => Complete(DeviceInformation.FindAllAsync(filter,
                properties, DeviceInformationKind.AssociationEndpoint), 8000)));
            if (!CurrentDetails(revision)) return;

            var pairedDevices = GroupBluetoothDevices(pairedGroups.SelectMany(group => group));
            RenderBluetoothList(pairedDevices, new DeviceInformation[0], revision, true);

            var unpairedFilters = new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(false), BluetoothLEDevice.GetDeviceSelectorFromPairingState(false) };
            DeviceInformation[] nearbyDevices = new DeviceInformation[0];
            try
            {
                var nearbyGroups = await Task.WhenAll(unpairedFilters.Select(filter => Complete(DeviceInformation.FindAllAsync(filter,
                    properties, DeviceInformationKind.AssociationEndpoint), 10000)));
                if (!CurrentDetails(revision)) return;
                var pairedKeys = new HashSet<string>(pairedDevices.Select(BluetoothGroupKey), StringComparer.OrdinalIgnoreCase);
                nearbyDevices = GroupBluetoothDevices(nearbyGroups.SelectMany(group => group))
                    .Where(device => !pairedKeys.Contains(BluetoothGroupKey(device))).ToArray();
            }
            catch (TimeoutException) { }
            if (!CurrentDetails(revision)) return;
            RenderBluetoothList(pairedDevices, nearbyDevices, revision, false);
        }

        private void RenderBluetoothList(DeviceInformation[] paired, DeviceInformation[] nearby, int revision, bool scanningNearby)
        {
            deviceRows.Children.Clear();
            if (paired.Length == 0 && nearby.Length == 0)
                detailStatus.Text = scanningNearby ? "Yakındaki cihazlar taranıyor…" : "Eşleştirilmiş veya yakında eşleştirme modunda cihaz bulunamadı.";
            else
                detailStatus.Text = scanningNearby ? "Yakındaki yeni cihazlar taranıyor…" : "";

            foreach (var device in paired)
            {
                bool connected = IsConnectedDevice(device);
                string state = connected ? "Bağlı · Ayarlar için tıkla" : "Eşleştirildi · Bağlanmak için ayarları aç";
                var button = DeviceButton(SafeDeviceName(device.Name), state, () => OpenSettings("ms-settings:bluetooth"));
                if (connected)
                {
                    button.Background = ThemePalette.AccentDark;
                    button.BorderBrush = ThemePalette.Accent;
                }
                deviceRows.Children.Add(button);
            }

            foreach (var device in nearby)
            {
                var captured = device;
                var button = DeviceButton(SafeDeviceName(device.Name), "Yakında · Eşleştir",
                    () => RunDeviceActionAsync(revision, "Cihaz eşleştirildi.", "Cihaz eşleştirilemedi. Cihazı eşleştirme moduna alın.", async () =>
                    {
                        var result = await Complete(captured.Pairing.PairAsync(), 60000);
                        return result.Status == DevicePairingResultStatus.Paired || result.Status == DevicePairingResultStatus.AlreadyPaired;
                    }, ReadBluetoothAsync));
                button.IsEnabled = device.Pairing.CanPair;
                deviceRows.Children.Add(button);
            }

            AddBluetoothFallback();
        }

        private static DeviceInformation[] GroupBluetoothDevices(IEnumerable<DeviceInformation> devices)
        {
            return devices.Where(device => !string.IsNullOrWhiteSpace(device.Name))
                .GroupBy(BluetoothGroupKey, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderByDescending(IsConnectedDevice).ThenByDescending(device => device.Pairing.IsPaired).First())
                .OrderByDescending(IsConnectedDevice).ThenByDescending(device => device.Pairing.IsPaired)
                .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        private static string BluetoothGroupKey(DeviceInformation device)
        {
            object container;
            return device.Properties.TryGetValue("System.Devices.ContainerId", out container) && container is Guid && (Guid)container != Guid.Empty
                ? container.ToString() : device.Id;
        }

        private void AddBluetoothFallback()
        {
            AddSettingsLinkButton("Windows Bluetooth Ayarları", "ms-settings:bluetooth");
        }

        private static bool IsConnectedDevice(DeviceInformation device)
        {
            object state;
            return device.Properties.TryGetValue(IsDeviceConnected, out state) && state is bool && (bool)state;
        }

        private bool RadioIsOff(RadioKind kind)
        {
            return radios.Any(item => item.Kind == kind && ReadRadioState(item) == RadioState.Off)
                && !radios.Any(item => item.Kind == kind && ReadRadioState(item) == RadioState.On);
        }

        private async Task RunDeviceActionAsync(int revision, string success, string failure, Func<Task<bool>> action, Func<int, Task> refreshDetails)
        {
            if (deviceAction || !CurrentDetails(revision)) return;
            deviceAction = true;
            deviceRows.IsEnabled = false;
            detailStatus.Text = "Bağlantı işlemi sürüyor…";
            string result;
            bool succeeded = false;
            try { succeeded = await action(); result = succeeded ? success : failure; }
            catch (TimeoutException) { result = "Windows sonucu henüz bildirmedi. Durumu kontrol etmek için listeyi yenileyin."; }
            catch (Exception error)
            {
                if (!IsDeviceError(error)) throw;
                result = failure;
            }
            finally { deviceAction = false; }
            if (!CurrentDetails(revision)) return;
            deviceRows.IsEnabled = true;
            if (succeeded)
            {
                var reload = RefreshDetailsAsync(refreshDetails);
                int refreshed = detailRevision;
                await reload;
                if (!CurrentDetails(refreshed) || !string.IsNullOrEmpty(detailStatus.Text)) return;
            }
            detailStatus.Text = result;
        }

        private Button DisplayTile(string label, string title, string glyph, string subtitle)
        {
            TextBlock state;
            var tile = Tile(label, glyph, () => OpenDetailsAsync(title, ReadDisplaysAsync), out state);
            state.Text = subtitle;
            return tile;
        }

        private Task ReadDisplaysAsync(int revision)
        {
            detailStatus.Text = "Kablosuz ekrana yayınlayın veya bağlı ekran modunu seçin.";
            AddWindowsConnectionButton("Kablosuz ekran seç (Win+K)", () => Task.FromResult(TaskbarNativeShell.OpenCast()));
            uint current = ReadActiveDisplayTopology();
            AddDisplayMode("Yalnızca bilgisayar ekranı", 1, current == 1, ReadDisplaysAsync);
            AddDisplayMode("Yinele", 2, current == 2, ReadDisplaysAsync);
            AddDisplayMode("Genişlet", 4, current == 4, ReadDisplaysAsync);
            AddDisplayMode("Yalnızca ikinci ekran", 8, current == 8, ReadDisplaysAsync);
            return Task.CompletedTask;
        }

        private Task ReadProjectDisplaysAsync(int revision)
        {
            uint current = ReadActiveDisplayTopology();
            detailStatus.Text = "Bağlı ekranlar için görüntü modunu seçin.";
            AddDisplayMode("Yalnızca bilgisayar ekranı", 1, current == 1, ReadProjectDisplaysAsync);
            AddDisplayMode("Yinele", 2, current == 2, ReadProjectDisplaysAsync);
            AddDisplayMode("Genişlet", 4, current == 4, ReadProjectDisplaysAsync);
            AddDisplayMode("Yalnızca ikinci ekran", 8, current == 8, ReadProjectDisplaysAsync);
            AddSettingsLinkButton("Windows Ekran Ayarları", "ms-settings:display");
            return Task.CompletedTask;
        }

        private Task ReadColorProfileAsync(int revision)
        {
            var switchProfile = DeviceButton("Sonraki renk profiline geç", "", async () =>
            {
                if (deviceAction || !CurrentDetails(revision)) return;
                deviceAction = true;
                try
                {
                    var result = await TaskbarNativeShell.InvokeQuickActionAsync(true, CancellationToken.None, "Microsoft.QuickAction.ColorProfile");
                    TaskbarNativeShell.CloseQuickAction(result);
                    if (CurrentDetails(revision))
                        detailStatus.Text = result.Invoked ? "Renk profili değiştirildi." : "Bu ekranın renk profili değiştirilemedi.";
                }
                finally { deviceAction = false; }
            });
            deviceRows.Children.Add(switchProfile);
            return Task.CompletedTask;
        }

        private void AddDisplayMode(string label, uint topology, bool active, Func<int, Task> reload)
        {
            var button = DeviceButton(label, active ? "Etkin" : "", async () =>
            {
                int result = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, 0x80 | topology);
                if (result == 0)
                {
                    projectState.Text = DisplayTopologyLabel(topology);
                    await RefreshDetailsAsync(reload);
                    detailStatus.Text = label + " seçildi.";
                }
                else detailStatus.Text = "Bu mod mevcut ekranlarla uygulanamadı.";
            });
            if (active)
            {
                button.Background = ThemePalette.AccentDark;
                button.BorderBrush = ThemePalette.Accent;
            }
            deviceRows.Children.Add(button);
        }

        private static uint ReadActiveDisplayTopology()
        {
            uint paths, modes;
            if (GetDisplayConfigBufferSizes(QdcDatabaseCurrent, out paths, out modes) != 0 || paths == 0) return 0;
            IntPtr pathBuffer = Marshal.AllocHGlobal((int)(paths * 72));
            IntPtr modeBuffer = Marshal.AllocHGlobal((int)(Math.Max(1u, modes) * 64));
            try
            {
                uint topology;
                int hr = QueryDisplayConfig(QdcDatabaseCurrent, ref paths, pathBuffer, ref modes, modeBuffer, out topology);
                return hr == 0 ? topology : 0;
            }
            finally
            {
                Marshal.FreeHGlobal(pathBuffer);
                Marshal.FreeHGlobal(modeBuffer);
            }
        }

        private static string ActiveDisplayTopologyLabel()
        {
            return DisplayTopologyLabel(ReadActiveDisplayTopology());
        }

        internal static string DisplayTopologyLabel(uint topology)
        {
            if (topology == 1) return "Tek ekran";
            if (topology == 2) return "Yinele";
            if (topology == 4) return "Genişlet";
            if (topology == 8) return "İkinci ekran";
            return "Ekran modu";
        }

        private Task ReadAccessibilityAsync(int revision)
        {
            detailStatus.Text = "Windows erişilebilirlik araçlarını doğrudan açın.";
            AddAccessibilityTool("Büyüteç", "Ekranı yakınlaştırır", Path.Combine(Environment.SystemDirectory, "Magnify.exe"));
            AddAccessibilityTool("Ekran Klavyesi", "Dokunmatik veya fare ile yazma", Path.Combine(Environment.SystemDirectory, "osk.exe"));
            AddAccessibilityTool("Ekran Okuyucu", "Ekrandaki metinleri seslendirir", Path.Combine(Environment.SystemDirectory, "Narrator.exe"));
            deviceRows.Children.Add(DeviceButton("Canlı alt yazı", IsLiveCaptionsRunning() ? "Açık · Kapatmak için tıkla" : "Kapalı · Açmak için tıkla", async () =>
            {
                await ToggleLiveCaptionsAsync();
                await RefreshDetailsAsync(ReadAccessibilityAsync);
            }));
            AddSettingsLinkButton("Tüm Erişilebilirlik Ayarları", "ms-settings:easeofaccess");
            return Task.CompletedTask;
        }

        private void AddAccessibilityTool(string name, string description, string executable)
        {
            deviceRows.Children.Add(DeviceButton(name, description, () =>
            {
                if (File.Exists(executable) && TaskbarWindows.Launch(executable)) Dismiss();
                else detailStatus.Text = name + " başlatılamadı.";
                return Task.CompletedTask;
            }));
        }

        private void AddSettingsLinkButton(string label, string uri)
        {
            var button = SettingsWindow.Button(label, async () => await OpenSettings(uri), navigation: true);
            button.Margin = new Thickness(0, 4, 0, 0);
            deviceRows.Children.Add(button);
        }

        private void AddWindowsConnectionButton(string label, Func<Task<bool>> open)
        {
            deviceRows.Children.Add(SettingsWindow.Button(label, async () =>
            {
                if (deviceAction) return;
                int request = detailRevision;
                deviceAction = true;
                bool shown;
                try { shown = await open(); }
                finally { deviceAction = false; }
                if (!CurrentDetails(request)) return;
                if (shown) Dismiss();
                else detailStatus.Text = "Windows seçim paneli açılamadı.";
            }, navigation: true));
        }

        private static Button DeviceButton(string name, string state, Func<Task> execute)
        {
            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = name, Foreground = ThemePalette.Text, TextTrimming = TextTrimming.CharacterEllipsis });
            if (state.Length > 0)
                info.Children.Add(new TextBlock { Text = state, Foreground = ThemePalette.Muted, FontSize = 11 });
            var button = SettingsWindow.Button(name, async () => await execute(), navigation: true);
            button.Content = info;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(1, 0, 1, 3);
            button.Padding = new Thickness(8, 5, 8, 5);
            AutomationProperties.SetName(button, name + (state.Length > 0 ? ", " + state : ""));
            return button;
        }

        private static string SafeDeviceName(string name)
        {
            string safe = new string(name.Where(value => !char.IsControl(value)
                && char.GetUnicodeCategory(value) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
            return safe.Length == 0 ? "Adsız cihaz" : safe;
        }

        private static bool IsDeviceError(Exception error)
        {
            return error is Win32Exception || error is COMException || error is UnauthorizedAccessException
                || error is TimeoutException || error is OperationCanceledException;
        }

        [DllImport("user32.dll")]
        private static extern int SetDisplayConfig(uint paths, IntPtr pathInfo, uint modes, IntPtr modeInfo, uint flags);
        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);
        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, IntPtr paths, ref uint modeCount, IntPtr modes, out uint topologyId);
    }
}
