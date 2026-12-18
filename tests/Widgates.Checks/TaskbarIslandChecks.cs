using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

namespace Widgates
{
    internal static class TaskbarIslandChecks
    {
        internal static void Run()
        {
            var restoredVisibility = new System.Collections.Generic.List<bool>();
            int restoredAutoHide = 0;
            Check(!TaskbarAutoHideSession.RestorePendingChanges(_ => ++restoredAutoHide > 1, (_, includeSecondary) =>
                {
                    restoredVisibility.Add(includeSecondary);
                    return true;
                })
                && restoredAutoHide == 2 && restoredVisibility.SequenceEqual(new[] { false, true }),
                "A failed taskbar auto-hide restore still restores primary and legacy taskbar visibility");
            restoredVisibility.Clear();
            Check(!TaskbarAutoHideSession.RestorePendingChanges(_ => true, (_, includeSecondary) =>
                {
                    restoredVisibility.Add(includeSecondary);
                    return includeSecondary;
                }) && restoredVisibility.SequenceEqual(new[] { false, true }),
                "An unsuccessful primary taskbar restore still tries legacy visibility recovery");
            Check(TaskbarAutoHideSession.RestorePendingChanges(_ => true, (_, __) => true),
                "Taskbar recovery succeeds after every pending restore succeeds");
            Check(TaskbarAutoHideSession.OverlapsDisplay(0, 1080, 1680, 1120, 0, 0, 1680, 1120)
                && !TaskbarAutoHideSession.OverlapsDisplay(0, 1118, 1680, 1158, 0, 0, 1680, 1120),
                "Taskbar recovery distinguishes a fully displayed taskbar from a hidden screen-edge sliver");

            var screen = new DisplayMonitor { Primary = true, Scale = 1, Bounds = new Rect(0, 0, 1680, 1120), Work = new Rect(0, 0, 1680, 1088) };
            Check(TaskbarIslandWindow.ReservedHeight(screen, 1088) == 32, "Taskbar island fits the complete reserved 32-DIP strip");
            screen.Scale = 1.5;
            Check(TaskbarIslandWindow.ReservedHeight(screen, 1088) == 0, "An unreadably short strip keeps the Windows taskbar available");
            screen.Work = new Rect(0, 0, 1680, 1060);
            Check(TaskbarIslandWindow.ReservedHeight(screen, 1060) == 40, "Taskbar island uses the monitor DPI to fit the strip");
            screen.Primary = false;
            Check(TaskbarIslandWindow.ReservedHeight(screen, 1060) == 0, "A secondary display never loses its Windows taskbar");
            screen.Primary = true;
            Check(TaskbarIslandWindow.ReservedHeight(screen, 1088) == 0, "A mismatched work area is left untouched");
            Check(TaskbarIslandWindow.BottomAlignedTop(screen, true, 48) == 1072
                && TaskbarIslandWindow.BottomAlignedTop(screen, false, 48) == 1012,
                "Taskbar island sits flush with the relevant bottom edge without a floating gap");
            var work = new Rect(-1440, 0, 1440, 960);
            var coverBounds = TaskbarNativeShell.TrayCoverBounds(new Rect(0, 0, 1920, 1080));
            Check(coverBounds.Width == 1920 && coverBounds.Height < 1080 && coverBounds.Bottom == 1080,
                "Tray capture cover stays strictly shorter than the full monitor so Explorer does not treat it as fullscreen");
            Check(TaskbarNativeShell.IsTrayOverflowButton("NotificationChevron", "", "Gizli simgeleri göster")
                && TaskbarNativeShell.IsTrayOverflowButton("", "", "Show hidden icons")
                && !TaskbarNativeShell.IsTrayOverflowButton("OverflowButton", "", "Görev Yöneticisi")
                && !TaskbarNativeShell.IsTrayOverflowButton("TaskManager", "", "Show hidden icons"),
                "Tray overflow selection requires the tray chevron identity or an unambiguous legacy label");
            var trayGuardIsland = CreateIsland((_, __, ___) => true);
            try
            {
                const BindingFlags privateFlags = BindingFlags.Instance | BindingFlags.NonPublic;
                var islandType = typeof(TaskbarIslandWindow);
                var trayRequestField = islandType.GetField("trayRequest", privateFlags);
                var shellFullscreenField = islandType.GetField("shellFullscreen", privateFlags);
                var hasPanelProp = islandType.GetProperty("HasTaskbarPanel", privateFlags);
                var callbackMsg = (uint)islandType.GetField("appBarCallback", privateFlags).GetValue(trayGuardIsland);
                var windowMsg = islandType.GetMethod("WindowMessage", privateFlags);
                using (var activeTrayRequest = new System.Threading.CancellationTokenSource())
                {
                    trayRequestField.SetValue(trayGuardIsland, activeTrayRequest);
                    try
                    {
                        object[] args = new object[] { IntPtr.Zero, unchecked((int)callbackMsg), new IntPtr(2), new IntPtr(1), false };
                        windowMsg.Invoke(trayGuardIsland, args);
                        Check(!(bool)shellFullscreenField.GetValue(trayGuardIsland),
                            "ABN_FULLSCREENAPP is ignored while a hidden-tray reveal request is active");
                        Check((bool)hasPanelProp.GetValue(trayGuardIsland, null),
                            "Hidden-tray reveal request counts as an active taskbar panel to prevent auto-hide");
                    }
                    finally { trayRequestField.SetValue(trayGuardIsland, null); }
                }
            }
            finally { trayGuardIsland.Close(); }
            var leading = new TaskbarPanelPlacement(work, new Rect(-1290, 960, 48, 40), 1.5, false);
            var trailing = new TaskbarPanelPlacement(work, new Rect(-210, 960, 150, 40), 1.5, true);
            Check(leading.Origin(400, 300) == new Point(-860, 332), "Start panel anchors left above its own button at mixed DPI with negative screen coordinates");
            Check(trailing.Origin(350, 280) == new Point(-390, 352)
                && trailing.Origin(410, 280).X + 410 == trailing.Origin(350, 280).X + 350,
                "Status panels with different widths share one right edge");
            Check(new TaskbarPanelPlacement(work, new Rect(-35, 960, 35, 40), 1.5, false).Origin(350, 280).X == -358,
                "Panels stay within the active monitor work area near the edge");
            Check(new TaskbarPanelPlacement(work, new Rect(-210, 960, 150, 40), 1.5, false, centered: true)
                .Origin(120, 120) == new Point(-150, 512), "A window preview centers on its icon at fractional DPI");
            Check(TaskbarPreviewWindow.FitThumbnail(new Rect(3, 4, 180, 100), 800, 800) == new Rect(43, 4, 100, 100)
                && TaskbarPreviewWindow.FitThumbnail(new Rect(0, 0, 100, 110), 200, 100) == new Rect(0, 30, 100, 50),
                "Desktop thumbnails fit wide and tall sources without stretching");
            Check(TaskbarNetwork.BarsForGlyph(null) == null && TaskbarNetwork.BarsForGlyph(0) == 0
                && TaskbarNetwork.BarsForGlyph(2) == 2 && TaskbarNetwork.BarsForGlyph(5) == 4
                && new TaskbarNetwork { Wifi = true, Name = "MorfNet" }.Hint == "Wi-Fi\nMorfNet\nİnternet bağlantısı yok"
                && new TaskbarNetwork { Wifi = true, Name = "MorfNet", Online = true }.Hint == "Wi-Fi\nMorfNet"
                && new TaskbarNetwork { Ethernet = true, Name = "Ofis", Online = true }.Hint == "Ethernet\nOfis",
                "The network hint identifies Wi-Fi and Ethernet connections by type and name");
            Check(TaskbarIslandWindow.FormatVolumeHint(new VolumeState { Available = true, Level = 0.42f }) == "Ses %42"
                && TaskbarIslandWindow.FormatVolumeHint(new VolumeState { Available = true, Level = 0.61f, Muted = true }) == "Ses %61 · Sessiz",
                "Volume hover text follows the actual wheel-adjusted audio state");
            int wheelRem = 0;
            Check(TaskbarBrightness.IsMethodSuccess(true) && !TaskbarBrightness.IsMethodSuccess(false)
                && TaskbarBrightness.IsMethodSuccess(0u) && !TaskbarBrightness.IsMethodSuccess(1u)
                && TaskbarBrightness.IsMethodSuccess(null),
                "WMI brightness write status accepts Boolean true, void null and numeric zero while rejecting false and non-zero errors");
            Check(TaskbarBrightness.StepWheel(22, 120, ref wheelRem) == 23
                && TaskbarBrightness.StepWheel(23, -120, ref wheelRem) == 22
                && TaskbarBrightness.StepWheel(22, 60, ref wheelRem) == 22
                && TaskbarBrightness.StepWheel(22, 60, ref wheelRem) == 23
                && TaskbarBrightness.StepWheel(100, 120, ref wheelRem) == 100
                && TaskbarBrightness.StepWheel(0, -120, ref wheelRem) == 0,
                "Brightness wheel stepping moves smoothly 1-by-1 and accumulates fractional wheel deltas");
            Check(TaskbarIslandWindow.FormatBrightnessHint(22) == "Parlaklık %22"
                && TaskbarIslandWindow.FormatBrightnessHint(null) == "Ekran parlaklığı kullanılamıyor",
                "Brightness hover text formats current brightness percentage cleanly");

            var startKey = new TaskbarStartKeyHook.StartKeyTracker();
            Check(!startKey.OnEvent(0x0100, 0x5B, 0, false) && startKey.OnEvent(0x0101, 0x5B, 0, false),
                "Standalone LWin press and release triggers Morf Start");
            Check(!startKey.OnEvent(0x0100, 0x5C, 0, false) && !startKey.OnEvent(0x0100, 0x5C, 0, false)
                && startKey.OnEvent(0x0101, 0x5C, 0, false),
                "Standalone RWin with key-repeat still triggers Morf Start on release");
            Check(!startKey.OnEvent(0x0100, 0x5B, 0, false) && !startKey.OnEvent(0x0100, 0x45, 0, false)
                && !startKey.OnEvent(0x0101, 0x45, 0, false) && !startKey.OnEvent(0x0101, 0x5B, 0, false),
                "Win+<key> chords such as Win+E pass through untouched without triggering Morf Start");
            Check(!startKey.OnEvent(0x0100, 0x5B, 0, true) && !startKey.OnEvent(0x0101, 0x5B, 0, true),
                "Ctrl/Alt/Shift + Win chords do not trigger Morf Start");
            Check(!startKey.OnEvent(0x0100, 0x5B, 0x10, false) && !startKey.OnEvent(0x0101, 0x5B, 0x10, false),
                "Injected Win keystrokes are ignored by the start key hook");

            var btDedup = TaskbarBluetooth.DeduplicateCandidates(new[]
            {
                new TaskbarBluetooth.PairingCandidate { Key = "BluetoothLE#a-d2:f9:22:24:2f:fb", Name = "MX Master 3S", Classic = false, Connected = false },
                new TaskbarBluetooth.PairingCandidate { Key = "BluetoothLE#a-d2:f9:22:24:30:02", Name = "MX Master 3S", Classic = false, Connected = true },
                new TaskbarBluetooth.PairingCandidate { Key = "Bluetooth#a-c4:d7:38:8a:4b:b2", Name = "MatePad", Classic = true, Connected = false },
                new TaskbarBluetooth.PairingCandidate { Key = "BluetoothLE#a-4c:44:e3:7d:f6:f9", Name = "MatePad", Classic = false, Connected = false }
            });
            Check(btDedup.Length == 2 && btDedup[0].Name == "MX Master 3S" && btDedup[0].Connected
                && btDedup[1].Name == "MatePad" && btDedup[1].Classic
                && TaskbarBluetooth.NormalizeAddress("", "Bluetooth#Bluetoothf4:6d:3f:f8:8c:d3-74:77:86:65:82:89") == "747786658289"
                && TaskbarBluetooth.DeviceGlyph("Mustafa (AirPods Pro 3)") == "\uE7F6"
                && TaskbarBluetooth.DeviceGlyph("MX Master 3S") == "\uE962"
                && TaskbarBluetooth.DeviceGlyph("MX Keys Mini") == "\uE765",
                "Bluetooth deduplication collapses multi-address and dual-mode entries while preserving connected and classic endpoints");
            Check(!TaskbarWindows.EndTask(new TaskbarEntry())
                && !TaskbarWindows.IsEndTaskPath(Path.Combine(Environment.SystemDirectory, "explorer.exe")),
                "End Task rejects stale entries and Windows executables");

            var local = new TaskbarPinItem { Key = "local" };
            var previous = new TaskbarPinItem { Key = "existing" };
            var duplicate = new TaskbarPinItem { Key = "EXISTING" };
            var imported = new TaskbarPinItem { Key = "imported" };
            var merged = TaskbarPins.Merge(new[] { local, previous }, new[] { duplicate, imported });
            Check(merged.SequenceEqual(new[] { local, previous, imported }), "Windows pin import preserves the local list and appends only missing pins");
            var pinA = new TaskbarPinItem { Key = "app:first", LaunchPath = @"shell:AppsFolder\First!App", Name = "First" };
            var pinB = new TaskbarPinItem { Key = "other", LaunchPath = @"shell:AppsFolder\FIRST!APP", Name = "First" };
            var pinC = new TaskbarPinItem { Key = "exe:brave", LaunchPath = @"C:\Program Files\Brave\brave.exe", Name = "Brave" };
            Check(TaskbarPins.SamePin(pinA, pinB) && !TaskbarPins.SamePin(pinA, pinC),
                "SamePin matches pins by normalized AppsFolder or executable identity across key variations");
            var probeNet = TaskbarNetwork.Read();
            Check(probeNet.Hint != null, "TaskbarNetwork.Read returns a valid struct without throwing");
            var firstStart = new TaskbarPinItem { Key = "app:first", LaunchPath = @"shell:AppsFolder\First!App" };
            var secondStart = new TaskbarPinItem { Key = "app:second", LaunchPath = @"shell:AppsFolder\Second" };
            var startLayout = TaskbarStartLayout.Parse("{\"pinnedList\":[{\"desktopAppId\":\"Second\"},{\"packagedAppId\":\"First!App\"},{\"desktopAppId\":\"Second\"}]}",
                new[] { firstStart, secondStart });
            Check(startLayout != null && startLayout.SequenceEqual(new[] { secondStart, firstStart }),
                "Start pins follow the exported Windows order and do not duplicate entries");
            var tileOrder = QuickTileOrder.Read("bluetooth,wifi,bluetooth,obsolete");
            Check(tileOrder.Take(3).SequenceEqual(new[] { "bluetooth", "wifi", "airplane" })
                && tileOrder.Distinct().Count() == QuickTileOrder.Read(null).Length,
                "Quick Settings keeps saved tile positions, dropping duplicates and obsolete IDs");
            Check(TaskbarQuickSettingsWindow.WheelValue(98, 120, 5) == 100
                && TaskbarQuickSettingsWindow.WheelValue(15, -120, 2) == 13
                && TaskbarQuickSettingsWindow.WheelValue(1, -120, 5) == 0,
                "Quick Settings adjusts each slider by its own wheel step and clamps to Windows percentages");
            Check(TaskbarIslandWindow.BatteryHint(new TaskbarIslandWindow.SystemPowerStatus { ACLineStatus = 0, BatteryLifeTime = 8040 }) == "2 sa 14 dk kaldı"
                && TaskbarIslandWindow.BatteryHint(new TaskbarIslandWindow.SystemPowerStatus { ACLineStatus = 0, BatteryLifeTime = -1 }) == "Pilde"
                && TaskbarIslandWindow.BatteryHint(new TaskbarIslandWindow.SystemPowerStatus { ACLineStatus = 1, BatteryLifeTime = 8040 }) == "Prizde",
                "Battery tooltip shows Windows' remaining runtime only while discharging and when the estimate is known");
            Check(TaskbarIslandWindow.ChargeMinutes(50000, 35000, 10000) == 90
                && TaskbarIslandWindow.ChargeMinutes(50000, 35000, null) == null
                && TaskbarIslandWindow.ChargeMinutes(50000, 35000, -10000) == null,
                "Charging tooltip computes a duration only when Windows reports capacity and a positive charge rate");
            var pendingStorePin = TaskbarStartLayout.Parse("{\"pinnedList\":[{\"packagedAppId\":\"Example.AppforWindows_pub!App\"}]}",
                new[] { firstStart });
            Check(pendingStorePin != null && pendingStorePin.Count == 1 && pendingStorePin[0].LaunchPath == "ms-windows-store://pdp/?PFN=Example.AppforWindows_pub",
                "Start keeps Store placeholders in the exported order even if they are not installed");

            var fullBounds = new Rect(0, 0, 1680, 1120);
            var reservedWork = new Rect(0, 0, 1680, 1080);
            Check(!DesktopPlacement.IsFullscreenBounds(reservedWork, fullBounds, reservedWork, true, true, false),
                "A normal maximized window stopping at the taskbar work area is not fullscreen");
            Check(DesktopPlacement.IsFullscreenBounds(fullBounds, fullBounds, reservedWork, true, true, false),
                "A fullscreen window covering the monitor bounds is detected even with caption and zoomed flags when work area is reserved");
            Check(!DesktopPlacement.IsFullscreenBounds(fullBounds, fullBounds, fullBounds, true, true, false),
                "A normal maximized captioned window is not misclassified as fullscreen when work area matches monitor bounds");
            Check(!DesktopPlacement.IsFullscreenBounds(fullBounds, fullBounds, fullBounds, false, true, false)
                && !DesktopPlacement.IsFullscreenBounds(fullBounds, fullBounds, new Rect(0, 0, 1680, 1117), true, true, false),
                "Captioned full-work-area windows and DPI auto-hide edge slivers are not misclassified as fullscreen");
            Check(DesktopPlacement.IsShellOverlayWindow("Windows.UI.Core.CoreWindow", "TextInputHost")
                && DesktopPlacement.IsShellOverlayWindow("Windows.UI.Core.CoreWindow", "StartMenuExperienceHost")
                && !DesktopPlacement.IsShellOverlayWindow("Chrome_WidgetWin_1", "brave"),
                "Windows shell input and overlay hosts are excluded from fullscreen suppression");
            Check(DesktopPlacement.IsFullscreenBounds(fullBounds, fullBounds, fullBounds, false, false, false)
                && DesktopPlacement.IsFullscreenBounds(fullBounds, fullBounds, fullBounds, true, true, true),
                "Borderless and shell-reported fullscreen windows remain detected after work area release");

            var adapterId = Guid.NewGuid();
            var ssidBytes = new byte[32];
            System.Text.Encoding.UTF8.GetBytes("MorfNet").CopyTo(ssidBytes, 0);
            var ssid = new TaskbarWifi.Ssid { Length = 7, Bytes = ssidBytes };
            var dupConnected = new TaskbarWifi.Network { Adapter = adapterId, Data = new TaskbarWifi.AvailableNetwork { Ssid = ssid, Signal = 78, Flags = 3 } };
            var dupBeacon = new TaskbarWifi.Network { Adapter = adapterId, Data = new TaskbarWifi.AvailableNetwork { Ssid = ssid, Signal = 92, Flags = 0 } };
            var dedupedWifi = TaskbarWifi.Deduplicate(new[] { dupBeacon, dupConnected });
            var securedTwin = new TaskbarWifi.Network { Adapter = adapterId, Data = new TaskbarWifi.AvailableNetwork
                { Ssid = ssid, Secure = true, Auth = 7, Cipher = 4 } };
            Check(TaskbarWifi.Deduplicate(new[] { dupBeacon, securedTwin }).Count == 2,
                "Wi-Fi keeps open and secured networks with the same SSID distinct");
            var unknownByteA = new TaskbarWifi.Network { Adapter = adapterId, Data = new TaskbarWifi.AvailableNetwork
                { Ssid = new TaskbarWifi.Ssid { Bytes = new byte[] { 0xFF }, Length = 1 } } };
            var unknownByteB = new TaskbarWifi.Network { Adapter = adapterId, Data = new TaskbarWifi.AvailableNetwork
                { Ssid = new TaskbarWifi.Ssid { Bytes = new byte[] { 0xFE }, Length = 1 } } };
            Check(unknownByteA.Name == unknownByteB.Name && TaskbarWifi.Deduplicate(new[] { unknownByteA, unknownByteB }).Count == 2,
                "Wi-Fi distinguishes raw SSIDs that decode to the same display text");
            string manualProfile = TaskbarWifi.ProtectedNetworkProfile(securedTwin, "example<&", false);
            string autoProfile = TaskbarWifi.ProtectedNetworkProfile(securedTwin, "example<&", true);
            Check(manualProfile.Contains("<connectionMode>manual</connectionMode>")
                && autoProfile.Contains("<connectionMode>auto</connectionMode>")
                && manualProfile.Contains("<keyMaterial>example&lt;&amp;</keyMaterial>"),
                "Wi-Fi profile XML escapes credentials and selects the requested connection mode");
            Check(dedupedWifi.Count == 1 && dedupedWifi[0].IsConnected,
                "Wi-Fi list deduplicates identical SSIDs on the same adapter and preserves the connected entry");

            Check(TaskbarQuickSettingsWindow.DisplayTopologyLabel(1) == "Tek ekran"
                && TaskbarQuickSettingsWindow.DisplayTopologyLabel(4) == "Genişlet",
                "Project tile maps Windows display topologies to concise Turkish labels");
            Check(!new WidgetSettings().TaskbarUseNativeFlyouts,
                "Morf taskbar defaults to independent Morf glass panels instead of Windows taskbar flyouts");

            var island = CreateIsland((_, __, ___) => false);
            try
            {
                Check(!island.Topmost && !island.ShowActivated, "Taskbar island starts at normal z-order without activating");
                var menu = island.CreateControlMenu(new Button(), new Control[0], true);
                Check(menu.Items.OfType<MenuItem>().Select(item => item.Header).SequenceEqual(new[] { "Görev Yöneticisi", "Görev çubuğu ayarları" }),
                    "Taskbar context menu exposes both Windows commands first");
                var appMenu = island.CreateControlMenu(new Button(), new Control[] { new MenuItem { Header = "Pencereyi kapat" } }, false);
                var position = appMenu.CustomPopupPlacementCallback(new Size(200, 90), new Size(40, 38), new Point())[0].Point;
                Check(appMenu.Items.Count == 1 && position == new Point(-80, -97),
                    "The app menu keeps only app commands and centers over its icon");
                var startItems = island.StartContextItems().OfType<MenuItem>().ToArray();
                Check(startItems.Length == 18 && Equals(startItems[0].Header, "Yüklü uygulamalar")
                    && Equals(startItems.Last().Header, "Masaüstü")
                    && startItems.Single(item => item.HasItems).Items.OfType<MenuItem>().Any(item => Equals(item.Header, "Oturumu kapat")),
                    "Start context builds the Morf power-user menu and its power submenu");
                var hint = TaskbarIslandWindow.PlaceTooltip(new ToolTip(), new Button());
                Check(hint.CustomPopupPlacementCallback(new Size(100, 22), new Size(20, 33), new Point())[0].Point == new Point(-40, -30),
                    "Taskbar tooltips are horizontally centered and separated from their anchor");
                Check(!TaskbarWindows.Activate(new TaskbarEntry()), "A stale taskbar window is rejected without trying to activate it");
                var trayBtn = (Button)typeof(TaskbarIslandWindow).GetField("trayOverflowButton", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(island);
                var quickBtnCheck = (Button)typeof(TaskbarIslandWindow).GetField("quickSettingsButton", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(island);
                var quickPanel = (StackPanel)quickBtnCheck.Content;
                var volAnchor = (Border)typeof(TaskbarIslandWindow).GetField("volumeAnchor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(island);
                var brightAnchor = (Border)typeof(TaskbarIslandWindow).GetField("brightnessAnchor", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(island);
                Check(quickPanel.Children.IndexOf(brightAnchor) == quickPanel.Children.IndexOf(volAnchor) + 1,
                    "Taskbar brightness icon sits immediately to the right of the volume icon");
                var trayReqField = typeof(TaskbarIslandWindow).GetField("trayRequest", BindingFlags.Instance | BindingFlags.NonPublic);
                using (var activeTrayRequest = new System.Threading.CancellationTokenSource())
                {
                    trayReqField.SetValue(island, activeTrayRequest);
                    try
                    {
                        trayBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(!activeTrayRequest.IsCancellationRequested && ReferenceEquals(trayReqField.GetValue(island), activeTrayRequest),
                            "Repeated hidden-icon clicks let an in-flight Explorer tray read finish instead of cancelling it");
                    }
                    finally { trayReqField.SetValue(island, null); }
                }
            }
            finally { island.Close(); }
        }

        internal static async Task RunNativeAsync(string output)
        {
            var island = CreateIsland((_, __, ___) => false);
            try
            {
                IntPtr before = GetForegroundWindow();
                island.SetAvailable(true);
                IntPtr handle = new WindowInteropHelper(island).Handle;
                Check(island.IsVisible && handle != IntPtr.Zero && (GetWindowLong(handle, -20) & 8) == 0, "The visible native taskbar island stays in the normal z-order band");
                Check((GetWindowLong(handle, -20) & 0x80) != 0, "Taskbar island identifies itself to Windows as a tool window");
                Check(GetForegroundWindow() == before, "Showing the native taskbar island preserves foreground focus");
                island.SetAvailable(true, true);
                Check(!island.IsVisible, "Full-screen suppression hides the bar without disabling its tracker");
                island.SetAvailable(true, false);
                Check(island.IsVisible && handle == new WindowInteropHelper(island).Handle && GetForegroundWindow() == before,
                    "Leaving full screen restores the same native bar without activating it");
                Check(!Descendants(island).OfType<Button>().Any(button => Equals(button.ToolTip, "Morf Ayarları")),
                    "The taskbar has no fixed Morf settings button");
                var quickBtn = Descendants(island).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Hızlı Ayarlar");
                Check(quickBtn.ToolTip == null, "Quick Settings exposes individual icon hints without a generic cluster tooltip");
                Check(quickBtn.Template != null && !quickBtn.Template.Triggers.OfType<Trigger>().Any(trigger => trigger.Property == UIElement.IsKeyboardFocusedProperty),
                    "Taskbar buttons do not paint an IsKeyboardFocused border frame on mouse click");
                Check(!quickBtn.Template.Triggers.OfType<Trigger>().SelectMany(trigger => trigger.Setters.OfType<Setter>())
                    .Any(setter => setter.Property == UIElement.RenderTransformProperty),
                    "Taskbar hover keeps app and status icons still");
                var hwndSource = HwndSource.FromHwnd(handle);
                using (var trackedPlacement = new DesktopPlacement(island, hwndSource, true))
                    Check(trackedPlacement.TrackFullscreen, "DesktopPlacement initializes cleanly when fullscreen tracking starts enabled");
                var subscription = new TaskbarAppBar();
                var workBefore = MonitorCatalog.Resolve("", MonitorCatalog.All()).Work;
                try
                {
                    subscription.Subscribe(handle, RegisterWindowMessage("MorfTaskbarCheckNotification"), false);
                    Check(MonitorCatalog.Resolve("", MonitorCatalog.All()).Work == workBefore,
                        "Fullscreen notification subscription leaves the maximized window work area untouched");
                }
                finally { subscription.Release(); }
                await VerifyHiddenStatusAsync(island, output);
                await VerifyNetworkRefreshAsync();
                island.SetAvailable(false);
                Check(!island.IsVisible, "Taskbar suppression hides the isolated WPF window");
                VerifyWindowsTaskbarStatus();
                VerifyDesktopThumbnail();
                island.SetAvailable(true);
                island.RevealFromShortcut();
                Check(island.IsVisible, "The tray click fixture reveals the smart-hidden taskbar before pressing its button");
                var trayButton = Descendants(island).OfType<Button>().Single(button => Equals(button.ToolTip, "Gizli simgeleri göster")
                    || AutomationProperties.GetName(button) == "Gizli simgeleri göster");
                trayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var fields = BindingFlags.Instance | BindingFlags.NonPublic;
                var request = typeof(TaskbarIslandWindow).GetField("trayRequest", fields);
                for (int attempt = 0; attempt < 100 && request.GetValue(island) != null; attempt++) await Task.Delay(50);
                var panel = (TaskbarTrayWindow)typeof(TaskbarIslandWindow).GetField("trayPanel", fields).GetValue(island);
                Check(request.GetValue(island) == null && island.IsVisible && panel != null && panel.IsVisible,
                    "Clicking hidden icons completes the normal tray flow with the Morf bar and icon panel visible"
                    + " (request=" + (request.GetValue(island) != null) + ", bar=" + island.IsVisible
                    + ", panel=" + (panel == null ? "none" : panel.IsVisible.ToString()) + ", fullscreen=" + typeof(TaskbarIslandWindow).GetProperty("InFullscreen", fields).GetValue(island, null)
                    + ", closed=" + typeof(TaskbarIslandWindow).GetField("closed", fields).GetValue(island)
                    + ", tracker=" + (typeof(TaskbarIslandWindow).GetField("tracker", fields).GetValue(island) != null) + ")");
                Capture(panel, Path.Combine(output, "live-hidden-tray.png"));
                panel.Dismiss();
            }
            finally { island.Close(); }
        }

        private static async Task VerifyHiddenStatusAsync(TaskbarIslandWindow island, string output)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(TaskbarIslandWindow);
            var overlap = type.GetField("foregroundOverlaps", fields);
            var visibility = type.GetMethod("ApplyAutoHideVisibility", fields);
            var settings = new WidgetSettings { TaskbarHiddenStatus = true };
            island.ApplySurface(settings);
            var foreground = GetForegroundWindow();
            overlap.SetValue(island, true);
            var requestField = type.GetField("trayRequest", fields);
            using (var request = new System.Threading.CancellationTokenSource())
            {
                requestField.SetValue(island, request);
                try
                {
                    visibility.Invoke(island, null);
                    Check(island.IsVisible, "Smart hide keeps the tray anchor visible while Explorer is reading hidden icons");
                }
                finally { requestField.SetValue(island, null); }
            }
            visibility.Invoke(island, null);
            var summary = (TaskbarStatusWindow)type.GetField("statusPeek", fields).GetValue(island);
            Check(!island.IsVisible && summary != null && summary.IsVisible && GetForegroundWindow() == foreground,
                "A covered taskbar automatically shows its non-activating summary without edge input");
            var source = new WindowInteropHelper(summary).Handle;
            Check((GetWindowLong(source, -20) & 0x08000020) == 0x08000020 && !summary.IsHitTestVisible,
                "The smart-hide summary allows interaction with the foreground application beneath it");

            await Task.Delay(190);
            var summaryType = typeof(TaskbarStatusWindow);
            summaryType.GetMethod("SetNetwork", fields).Invoke(summary, new object[] { new TaskbarNetwork { Wifi = true, Bars = 2 } });
            summary.UpdateLayout();
            var surface = (Grid)summary.Content;
            var clock = (TextBlock)summaryType.GetField("statusClock", fields).GetValue(summary);
            var wifi = (System.Windows.Shapes.Path[])summaryType.GetField("statusWifiBars", fields).GetValue(summary);
            var battery = (System.Windows.Shapes.Path)summaryType.GetField("statusPower", fields).GetValue(summary);
            Check(wifi.Count(bar => bar.Opacity == 1) == 2 && wifi.All(bar => bar.IsVisible),
                "The summary shows two highlighted Wi-Fi arcs for a two-bar signal (lit "
                + wifi.Count(bar => bar.Opacity == 1) + ", visible " + wifi.Count(bar => bar.IsVisible)
                + ", summary active " + summary.Active + ", bar visible " + island.IsVisible
                + ", foreground overlap " + overlap.GetValue(island) + ")");
            double center = clock.TranslatePoint(new Point(clock.ActualWidth / 2, 0), surface).X;
            Check(Math.Abs(center - surface.ActualWidth / 2) <= 1 && surface.Background == null && surface.Children.Count == 3,
                "Three separate status items share no background and the clock is centered");
            var updateBattery = summaryType.GetMethod("UpdateHiddenBatteryNumber", fields);
            updateBattery.Invoke(summary, new object[] { "82", true });
            var chargingLabel = (GeometryGroup)battery.Data;
            Check(chargingLabel.Children.Count == 2 && chargingLabel.Children[0].Bounds.Right < chargingLabel.Children[1].Bounds.Left
                && Math.Abs(chargingLabel.Bounds.Left + chargingLabel.Bounds.Width / 2 - 13) < 0.01,
                "The plugged-in battery keeps its digits and centers them with the lightning symbol");
            updateBattery.Invoke(summary, new object[] { "82", false });
            var ink = battery.Data.Bounds;
            Check(Math.Abs(ink.Left + ink.Width / 2 - 13) < 0.01 && Math.Abs(ink.Top + ink.Height / 2 - 8) < 0.01,
                "The visible battery digits are optically centered in the battery outline");
            if (!SystemParameters.HighContrast) await VerifyHiddenStatusContrastAsync(summary);
            Capture(summary, Path.Combine(output, "hidden-status.png"));

            overlap.SetValue(island, false);
            visibility.Invoke(island, null);
            Check(island.IsVisible, "The bar is restored while the summary exits");
            if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
                Check(summary.IsVisible && surface.HasAnimatedProperties, "The summary fades when the full bar returns");
            await Task.Delay(210);
            Check(!summary.IsVisible, "The summary is hidden after the bar transition completes");
            overlap.SetValue(island, true);
            visibility.Invoke(island, null);
            island.SetAvailable(true, true);
            Check(!summary.IsVisible && !island.IsVisible, "True fullscreen immediately hides both the summary and the bar");
            island.SetAvailable(true, false);
        }

        private static Task VerifyNetworkRefreshAsync()
        {
            var oldWifi = new TaskCompletionSource<TaskbarNetwork>();
            var ethernet = new TaskCompletionSource<TaskbarNetwork>();
            int reads = 0;
            var summary = new TaskbarStatusWindow(() => ++reads == 1 ? oldWifi.Task : ethernet.Task);
            try
            {
                var anchor = new Rect(20, 100, 200, 32);
                summary.Present(anchor, 1);
                summary.Dismiss();
                summary.Present(anchor, 1);

                oldWifi.SetResult(new TaskbarNetwork { Wifi = true, Online = true, Bars = 2 });
                var connection = (FrameworkElement)typeof(TaskbarStatusWindow)
                    .GetField("statusConnection", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(summary);
                Check(reads == 2 && !AutomationProperties.GetName(connection).StartsWith("Wi-Fi", StringComparison.Ordinal),
                    "A previous summary session cannot show stale Wi-Fi after the device changed");
                ethernet.SetResult(new TaskbarNetwork { Ethernet = true, Online = true });
                Check(AutomationProperties.GetName(connection) == "Ethernet", "The reopened summary shows the new Ethernet connection");
            }
            finally { summary.Close(); }
            return Task.CompletedTask;
        }

        private static async Task VerifyHiddenStatusContrastAsync(TaskbarStatusWindow summary)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var monitor = MonitorCatalog.Resolve("", MonitorCatalog.All());
            var pixels = typeof(TaskbarStatusWindow).GetField("pixels", fields);
            var original = (Rect)pixels.GetValue(summary);
            double padding = 4 * monitor.Scale;
            // Keep this fixture away from the installed Morf summary at the screen edge.
            summary.Present(new Rect(monitor.Bounds.Left + monitor.Bounds.Width / 4,
                monitor.Bounds.Top + monitor.Bounds.Height / 2, original.Width, original.Height + padding), monitor.Scale);
            var bounds = (Rect)pixels.GetValue(summary);
            var backdrop = new Grid();
            var backdropParts = new[] { new Border { Background = Brushes.White }, new Border { Background = Brushes.Black },
                new Border { Background = Brushes.White } };
            for (int index = 0; index < backdropParts.Length; index++)
            {
                backdrop.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(backdropParts[index], index);
                backdrop.Children.Add(backdropParts[index]);
            }
            var fixture = new Window { Content = backdrop, ShowActivated = false, ShowInTaskbar = false, Topmost = true,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual,
                Width = bounds.Width / monitor.Scale, Height = bounds.Height / monitor.Scale,
                Left = bounds.Left / monitor.Scale, Top = bounds.Top / monitor.Scale };
            try
            {
                fixture.Show();
                SetWindowPos(new WindowInteropHelper(fixture).Handle, new WindowInteropHelper(summary).Handle,
                    (int)bounds.Left, (int)bounds.Top, (int)Math.Round(bounds.Width), (int)Math.Round(bounds.Height), 0x0010);
                var inks = (SolidColorBrush[])typeof(TaskbarStatusWindow).GetField("statusInks", fields).GetValue(summary);
                await Task.Delay(70);
                summary.RefreshContrast();
                for (int attempt = 0; attempt < 20 && (inks[0].Color != Colors.Black || inks[1].Color != Colors.White || inks[2].Color != Colors.Black); attempt++)
                    await Task.Delay(30);
                Check(inks[0].Color == Colors.Black && inks[1].Color == Colors.White && inks[2].Color == Colors.Black,
                    "Native backdrop sampling picks dark, light and dark ink independently over a split white and black window (ink "
                    + string.Join(",", inks.Select(ink => ink.Color.ToString())) + "; luminance "
                    + string.Join(",", TaskbarStatusContrast.Read(bounds).Select(value => value.ToString())) + ")");
                backdropParts[0].Background = backdropParts[2].Background = Brushes.Black;
                backdropParts[1].Background = Brushes.White;
                await Task.Delay(70);
                summary.RefreshContrast();
                for (int attempt = 0; attempt < 20 && (inks[0].Color != Colors.White || inks[1].Color != Colors.Black || inks[2].Color != Colors.White); attempt++)
                    await Task.Delay(30);
                Check(inks[0].Color == Colors.White && inks[1].Color == Colors.Black && inks[2].Color == Colors.White,
                    "Recoloring the native window reverses all three independent foreground colors (ink "
                    + string.Join(",", inks.Select(ink => ink.Color.ToString())) + "; luminance "
                    + string.Join(",", TaskbarStatusContrast.Read(bounds).Select(value => value.ToString())) + ")");

                var clockBackground = new Grid { Background = Brushes.White };
                clockBackground.Children.Add(new Border { Background = Brushes.Black, Height = 4, VerticalAlignment = VerticalAlignment.Top });
                clockBackground.Children.Add(new Border { Background = Brushes.Black, Height = 4, VerticalAlignment = VerticalAlignment.Bottom });
                backdropParts[1].Child = clockBackground;
                await Task.Delay(70);
                var surface = (Grid)summary.Content;
                var testInk = new Border { Background = Brushes.Black, Width = 26, Height = 12,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(testInk, 1);
                surface.Children.Add(testInk);
                try
                {
                    await Task.Delay(70);
                    var sampled = TaskbarStatusContrast.Read(bounds);
                    Check(sampled[1].HasValue && sampled[1].Value > 0.9,
                        "Contrast sees the light background beside the clock despite dark ink and edge rules");
                }
                finally { surface.Children.Remove(testInk); }
                Check(TaskbarStatusContrast.UseDarkInk(0.18, true, false) && !TaskbarStatusContrast.UseDarkInk(0.18, false, true)
                    && TaskbarStatusContrast.UseDarkInk(0.30, false, false) && !TaskbarStatusContrast.UseDarkInk(0.08, true, true),
                    "Mid-gray readings retain the last ink while clear background changes still switch contrast");
            }
            finally { fixture.Close(); summary.Present(new Rect(original.Left, original.Top, original.Width, original.Height + padding), monitor.Scale); }
        }

        private static void VerifyWindowsTaskbarStatus()
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var monitor = MonitorCatalog.Resolve("", MonitorCatalog.All());
            var screen = monitor.Bounds;
            var hidden = new Rect(screen.Left, screen.Bottom - 2 * monitor.Scale, screen.Width, 42 * monitor.Scale);
            var shown = new Rect(screen.Left, screen.Bottom - 42 * monitor.Scale, screen.Width, 42 * monitor.Scale);
            Check(WindowsTaskbarStatus.IsHidden(hidden, screen, monitor.Scale) && !WindowsTaskbarStatus.IsHidden(shown, screen, monitor.Scale)
                && !WindowsTaskbarStatus.IsHidden(Rect.Empty, screen, monitor.Scale),
                "Windows taskbar geometry distinguishes the thin hidden edge, a revealed bar and an unknown window");
            Check(WindowsTaskbarStatus.IsHidden(new Rect(-1920, -2, 1920, 60), new Rect(-1920, -1080, 1920, 1080), 1.5),
                "Windows taskbar geometry handles a scaled display with negative coordinates");

            var stateBefore = TaskbarAutoHideSession.IsWindowsAutoHideEnabled();
            var workBefore = monitor.Work;
            var settings = new WidgetSettings { WindowsTaskbarHiddenStatus = true };
            var feature = new TaskbarIslandFeature(null, null, null, null, null);
            var native = typeof(TaskbarIslandFeature).GetField("windowsStatus", fields);
            try
            {
                feature.ApplySurface(settings);
                var watcher = (WindowsTaskbarStatus)native.GetValue(feature);
                Check(watcher != null && !feature.Enabled && !feature.ReplacementActive,
                    "Windows-only mode starts a summary watcher without creating a Morf taskbar replacement");
                Check(TaskbarAutoHideSession.IsWindowsAutoHideEnabled() == stateBefore
                    && MonitorCatalog.Resolve("", MonitorCatalog.All()).Work == workBefore,
                    "The Windows summary watcher leaves the native auto-hide setting and work area intact");

                var watcherType = typeof(WindowsTaskbarStatus);
                var update = watcherType.GetMethod("ApplyVisibility", fields);
                var summaryField = watcherType.GetField("summary", fields);
                feature.SetAvailable(true, false);
                ((System.Windows.Threading.DispatcherTimer)watcherType.GetField("refresh", fields).GetValue(watcher)).Stop();
                update.Invoke(watcher, new object[] { monitor, false, hidden });
                Check(summaryField.GetValue(watcher) == null, "A hidden-looking taskbar does not show an overlay with Windows auto-hide disabled");
                update.Invoke(watcher, new object[] { monitor, true, hidden });
                var summary = (TaskbarStatusWindow)summaryField.GetValue(watcher);
                Check(summary != null && summary.Active, "Windows auto-hide presents the shared summary when only the edge is visible");
                var taskbarFixture = new Window { ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = shown.Left / monitor.Scale, Top = shown.Top / monitor.Scale,
                    Width = shown.Width / monitor.Scale, Height = shown.Height / monitor.Scale };
                try
                {
                    taskbarFixture.Show();
                    var taskbarHandle = new WindowInteropHelper(taskbarFixture).Handle;
                    SetWindowPos(taskbarHandle, IntPtr.Zero, (int)shown.Left, (int)shown.Top,
                        (int)shown.Width, (int)shown.Height, 0x0014);
                    watcherType.GetField("taskbar", fields).SetValue(watcher, taskbarHandle);
                    watcherType.GetField("activeMonitor", fields).SetValue(watcher, monitor);
                    watcherType.GetMethod("OnWinEvent", fields).Invoke(watcher, new object[] { IntPtr.Zero, 0x800Bu, taskbarHandle, 0, 0, 0u, 0u });
                    Check(!summary.IsVisible, "The Windows taskbar location event hides the summary immediately, before the queued refresh");
                }
                finally { taskbarFixture.Close(); }
                update.Invoke(watcher, new object[] { monitor, true, hidden });
                update.Invoke(watcher, new object[] { monitor, true, shown });
                Check(!summary.IsVisible, "Geometry refresh also clears the summary immediately when the Windows taskbar is revealed");
                update.Invoke(watcher, new object[] { monitor, true, hidden });
                feature.SetAvailable(true, true);
                Check(!summary.IsVisible, "Fullscreen suppression immediately hides the Windows summary");
                settings.TaskbarIsland = true;
                feature.ApplySurface(settings);
                Check(native.GetValue(feature) == null && settings.WindowsTaskbarHiddenStatus,
                    "Selecting Morf Taskbar Island stops the Windows watcher and keeps its saved preference");
            }
            finally
            {
                settings.WindowsTaskbarHiddenStatus = false;
                feature.ApplySurface(settings);
            }
        }

        private static void VerifyDesktopThumbnail()
        {
            var sample = new Window { Title = "Morf test thumbnail source", Width = 270, Height = 160, ShowActivated = false,
                Background = Brushes.SteelBlue };
            var preview = new TaskbarPreviewWindow();
            try
            {
                sample.Show();
                var monitor = MonitorCatalog.Resolve("", MonitorCatalog.All());
                var work = monitor.Work;
                var anchor = new TaskbarPanelPlacement(work, new Rect(work.Left + work.Width / 2, work.Bottom, 40, 40), monitor.Scale, false, centered: true);
                var entry = new TaskbarEntry { Handle = new WindowInteropHelper(sample).Handle,
                    ProcessId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id, Title = sample.Title };
                Point testWindow = sample.PointToScreen(new Point(40, 40));
                Check(TaskbarWindows.OverlapsTaskbar(entry.Handle, new Rect(testWindow, new Size(25, 25)))
                    && !TaskbarWindows.OverlapsTaskbar(entry.Handle, new Rect(testWindow.X, testWindow.Y + 300, 25, 25)),
                    "Smart hide detects overlap against the actual native window frame");
                IntPtr before = GetForegroundWindow();
                TaskbarEntry clicked = null, closed = null;
                preview.ShowAt(anchor, new[] { entry }, null, selected => clicked = selected, selected => closed = selected);
                Check(preview.IsVisible && preview.LiveCount == 1 && GetForegroundWindow() == before && !preview.Pinned,
                    "DWM registers a live desktop thumbnail without stealing focus");
                Descendants(preview).OfType<Button>().Single(button => Equals(AutomationProperties.GetName(button), entry.Title))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(clicked == entry, "Clicking a thumbnail selects precisely its source window");
                Descendants(preview).OfType<Button>().Single(button => Equals(button.Content, "×"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(closed == entry, "The thumbnail close button targets its own window");
                preview.PromoteToPinned("sample-slot");
                Check(preview.Pinned && preview.Topmost, "Promoting a multi-window preview enters interactive topmost pinned mode");
                var minimizedEntry = new TaskbarEntry { Handle = entry.Handle, ProcessId = entry.ProcessId, Title = "Küçültülmüş Pencere", Minimized = true };
                preview.ShowAt(anchor, new[] { minimizedEntry }, null, selected => clicked = selected, selected => closed = selected, pinned: true, slotKey: "sample-slot");
                Check(preview.Pinned && Descendants(preview).OfType<TextBlock>().Any(tb => tb.Text == "Küçültülmüş"),
                    "Pinned preview displays a clear placeholder card for minimized windows");
                sample.Close();
                Check(!preview.UpdateEntries(new TaskbarEntry[0]), "A disappeared source invalidates its preview");
                preview.Dismiss();
                Check(preview.LiveCount == 0 && !preview.IsVisible && preview.RecentlyClosedFor("sample-slot"),
                    "Dismissing the preview releases the native thumbnail and records toggle cooldown");
            }
            finally { preview.Close(); if (sample.IsVisible) sample.Close(); }
        }

        internal static async Task RunPanelsAsync(string output)
        {
            Console.WriteLine("OS " + Environment.OSVersion.VersionString + "; native WPF panels and read-only Windows providers");
            var apps = await Task.Run(() => TaskbarPins.LoadStartMenuApps());
            Check(apps.Any(app => app.LaunchPath.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)),
                "Start loads the live Windows application catalog, including AppsFolder launch targets");
            var liveStart = await TaskbarStartLayout.ReadAsync(apps);
            if (liveStart != null)
                Check(liveStart.All(app => app != null && !string.IsNullOrEmpty(app.LaunchPath)),
                    "Windows exports real Start pins and every resolved item has a launch target (" + liveStart.Count + " resolved)");
            else Console.WriteLine("UNVERIFIED Windows Start export was unavailable");
            var picture = await TaskbarAccountPicture.ReadAsync();
            if (picture != null) Check(picture.PixelWidth > 0 && picture.PixelHeight > 0, "Windows exposes the real account picture");
            else Console.WriteLine("UNVERIFIED Windows did not expose an account picture to this runtime");
            Check(Directory.Exists(TaskbarPins.DownloadsPath()), "The Downloads shortcut resolves the current Windows known folder");
            var light = await TaskbarBrightness.ReadAsync();
            if (light.HasValue)
                Check(light >= 0 && light <= 100, "Windows exposes valid internal display brightness");
            else
                Console.WriteLine("UNVERIFIED No internal brightness provider was readable");
            var volume = await new SystemVolume().ReadAsync();
            if (volume.Available)
                Check(volume.Level >= 0 && volume.Level <= 1, "Windows exposes a valid system volume endpoint");
            else
                Console.WriteLine("UNVERIFIED No system audio endpoint was readable");

            var monitor = MonitorCatalog.Resolve("", MonitorCatalog.All());
            var work = monitor.Work;
            var first = new TaskbarPanelPlacement(work, new Rect(work.Left + work.Width / 4, work.Bottom - 8, 46, 40), monitor.Scale, false);
            var end = new TaskbarPanelPlacement(work, new Rect(work.Left + work.Width * .7, work.Bottom - 8, 100, 40), monitor.Scale, true);
            var fixtures = apps.Where(app => app.Name.IndexOf("Visual Studio Code", StringComparison.OrdinalIgnoreCase) >= 0
                || app.Name == "WhatsApp" || app.Name == "Terminal" || app.Name == "Steam" || app.Name == "Brave" || app.Name == "Not Defteri").ToList();
            var settings = new WidgetSettings { WindowsNotifications = true, NotificationContent = false };
            var listener = new AppNotificationListener(Application.Current.Dispatcher);
            var time = DateTimeOffset.Now;
            var sample = AppMessage.Create(123, time, new[] { "Test private title", "Test private body" }, "Example.App", "Örnek uygulama");
            typeof(AppNotificationListener).GetField("centerMessages", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(listener, new[] { sample });
            var start = new TaskbarStartMenuWindow(() => fixtures, _ => { }, () => { }, _ => Task.FromResult(liveStart ?? fixtures));
            int requestedBrightness = -1;
            string orderPath = Path.Combine(output, "quick-settings-order.settings");
            var quick = new TaskbarQuickSettingsWindow(() => null, openMixer: () => { }, readBrightness: () => Task.FromResult<int?>(5),
                writeBrightness: value =>
                {
                    requestedBrightness = value;
                    return Task.FromResult<int?>(value > 0 ? (int?)value : null);
                }, saveTileOrder: () => settings.Save(orderPath));
            var calendar = new TaskbarCalendarWindow(listener, null);
            var tray = new TaskbarTrayWindow();
            try
            {
                start.ApplySurface(settings); start.ToggleAt(first, false); start.UpdateLayout();
                Check(start.IsVisible && start.Topmost, "Morf Start opens above PiP and normal windows as an anchored topmost WPF panel");
                var search = Descendants(start).OfType<TextBox>().Single();
                Check(FocusManager.GetFocusedElement(start) == search, "Opening Start from its normal button focuses search for the first keystroke");
                int expectedIcons = Math.Max(1, (liveStart ?? fixtures).Count);
                for (int attempt = 0; attempt < 35 && (Descendants(start).OfType<Image>().Count(icon => icon.Source != null) < expectedIcons
                    || picture != null && !Descendants(start).OfType<Border>().Any(border => border.Background is ImageBrush)); attempt++)
                    await Task.Delay(40);
                Check(Descendants(start).OfType<Image>().Any(icon => icon.Source != null), "Morf Start renders real Windows Shell icons");
                start.UpdateLayout();
                Check(Descendants(start).OfType<Button>().Any(button => Equals(button.ToolTip, "Morf Ayarları")
                    && button.Content is Image && ((Image)button.Content).Source == BrandAssets.HeaderLogo)
                    && Descendants(start).OfType<Button>().Any(button => Equals(button.ToolTip, "Windows Ayarları")
                        && button.Content is TextBlock && ((TextBlock)button.Content).Text == "\uE713"),
                    "Start uses the Morf logo and the shared Windows settings glyph");
                Capture(start, Path.Combine(output, "start.png"));
                var startPinSample = new TaskbarPinItem { Key = "test:intel", Name = "Intel Graphics", LaunchPath = @"shell:AppsFolder\Intel!App" };
                start.ToggleStartPin(startPinSample);
                Check(start.IsStartPinned(startPinSample),
                    "Start pin management adds a pin immediately and tracks its pinned state");
                start.ToggleStartPin(startPinSample);
                Check(!start.IsStartPinned(startPinSample),
                    "Toggling an existing Start pin removes it cleanly");
                var power = Descendants(start).OfType<Button>().Single(button => Equals(button.ToolTip, "Güç seçenekleri"));
                power.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var powerMenu = (ContextMenu)typeof(TaskbarStartMenuWindow).GetField("activeMenu", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(start);
                var options = TaskbarPower.Read();
                var powerNames = powerMenu == null ? new string[0] : powerMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetName).ToArray();
                Check((powerMenu == null || powerMenu.PlacementTarget == power)
                    && powerNames.Contains("Hazırda beklet") == options.Hibernate && powerNames.Contains("Uyku") == options.Sleep
                    && powerNames.Contains("Kapat") == options.Power && powerNames.Contains("Yeniden başlat") == options.Power,
                    "Start power actions match Windows capabilities and flyout policy");
                Console.WriteLine("Windows power menu: " + string.Join(", ", powerNames));
                start.Dismiss();
                quick.ApplySurface(settings); await quick.ToggleAt(end); quick.UpdateLayout();
                Check(quick.IsVisible && Descendants(quick).OfType<TextBlock>().Any(label => label.Text == "Bluetooth"), "Morf Quick Settings renders hardware controls");
                Check(!Descendants(quick).OfType<Button>().Any(button => AutomationProperties.GetName(button) == "Oynat veya duraklat"),
                    "Quick Settings keeps media controls in the island");
                Capture(quick, Path.Combine(output, "quick-settings.png"));
                var tileScroll = Descendants(quick).OfType<ScrollViewer>().Single(view => AutomationProperties.GetAutomationId(view) == "MorfQuickTiles");
                var tileGrid = Descendants(tileScroll).OfType<Grid>().Single(grid => AutomationProperties.GetAutomationId(grid) == "MorfQuickTileGrid");
                var tileButtons = tileGrid.Children.Cast<UIElement>().Select(element => element as Button
                    ?? ((Grid)element).Children.OfType<Button>().First()).ToArray();
                var names = new[] { "Wi-Fi", "Bluetooth", "Uçak modu", "Enerji tasarrufu", "Gece ışığı", "Yayınla", "Yansıt",
                    "Mobil etkin nokta", "Yakın paylaşım", "Erişilebilirlik", "Canlı alt yazı" };
                if (Environment.OSVersion.Version.Build >= 26100) names = names.Concat(new[] { "Renk profili" }).ToArray();
                var lastRow = tileGrid.Children.Cast<UIElement>().Where(tile => Grid.GetRow(tile) == tileGrid.RowDefinitions.Count - 1).ToArray();
                Check(tileButtons.Select(AutomationProperties.GetName).SequenceEqual(names)
                    && Grid.GetColumn(lastRow[0]) == tileGrid.ColumnDefinitions.Count - Grid.GetColumn(lastRow.Last()) - 2
                    && tileButtons.All(button => button.FocusVisualStyle != null)
                    && (quick.MaxHeight < 470 || tileScroll.ScrollableHeight == 0),
                    "Quick Settings shows the platform's control order and centers the last row");
                Check(!Descendants(tileScroll).OfType<ScrollViewer>().Any(view => AutomationProperties.GetAutomationId(view) == "MorfQuickDetailList"),
                    "Quick Settings has a single overview viewport outside the details list");
                Check(Descendants(quick).OfType<Button>().Any(button => AutomationProperties.GetName(button) == "Odak ayarları")
                    && Descendants(quick).OfType<Button>().Any(button => AutomationProperties.GetName(button) == "Windows Ayarları"),
                    "Focus and Windows Settings shortcuts remain visible without a battery");
                var wifiTile = tileButtons.Single(button => AutomationProperties.GetName(button) == "Wi-Fi");
                var bluetoothTile = tileButtons.Single(button => AutomationProperties.GetName(button) == "Bluetooth");
                foreach (var radio in new[] { wifiTile, bluetoothTile })
                {
                    var card = (Grid)radio.Parent;
                    var arrow = card.Children.OfType<Button>().Last();
                    Check(radio.Margin == new Thickness(0) && card.ColumnDefinitions.Count == 0
                        && Math.Abs(radio.ActualWidth - card.ActualWidth) < 1 && arrow.Background == Brushes.Transparent,
                        "The radio toggle and details arrow share a single full-width tile");
                }
                Check(Equals(wifiTile.ContextMenu.Items.OfType<MenuItem>().Single().CommandParameter, "ms-settings:network-wifi")
                    && Equals(bluetoothTile.ContextMenu.Items.OfType<MenuItem>().Single().CommandParameter, "ms-settings:bluetooth")
                    && tileButtons.All(button => button.ContextMenu != null),
                    "Quick Settings tiles route advanced settings through their context menus");
                bluetoothTile.ContextMenu.PlacementTarget = bluetoothTile;
                bluetoothTile.ContextMenu.IsOpen = true;
                await Task.Delay(60);
                Check(quick.IsVisible && bluetoothTile.ContextMenu.IsOpen,
                    "Opening a tile context menu keeps Morf Quick Settings visible");
                bluetoothTile.ContextMenu.IsOpen = false;
                var edit = Descendants(quick).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Kartları düzenle");
                edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var tileType = typeof(TaskbarQuickSettingsWindow);
                const BindingFlags tileFlags = BindingFlags.Instance | BindingFlags.NonPublic;
                tileType.GetMethod("MoveTile", tileFlags).Invoke(quick, new object[] { 0, 2 });
                Check(AutomationProperties.GetAutomationId(tileGrid.Children[2]) == "wifi"
                    && WidgetSettings.Load(orderPath).TaskbarQuickTileOrder.StartsWith("bluetooth,airplane,wifi,", StringComparison.Ordinal),
                    "Reordering a Quick Settings tile updates the grid and persists its ID order");
                quick.UpdateLayout();
                Capture(quick, Path.Combine(output, "quick-settings-edit.png"));
                edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                quick.ApplySurface(WidgetSettings.Load(orderPath));
                Check(AutomationProperties.GetAutomationId(tileGrid.Children[2]) == "wifi",
                    "Refreshing Quick Settings restores the saved tile positions");
                var energy = tileButtons.Single(button => AutomationProperties.GetName(button) == "Enerji tasarrufu");
                energy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                quick.UpdateLayout();
                Check(quick.IsVisible && Descendants(quick).OfType<Button>().Any(button => button.IsVisible
                    && AutomationProperties.GetName(button).StartsWith("Enerji tasarrufu ayarlarını aç", StringComparison.Ordinal)),
                    "Energy Saver opens a Morf status view without opening or invoking the Windows flyout");
                Descendants(quick).OfType<Button>().Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Hızlı Ayarlar'a dön")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var brightness = Descendants(quick).OfType<Slider>().Single(slider => AutomationProperties.GetName(slider) == "Dahili ekran parlaklığı");
                var sound = Descendants(quick).OfType<Slider>().Single(slider => AutomationProperties.GetName(slider) == "Sistem sesi");
                Check(Math.Abs(brightness.ActualWidth - sound.ActualWidth) < 1
                    && Math.Abs(brightness.TranslatePoint(new Point(), quick).X - sound.TranslatePoint(new Point(), quick).X) < 1,
                    "Quick Settings brightness and volume tracks line up with the mixer button present");
                brightness.Value = 0;
                await Task.Delay(300);
                Check(requestedBrightness == 0 && brightness.IsEnabled && brightness.Value == 5,
                    "A rejected zero brightness leaves the slider enabled at the last confirmed level");
                brightness.Value = TaskbarQuickSettingsWindow.WheelValue(brightness.Value, 120, 1);
                await Task.Delay(200);
                Check(requestedBrightness == 6 && brightness.IsEnabled && brightness.Value == 6,
                    "Brightness accepts a 1-by-1 wheel adjustment after a rejected zero");
                var brightnessThumb = Descendants(brightness).OfType<System.Windows.Controls.Primitives.Thumb>().Single();
                brightnessThumb.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0)
                    { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragStartedEvent });
                brightness.Value = 15;
                brightness.Value = 35;
                await Task.Delay(250);
                Check(requestedBrightness == 6, "Dragging the brightness thumb does not write intermediate WMI levels");
                brightnessThumb.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(0, 0, false)
                    { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragCompletedEvent });
                Check(requestedBrightness == 35 && brightness.Value == 35, "Releasing the brightness thumb applies the latest level");
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var quickType = typeof(TaskbarQuickSettingsWindow);
                var deviceAction = quickType.GetField("deviceAction", flags);
                deviceAction.SetValue(quick, true);
                Descendants(quick).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Ses çıkışları")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int attempt = 0; attempt < 20 && !Descendants(quick).OfType<Button>().Any(button => button.IsVisible
                    && AutomationProperties.GetName(button) == "Morf Ses Karıştırıcısı"); attempt++)
                    await Task.Delay(25);
                Check(quick.IsVisible && Descendants(quick).OfType<Button>().Any(button => button.IsVisible
                    && AutomationProperties.GetName(button) == "Morf Ses Karıştırıcısı"),
                    "Quick Settings can show audio outputs and the mixer link while a previous detail action finishes");
                deviceAction.SetValue(quick, false);
                Descendants(quick).OfType<Button>().Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Hızlı Ayarlar'a dön")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Descendants(tileGrid).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Bluetooth ayrıntıları")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                quick.UpdateLayout();
                var toggle = Descendants(quick).OfType<CheckBox>().Single(item => item.IsVisible
                    && AutomationProperties.GetName(item) == "Bluetooth aç veya kapat");
                var list = Descendants(quick).OfType<ScrollViewer>().Single(view => AutomationProperties.GetAutomationId(view) == "MorfQuickDetailList");
                Check(!Descendants(list).Contains(toggle) && list.MaxHeight <= 330
                    && !Descendants(quick).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "Windows Bluetooth Ayarları")),
                    "Clicking the Bluetooth tile opens its detail view with the radio switch inside");
                Capture(quick, Path.Combine(output, "quick-settings-bluetooth.png"));
                Descendants(quick).OfType<Button>().Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Hızlı Ayarlar'a dön")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Descendants(tileGrid).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Wi-Fi ayrıntıları")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                quick.UpdateLayout();
                Check(Descendants(quick).OfType<CheckBox>().Any(item => item.IsVisible && AutomationProperties.GetName(item) == "Wi-Fi aç veya kapat")
                    && !Descendants(quick).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "Windows Wi-Fi Ayarları")),
                    "The Wi-Fi tile opens the Morf panel without an inline Windows settings link");
                Descendants(quick).OfType<Button>().Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Hızlı Ayarlar'a dön")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Descendants(quick).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Yayınla")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                quick.UpdateLayout();
                Check(Descendants(quick).OfType<TextBlock>().Any(label => label.IsVisible && label.Text == "Ekran paylaşımı")
                    && Descendants(quick).OfType<Button>().Any(button => button.IsVisible && AutomationProperties.GetName(button) == "Kablosuz ekran seç")
                    && !Descendants(quick).OfType<Button>().Any(button => button.IsVisible && AutomationProperties.GetName(button).StartsWith("Yalnızca bilgisayar ekranı")),
                    "Screen sharing exposes the Windows receiver picker while display modes stay in Project");
                Capture(quick, Path.Combine(output, "quick-settings-display.png"));
                Descendants(quick).OfType<Button>().Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Hızlı Ayarlar'a dön")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Descendants(quick).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Yansıt")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int attempt = 0; attempt < 20 && !Descendants(quick).OfType<Button>().Any(button => button.IsVisible
                    && AutomationProperties.GetName(button).StartsWith("Yalnızca bilgisayar ekranı")); attempt++)
                    await Task.Delay(25);
                quick.UpdateLayout();
                Check(Descendants(quick).OfType<TextBlock>().Any(label => label.IsVisible && label.Text == "Ekran modu")
                    && Descendants(quick).OfType<Button>().Any(button => button.IsVisible && AutomationProperties.GetName(button).StartsWith("Yalnızca bilgisayar ekranı"))
                    && !Descendants(quick).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "Windows Ekran Ayarları")),
                    "Project tile opens its own Display Mode view separately from Cast");
                Descendants(quick).OfType<Button>().Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Hızlı Ayarlar'a dön")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Descendants(quick).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Erişilebilirlik")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                quick.UpdateLayout();
                Check(Descendants(quick).OfType<TextBlock>().Any(label => label.IsVisible && label.Text == "Büyüteç")
                    && Descendants(quick).OfType<TextBlock>().Any(label => label.IsVisible && label.Text == "Ekran Klavyesi"),
                    "Accessibility tile opens native tools directly without Windows Quick Settings");
                if (Environment.OSVersion.Version.Build >= 26100)
                {
                    Descendants(quick).OfType<Button>().Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Hızlı Ayarlar'a dön")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Descendants(quick).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Renk profili")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    quick.UpdateLayout();
                    Check(Descendants(quick).OfType<TextBlock>().Any(label => label.IsVisible && label.Text == "Renk profili ayarlarını aç"),
                        "Color Profile shows its explicit Settings action without changing the active profile");
                }
                Check(quickType.GetField("volumeWatch", flags).GetValue(quick) != null,
                    "Quick Settings holds its Core Audio watch only within the visible session");
                var otherWindow = new Window { Width = 80, Height = 50, ShowInTaskbar = false };
                try
                {
                    quick.Activate();
                    deviceAction.SetValue(quick, true);
                    otherWindow.Show();
                    if (!quick.IsActive && otherWindow.IsActive)
                    {
                        await Task.Delay(35);
                        Check(quick.IsVisible, "Deactivation lets an in-progress device action finish");
                        deviceAction.SetValue(quick, false);
                        quickType.GetMethod("DismissAfterDeactivation", flags).Invoke(quick, null);
                        Check(!quick.IsVisible, "Quick Settings dismisses after the action when Windows focus moved elsewhere");
                    }
                    else Console.WriteLine("UNVERIFIED Quick Settings deactivation (desktop did not grant activation)");
                }
                finally { deviceAction.SetValue(quick, false); otherWindow.Close(); }
                quick.Dismiss();
                Check(quickType.GetField("volumeWatch", flags).GetValue(quick) == null,
                    "Closing Quick Settings immediately detaches the volume watch from the panel");
                calendar.ApplySurface(settings); calendar.ToggleAt(end); calendar.UpdateLayout();
                var calendarSurface = (Border)typeof(TaskbarCalendarWindow).GetField("surface", flags).GetValue(calendar);
                Check(calendarSurface.CornerRadius == new CornerRadius(TaskbarPanelPlacement.PanelRadius),
                    "Calendar panel uses the unified taskbar panel corner radius");
                var text = Descendants(calendar).OfType<TextBlock>().Select(label => label.Text).ToArray();
                Check(text.Contains("Yeni bildirim") && !text.Contains("Test private title") && !text.Contains("Test private body"),
                    "Notifications and Calendar respects hidden notification content");
                Check(Descendants(calendar).OfType<Image>().Any(), "Notification cards reserve a dedicated application icon");
                Check(Descendants(calendar).OfType<Button>().Any(button => Equals(button.Content, "Bildirim ayarları"))
                    && Descendants(calendar).OfType<Button>().Any(button => Equals(button.Content, "Odak ayarları")),
                    "Calendar panel links directly to Notification and Focus settings without Windows Notification Center");
                var notificationViewport = Descendants(calendar).OfType<ScrollViewer>().Single();
                var dayGrid = Descendants(calendar).OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(grid => grid.Children.Count == 42);
                Check(!Descendants(notificationViewport).Contains(dayGrid) && notificationViewport.ViewportHeight > 0,
                    "Calendar date cells stay outside the notification scroll area");
                Capture(calendar, Path.Combine(output, "notifications-calendar.png"));
                var clear = Descendants(calendar).OfType<Button>().Single(button => Equals(button.Content, "Temizle"));
                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(listener.CenterMessages.Count == 1 && !clear.IsEnabled, "Calendar clear removes local previews without clearing Windows notifications");
                calendar.Dismiss();
                await VerifyTrayCompositorAsync(monitor);
                var trayItem = new TaskbarNativeShell.TrayItem { Name = "Örnek arka plan uygulaması", AutomationId = "SystemTrayIcon" };
                TaskbarNativeShell.TrayItem selected = null;
                var trayPixels = new byte[40 * 40 * 4];
                for (int y = 12; y < 22; y++)
                    for (int x = 23; x < 32; x++) trayPixels[(y * 40 + x) * 4 + 2] = 255;
                trayItem.Icon = TaskbarNativeShell.CropTrayIcon(trayPixels, 160, 40, new Rect(0, 0, 40, 40));
                var center = new byte[4];
                trayItem.Icon.CopyPixels(new Int32Rect(trayItem.Icon.PixelWidth / 2, trayItem.Icon.PixelHeight / 2, 1, 1), center, 4, 0);
                Check(center[2] == 255 && center[3] == 255, "An off-center tray glyph is centered in its transparent canvas");
                tray.ApplySurface(settings);
                tray.ShowAt(end, new[] { trayItem }, item => selected = item, (_, __) => { });
                var traySurface = (Border)typeof(TaskbarTrayWindow).GetField("surface", flags).GetValue(tray);
                Check(traySurface.CornerRadius == new CornerRadius(TaskbarPanelPlacement.PanelRadius),
                    "Hidden tray panel uses the unified taskbar panel corner radius");
                var trayButton = Descendants(tray).OfType<Button>().Single(button => AutomationProperties.GetName(button) == trayItem.Label);
                Check(tray.IsVisible && tray.ItemCount == 1 && trayItem.Icon != null && trayButton.Content is Image,
                    "Morf renders the hidden tray icon as an image tile with an accessible name");
                Capture(tray, Path.Combine(output, "hidden-tray.png"));
                trayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(selected == trayItem, "The tray panel forwards the exact icon identity on selection");
                tray.BeginNativeContext();
                var other = new Window { Width = 80, Height = 50, ShowInTaskbar = false };
                try
                {
                    other.Show();
                    other.Activate();
                    tray.Activate();
                    tray.EndNativeContext(true);
                    other.Activate();
                    await Task.Delay(60);
                    Check(tray.IsVisible, "The hidden-icon panel remains open even when the native context menu claims focus after EndNativeContext returns");
                    tray.BeginNativeContext();
                    other.Activate();
                    tray.EndNativeContext(true);
                    await Task.Delay(60);
                    Check(tray.IsVisible, "The hidden-icon panel remains visible after an immediate menu handoff takes focus");
                }
                finally { other.Close(); tray.EndNativeContext(false); }
                var previewSurfaceCheck = new TaskbarPreviewWindow();
                try
                {
                    Check(ReferenceEquals(previewSurfaceCheck.Background, ThemePalette.Surface)
                        && ((Border)previewSurfaceCheck.Content).CornerRadius == new CornerRadius(TaskbarPanelPlacement.PanelRadius),
                        "Taskbar preview uses opaque ThemePalette.Surface and unified corner radius");
                }
                finally { previewSurfaceCheck.Close(); }
            }
            finally { start.Close(); quick.Close(); calendar.Close(); tray.Close(); listener.Dispose(); }
        }

        private static async Task VerifyTrayCompositorAsync(DisplayMonitor monitor)
        {
            var host = new Window { Width = 80, Height = 40, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual,
                AllowsTransparency = true, Background = Brushes.Transparent };
            host.Left = (monitor.Work.Left + monitor.Work.Width / 2) / monitor.Scale;
            host.Top = (monitor.Work.Top + monitor.Work.Height / 3) / monitor.Scale;
            var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Background = Brushes.DimGray };
            foreach (var brush in new[] { Brushes.OrangeRed, Brushes.DeepSkyBlue })
            {
                var cell = new Grid();
                cell.Children.Add(new Border { Background = brush, Width = 14, Height = 14 });
                tiles.Children.Add(cell);
            }
            host.Content = tiles;
            try
            {
                host.Show();
                await Task.Delay(100);
                var handle = new WindowInteropHelper(host).Handle;
                Rect bounds;
                var pixels = TaskbarNativeShell.CaptureTraySurface(handle, out bounds);
                Check(pixels != null && bounds.Width >= 76, "The tray capture reads the composed surface of a visible layered window");
                double cellWidth = bounds.Width / 2;
                var first = new Rect(bounds.Left, bounds.Top, cellWidth, bounds.Height);
                Check(TaskbarNativeShell.IsTrayCellVisible(handle, first)
                    && !TaskbarNativeShell.IsTrayCellVisible(handle, new Rect(bounds.Right + 2, bounds.Top, cellWidth, bounds.Height)),
                    "Tray pixels are accepted only where the target window owns the icon cell");
                var occluder = new Window { Width = host.Width, Height = host.Height, Left = host.Left, Top = host.Top,
                    ShowInTaskbar = false, ShowActivated = false, Topmost = true, WindowStyle = WindowStyle.None,
                    WindowStartupLocation = WindowStartupLocation.Manual, Background = Brushes.Black };
                try
                {
                    occluder.Show();
                    SetWindowPos(new WindowInteropHelper(occluder).Handle, new IntPtr(-1), (int)bounds.Left, (int)bounds.Top,
                        (int)bounds.Width, (int)bounds.Height, 0x0010);
                    Check(!TaskbarNativeShell.IsTrayCellVisible(handle, first), "Another topmost window can cover the tray icon cells");
                    var foreground = GetForegroundWindow();
                    Check(TaskbarNativeShell.ShowOverflowForCapture(handle, bounds, false)
                        && TaskbarNativeShell.IsTrayCellVisible(handle, first) && GetForegroundWindow() == foreground,
                        "Tray capture raises a covered overflow without taking foreground focus");
                }
                finally { occluder.Close(); }
                var icons = Enumerable.Range(0, 2).Select(index => TaskbarNativeShell.CropTrayIcon(pixels, (int)bounds.Width * 4,
                    (int)bounds.Height, new Rect(cellWidth * index, 0, cellWidth, bounds.Height))).ToArray();
                Check(icons.All(icon => icon != null && icon.IsFrozen), "Neighboring tray cells yield distinct renderable icon images");
                var samples = icons.Select(icon =>
                {
                    var pixel = new byte[4];
                    icon.CopyPixels(new Int32Rect(icon.PixelWidth / 2, icon.PixelHeight / 2, 1, 1), pixel, 4, 0);
                    return pixel;
                }).ToArray();
                Check(samples[0][2] > samples[0][0] && samples[1][0] > samples[1][2],
                    "Captured hidden icons retain their original colors and order");
                if (Environment.OSVersion.Version.Build >= 19041)
                {
                    using (var cover = TaskbarNativeShell.TrayCaptureCover.TryShow(bounds))
                    {
                        Check(cover != null, "The on-demand tray cover can be excluded from desktop capture");
                        await cover.PresentAsync();
                        tiles.Background = Brushes.DarkGreen;
                        await Task.Delay(100);
                        var underCover = TaskbarNativeShell.CaptureTraySurface(handle, out bounds);
                        int pixel = ((int)bounds.Width * ((int)bounds.Height / 2) + (int)bounds.Width / 2) * 4;
                        Check(underCover != null && underCover[pixel + 1] > underCover[pixel + 2]
                            && TaskbarNativeShell.IsTrayCellVisible(handle, first),
                            "Tray capture and hit testing reach the original surface through the cover");
                    }
                }
                host.Hide();
                Check(TaskbarNativeShell.CaptureTraySurface(handle, out bounds) == null,
                    "A hidden native tray cannot capture unrelated content from the desktop");
            }
            finally { host.Close(); }
        }

        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            yield return root;
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
                foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
        }

        private static void Capture(Window window, string path)
        {
            var surface = (FrameworkElement)window.Content;
            var image = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth), (int)Math.Ceiling(surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            image.Render(surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(path)) encoder.Save(file);
        }

        private static TaskbarIslandWindow CreateIsland(Func<bool, bool, bool, bool> replace)
        {
            return new TaskbarIslandWindow(() => { }, () => { }, replace, () => IntPtr.Zero, () => { }, new TaskbarPinItem[0]);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
