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
using System.Windows.Input;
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
        private RadioKind? detailRadio;
        private int detailRevision;
        private int deviceActionRevision;
        private bool deviceAction;
        private CancellationTokenSource detailRead;
        private PasswordBox wifiPassword;
        private const string IsDeviceConnected = "System.Devices.Aep.IsConnected";
        private const string DeviceAddress = "System.Devices.Aep.DeviceAddress";
        private const string DeviceContainer = "System.Devices.ContainerId";
        private const string WifiSettings = "ms-settings:network-wifi";
        private const string BluetoothSettings = "ms-settings:bluetooth";
        private const string DisplaySettings = "ms-settings:display";
        private const string AccessibilitySettings = "ms-settings:easeofaccess";
        private const uint QdcDatabaseCurrent = 0x00000004;

        private Task OpenDetailsAsync(string title, Func<int, Task> read, string settingsUri, RadioKind? radio = null)
        {
            detailEntry = Keyboard.FocusedElement as Control;
            details.Children.Clear();
            var back = QuickButton("‹", CloseDetails, navigation: true);
            back.Content = NeutralGlyph("\uE72B", 13);
            back.Width = back.Height = 30;
            back.Padding = new Thickness(0);
            back.ToolTip = "Geri";
            AutomationProperties.SetName(back, "Hızlı Ayarlar'a dön");
            var header = new DockPanel { Margin = new Thickness(1, 0, 1, 8), Background = System.Windows.Media.Brushes.Transparent };
            DockPanel.SetDock(back, Dock.Left);
            header.Children.Add(back);
            if (radio.HasValue)
            {
                detailRadio = radio;
                var toggle = detailRadioToggle = new CheckBox { Width = 40, Height = 24, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 4, 0) };
                DockPanel.SetDock(toggle, Dock.Right);
                header.Children.Add(toggle);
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
                    bool? turnedOn;
                    try { turnedOn = await ToggleRadioAsync(radio.Value); }
                    finally { toggle.IsEnabled = true; }
                    UpdateDetailRadio();
                    if (!CurrentDetails(request)) return;
                    if (!turnedOn.HasValue)
                    {
                        detailStatus.Text = "Bağlantı durumu değiştirilemedi.";
                        return;
                    }
                    if (turnedOn.Value && radio.Value == RadioKind.WiFi)
                    {
                        detailStatus.Text = "Wi-Fi açılıyor…";
                        await Task.Delay(900);
                    }
                    if (CurrentDetails(request)) await RefreshDetailsAsync(read);
                };
                AutomationProperties.SetName(toggle, (radio == RadioKind.WiFi ? "Wi-Fi" : "Bluetooth") + " aç veya kapat");
                var refresh = QuickButton("Yenile", async () => await RefreshDetailsAsync(read), navigation: true);
                refresh.Content = NeutralGlyph("\uE72C", 13);
                refresh.Width = refresh.Height = 30;
                refresh.Padding = new Thickness(0);
                refresh.ToolTip = "Yenile";
                AutomationProperties.SetName(refresh, "Yenile");
                DockPanel.SetDock(refresh, Dock.Right);
                header.Children.Add(refresh);
            }
            header.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = ThemePalette.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0),
                TextTrimming = TextTrimming.CharacterEllipsis });
            var heading = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = ThemePalette.Stroke, Margin = new Thickness(0, 0, 0, 5) };
            details.Children.Add(heading);
            detailStatus = new TextBlock { Foreground = ThemePalette.Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 3, 8, 6) };
            var statusStyle = new Style(typeof(TextBlock));
            var empty = new Trigger { Property = TextBlock.TextProperty, Value = "" };
            empty.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            statusStyle.Triggers.Add(empty);
            detailStatus.Style = statusStyle;
            AutomationProperties.SetLiveSetting(detailStatus, AutomationLiveSetting.Polite);
            Grid.SetRow(detailStatus, 1);
            details.Children.Add(detailStatus);
            deviceRows = new StackPanel();
            var list = new ScrollViewer { Content = deviceRows, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 5, 0) };
            AutomationProperties.SetAutomationId(list, "MorfQuickDetailList");
            Grid.SetRow(list, 2);
            details.Children.Add(list);
            AddSettingsMenu(details, settingsUri);
            overview.Visibility = Visibility.Collapsed;
            details.Visibility = Visibility.Visible;
            back.Focus();
            return RefreshDetailsAsync(read, opening: true);
        }

        private void CloseDetails()
        {
            detailRevision++;
            deviceAction = false;
            deviceActionRevision++;
            if (detailRead != null) detailRead.Cancel();
            ClearWifiPassword();
            detailRadioToggle = null;
            detailRadio = null;
            details.Visibility = Visibility.Collapsed;
            details.Children.Clear();
            overview.Visibility = Visibility.Visible;
            if (IsVisible)
            {
                PositionPanel();
                if (detailEntry != null && detailEntry.IsVisible) detailEntry.Focus();
            }
            detailEntry = null;
        }

        private void UpdateDetailRadio()
        {
            if (detailRadioToggle == null) return;
            detailRadioToggle.IsChecked = detailRadio == RadioKind.WiFi ? wifiOn : bluetoothOn;
        }

        private bool CurrentDetails(int revision)
        {
            return !closed && IsVisible && details.Visibility == Visibility.Visible && detailRevision == revision;
        }

        private async Task RefreshDetailsAsync(Func<int, Task> read, bool opening = false)
        {
            if ((deviceAction && !opening) || !IsVisible || details.Visibility != Visibility.Visible) return;
            if (detailRead != null) detailRead.Cancel();
            var cancellation = new CancellationTokenSource();
            detailRead = cancellation;
            int revision = ++detailRevision;
            ClearWifiPassword();
            deviceRows.Children.Clear();
            detailStatus.Text = "Aranıyor…";
            try { await read(revision); }
            catch (OperationCanceledException)
            {
                if (!cancellation.IsCancellationRequested && CurrentDetails(revision))
                    detailStatus.Text = "Windows isteği iptal etti.";
            }
            catch (Win32Exception error)
            {
                if (!CurrentDetails(revision)) return;
                if (error.NativeErrorCode == 5 && (read == ReadWifiAsync || read == ReadWifiCachedAsync))
                {
                    ClearWifiPassword();
                    deviceRows.Children.Clear();
                    detailStatus.Text = "Wi-Fi listesi için Windows konum izni gerekli.";
                    deviceRows.Children.Add(DeviceButton("Konum izinleri", "", () =>
                    {
                        if (TaskbarWindows.Launch("ms-settings:privacy-location")) Dismiss();
                        else detailStatus.Text = "Konum ayarları açılamadı.";
                        return Task.CompletedTask;
                    }));
                }
                else detailStatus.Text = "Bağlantı bilgileri alınamadı.";
            }
            catch (Exception error)
            {
                if (!CurrentDetails(revision)) return;
                detailStatus.Text = IsDeviceError(error) ? "Cihaz bilgileri alınamadı." : "Bilgiler şu an okunamadı.";
            }
            finally
            {
                if (detailRead == cancellation) detailRead = null;
                cancellation.Dispose();
            }
        }

        private Task ReadWifiAsync(int revision) { return ReadWifiAsync(revision, true); }
        private Task ReadWifiCachedAsync(int revision) { return ReadWifiAsync(revision, false); }

        private async Task ReadWifiAsync(int revision, bool scan)
        {
            if (RadioIsOff(RadioKind.WiFi))
            {
                detailStatus.Text = "Wi-Fi kapalı.";
                return;
            }
            CancellationToken cancellation = detailRead.Token;
            var networks = await Task.Run(() => TaskbarWifi.ReadAsync(false, cancellation), cancellation);
            if (!CurrentDetails(revision)) return;
            RenderWifiNetworks(networks, revision);
            if (!scan)
            {
                detailStatus.Text = networks.Count == 0 ? "Yakında Wi-Fi ağı bulunamadı." : "";
                return;
            }
            detailStatus.Text = "Yakındaki ağlar aranıyor…";
            try { networks = await Task.Run(() => TaskbarWifi.ReadAsync(true, cancellation), cancellation); }
            catch (Win32Exception error)
            {
                if (error.NativeErrorCode == 5 || networks.Count == 0) throw;
                if (CurrentDetails(revision) && !deviceAction && wifiPassword == null)
                    detailStatus.Text = "Tarama tamamlanamadı. Son bilinen ağlar gösteriliyor.";
                return;
            }
            if (!CurrentDetails(revision) || deviceAction || wifiPassword != null || activeMenu != null) return;
            RenderWifiNetworks(networks, revision);
            detailStatus.Text = deviceRows.Children.Count == 0 ? "Yakında Wi-Fi ağı bulunamadı." : "";
        }

        private void RenderWifiNetworks(List<TaskbarWifi.Network> networks, int revision)
        {
            var previousFocus = deviceRows.Children.OfType<StackPanel>().FirstOrDefault(row => row.IsKeyboardFocusWithin);
            FrameworkElement restoreFocus = null;
            deviceRows.Children.Clear();
            foreach (var network in networks)
            {
                string state = network.IsConnected ? "Bağlı" : !network.CanConnect ? "Kullanılamıyor"
                    : network.Saved ? "Kayıtlı" : network.NeedsPassword ? "Şifreli" : "Açık ağ";
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 3), Tag = network.Identity };
                System.Windows.Shapes.Path[] bars;
                var signal = TaskbarStatusWindow.CreateWifiGlyph(out bars, ThemePalette.Accent);
                int strength = (int)Math.Ceiling(Math.Min(100u, network.Data.Signal) / 25d);
                for (int i = 0; i < bars.Length; i++) bars[i].Opacity = i < strength ? 1 : 0.25;
                string name = SafeDeviceName(network.Name);
                if (network.IsConnected || !network.CanConnect)
                {
                    var line = DeviceInfo(name, state, signal);
                    var entry = new Border { Child = line, Padding = new Thickness(8, 4, 8, 4), Focusable = true,
                        Background = network.IsConnected ? ThemePalette.AccentDark : System.Windows.Media.Brushes.Transparent,
                        CornerRadius = new CornerRadius(8) };
                    AutomationProperties.SetName(entry, name + (network.IsConnected ? ", Bağlı" : ", Kullanılamıyor"));
                    if (network.IsConnected)
                    {
                        var disconnect = QuickButton("Kes", async () => await ChangeWifiAsync(network, null, revision), navigation: true);
                        AutomationProperties.SetName(disconnect, name + " bağlantısını kes");
                        disconnect.Padding = new Thickness(8, 3, 8, 3);
                        DockPanel.SetDock(disconnect, Dock.Right);
                        line.Children.Insert(0, disconnect);
                    }
                    row.Children.Add(entry);
                }
                else
                {
                    row.Children.Add(DeviceButton(name, state, () => !network.NeedsPassword
                        ? ChangeWifiAsync(network, null, revision)
                        : AskWifiPasswordAsync(row, network, revision), signal));
                }
                deviceRows.Children.Add(row);
                if (previousFocus != null && Equals(previousFocus.Tag, row.Tag)) restoreFocus = (FrameworkElement)row.Children[0];
            }
            if (restoreFocus != null) restoreFocus.Focus();
        }

        private Task AskWifiPasswordAsync(StackPanel row, TaskbarWifi.Network network, int revision)
        {
            if (deviceAction || !CurrentDetails(revision)) return Task.CompletedTask;
            bool wasOpen = row.Children.Count > 1;
            ClearWifiPassword();
            if (wasOpen) return Task.CompletedTask;
            detailStatus.Text = "";
            var password = wifiPassword = new PasswordBox { Margin = new Thickness(4, 5, 4, 5), MaxLength = 63, MinHeight = 27 };
            password.SetResourceReference(StyleProperty, "MorfPasswordBox");
            AutomationProperties.SetName(password, "Wi-Fi parolası");
            var save = new CheckBox { Content = "Ağı kaydet", Margin = new Thickness(4) };
            save.SetResourceReference(StyleProperty, "MorfCheckBox");
            var autoConnect = new CheckBox { Content = "Otomatik bağlan", Margin = new Thickness(4), IsEnabled = false };
            autoConnect.SetResourceReference(StyleProperty, "MorfCheckBox");
            save.Checked += (_, __) => autoConnect.IsEnabled = true;
            save.Unchecked += (_, __) => { autoConnect.IsChecked = false; autoConnect.IsEnabled = false; };
            Func<Task> connect = async () =>
            {
                if (deviceAction || !CurrentDetails(revision) || wifiPassword != password) return;
                string value = password.Password;
                if (value.Length < 8) { detailStatus.Text = "Parola en az 8 karakter olmalı."; return; }
                password.Clear();
                await ChangeWifiAsync(network, value, revision, save.IsChecked == true, autoConnect.IsChecked == true);
            };
            password.KeyDown += async (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                e.Handled = true;
                await connect();
            };
            var entry = new DockPanel();
            var confirm = QuickButton("Bağlan", async () => await connect());
            DockPanel.SetDock(confirm, Dock.Right);
            entry.Children.Add(confirm);
            entry.Children.Add(password);
            var editor = new StackPanel();
            editor.Children.Add(entry);
            var options = new WrapPanel();
            options.Children.Add(save);
            options.Children.Add(autoConnect);
            editor.Children.Add(options);
            row.Children.Add(editor);
            password.Focus();
            return Task.CompletedTask;
        }

        private void ClearWifiPassword()
        {
            if (wifiPassword == null) return;
            wifiPassword.Clear();
            var input = wifiPassword.Parent as DockPanel;
            var editor = input == null ? null : input.Parent as StackPanel;
            var row = editor == null ? null : editor.Parent as StackPanel;
            if (row != null) row.Children.Remove(editor);
            wifiPassword = null;
        }

        private async Task ChangeWifiAsync(TaskbarWifi.Network network, string password, int revision, bool save = false, bool autoConnect = false)
        {
            string success = network.IsConnected ? "Bağlantı kesildi." : "Bağlandı.";
            string failure = network.IsConnected ? "Bağlantı kesilemedi. Ağ durumunu yenileyin."
                : "Ağa bağlanılamadı. Parolayı ve sinyali kontrol edin.";
            await RunDeviceActionAsync(revision, success, failure, async () =>
            {
                if (network.IsConnected) return await Task.Run(() => TaskbarWifi.DisconnectAsync(network));
                var result = await Task.Run(() => TaskbarWifi.ConnectAsync(network, password, save, autoConnect));
                if (result == TaskbarWifi.ConnectResult.ConnectedProfileNotSaved) success = "Bağlandı. Windows ağı kaydedemedi.";
                return result != TaskbarWifi.ConnectResult.Failed;
            }, ReadWifiCachedAsync, () => success);
        }

        private async Task ReadBluetoothAsync(int revision)
        {
            if (RadioIsOff(RadioKind.Bluetooth))
            {
                detailStatus.Text = "Bluetooth kapalı.";
                return;
            }
            var properties = new[] { IsDeviceConnected, DeviceContainer, DeviceAddress };
            CancellationToken cancellation = detailRead.Token;
            var pairedFilters = new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) };
            var pairedGroups = await Task.WhenAll(pairedFilters.Select(filter => Complete(DeviceInformation.FindAllAsync(filter,
                properties, DeviceInformationKind.AssociationEndpoint), 8000, cancellation)));
            if (!CurrentDetails(revision)) return;

            var pairedEntries = TaskbarBluetooth.GroupPaired(pairedGroups.SelectMany(group => group));
            RenderPairedBluetooth(pairedEntries, revision);

            var unpairedFilters = new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(false), BluetoothLEDevice.GetDeviceSelectorFromPairingState(false) };
            DeviceInformation[] nearbyDevices = new DeviceInformation[0];
            try
            {
                var nearbyGroups = await Task.WhenAll(unpairedFilters.Select(filter => Complete(DeviceInformation.FindAllAsync(filter,
                    properties, DeviceInformationKind.AssociationEndpoint), 10000, cancellation)));
                if (!CurrentDetails(revision)) return;
                var pairedKeys = new HashSet<string>(pairedEntries.SelectMany(entry => entry.Endpoints).Select(BluetoothGroupKey), StringComparer.OrdinalIgnoreCase);
                var pairedNames = new HashSet<string>(pairedEntries.Select(entry => entry.Name), StringComparer.CurrentCultureIgnoreCase);
                nearbyDevices = GroupBluetoothDevices(nearbyGroups.SelectMany(group => group))
                    .Where(device => device.Pairing.CanPair
                        && !pairedKeys.Contains(BluetoothGroupKey(device))
                        && !pairedNames.Contains(SafeDeviceName(device.Name))).ToArray();
            }
            catch (TimeoutException) { }
            if (!CurrentDetails(revision) || deviceAction) return;
            if (nearbyDevices.Length > 0) AddDeviceSection("Yakındaki cihazlar");
            foreach (var device in nearbyDevices)
            {
                var captured = device;
                var button = DeviceButton(SafeDeviceName(device.Name), "Eşleştir",
                    () => RunDeviceActionAsync(revision, "Cihaz eşleştirildi.", "Cihaz eşleştirilemedi.", async () =>
                    {
                        var result = await Complete(captured.Pairing.PairAsync(), 60000);
                        return result.Status == DevicePairingResultStatus.Paired || result.Status == DevicePairingResultStatus.AlreadyPaired;
                    }, ReadBluetoothAsync), Glyph(TaskbarBluetooth.DeviceGlyph(device.Name), 14));
                deviceRows.Children.Add(button);
            }
            detailStatus.Text = deviceRows.Children.Count == 0 ? "Bluetooth cihazı bulunamadı." : "";
        }

        private void RenderPairedBluetooth(TaskbarBluetooth.DeviceEntry[] paired, int revision)
        {
            detailStatus.Text = "Yakındaki cihazlar aranıyor…";
            if (paired.Length > 0) AddDeviceSection("Eşleştirilmiş cihazlar");
            foreach (var entry in paired)
            {
                var captured = entry;
                string name = entry.Name;
                string glyph = TaskbarBluetooth.DeviceGlyph(name);
                if (entry.Connected)
                {
                    TextBlock statusLabel;
                    var line = DeviceInfo(name, "Bağlı", Glyph(glyph, 14), out statusLabel);
                    var disconnect = QuickButton("Kes", async () => await ChangeBluetoothConnectionAsync(captured, false, statusLabel, revision), navigation: true);
                    AutomationProperties.SetName(disconnect, name + " bağlantısını kes");
                    disconnect.Padding = new Thickness(8, 3, 8, 3);
                    disconnect.Margin = new Thickness(6, 0, 0, 0);
                    DockPanel.SetDock(disconnect, Dock.Right);
                    line.Children.Insert(0, disconnect);
                    var row = new Border
                    {
                        Child = line,
                        Padding = new Thickness(8, 4, 8, 4),
                        Margin = new Thickness(1, 0, 1, 3),
                        Focusable = true,
                        Background = ThemePalette.AccentDark,
                        CornerRadius = new CornerRadius(8)
                    };
                    row.SetResourceReference(FocusVisualStyleProperty, "RoundedFocusVisual");
                    AutomationProperties.SetName(row, name + ", Bağlı");
                    AddBluetoothDeviceMenu(row, true, () => ChangeBluetoothConnectionAsync(captured, false, statusLabel, revision));
                    deviceRows.Children.Add(row);
                }
                else
                {
                    TextBlock statusLabel;
                    var line = DeviceInfo(name, "Bağlan", Glyph(glyph, 14), out statusLabel);
                    var button = QuickButton(name, async () => await ChangeBluetoothConnectionAsync(captured, true, statusLabel, revision), navigation: true);
                    button.Content = line;
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    button.Margin = new Thickness(1, 0, 1, 3);
                    button.Padding = new Thickness(8, 4, 8, 4);
                    AutomationProperties.SetName(button, name + ", Bağlan");
                    AddBluetoothDeviceMenu(button, false, () => ChangeBluetoothConnectionAsync(captured, true, statusLabel, revision));
                    deviceRows.Children.Add(button);
                }
            }
        }

        private void AddBluetoothDeviceMenu(FrameworkElement target, bool connected, Func<Task> action)
        {
            var menu = new ContextMenu();
            PopupTheme.ApplyMenu(menu);
            menu.Opened += (_, __) => activeMenu = menu;
            menu.Closed += (_, __) =>
            {
                if (activeMenu == menu) activeMenu = null;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(DismissAfterDeactivation));
            };
            var toggleItem = new MenuItem { Header = connected ? "Bağlantıyı kes" : "Bağlan" };
            toggleItem.Click += async (_, __) => await action();
            menu.Items.Add(toggleItem);
            menu.Items.Add(SettingsMenuItem("Windows Bluetooth Ayarları", BluetoothSettings));
            target.ContextMenu = menu;
        }

        private async Task ChangeBluetoothConnectionAsync(TaskbarBluetooth.DeviceEntry entry, bool connect, TextBlock statusLabel, int revision)
        {
            if (deviceAction || !CurrentDetails(revision)) return;
            if (detailRead != null) detailRead.Cancel();
            int actionId = ++deviceActionRevision;
            deviceAction = true;
            deviceRows.IsEnabled = false;
            string previousLabel = statusLabel == null ? "" : statusLabel.Text;
            if (statusLabel != null) statusLabel.Text = connect ? "Bağlanıyor…" : "Kesiliyor…";
            detailStatus.Text = connect ? entry.Name + " bağlanıyor…" : entry.Name + " bağlantısı kesiliyor…";
            TaskbarBluetooth.ActionResult result = null;
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
                    result = connect
                        ? await TaskbarBluetooth.ConnectAsync(entry, cts.Token)
                        : await TaskbarBluetooth.DisconnectAsync(entry, cts.Token);
            }
            catch (Exception)
            {
                result = new TaskbarBluetooth.ActionResult
                {
                    Succeeded = false,
                    Message = connect ? entry.Name + " bağlanamadı." : entry.Name + " bağlantısı kesilemedi."
                };
            }
            finally
            {
                if (deviceActionRevision == actionId)
                {
                    deviceAction = false;
                    DismissAfterDeactivation();
                }
            }
            if (!CurrentDetails(revision)) return;
            deviceRows.IsEnabled = true;
            if (result != null && result.Succeeded)
            {
                var reload = RefreshDetailsAsync(ReadBluetoothAsync);
                int refreshed = detailRevision;
                await reload;
                if (!CurrentDetails(refreshed)) return;
                if (string.IsNullOrEmpty(detailStatus.Text)) detailStatus.Text = result.Message;
                return;
            }
            if (statusLabel != null) statusLabel.Text = previousLabel;
            detailStatus.Text = result != null && !string.IsNullOrEmpty(result.Message)
                ? result.Message
                : (connect ? entry.Name + " bağlanamadı." : entry.Name + " bağlantısı kesilemedi.");
        }

        private void AddDeviceSection(string title)
        {
            deviceRows.Children.Add(new TextBlock { Text = title, Foreground = ThemePalette.Muted, FontSize = 11,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 5, 8, 3) });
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
            if (device.Properties.TryGetValue(DeviceContainer, out container) && container is Guid && (Guid)container != Guid.Empty)
                return container.ToString();
            object address;
            return device.Properties.TryGetValue(DeviceAddress, out address) && address is string && !string.IsNullOrWhiteSpace((string)address)
                ? "Bluetooth:" + address : device.Id;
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

        private async Task RunDeviceActionAsync(int revision, string success, string failure, Func<Task<bool>> action,
            Func<int, Task> refreshDetails, Func<string> successMessage = null)
        {
            if (deviceAction || !CurrentDetails(revision)) return;
            int actionId = ++deviceActionRevision;
            deviceAction = true;
            deviceRows.IsEnabled = false;
            detailStatus.Text = "Bağlantı işlemi sürüyor…";
            string result;
            bool succeeded = false;
            try { succeeded = await action(); result = succeeded ? (successMessage == null ? success : successMessage()) : failure; }
            catch (TimeoutException) { result = "Windows sonucu henüz bildirmedi. Durumu kontrol etmek için listeyi yenileyin."; }
            catch (Exception) { result = failure; }
            finally
            {
                if (deviceActionRevision == actionId)
                {
                    deviceAction = false;
                    DismissAfterDeactivation();
                }
            }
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
            var tile = Tile(label, glyph, () => OpenDetailsAsync(title, ReadDisplaysAsync, "ms-settings:project"), out state, "ms-settings:project", opensDetails: true);
            state.Text = subtitle;
            return tile;
        }

        private Task ReadDisplaysAsync(int revision)
        {
            detailStatus.Text = "";
            AddWindowsConnectionButton("Kablosuz ekran seç", () => Task.FromResult(TaskbarNativeShell.OpenCast()));
            return Task.CompletedTask;
        }

        private Button WindowsSettingTile(string label, string glyph, string uri)
        {
            TextBlock status;
            var tile = Tile(label, glyph, () => OpenWindowsSettingDetailsAsync(label, label + " ayarlarını aç", uri),
                out status, uri, opensDetails: true);
            status.Text = "Windows ayarı";
            return tile;
        }

        private Task OpenWindowsSettingDetailsAsync(string title, string label, string uri, Func<string> readStatus = null)
        {
            return OpenDetailsAsync(title, _ =>
            {
                detailStatus.Text = readStatus == null ? "" : readStatus();
                deviceRows.Children.Add(DeviceButton(label, "Windows Ayarları", () =>
                {
                    if (TaskbarWindows.Launch(uri)) Dismiss();
                    else detailStatus.Text = "Windows ayarları açılamadı.";
                    return Task.CompletedTask;
                }, Glyph("\uE713", 14)));
                return Task.CompletedTask;
            }, uri);
        }

        private async Task ReadProjectDisplaysAsync(int revision)
        {
            uint current = await Task.Run(() => ReadActiveDisplayTopology());
            if (!CurrentDetails(revision)) return;
            detailStatus.Text = "";
            AddDisplayMode("Yalnızca bilgisayar ekranı", 1, current == 1, ReadProjectDisplaysAsync);
            AddDisplayMode("Yinele", 2, current == 2, ReadProjectDisplaysAsync);
            AddDisplayMode("Genişlet", 4, current == 4, ReadProjectDisplaysAsync);
            AddDisplayMode("Yalnızca ikinci ekran", 8, current == 8, ReadProjectDisplaysAsync);
        }

        private async Task ReadAudioOutputsAsync(int revision)
        {
            var outputs = (await Task.Run(() => AudioDevices.List())).Where(output => !output.Input).ToArray();
            if (!CurrentDetails(revision)) return;
            detailStatus.Text = outputs.Length == 0 ? "Kullanılabilir ses çıkışı yok." : "";
            foreach (var output in outputs)
            {
                string displayName = SafeDeviceName(output.Name);
                if (output.Default)
                {
                    var row = new Border
                    {
                        Child = DeviceInfo(displayName, "Varsayılan", Glyph("\uE767", 14)),
                        Background = ThemePalette.AccentDark,
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(8, 4, 8, 4),
                        Margin = new Thickness(1, 0, 1, 3),
                        Focusable = true
                    };
                    row.SetResourceReference(FocusVisualStyleProperty, "RoundedFocusVisual");
                    AutomationProperties.SetName(row, displayName + ", Varsayılan");
                    deviceRows.Children.Add(row);
                }
                else
                {
                    deviceRows.Children.Add(DeviceButton(displayName, "Ses ayarlarında seç", () =>
                    {
                        if (TaskbarWindows.Launch("ms-settings:sound")) Dismiss();
                        else detailStatus.Text = "Windows Ses ayarları açılamadı.";
                        return Task.CompletedTask;
                    }, Glyph("\uE767", 14)));
                }
            }
            if (openMixer == null) return;
            deviceRows.Children.Add(DeviceButton("Morf Ses Karıştırıcısı", "", () =>
            {
                Dismiss();
                openMixer();
                return Task.CompletedTask;
            }, Glyph("\uE9E9", 14)));
        }

        private void AddDisplayMode(string label, uint topology, bool active, Func<int, Task> reload)
        {
            int revision = detailRevision;
            var button = QuickButton(label, async () =>
            {
                await RunDeviceActionAsync(revision, "Ekran modu güncellendi.", "Bu mod mevcut ekranlarla uygulanamadı.",
                    () => Task.Run(() => SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, 0x80 | topology) == 0), reload);
                await RefreshQuickTilesAsync();
            }, accentTile: true);
            button.Content = DeviceInfo(label, active ? "Etkin" : "", null);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(1, 0, 1, 3);
            button.Padding = new Thickness(8, 5, 8, 5);
            AutomationProperties.SetName(button, label + (active ? ", Etkin" : ""));
            button.Background = active ? ThemePalette.AccentDark : System.Windows.Media.Brushes.Transparent;
            button.BorderBrush = active ? ThemePalette.Accent : System.Windows.Media.Brushes.Transparent;
            button.Tag = active;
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
            detailStatus.Text = "";
            AddAccessibilityTool("Büyüteç", "\uE8A3", Path.Combine(Environment.SystemDirectory, "Magnify.exe"), "ms-settings:easeofaccess-magnifier");
            AddAccessibilityTool("Ekran Klavyesi", "\uE765", Path.Combine(Environment.SystemDirectory, "osk.exe"), "ms-settings:easeofaccess-keyboard");
            AddAccessibilityTool("Ekran Okuyucu", "\uE8D6", Path.Combine(Environment.SystemDirectory, "Narrator.exe"), "ms-settings:easeofaccess-narrator");
            var captions = DeviceButton("Canlı alt yazı", captionsState.Text, async () =>
            {
                await ToggleLiveCaptionsAsync();
                if (!CurrentDetails(revision)) return;
                await RefreshDetailsAsync(ReadAccessibilityAsync);
                if (CurrentDetails(detailRevision) && captionsState.Text == "Kullanılamıyor")
                    detailStatus.Text = "Canlı alt yazı kullanılamıyor.";
            }, Glyph("\uE90A", 14));
            AddSettingsMenu(captions, "ms-settings:easeofaccess-closedcaptioning");
            deviceRows.Children.Add(captions);
            return Task.CompletedTask;
        }

        private void AddAccessibilityTool(string name, string glyph, string executable, string settingsUri)
        {
            var button = DeviceButton(name, "", () =>
            {
                if (File.Exists(executable) && TaskbarWindows.Launch(executable)) Dismiss();
                else detailStatus.Text = name + " başlatılamadı.";
                return Task.CompletedTask;
            }, Glyph(glyph, 14));
            AddSettingsMenu(button, settingsUri);
            deviceRows.Children.Add(button);
        }

        private void AddWindowsConnectionButton(string label, Func<Task<bool>> open)
        {
            deviceRows.Children.Add(DeviceButton(label, "", async () =>
            {
                if (deviceAction) return;
                int request = detailRevision;
                int actionId = ++deviceActionRevision;
                deviceAction = true;
                bool shown;
                try { shown = await open(); }
                finally
                {
                    if (deviceActionRevision == actionId)
                    {
                        deviceAction = false;
                        DismissAfterDeactivation();
                    }
                }
                if (!CurrentDetails(request)) return;
                if (shown) Dismiss();
                else detailStatus.Text = "Windows seçim paneli açılamadı.";
            }, Glyph("\uEC15", 14)));
        }

        private static Button DeviceButton(string name, string state, Func<Task> execute, FrameworkElement icon = null)
        {
            var button = QuickButton(name, async () => await execute(), navigation: true);
            button.Content = DeviceInfo(name, state, icon);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(1, 0, 1, 3);
            button.Padding = new Thickness(8, 4, 8, 4);
            AutomationProperties.SetName(button, name + (state.Length > 0 ? ", " + state : ""));
            return button;
        }

        private static DockPanel DeviceInfo(string name, string state, FrameworkElement icon)
        {
            TextBlock statusLabel;
            return DeviceInfo(name, state, icon, out statusLabel);
        }

        private static DockPanel DeviceInfo(string name, string state, FrameworkElement icon, out TextBlock statusLabel)
        {
            var line = new DockPanel { MinHeight = 23 };
            statusLabel = null;
            if (icon != null)
            {
                var leading = new Border { Width = 24, Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center, Child = icon };
                DockPanel.SetDock(leading, Dock.Left);
                line.Children.Add(leading);
            }
            if (state.Length > 0)
            {
                statusLabel = new TextBlock { Text = state, Foreground = ThemePalette.Muted, FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(statusLabel, Dock.Right);
                line.Children.Add(statusLabel);
            }
            line.Children.Add(new TextBlock { Text = name, Foreground = ThemePalette.Text, FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            return line;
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
