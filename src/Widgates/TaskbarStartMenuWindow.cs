using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Widgates
{
    internal sealed class TaskbarStartMenuWindow : Window
    {
        private const double MenuWidth = 544, MenuHeight = 484;
        private readonly MaterialSurface material = new MaterialSurface();
        private readonly Border surface, searchShell;
        private readonly GlassBackdrop backdrop;
        private readonly TextBox searchBox;
        private readonly TextBlock searchPlaceholder, headerLabel, toggleAllLabel, emptyLabel, statusBanner;
        private readonly Button toggleAllButton;
        private readonly Button powerButton;
        private readonly UniformGrid pinnedGrid;
        private readonly StackPanel allAppsList, places;
        private readonly UniformGrid placeLinks;
        private readonly Button windowsSearch;
        private readonly ScrollViewer scroll;
        private readonly Func<List<TaskbarPinItem>> getPins;
        private readonly Action<TaskbarPinItem> togglePin;
        private readonly Action openSettings;
        private readonly Func<IReadOnlyList<TaskbarPinItem>, Task<List<TaskbarPinItem>>> readStartPins;
        private readonly Border avatar;
        private List<TaskbarPinItem> catalog = new List<TaskbarPinItem>();
        private List<TaskbarPinItem> startPins = new List<TaskbarPinItem>();
        private bool catalogLoaded, catalogLoading, startReady, showingAllApps, closed, powerActionPending, deactivated, avatarLoaded;
        private WidgetSettings currentSettings;
        private ContextMenu activeMenu;
        private DateTime closedAtUtc, catalogReadAt;
        private int visibleApps = 40;
        private TaskbarPanelPlacement placement;

        internal bool RecentlyClosed { get { return (DateTime.UtcNow - closedAtUtc).TotalMilliseconds < 220; } }

        internal TaskbarStartMenuWindow(Func<List<TaskbarPinItem>> getPins, Action<TaskbarPinItem> togglePin, Action openSettings,
            Func<IReadOnlyList<TaskbarPinItem>, Task<List<TaskbarPinItem>>> readStartPins = null)
        {
            this.getPins = getPins;
            this.togglePin = togglePin;
            this.openSettings = openSettings;
            this.readStartPins = readStartPins ?? TaskbarStartLayout.ReadAsync;

            Title = "Morf Başlat";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = MenuWidth;
            Height = MenuHeight;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            PopupTheme.ApplyControls(Resources);
            PopupTheme.ApplyTooltips(Resources);

            var rootGrid = new Grid { Margin = new Thickness(18, 16, 18, 12) };
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Section header
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Content
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // Search bar
            var searchGrid = new Grid();
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var searchIcon = new Path
            {
                Data = Geometry.Parse("M 6.5,1 A 5.5,5.5 0 1 0 6.5,12 A 5.5,5.5 0 1 0 6.5,1 Z M 10.6,10.6 L 14,14"),
                Stroke = ThemePalette.Muted, StrokeThickness = 1.6, Width = 13, Height = 13, Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0), IsHitTestVisible = false
            };
            searchGrid.Children.Add(searchIcon);
            searchPlaceholder = new TextBlock
            {
                Text = "Uygulama ara…", Foreground = ThemePalette.Muted, FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), IsHitTestVisible = false
            };
            Grid.SetColumn(searchPlaceholder, 1);
            searchGrid.Children.Add(searchPlaceholder);

            searchBox = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = ThemePalette.Text,
                CaretBrush = ThemePalette.Text, FontSize = 12.5, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0, 7, 12, 7)
            };
            AutomationProperties.SetName(searchBox, "Uygulama ara");
            searchBox.TextChanged += (_, __) =>
            {
                searchPlaceholder.Visibility = string.IsNullOrEmpty(searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                RenderLists();
            };
            searchBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    var match = FindTopMatch();
                    if (match != null) { LaunchAndDismiss(match.LaunchPath, match.ExecutablePath); e.Handled = true; }
                }
            };
            Grid.SetColumn(searchBox, 1);
            searchGrid.Children.Add(searchBox);

            searchShell = new Border
            {
                Child = searchGrid, Background = ThemePalette.Card, BorderBrush = ThemePalette.Stroke,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 14)
            };
            rootGrid.Children.Add(searchShell);

            // Section header row: "Sabitlenenler" + "Tüm uygulamalar ›" toggle
            var headerRow = new DockPanel { Margin = new Thickness(4, 0, 4, 10) };
            toggleAllLabel = new TextBlock { Text = "Tüm uygulamalar ›", Foreground = ThemePalette.Muted, FontSize = 11.5, FontWeight = FontWeights.Medium };
            toggleAllButton = MakePillButton(toggleAllLabel, () =>
            {
                showingAllApps = !showingAllApps;
                visibleApps = 40;
                scroll.ScrollToTop();
                RenderLists();
            });
            DockPanel.SetDock(toggleAllButton, Dock.Right);
            headerRow.Children.Add(toggleAllButton);
            headerLabel = new TextBlock { Text = "Sabitlenenler", Foreground = ThemePalette.Text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            headerRow.Children.Add(headerLabel);
            Grid.SetRow(headerRow, 1);
            rootGrid.Children.Add(headerRow);

            // Body
            var body = new StackPanel();
            pinnedGrid = new UniformGrid { Columns = 6 };
            body.Children.Add(pinnedGrid);
            allAppsList = new StackPanel { Visibility = Visibility.Collapsed };
            body.Children.Add(allAppsList);
            emptyLabel = new TextBlock
            {
                Text = "Eşleşen uygulama bulunamadı.", Foreground = ThemePalette.Muted, FontSize = 12,
                Margin = new Thickness(4, 14, 0, 0), Visibility = Visibility.Collapsed
            };
            body.Children.Add(emptyLabel);
            windowsSearch = MakePillButton(new TextBlock { Text = "Windows'ta dosya ara", Foreground = ThemePalette.Text }, () =>
            {
                string query = searchBox.Text.Trim();
                if (query.Length > 0) LaunchAndDismiss("search-ms:query=" + Uri.EscapeDataString(query));
            });
            windowsSearch.HorizontalAlignment = HorizontalAlignment.Left;
            windowsSearch.Visibility = Visibility.Collapsed;
            body.Children.Add(windowsSearch);
            places = new StackPanel { Margin = new Thickness(4, 16, 4, 0) };
            places.Children.Add(new TextBlock { Text = "Konumlar", Foreground = ThemePalette.Text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            placeLinks = new UniformGrid { Columns = 3 };
            places.Children.Add(placeLinks);
            AddPlace("Masaüstü", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddPlace("Belgeler", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddPlace("İndirilenler", TaskbarPins.DownloadsPath());
            body.Children.Add(places);

            scroll = new ScrollViewer
            {
                Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 2, 0)
            };
            Grid.SetRow(scroll, 2);
            rootGrid.Children.Add(scroll);

            // Footer
            var footerContainer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            statusBanner = new TextBlock
            {
                Foreground = ThemePalette.Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 0, 4, 8), Visibility = Visibility.Collapsed
            };
            footerContainer.Children.Add(statusBanner);
            footerContainer.Children.Add(new Border { Height = 1, Background = ThemePalette.Stroke, Margin = new Thickness(0, 0, 0, 10) });
            var footer = new DockPanel();

            powerButton = FooterIconButton("Güç seçenekleri", "\uE7E8");
            powerButton.Click += (_, __) => ShowPowerMenu(powerButton);
            DockPanel.SetDock(powerButton, Dock.Right);
            footer.Children.Add(powerButton);

            var winSettingsButton = FooterIconButton("Windows Ayarları", "\uE713");
            winSettingsButton.Click += (_, __) => LaunchAndDismiss("ms-settings:");
            DockPanel.SetDock(winSettingsButton, Dock.Right);
            footer.Children.Add(winSettingsButton);

            var morfSettingsButton = MakeTileButton(new Image { Source = BrandAssets.HeaderLogo, Width = 19, Height = 19 },
                32, 32, () => { Dismiss(); this.openSettings(); });
            morfSettingsButton.ToolTip = "Morf Ayarları";
            AutomationProperties.SetName(morfSettingsButton, "Morf Ayarları");
            DockPanel.SetDock(morfSettingsButton, Dock.Right);
            footer.Children.Add(morfSettingsButton);

            string userName = string.IsNullOrWhiteSpace(Environment.UserName) ? "Kullanıcı" : Environment.UserName;
            string initial = userName.Substring(0, 1).ToUpperInvariant();
            avatar = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
                Background = ThemePalette.Accent, Margin = new Thickness(2, 0, 10, 0),
                Child = new TextBlock { Text = initial, Foreground = ThemePalette.AccentInk, FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var userRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center, LastChildFill = true };
            DockPanel.SetDock(avatar, Dock.Left);
            userRow.Children.Add(avatar);
            userRow.Children.Add(new TextBlock { Text = userName, Foreground = ThemePalette.Text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            footer.Children.Add(userRow);
            footerContainer.Children.Add(footer);
            Grid.SetRow(footerContainer, 3);
            rootGrid.Children.Add(footerContainer);

            surface = new Border { CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), BorderThickness = new Thickness(1), ClipToBounds = true, Child = rootGrid };
            Content = surface;
            backdrop = GlassBackdrop.Attach(this, surface, () => !closed && IsVisible && ThemePalette.IsLiquidGlass);

            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
            SizeChanged += (_, __) => { if (IsVisible && placement != null) placement.Position(this, Height); };
            Activated += (_, __) => deactivated = false;
            Deactivated += (_, __) =>
            {
                deactivated = true;
                if (activeMenu == null || !activeMenu.IsOpen) Dismiss();
            };
            ThemePalette.SurfaceChanged += OnSurfaceChanged;
            Closed += (_, __) =>
            {
                closed = true;
                ThemePalette.SurfaceChanged -= OnSurfaceChanged;
                backdrop.Dispose();
            };
        }

        internal void ApplySurface(WidgetSettings settings)
        {
            currentSettings = settings;
            if (settings == null || closed) return;
            material.Update(settings, SystemParameters.HighContrast);
            surface.Background = material.Background;
            surface.BorderBrush = material.Edge;
            backdrop.Refresh();
        }

        internal void ToggleAt(TaskbarPanelPlacement anchor, bool focusSearch)
        {
            if (IsVisible) { Dismiss(); return; }
            placement = anchor;
            placement.Fit(this, Math.Max(MenuWidth, Math.Min(640, placement.WorkWidth * 0.48)),
                Math.Max(MenuHeight, Math.Min(660, placement.AvailableHeight * 0.84)));
            Height = MaxHeight;
            pinnedGrid.Columns = Math.Max(1, Math.Min(6, (int)((Width - 36) / 78)));
            placeLinks.Columns = Math.Max(1, Math.Min(3, (int)((Width - 36) / 118)));
            showingAllApps = false;
            visibleApps = 40;
            deactivated = false;
            statusBanner.Text = "";
            statusBanner.Visibility = Visibility.Collapsed;
            searchBox.Text = "";
            scroll.ScrollToTop();
            RenderLists();
            placement.Position(this, Height);
            EnsureCatalogAsync();
            Show();
            placement.Position(this, Height);
            Activate();
            searchBox.Focus();
            if (focusSearch) Keyboard.Focus(searchBox);
            var power = TaskbarPower.Read();
            powerButton.Visibility = power.Power || power.Lock ? Visibility.Visible : Visibility.Collapsed;
            backdrop.Refresh(true);
        }

        internal void RepositionAt(TaskbarPanelPlacement anchor)
        {
            if (closed || !IsVisible) return;
            placement = anchor;
            placement.Fit(this, Math.Max(MenuWidth, Math.Min(640, placement.WorkWidth * 0.48)),
                Math.Max(MenuHeight, Math.Min(660, placement.AvailableHeight * 0.84)));
            Height = Math.Min(Height, MaxHeight);
            placement.Position(this, Height);
            backdrop.Refresh(true);
        }

        private void DismissAfterMenuClosed()
        {
            if (!closed && deactivated && !IsActive && (activeMenu == null || !activeMenu.IsOpen))
                Dismiss();
        }

        internal void Dismiss()
        {
            if (!IsVisible) return;
            if (activeMenu != null) { activeMenu.IsOpen = false; activeMenu = null; }
            closedAtUtc = DateTime.UtcNow;
            Hide();
            backdrop.Refresh();
        }

        private async void EnsureCatalogAsync()
        {
            if (catalogLoading || (catalogLoaded && DateTime.UtcNow - catalogReadAt < TimeSpan.FromMinutes(3))) return;
            catalogLoading = true;
            try
            {
                var loaded = await Task.Run(() => TaskbarPins.LoadStartMenuApps());
                if (closed) return;
                catalog = loaded;
                catalogLoaded = true;
                catalogReadAt = DateTime.UtcNow;
                if (showingAllApps || !string.IsNullOrEmpty(searchBox.Text)) RenderLists();
                if (!avatarLoaded) { Task avatarLoad = RefreshAvatarAsync(); }
                List<TaskbarPinItem> pins = null;
                try { pins = await readStartPins(loaded); }
                catch (Exception) { }
                if (closed) return;
                if (pins != null) startPins = pins;
                startReady = true;
                if (!showingAllApps && string.IsNullOrEmpty(searchBox.Text)) RenderLists();
            }
            catch (Exception) { }
            finally { catalogLoading = false; }
        }

        private async Task RefreshAvatarAsync()
        {
            try
            {
                var picture = await TaskbarAccountPicture.ReadAsync();
                if (closed || picture == null) return;
                avatarLoaded = true;
                avatar.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
                avatar.Child = null;
            }
            catch (Exception) { }
        }

        private void RenderLists()
        {
            emptyLabel.Text = "Eşleşen uygulama bulunamadı.";
            string query = (searchBox.Text ?? "").Trim();
            bool searching = query.Length > 0;
            var dockPins = getPins != null ? getPins() : new List<TaskbarPinItem>();
            var pins = startPins.Count > 0 ? startPins : (startReady ? dockPins : startPins);
            bool showList = searching || showingAllApps || (startReady && pins.Count == 0);
            if (placement != null)
            {
                int rows = (pins.Count + pinnedGrid.Columns - 1) / pinnedGrid.Columns;
                Height = Math.Min(MaxHeight, showList ? MaxHeight : Math.Max(326, 253 + rows * 72));
            }
            places.Visibility = searching || showingAllApps ? Visibility.Collapsed : Visibility.Visible;
            windowsSearch.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;

            toggleAllButton.Visibility = searching || (startReady && pins.Count == 0) ? Visibility.Collapsed : Visibility.Visible;
            toggleAllLabel.Text = showingAllApps ? "‹ Sabitlenenler" : "Tüm uygulamalar ›";
            headerLabel.Text = searching ? "Arama sonuçları" : (showList ? "Tüm uygulamalar" : "Sabitlenenler");

            pinnedGrid.Children.Clear();
            allAppsList.Children.Clear();

            if (!showList)
            {
                pinnedGrid.Visibility = Visibility.Visible;
                allAppsList.Visibility = Visibility.Collapsed;
                emptyLabel.Text = "Windows Başlat sabitleri okunuyor…";
                emptyLabel.Visibility = pins.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                foreach (var pin in pins)
                    pinnedGrid.Children.Add(CreatePinnedTile(pin, dockPins.Any(p => string.Equals(p.Key, pin.Key, StringComparison.OrdinalIgnoreCase))));
                return;
            }

            pinnedGrid.Visibility = Visibility.Collapsed;
            allAppsList.Visibility = Visibility.Visible;

            IEnumerable<TaskbarPinItem> items = searching
                ? catalog.Where(app => app.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    .OrderByDescending(app => app.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase))
                    .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(24)
                : catalog.Take(visibleApps);

            int count = 0;
            foreach (var app in items)
            {
                allAppsList.Children.Add(CreateAppRow(app, dockPins.Any(p => string.Equals(p.Key, app.Key, StringComparison.OrdinalIgnoreCase))));
                count++;
            }
            if (!searching && catalog.Count > visibleApps)
            {
                allAppsList.Children.Add(MakePillButton(new TextBlock { Text = "Daha fazla uygulama", Foreground = ThemePalette.Text }, () =>
                {
                    double offset = scroll.VerticalOffset;
                    visibleApps += 40;
                    RenderLists();
                    scroll.ScrollToVerticalOffset(offset);
                }));
            }
            emptyLabel.Visibility = count == 0 && catalogLoaded ? Visibility.Visible : Visibility.Collapsed;
        }

        private TaskbarPinItem FindTopMatch()
        {
            string query = (searchBox.Text ?? "").Trim();
            if (query.Length == 0) return null;
            return catalog.Where(app => app.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderByDescending(app => app.Name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase))
                .FirstOrDefault();
        }

        private Button CreatePinnedTile(TaskbarPinItem item, bool dockPinned)
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var icon = new Image { Width = 28, Height = 28, Margin = new Thickness(0, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            if (IsStorePin(item))
            {
                var store = FooterGlyph("\uE719");
                store.FontSize = 25;
                store.HorizontalAlignment = HorizontalAlignment.Center;
                store.Height = 28;
                store.Margin = icon.Margin;
                stack.Children.Add(store);
            }
            else
            {
                var iconSlot = new Grid { Width = 28, Height = 28, Margin = icon.Margin };
                icon.Margin = new Thickness(0);
                var fallback = FooterGlyph("\uE71D");
                fallback.FontSize = 22;
                fallback.Foreground = ThemePalette.Muted;
                fallback.HorizontalAlignment = HorizontalAlignment.Center;
                iconSlot.Children.Add(fallback);
                iconSlot.Children.Add(icon);
                LoadIconAsync(item, icon, fallback);
                stack.Children.Add(iconSlot);
            }
            stack.Children.Add(new TextBlock
            {
                Text = item.Name, Foreground = ThemePalette.Text, FontSize = 10.5, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxWidth = 68, MaxHeight = 27
            });
            var button = MakeTileButton(stack, double.NaN, 70, () => LaunchAndDismiss(item.LaunchPath, item.ExecutablePath));
            AutomationProperties.SetName(button, item.Name);
            button.ToolTip = item.Name;
            button.MouseRightButtonUp += (_, e) =>
            {
                ShowItemMenu(button, item, dockPinned);
                e.Handled = true;
            };
            return button;
        }

        private Button CreateAppRow(TaskbarPinItem item, bool isPinned)
        {
            var row = new DockPanel { LastChildFill = true };
            var icon = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            LoadIconAsync(item, icon);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock
            {
                Text = item.Name, Foreground = ThemePalette.Text, FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            var button = MakeTileButton(row, double.NaN, 34, () => LaunchAndDismiss(item.LaunchPath, item.ExecutablePath));
            AutomationProperties.SetName(button, item.Name);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(8, 4, 8, 4);
            button.Margin = new Thickness(0, 1, 0, 1);
            button.MouseRightButtonUp += (_, e) =>
            {
                ShowItemMenu(button, item, isPinned);
                e.Handled = true;
            };
            return button;
        }

        private async void LoadIconAsync(TaskbarPinItem item, Image target, UIElement fallback = null)
        {
            var source = await Task.Run(() => TaskbarWindows.ReadFileIcon(item.LaunchPath) ?? TaskbarWindows.ReadFileIcon(item.ExecutablePath));
            if (!closed && source != null)
            {
                target.Source = source;
                if (fallback != null) fallback.Visibility = Visibility.Collapsed;
            }
        }

        private void ShowItemMenu(FrameworkElement anchor, TaskbarPinItem item, bool isPinned)
        {
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.MousePoint };
            PopupTheme.ApplyMenu(menu);
            var open = new MenuItem { Header = IsStorePin(item) ? "Microsoft Store'da aç" : "Aç" };
            open.Click += (_, __) => LaunchAndDismiss(item.LaunchPath, item.ExecutablePath);
            menu.Items.Add(open);
            var pin = new MenuItem { Header = isPinned ? "Görev Adası'ndan kaldır" : "Görev Adası'na sabitle" };
            pin.Click += (_, __) => { if (togglePin != null) { togglePin(item); RenderLists(); } };
            if (!IsStorePin(item)) menu.Items.Add(pin);
            activeMenu = menu;
            menu.Closed += (_, __) =>
            {
                if (activeMenu == menu) activeMenu = null;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(DismissAfterMenuClosed));
            };
            menu.IsOpen = true;
        }

        private void ShowPowerMenu(Button anchor)
        {
            if (powerActionPending) return;
            if (activeMenu != null) activeMenu.IsOpen = false;
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Custom, MinWidth = 178 };
            menu.CustomPopupPlacementCallback = (popup, target, offset) =>
                new[] { new CustomPopupPlacement(new Point(target.Width - popup.Width, -popup.Height - 5), PopupPrimaryAxis.Vertical) };
            PopupTheme.ApplyMenu(menu);
            var options = TaskbarPower.Read();
            if (options.Lock) menu.Items.Add(PowerMenuItem("Kilitle", "\uE72E", TaskbarPower.LockWorkStation));
            if (options.Sleep) menu.Items.Add(PowerMenuItem("Uyku", "\uE708", TaskbarPower.Sleep));
            if (options.Hibernate) menu.Items.Add(PowerMenuItem("Hazırda beklet", "\uE823", () => TaskbarPower.Shutdown("/h")));
            if (options.Power)
            {
                menu.Items.Add(PowerMenuItem("Kapat", "\uE7E8", () => TaskbarPower.Shutdown("/s /t 0")));
                menu.Items.Add(PowerMenuItem("Yeniden başlat", "\uE72C", () => TaskbarPower.Shutdown("/r /t 0")));
            }
            if (menu.Items.Count == 0) return;
            activeMenu = menu;
            menu.Closed += (_, __) =>
            {
                if (activeMenu == menu) activeMenu = null;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(DismissAfterMenuClosed));
            };
            menu.IsOpen = true;
        }

        private MenuItem PowerMenuItem(string text, string glyph, Func<bool> action)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var icon = FooterGlyph(glyph);
            icon.Width = 24;
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var item = new MenuItem { Header = row, MinHeight = 33 };
            AutomationProperties.SetName(item, text);
            item.Click += async (_, __) =>
            {
                if (powerActionPending) return;
                powerActionPending = true;
                if (activeMenu != null) activeMenu.IsOpen = false;
                try
                {
                    if (await Task.Run(action)) Dismiss();
                    else if (IsVisible) ShowLaunchFailure("Windows güç işlemini başlatamadı.");
                }
                finally { powerActionPending = false; }
            };
            return item;
        }

        private void AddPlace(string name, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var row = new DockPanel();
            var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0) };
            LoadIconAsync(new TaskbarPinItem { LaunchPath = path }, icon);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = name, Foreground = ThemePalette.Text, VerticalAlignment = VerticalAlignment.Center });
            var button = SettingsWindow.Button(name, () => LaunchAndDismiss(path));
            button.Content = row;
            button.Background = ThemePalette.Card;
            button.Height = 38;
            button.Margin = new Thickness(2, 0, 4, 4);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(8, 0, 8, 0);
            AutomationProperties.SetName(button, name);
            placeLinks.Children.Add(button);
        }

        private void LaunchAndDismiss(string target, string executable = null)
        {
            bool shellAction = target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("search-ms:", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("ms-windows-store:", StringComparison.OrdinalIgnoreCase) || System.IO.Directory.Exists(target);
            if (shellAction ? TaskbarWindows.Launch(target) : TaskbarNativeShell.LaunchApp(target, executable))
                Dismiss();
            else ShowLaunchFailure("Bu konum veya uygulama açılamadı.");
        }

        private void ShowLaunchFailure(string message)
        {
            statusBanner.Text = message;
            statusBanner.Visibility = Visibility.Visible;
        }

        private static bool IsStorePin(TaskbarPinItem item)
        {
            return item.LaunchPath.StartsWith("ms-windows-store:", StringComparison.OrdinalIgnoreCase);
        }

        private void OnSurfaceChanged()
        {
            if (!closed && !Dispatcher.HasShutdownStarted && currentSettings != null)
                ApplySurface(currentSettings);
        }

        private static TextBlock FooterGlyph(string symbol)
        {
            return new TextBlock
            {
                Text = symbol, FontSize = 16, Foreground = ThemePalette.Text,
                VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")
            };
        }

        private static Button FooterIconButton(string tooltip, string symbol)
        {
            var button = MakeTileButton(FooterGlyph(symbol), 32, 32, () => { });
            button.ToolTip = tooltip;
            AutomationProperties.SetName(button, tooltip);
            return button;
        }

        private static Button MakePillButton(UIElement content, Action click)
        {
            var button = MakeTileButton(content, double.NaN, 24, click);
            button.Padding = new Thickness(10, 2, 10, 2);
            button.Margin = new Thickness(0);
            return button;
        }

        private static Button MakeTileButton(UIElement content, double width, double height, Action click)
        {
            var button = new Button
            {
                Content = content, Height = height, Cursor = Cursors.Hand,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(2)
            };
            button.SetResourceReference(FocusVisualStyleProperty, "RoundedFocusVisual");
            if (!double.IsNaN(width)) button.Width = width;
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "Tile");
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            template.VisualTree = border;
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemePalette.Hover, "Tile"));
            template.Triggers.Add(hover);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, ThemePalette.Pressed, "Tile"));
            template.Triggers.Add(pressed);
            button.Template = template;
            button.Click += (_, __) => click();
            return button;
        }

    }
}
