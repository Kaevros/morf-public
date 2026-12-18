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
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class TaskbarStartMenuWindow : Window
    {
        private const double MenuWidth = 544, MenuHeight = 484;
        private const string PinDragFormat = "MorfStartPinDragIndex";
        private readonly MaterialSurface material = new MaterialSurface();
        private readonly Border surface, searchShell;
        private readonly GlassBackdrop backdrop;
        private readonly TextBox searchBox;
        private readonly TextBlock searchPlaceholder, headerLabel, toggleAllLabel, emptyLabel, statusBanner;
        private readonly Button toggleAllButton, editPinsButton, importPinsButton, powerButton;
        private readonly UniformGrid pinnedGrid;
        private readonly StackPanel allAppsList, places;
        private readonly UniformGrid placeLinks;
        private readonly Button windowsSearch;
        private readonly ScrollViewer scroll;
        private readonly Func<List<TaskbarPinItem>> getPins;
        private readonly Action<TaskbarPinItem> togglePin;
        private readonly Action openSettings;
        private readonly Func<IReadOnlyList<TaskbarPinItem>, Task<List<TaskbarPinItem>>> readStartPins;
        private readonly bool persistPins;
        private readonly Border avatar;
        private readonly ControlTemplate tileTemplate;
        private readonly DispatcherTimer searchDebounce;
        private List<TaskbarPinItem> catalog = new List<TaskbarPinItem>();
        private List<TaskbarPinItem> startPins = new List<TaskbarPinItem>();
        private bool catalogLoaded, catalogLoading, startReady, startSeeded, showingAllApps, editingPins, closed, powerActionPending, deactivated, avatarLoaded, suppressingSearch, importingStart;
        private WidgetSettings currentSettings;
        private ContextMenu activeMenu;
        private long closedAtTick;
        private DateTime catalogReadAt;
        private int visibleApps = 40;
        private int pinRevision, renderedPinRevision = -1, renderedColumns = -1, renderGeneration;
        private bool renderedEditing, renderedShowingAll, renderedSearching;
        private TaskbarPanelPlacement placement;
        private Point dragOrigin;
        private int dragIndex = -1;

        internal bool RecentlyClosed { get { return closedAtTick > 0 && ClockTools.GetTickCount64() - closedAtTick < 220; } }

        internal TaskbarStartMenuWindow(Func<List<TaskbarPinItem>> getPins, Action<TaskbarPinItem> togglePin, Action openSettings,
            Func<IReadOnlyList<TaskbarPinItem>, Task<List<TaskbarPinItem>>> readStartPins = null)
        {
            this.getPins = getPins;
            this.togglePin = togglePin;
            this.openSettings = openSettings;
            this.persistPins = readStartPins == null;
            this.readStartPins = readStartPins ?? TaskbarStartLayout.ReadAsync;

            if (persistPins)
            {
                var saved = TaskbarPins.LoadStartPins();
                if (saved != null)
                {
                    startPins = saved;
                    startReady = true;
                    startSeeded = true;
                }
            }

            Title = "Morf Başlat";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = MenuWidth;
            Height = MenuHeight;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            PopupTheme.ApplyControls(Resources);
            PopupTheme.ApplyTooltips(Resources);
            tileTemplate = CreateTileTemplate();

            searchDebounce = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
            searchDebounce.Tick += (_, __) => { searchDebounce.Stop(); RenderLists(); };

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
                if (suppressingSearch) return;
                if (string.IsNullOrEmpty(searchBox.Text))
                {
                    searchDebounce.Stop();
                    RenderLists();
                }
                else
                {
                    searchDebounce.Stop();
                    searchDebounce.Start();
                }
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

            // Section header row: "Sabitlenenler" + edit/import + "Tüm uygulamalar ›" toggle
            var headerRow = new DockPanel { Margin = new Thickness(4, 0, 4, 10) };
            var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            importPinsButton = MakePillButton(new TextBlock { Text = "Windows'tan içe aktar", Foreground = ThemePalette.Muted, FontSize = 11 }, () => ImportWindowsStartPinsAsync());
            importPinsButton.ToolTip = "Windows Başlat sabitlerini listeye ekle";
            importPinsButton.Margin = new Thickness(0, 0, 4, 0);
            importPinsButton.Visibility = Visibility.Collapsed;
            headerActions.Children.Add(importPinsButton);

            editPinsButton = MakePillButton(MakeEditLabel(false), () =>
            {
                editingPins = !editingPins;
                editPinsButton.Content = MakeEditLabel(editingPins);
                importPinsButton.Visibility = editingPins ? Visibility.Visible : Visibility.Collapsed;
                RenderLists(force: true);
            });
            editPinsButton.ToolTip = "Başlat sabitlerini sırala veya kaldır";
            editPinsButton.Margin = new Thickness(0, 0, 4, 0);
            AutomationProperties.SetName(editPinsButton, "Başlat sabitlerini düzenle");
            headerActions.Children.Add(editPinsButton);

            toggleAllLabel = new TextBlock { Text = "Tüm uygulamalar ›", Foreground = ThemePalette.Muted, FontSize = 11.5, FontWeight = FontWeights.Medium };
            toggleAllButton = MakePillButton(toggleAllLabel, () =>
            {
                showingAllApps = !showingAllApps;
                if (showingAllApps && editingPins) SetEditingPins(false);
                visibleApps = 40;
                scroll.ScrollToTop();
                RenderLists(force: true);
            });
            headerActions.Children.Add(toggleAllButton);
            DockPanel.SetDock(headerActions, Dock.Right);
            headerRow.Children.Add(headerActions);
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
            backdrop = GlassBackdrop.Attach(this, surface, () => !closed && IsVisible && ThemePalette.HasBackdrop);

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    if (editingPins) { SetEditingPins(false); RenderLists(force: true); }
                    else Dismiss();
                    e.Handled = true;
                }
            };
            SizeChanged += (_, __) => { if (IsVisible && placement != null) { placement.Position(this, Height); backdrop.Refresh(true); } };
            Activated += (_, __) => deactivated = false;
            Deactivated += (_, __) =>
            {
                deactivated = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(DismissAfterMenuClosed));
            };
            ThemePalette.SurfaceChanged += OnSurfaceChanged;
            Closed += (_, __) =>
            {
                closed = true;
                searchDebounce.Stop();
                ThemePalette.SurfaceChanged -= OnSurfaceChanged;
                backdrop.Dispose();
            };
        }

        internal void PrewarmAsync()
        {
            if (closed || catalogLoaded || catalogLoading) return;
            EnsureCatalogAsync();
        }

        internal bool IsStartPinned(TaskbarPinItem item)
        {
            return item != null && startPins.Any(pin => TaskbarPins.SamePin(pin, item));
        }

        internal void ToggleStartPin(TaskbarPinItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.LaunchPath)) return;
            var updated = new List<TaskbarPinItem>(startPins);
            int idx = updated.FindIndex(pin => TaskbarPins.SamePin(pin, item));
            if (idx >= 0) updated.RemoveAt(idx);
            else updated.Add(item);
            CommitStartPins(updated);
        }

        internal string ResolveFriendlyName(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            var match = catalog.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
                ?? startPins.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
            return match == null ? null : match.Name;
        }

        private void CommitStartPins(List<TaskbarPinItem> updated)
        {
            if (persistPins && !TaskbarPins.SaveStartPins(updated))
            {
                ShowLaunchFailure("Başlat sabitleri kaydedilemedi.");
                return;
            }
            startPins = updated;
            startReady = true;
            pinRevision++;
            RenderLists(force: true);
        }

        private void MoveStartPin(int from, int to)
        {
            if (from < 0 || from >= startPins.Count || to < 0 || to >= startPins.Count || from == to) return;
            var updated = new List<TaskbarPinItem>(startPins);
            var item = updated[from];
            updated.RemoveAt(from);
            updated.Insert(to, item);
            CommitStartPins(updated);
        }

        private void SetEditingPins(bool enabled)
        {
            editingPins = enabled;
            editPinsButton.Content = MakeEditLabel(enabled);
            importPinsButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        }

        private static UIElement MakeEditLabel(bool editing)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!editing)
            {
                var glyph = new TextBlock
                {
                    Text = "\uE70F", FontSize = 11, Foreground = ThemePalette.Muted,
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
                };
                panel.Children.Add(glyph);
            }
            panel.Children.Add(new TextBlock
            {
                Text = editing ? "Bitti" : "Düzenle",
                Foreground = editing ? ThemePalette.Accent : ThemePalette.Muted,
                FontSize = 11.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center
            });
            return panel;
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
            SetEditingPins(false);
            visibleApps = 40;
            deactivated = false;
            statusBanner.Text = "";
            statusBanner.Visibility = Visibility.Collapsed;
            searchDebounce.Stop();
            suppressingSearch = true;
            try
            {
                searchBox.Text = "";
                searchPlaceholder.Visibility = Visibility.Visible;
            }
            finally { suppressingSearch = false; }
            scroll.ScrollToTop();
            RenderLists();
            placement.Position(this, Height);
            EnsureCatalogAsync();
            Show();
            placement.Position(this, Height);
            TaskbarPanelPlacement.RaiseTopmost(this);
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
            searchDebounce.Stop();
            SetEditingPins(false);
            if (activeMenu != null) { activeMenu.IsOpen = false; activeMenu = null; }
            closedAtTick = ClockTools.GetTickCount64();
            Hide();
            backdrop.Refresh();
        }

        private async void EnsureCatalogAsync()
        {
            if (catalogLoading || (catalogLoaded && DateTime.UtcNow - catalogReadAt < TimeSpan.FromMinutes(15))) return;
            catalogLoading = true;
            try
            {
                if (!avatarLoaded) { Task avatarLoad = RefreshAvatarAsync(); }
                var loaded = await Task.Run(() => TaskbarPins.LoadStartMenuApps());
                if (closed) return;
                catalog = loaded;
                catalogLoaded = true;
                catalogReadAt = DateTime.UtcNow;
                if (IsVisible && (showingAllApps || !string.IsNullOrEmpty(searchBox.Text))) RenderLists(force: true);
                if (!startSeeded)
                {
                    List<TaskbarPinItem> pins = null;
                    try { pins = await readStartPins(loaded); }
                    catch (Exception) { }
                    if (closed) return;
                    if (pins != null && pins.Count > 0)
                    {
                        startPins = startPins.Count > 0 ? TaskbarPins.Merge(pins, startPins) : pins;
                        if (persistPins) TaskbarPins.SaveStartPins(startPins);
                    }
                    else if (startPins.Count == 0 && persistPins && getPins != null)
                    {
                        var fallback = getPins();
                        if (fallback != null && fallback.Count > 0)
                        {
                            startPins = new List<TaskbarPinItem>(fallback);
                            TaskbarPins.SaveStartPins(startPins);
                        }
                    }
                    startSeeded = true;
                    startReady = true;
                    pinRevision++;
                    if (IsVisible && !showingAllApps && string.IsNullOrEmpty(searchBox.Text)) RenderLists(force: true);
                }
            }
            catch (Exception) { }
            finally { catalogLoading = false; }
        }

        private async void ImportWindowsStartPinsAsync()
        {
            if (importingStart || closed) return;
            importingStart = true;
            importPinsButton.IsEnabled = false;
            ShowLaunchFailure("Windows Başlat sabitleri okunuyor…");
            try
            {
                var sourceCatalog = catalogLoaded ? catalog : await Task.Run(() => TaskbarPins.LoadStartMenuApps());
                if (closed) return;
                if (!catalogLoaded) { catalog = sourceCatalog; catalogLoaded = true; catalogReadAt = DateTime.UtcNow; }
                var imported = await readStartPins(sourceCatalog);
                if (closed) return;
                if (imported == null || imported.Count == 0)
                {
                    ShowLaunchFailure("Windows Başlat sabitleri alınamadı.");
                    return;
                }
                var merged = TaskbarPins.Merge(startPins, imported);
                CommitStartPins(merged);
                ShowLaunchFailure("Windows Başlat sabitleri eklendi.");
            }
            catch (Exception) { if (!closed) ShowLaunchFailure("Windows Başlat sabitleri alınamadı."); }
            finally
            {
                importingStart = false;
                if (!closed) importPinsButton.IsEnabled = true;
            }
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

        private static bool MatchesQuery(string name, string query)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0
                || name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool StartsWithQuery(string name, string query)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)
                || name.StartsWith(query, StringComparison.OrdinalIgnoreCase);
        }

        private void RenderLists(bool force = false)
        {
            emptyLabel.Text = "Eşleşen uygulama bulunamadı.";
            string query = (searchBox.Text ?? "").Trim();
            bool searching = query.Length > 0;
            var dockPins = getPins != null ? getPins() : new List<TaskbarPinItem>();
            var pins = startPins.Count > 0 ? startPins : (startReady ? dockPins : startPins);
            bool showList = searching || showingAllApps || (startReady && pins.Count == 0);
            if (placement != null)
            {
                int rows = (pins.Count + pinnedGrid.Columns - 1) / Math.Max(1, pinnedGrid.Columns);
                Height = Math.Min(MaxHeight, showList ? MaxHeight : Math.Max(326, 253 + rows * 72));
            }
            places.Visibility = searching || showingAllApps ? Visibility.Collapsed : Visibility.Visible;
            windowsSearch.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;

            bool canEditPins = !showList && startReady && startPins.Count > 0;
            editPinsButton.Visibility = canEditPins ? Visibility.Visible : Visibility.Collapsed;
            importPinsButton.Visibility = canEditPins && editingPins ? Visibility.Visible : Visibility.Collapsed;
            toggleAllButton.Visibility = searching || (startReady && pins.Count == 0) ? Visibility.Collapsed : Visibility.Visible;
            toggleAllLabel.Text = showingAllApps ? "‹ Sabitlenenler" : "Tüm uygulamalar ›";
            headerLabel.Text = searching ? "Arama sonuçları" : (showList ? "Tüm uygulamalar" : (editingPins ? "Sabitlenenleri düzenle (sürükleyin)" : "Sabitlenenler"));

            if (!showList)
            {
                pinnedGrid.Visibility = Visibility.Visible;
                allAppsList.Visibility = Visibility.Collapsed;
                emptyLabel.Text = "Windows Başlat sabitleri okunuyor…";
                emptyLabel.Visibility = pins.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (!force && !renderedShowingAll && !renderedSearching
                    && renderedPinRevision == pinRevision && renderedColumns == pinnedGrid.Columns
                    && renderedEditing == editingPins && pinnedGrid.Children.Count == pins.Count)
                    return;
                renderGeneration++;
                pinnedGrid.Children.Clear();
                allAppsList.Children.Clear();
                renderedPinRevision = pinRevision;
                renderedColumns = pinnedGrid.Columns;
                renderedEditing = editingPins;
                renderedShowingAll = false;
                renderedSearching = false;
                int generation = renderGeneration;
                for (int idx = 0; idx < pins.Count; idx++)
                {
                    var pin = pins[idx];
                    bool isDockPinned = dockPins.Any(p => TaskbarPins.SamePin(p, pin));
                    pinnedGrid.Children.Add(CreatePinnedTile(pin, idx, isDockPinned, generation));
                }
                return;
            }

            renderGeneration++;
            int listGen = renderGeneration;
            renderedShowingAll = true;
            renderedSearching = searching;
            pinnedGrid.Visibility = Visibility.Collapsed;
            allAppsList.Visibility = Visibility.Visible;
            allAppsList.Children.Clear();

            IEnumerable<TaskbarPinItem> items = searching
                ? catalog.Where(app => MatchesQuery(app.Name, query))
                    .OrderByDescending(app => StartsWithQuery(app.Name, query))
                    .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(24)
                : catalog.Take(visibleApps);

            int count = 0;
            foreach (var app in items)
            {
                allAppsList.Children.Add(CreateAppRow(app, dockPins.Any(p => TaskbarPins.SamePin(p, app)), listGen));
                count++;
            }
            if (!searching && catalog.Count > visibleApps)
            {
                allAppsList.Children.Add(MakePillButton(new TextBlock { Text = "Daha fazla uygulama", Foreground = ThemePalette.Text }, () =>
                {
                    double offset = scroll.VerticalOffset;
                    visibleApps += 40;
                    RenderLists(force: true);
                    scroll.ScrollToVerticalOffset(offset);
                }));
            }
            emptyLabel.Visibility = count == 0 && catalogLoaded ? Visibility.Visible : Visibility.Collapsed;
        }

        private TaskbarPinItem FindTopMatch()
        {
            string query = (searchBox.Text ?? "").Trim();
            if (query.Length == 0) return null;
            return catalog.Where(app => MatchesQuery(app.Name, query))
                .OrderByDescending(app => StartsWithQuery(app.Name, query))
                .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
                .FirstOrDefault();
        }

        private UIElement CreatePinnedTile(TaskbarPinItem item, int index, bool dockPinned, int generation)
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
                LoadIcon(item, icon, fallback, generation);
                stack.Children.Add(iconSlot);
            }
            stack.Children.Add(new TextBlock
            {
                Text = item.Name, Foreground = ThemePalette.Text, FontSize = 10.5, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxWidth = 68, MaxHeight = 27
            });
            var button = MakeTileButton(stack, double.NaN, 70, () =>
            {
                if (!editingPins) LaunchAndDismiss(item.LaunchPath, item.ExecutablePath);
            });
            AutomationProperties.SetName(button, item.Name);
            button.ToolTip = editingPins ? item.Name + " · Taşımak için sürükleyin" : item.Name;
            button.MouseRightButtonUp += (_, e) =>
            {
                ShowItemMenu(button, item, dockPinned, index);
                e.Handled = true;
            };

            if (!editingPins) return button;

            var host = new Grid { AllowDrop = true };
            button.AllowDrop = true;
            button.Cursor = Cursors.SizeAll;
            button.PreviewMouseLeftButtonDown += (_, e) =>
            {
                dragOrigin = e.GetPosition(this);
                dragIndex = index;
            };
            button.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || dragIndex != index) return;
                Point current = e.GetPosition(this);
                if (Math.Abs(current.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(current.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragIndex = -1;
                DragDrop.DoDragDrop(button, new DataObject(PinDragFormat, index), DragDropEffects.Move);
            };
            button.PreviewKeyDown += (_, e) =>
            {
                int cols = Math.Max(1, pinnedGrid.Columns);
                int target = -1;
                if (e.Key == Key.Left) target = index - 1;
                else if (e.Key == Key.Right) target = index + 1;
                else if (e.Key == Key.Up) target = index - cols;
                else if (e.Key == Key.Down) target = index + cols;
                if (target >= 0 && target < startPins.Count)
                {
                    e.Handled = true;
                    MoveStartPin(index, target);
                    if (target < pinnedGrid.Children.Count)
                    {
                        var moved = pinnedGrid.Children[target] as Grid;
                        var focusTarget = moved == null ? pinnedGrid.Children[target] as Button : moved.Children.OfType<Button>().FirstOrDefault();
                        if (focusTarget != null) focusTarget.Focus();
                    }
                }
            };
            DragEventHandler onDragOver = (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(PinDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            DragEventHandler onDrop = (_, e) =>
            {
                if (!e.Data.GetDataPresent(PinDragFormat)) return;
                int sourceIndex = (int)e.Data.GetData(PinDragFormat);
                e.Handled = true;
                MoveStartPin(sourceIndex, index);
            };
            host.DragOver += onDragOver;
            host.Drop += onDrop;
            host.Children.Add(button);

            var remove = MakeTileButton(new TextBlock { Text = "×", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = ThemePalette.Text },
                18, 18, () => ToggleStartPin(item));
            remove.HorizontalAlignment = HorizontalAlignment.Right;
            remove.VerticalAlignment = VerticalAlignment.Top;
            remove.Margin = new Thickness(0, 2, 2, 0);
            remove.Background = ThemePalette.Card;
            remove.ToolTip = "Başlat'tan kaldır";
            AutomationProperties.SetName(remove, item.Name + " · Başlat'tan kaldır");
            host.Children.Add(remove);
            return host;
        }

        private Button CreateAppRow(TaskbarPinItem item, bool isPinned, int generation)
        {
            var row = new DockPanel { LastChildFill = true };
            var icon = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            LoadIcon(item, icon, null, generation);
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
                ShowItemMenu(button, item, isPinned, -1);
                e.Handled = true;
            };
            return button;
        }

        private void LoadIcon(TaskbarPinItem item, Image target, UIElement fallback, int generation)
        {
            if (item == null) return;
            System.Windows.Media.Imaging.BitmapSource cached;
            if ((TaskbarWindows.TryGetCachedFileIcon(item.LaunchPath, out cached) && cached != null)
                || (TaskbarWindows.TryGetCachedFileIcon(item.ExecutablePath, out cached) && cached != null))
            {
                target.Source = cached;
                if (fallback != null) fallback.Visibility = Visibility.Collapsed;
                return;
            }
            LoadIconAsync(item, target, fallback, generation);
        }

        private async void LoadIconAsync(TaskbarPinItem item, Image target, UIElement fallback, int generation)
        {
            try
            {
                var source = await Task.Run(() => TaskbarWindows.ReadFileIcon(item.LaunchPath) ?? TaskbarWindows.ReadFileIcon(item.ExecutablePath));
                if (!closed && source != null && (generation < 0 || generation == renderGeneration))
                {
                    target.Source = source;
                    if (fallback != null) fallback.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception) { }
        }

        private void ShowItemMenu(FrameworkElement anchor, TaskbarPinItem item, bool isDockPinned, int pinnedIndex)
        {
            if (activeMenu != null) { activeMenu.IsOpen = false; activeMenu = null; }
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.MousePoint };
            PopupTheme.ApplyMenu(menu);
            var open = new MenuItem { Header = IsStorePin(item) ? "Microsoft Store'da aç" : "Aç" };
            open.Click += (_, __) => LaunchAndDismiss(item.LaunchPath, item.ExecutablePath);
            menu.Items.Add(open);

            bool inStart = IsStartPinned(item);
            var startPinItem = new MenuItem { Header = inStart ? "Başlat'tan kaldır" : "Başlat'a sabitle" };
            startPinItem.Click += (_, __) =>
            {
                ToggleStartPin(item);
                KeepOpenAfterMenuAction();
            };
            menu.Items.Add(startPinItem);

            if (!IsStorePin(item))
            {
                var pin = new MenuItem { Header = isDockPinned ? "Görev Adası'ndan kaldır" : "Görev Adası'na sabitle" };
                pin.Click += (_, __) =>
                {
                    if (togglePin != null) { togglePin(item); RenderLists(force: true); }
                    KeepOpenAfterMenuAction();
                };
                menu.Items.Add(pin);
            }

            if (pinnedIndex >= 0 && pinnedIndex < startPins.Count && startPins.Count > 1)
            {
                menu.Items.Add(new Separator());
                if (pinnedIndex > 0)
                {
                    var moveFirst = new MenuItem { Header = "Başa taşı" };
                    moveFirst.Click += (_, __) => { MoveStartPin(pinnedIndex, 0); KeepOpenAfterMenuAction(); };
                    menu.Items.Add(moveFirst);
                    var moveLeft = new MenuItem { Header = "Sola taşı" };
                    moveLeft.Click += (_, __) => { MoveStartPin(pinnedIndex, pinnedIndex - 1); KeepOpenAfterMenuAction(); };
                    menu.Items.Add(moveLeft);
                }
                if (pinnedIndex < startPins.Count - 1)
                {
                    var moveRight = new MenuItem { Header = "Sağa taşı" };
                    moveRight.Click += (_, __) => { MoveStartPin(pinnedIndex, pinnedIndex + 1); KeepOpenAfterMenuAction(); };
                    menu.Items.Add(moveRight);
                }
            }

            activeMenu = menu;
            menu.Closed += (_, __) =>
            {
                if (activeMenu == menu) activeMenu = null;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(DismissAfterMenuClosed));
            };
            menu.IsOpen = true;
        }

        private void KeepOpenAfterMenuAction()
        {
            deactivated = false;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!closed && IsVisible) Activate();
            }));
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
            if (options.Hibernate) menu.Items.Add(PowerMenuItem("Hazırda beklet", "\uE823", TaskbarPower.Hibernate));
            if (options.Power)
            {
                menu.Items.Add(PowerMenuItem("Kapat", "\uE7E8", TaskbarPower.PowerOff));
                menu.Items.Add(PowerMenuItem("Yeniden başlat", "\uE72C", TaskbarPower.Restart));
            }
            if (menu.Items.Count == 0) return;
            activeMenu = menu;
            menu.Closed += (_, __) =>
            {
                if (activeMenu == menu) activeMenu = null;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(DismissAfterMenuClosed));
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
                // Dismiss immediately so Start never hangs open while Windows suspends or shuts down.
                Dismiss();
                try
                {
                    await Task.Run(action);
                }
                catch (Exception) { }
                finally { powerActionPending = false; }
            };
            return item;
        }

        private void AddPlace(string name, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var row = new DockPanel();
            var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0) };
            LoadIcon(new TaskbarPinItem { LaunchPath = path }, icon, null, -1);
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
            if (string.IsNullOrWhiteSpace(target) && string.IsNullOrWhiteSpace(executable))
            {
                ShowLaunchFailure("Bu konum veya uygulama açılamadı.");
                return;
            }
            bool shellAction = !string.IsNullOrWhiteSpace(target) && (
                target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("search-ms:", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("ms-windows-store:", StringComparison.OrdinalIgnoreCase) || System.IO.Directory.Exists(target));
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
            return item != null && !string.IsNullOrEmpty(item.LaunchPath)
                && item.LaunchPath.StartsWith("ms-windows-store:", StringComparison.OrdinalIgnoreCase);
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

        private Button FooterIconButton(string tooltip, string symbol)
        {
            var button = MakeTileButton(FooterGlyph(symbol), 32, 32, () => { });
            button.ToolTip = tooltip;
            AutomationProperties.SetName(button, tooltip);
            return button;
        }

        private Button MakePillButton(UIElement content, Action click)
        {
            var button = MakeTileButton(content, double.NaN, 24, click);
            button.Padding = new Thickness(10, 2, 10, 2);
            button.Margin = new Thickness(0);
            return button;
        }

        private Button MakeTileButton(UIElement content, double width, double height, Action click)
        {
            var button = new Button
            {
                Content = content, Height = height, Cursor = Cursors.Hand,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(2),
                Template = tileTemplate
            };
            button.SetResourceReference(FocusVisualStyleProperty, "RoundedFocusVisual");
            if (!double.IsNaN(width)) button.Width = width;
            button.Click += (_, __) => click();
            return button;
        }

        private static ControlTemplate CreateTileTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "Tile");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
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
            return template;
        }
    }
}
