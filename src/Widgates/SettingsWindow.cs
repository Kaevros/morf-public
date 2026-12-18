using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Widgates
{
    // Created on demand and released on close. No media subscription, polling or display clock.
    internal sealed partial class SettingsWindow : Window
    {
        private static readonly UiPalette Palette = ThemePalette.Settings;
        private readonly WidgetSettings settings;
        private readonly Action<bool> apply;
        private readonly Func<ThemePreference, bool> selectTheme;
        private readonly Func<bool, bool> configureStartup;
        private readonly SettingsActions actions;
        private readonly StackPanel page;
        private readonly Button[] navigation;
        private readonly TextBlock heading, subtitle, notice;
        private readonly ScrollViewer scroll;
        private bool dirty;
        private TextBlock sleepStatus, mediaStatus, pipStatus;
        private Button sleepStart;
        private StackPanel cardTarget;
        private readonly TextBlock shortcuts;
        private Border resetConfirmation;
        private readonly Grid layout, body;
        private readonly Border sidebar, root;
        private readonly MaterialSurface windowMaterial = new MaterialSurface();
        private readonly GlassBackdrop backdrop;
        private readonly ComboBox compactNavigation;
        private readonly Button compactExit;
        private readonly Button refreshButton, compactRefresh;
        private Border exitOverlay;
        private bool refreshingApplication;
        private bool syncingNavigation;
        internal int SelectedPage { get; private set; }
        private static readonly string[] PageNames = { "Görünüm", "Kapsül", "Medya ve ses", "Windows", "Kısayollar", "Hakkında", "Bildirimler", "Görev Adası" };
        private static readonly int[] PageOrder = { 0, 1, 7, 2, 6, 3, 4, 5 };
        private static readonly string[] PageDescriptions = {
            "Morf'un temasını ve yüzeyini kişiselleştirin. Ayarlar penceresi sabit kalır.",
            "Ekranda ne kadar yer kaplayacağını ve nasıl açılacağını seçin.",
            "Oynatma önceliğini, süreyi, ses denetimini ve PiP ayarlarını yönetin.",
            "Oyunlar, ekranlar, güç kullanımı ve Windows başlangıcını yönetin.",
            "Bir alana tıklayın ve kullanmak istediğiniz tuşlara basın.",
            "Sürüm, varsayılan ayarlar ve yerel tanılama.",
            "Bildirimlerin görünümünü ve uygulama tercihlerini seçin.",
            "Windows görev çubuğunun işlevlerini Morf tasarımında yönetin." };

        internal SettingsWindow(WidgetSettings settings, Action<bool> apply, Func<ThemePreference, bool> selectTheme,
            Func<bool, bool> configureStartup, Action exit)
            : this(settings, new SettingsActions { Apply = apply, SelectTheme = selectTheme, ConfigureStartup = configureStartup, Exit = exit }) { }

        internal SettingsWindow(WidgetSettings settings, SettingsActions actions)
        {
            this.settings = settings; this.actions = actions; this.apply = actions.Apply; this.selectTheme = actions.SelectTheme; this.configureStartup = actions.ConfigureStartup;
            Title = "Morf · Ayarlar"; Icon = BrandAssets.WindowIcon;
            Width = Math.Min(760, Math.Max(240, SystemParameters.WorkArea.Width - 24));
            Height = Math.Min(640, Math.Max(240, SystemParameters.WorkArea.Height - 24));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
            ShowInTaskbar = false; Background = Brushes.Transparent; Topmost = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Resources[SystemColors.WindowBrushKey] = Palette.Card;
            Resources[SystemColors.WindowTextBrushKey] = Palette.Text;
            Resources[SystemColors.ControlBrushKey] = Palette.Surface;
            Resources[SystemColors.ControlTextBrushKey] = Palette.Text;
            Resources[SystemColors.MenuBrushKey] = Palette.TooltipSurface;
            Resources[SystemColors.MenuTextBrushKey] = Palette.Text;
            Resources[SystemColors.HighlightBrushKey] = Palette.Hover;
            Resources[SystemColors.HighlightTextBrushKey] = Palette.Text;
            PopupTheme.ApplyControls(Resources, Palette); PopupTheme.ApplyTooltips(Resources, Palette);
            root = new Border { Background = Palette.Surface, BorderBrush = Palette.Stroke,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), ClipToBounds = true };
            Content = root;
            layout = new Grid(); root.Child = layout;
            backdrop = GlassBackdrop.Attach(this, root, () => Palette.HasBackdrop, () => Palette.BackdropBlurIntensity);
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var sidebarContent = new Grid();
            sidebarContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sidebarContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            sidebarContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sidebar = new Border
            {
                Background = Palette.Shelf,
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(8, 8, 0, 8),
                ClipToBounds = true,
                Child = sidebarContent
            };
            layout.Children.Add(sidebar);

            var brand = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Margin = new Thickness(14, 19, 8, 20) };
            brand.Children.Add(new Image { Source = BrandAssets.HeaderLogo, Width = 30, Height = 30, Margin = new Thickness(0, 0, 9, 0) });
            brand.Children.Add(Text("Morf", 20, true));
            brand.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch (InvalidOperationException) { } } };
            sidebarContent.Children.Add(brand);

            var nav = new StackPanel { Margin = new Thickness(6, 0, 8, 0) };
            var navScroll = new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Grid.SetRow(navScroll, 1); sidebarContent.Children.Add(navScroll);
            navigation = new Button[PageNames.Length];
            foreach (int i in PageOrder)
            {
                int index = i;
                var button = SettingsButton(PageNames[i], () => SelectPage(index), navigation: true, accentTile: true);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.Margin = new Thickness(0, 0, 0, 6);
                navigation[i] = button; nav.Children.Add(button);
            }

            var bottom = new StackPanel { Margin = new Thickness(14, 12, 12, 12) };
            shortcuts = Text(settings.PanelHotkey + " · Aç / kapat\nEsc · Paneli kapat", 10);
            shortcuts.Foreground = Palette.Muted; shortcuts.Margin = new Thickness(0, 0, 0, 12);
            bottom.Children.Add(shortcuts);
            refreshButton = SettingsButton("Yenile", async () => await RefreshApplicationAsync());
            refreshButton.ToolTip = "Görünümü ve bağlantıları yenile; raf ve ayarlar korunur.";
            refreshButton.Margin = new Thickness(0, 0, 0, 8);
            bottom.Children.Add(refreshButton);
            var exitButton = SettingsButton("Morf'tan Çık", RequestExitConfirmation, true);
            AutomationProperties.SetName(exitButton, "Morf uygulamasından çık"); bottom.Children.Add(exitButton);
            Grid.SetRow(bottom, 2); sidebarContent.Children.Add(bottom);

            body = new Grid { Margin = new Thickness(24, 20, 14, 16) }; Grid.SetColumn(body, 1); layout.Children.Add(body);
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var titleRow = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 10, 16) };
            var close = SettingsButton("×", Close, navigation: true); close.Width = 28; close.Height = 28; close.Padding = new Thickness(0);
            close.Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2,2 L 10,10 M 10,2 L 2,10"),
                Stroke = Palette.Text, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Width = 12, Height = 12, Stretch = Stretch.Uniform };
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(6, 2, 0, 0);
            AutomationProperties.SetName(close, "Yalnızca ayarları kapat");
            DockPanel.SetDock(close, Dock.Right); titleRow.Children.Add(close);
            var labels = new StackPanel { Background = Brushes.Transparent }; heading = Text("", 22, true); subtitle = Text("", 11);
            compactNavigation = new ComboBox { ItemsSource = PageOrder.Select(index => new ComboBoxItem { Content = PageNames[index], Tag = index }).ToArray(), SelectedValuePath = "Tag", SelectedValue = 0, Visibility = Visibility.Collapsed, MinHeight = 34, Foreground = Palette.Text, FontSize = 12 };
            IslandWindow.StyleSessionPicker(compactNavigation, false, Palette); AutomationProperties.SetName(compactNavigation, "Ayar bölümü");
            compactNavigation.SelectionChanged += (_, __) => { if (!syncingNavigation && compactNavigation.SelectedValue is int) SelectPage((int)compactNavigation.SelectedValue); };
            labels.Children.Add(compactNavigation);
            subtitle.Foreground = Palette.Muted; subtitle.Margin = new Thickness(0, 6, 8, 0);
            labels.Children.Add(heading); labels.Children.Add(subtitle); titleRow.Children.Add(labels);
            titleRow.MouseLeftButtonDown += (_, e) => { if ((e.Source == titleRow || e.Source == labels || e.Source is TextBlock) && e.LeftButton == MouseButtonState.Pressed) { try { DragMove(); } catch (InvalidOperationException) { } } };
            body.Children.Add(titleRow);

            page = new StackPanel();
            scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 10, 0) };
            Grid.SetRow(scroll, 1); body.Children.Add(scroll);

            notice = Text("", 11); notice.Foreground = Palette.Muted; notice.Visibility = Visibility.Collapsed;
            notice.Margin = new Thickness(0, 10, 10, 0);
            var footer = new StackPanel(); footer.Children.Add(notice);
            compactRefresh = SettingsButton("Yenile", async () => await RefreshApplicationAsync()); compactRefresh.Visibility = Visibility.Collapsed; compactRefresh.Margin = new Thickness(0, 8, 10, 0); footer.Children.Add(compactRefresh);
            compactExit = SettingsButton("Morf'tan Çık", RequestExitConfirmation, true); compactExit.Visibility = Visibility.Collapsed; compactExit.Margin = new Thickness(0, 8, 10, 0); footer.Children.Add(compactExit);
            Grid.SetRow(footer, 2); body.Children.Add(footer);

            PreviewKeyDown += OnWindowPreviewKeyDown;
            Loaded += (_, __) => { MonitorCatalog.PlaceSettings(this, settings.MonitorDevice); ApplyWindowMaterial(); };
            SizeChanged += (_, __) => ApplyResponsive(ActualWidth);
            DpiChanged += (_, __) => { if (backdrop != null) backdrop.Refresh(true); };
            SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
            Closing += (_, __) => { CloseApplicationsPickers(); FinishApplicationsMotion(); Commit(); };
            Closed += (_, __) => { SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged; backdrop.Dispose(); };
            ApplyWindowMaterial();
            SelectPage(0);
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (HasOpenDropDown(this)) return;
            var focusedText = Keyboard.FocusedElement as TextBox;
            if (focusedText != null && Equals(focusedText.Tag, "ShortcutCapture"))
            {
                Keyboard.ClearFocus();
                e.Handled = true;
                return;
            }
            e.Handled = true;
            if (exitOverlay != null) DismissExitConfirmation();
            else if (resetConfirmation != null) CancelReset();
            else Close();
        }

        private static bool HasOpenDropDown(DependencyObject rootElement)
        {
            var picker = rootElement as ComboBox;
            if (picker != null && picker.IsDropDownOpen) return true;
            foreach (var child in LogicalTreeHelper.GetChildren(rootElement).OfType<DependencyObject>())
                if (HasOpenDropDown(child)) return true;
            return false;
        }

        private void OnSystemParametersChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e == null || e.PropertyName != "HighContrast" || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ThemePalette.Refresh();
                ApplyWindowMaterial();
                if (SelectedPage == 0) SelectPage(0);
            }));
        }

        internal void ApplyWindowMaterial()
        {
            // Settings window stays fixed on Dark Liquid Glass · Hafif Renkli (with HighContrast accessibility).
            bool highContrast = SystemParameters.HighContrast;
            windowMaterial.Update(MaterialSurface.FixedSettingsAppearance, highContrast, 0, Palette.BaseSurfaceColor, Palette.Stroke.Color);
            if (!highContrast)
            {
                root.Background = windowMaterial.Background;
                root.BorderBrush = windowMaterial.Edge;
                root.CornerRadius = new CornerRadius(22);
            }
            else
            {
                root.Background = Palette.Surface;
                root.BorderBrush = Palette.Stroke;
                root.CornerRadius = new CornerRadius(18);
            }
            if (backdrop != null) backdrop.Refresh();
        }

        internal void SetNotice(string value) { notice.Text = value; notice.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; }

        internal void ApplyResponsive(double width)
        {
            bool narrow = width < 520;
            sidebar.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            layout.ColumnDefinitions[0].Width = new GridLength(narrow ? 0 : width < 600 ? 136 : 176);
            body.Margin = new Thickness(width < 600 ? 12 : 24, 20, width < 600 ? 8 : 14, 16);
            compactNavigation.Visibility = compactExit.Visibility = compactRefresh.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
            heading.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void SelectPage(int index)
        {
            if (index < 0 || index >= PageNames.Length) return;
            ResetApplicationsDrawer();
            Commit(); CancelReset(); SetNotice("");
            SelectedPage = index; sleepStatus = mediaStatus = notificationStatus = pipStatus = null; sleepStart = null; cardTarget = null;
            notificationConnect = null;
            syncingNavigation = true; compactNavigation.SelectedValue = index; syncingNavigation = false;
            for (int i = 0; i < navigation.Length; i++)
            {
                navigation[i].Background = i == index ? Palette.AccentDark : Brushes.Transparent;
                navigation[i].Tag = i == index;
                AutomationProperties.SetItemStatus(navigation[i], i == index ? "Seçili" : "");
            }
            heading.Text = PageNames[index]; subtitle.Text = PageDescriptions[index];
            page.Children.Clear(); scroll.ScrollToTop();
            if (index == 0) AppearanceControls();
            else if (index == 1) CapsuleControls();
            else if (index == 2) MediaControls();
            else if (index == 3) WindowsControls();
            else if (index == 4) HotkeyControls();
            else if (index == 6) ApplicationsControls();
            else if (index == 7) TaskbarIslandControls();
            else MaintenanceControls();
            RefreshRuntimeStatus();
        }

        private void AppearanceControls()
        {
            var theme = Labels("Tema", "Sistem seçimi Windows'un uygulama temasını izler.");
            theme.Children.Add(SettingsChoices.Create("Tema", new[] { "Sistem", "Açık", "Koyu" }, (int)ThemePalette.Preference,
                value => selectTheme((ThemePreference)value), "theme", Palette));
            Card(theme);

            Border opacityCard = null, liquidCard = null, colorCard = null;
            Action updateSurfaceControls = () =>
            {
                bool liquid = settings.Style == SurfaceStyle.LiquidGlass;
                if (liquidCard != null) liquidCard.Visibility = liquid ? Visibility.Visible : Visibility.Collapsed;
                if (colorCard != null) colorCard.Visibility = liquid ? Visibility.Collapsed : Visibility.Visible;
                if (opacityCard != null) opacityCard.Visibility = liquid ? Visibility.Collapsed : Visibility.Visible;
            };

            var styles = new[] { SurfaceStyle.Gradient, SurfaceStyle.LiquidGlass };
            int selectedStyle = Array.IndexOf(styles, settings.Style);
            if (selectedStyle < 0) selectedStyle = 1;
            var surface = Labels("Yüzey", "Morf kapsülü, görev çubuğu ve panellerdeki cam tasarımını seçin.");
            surface.Children.Add(SettingsChoices.Create("Yüzey", new[] { "Gradyan", "Liquid Glass" }, selectedStyle,
                value =>
                {
                    settings.Style = styles[value];
                    ThemePalette.ApplySurface(settings.Style, settings.LiquidTransparency, settings.Opacity, settings.GlassTint);
                    updateSurfaceControls();
                    apply(true);
                }, "surface", Palette));
            Card(surface);

            LiquidGlassControls();
            liquidCard = (Border)page.Children[page.Children.Count - 1];

            GlassColorControls();
            colorCard = (Border)page.Children[page.Children.Count - 1];

            Range("Yüzey opaklığı", "Blurlu Gradyan yüzeyinin koyuluğunu ayarlar; metinler net kalır.", 45, 100, settings.Opacity * 100,
                value =>
                {
                    settings.Opacity = value / 100.0;
                    ThemePalette.ApplySurface(settings.Style, settings.LiquidTransparency, settings.Opacity, settings.GlassTint);
                }, !SystemParameters.HighContrast);
            opacityCard = (Border)page.Children[page.Children.Count - 1];

            updateSurfaceControls();
        }

        private void LiquidGlassControls()
        {
            var container = new StackPanel();
            var headerRow = new DockPanel();
            var valueText = Text("%" + Math.Round(settings.LiquidTransparency * 100), 12, true);
            valueText.Foreground = Palette.Muted;
            valueText.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(valueText, Dock.Right);
            headerRow.Children.Add(valueText);
            headerRow.Children.Add(Text("Liquid Glass seviyesi", 13, true));
            container.Children.Add(headerRow);

            var desc = Text("Üç varsayılan seviyeden seçebilir veya çubukla istediğiniz yüzdeye ince ayar yapabilirsiniz.", 11);
            desc.Foreground = Palette.Muted;
            desc.Margin = new Thickness(0, 5, 0, 10);
            container.Children.Add(desc);

            double[] presetValues = { 0.85, 0.50, 0.15 };
            string[] presetLabels = { "Saydam", "Dengeli", "Hafif Renkli" };
            var presetButtons = new Button[presetValues.Length];
            var presetGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-3, 0, -3, 10) };

            bool syncingSlider = false;
            Action<double> updatePresetHighlight = transparency =>
            {
                for (int i = 0; i < presetValues.Length; i++)
                {
                    bool matched = Math.Abs(transparency - presetValues[i]) <= 0.015;
                    presetButtons[i].Background = matched ? Palette.AccentDark : Palette.Shelf;
                    presetButtons[i].BorderBrush = matched ? Palette.Accent : Palette.ControlBorder;
                    presetButtons[i].Tag = matched;
                }
            };

            Slider slider = null;
            for (int i = 0; i < presetLabels.Length; i++)
            {
                int idx = i;
                var chip = SettingsButton(presetLabels[i], () =>
                {
                    double target = presetValues[idx];
                    settings.LiquidTransparency = target;
                    syncingSlider = true;
                    try { if (slider != null) slider.Value = Math.Round(target * 100); }
                    finally { syncingSlider = false; }
                    valueText.Text = "%" + Math.Round(target * 100);
                    updatePresetHighlight(target);
                    ThemePalette.ApplySurface(settings.Style, settings.LiquidTransparency, settings.Opacity, settings.GlassTint);
                    apply(true);
                }, accentTile: true);
                chip.Padding = new Thickness(8, 7, 8, 7);
                chip.Margin = new Thickness(3, 0, 3, 0);
                chip.FontSize = 12;
                AutomationProperties.SetName(chip, "Liquid Glass seviyesi · " + presetLabels[i]);
                presetButtons[i] = chip;
                presetGrid.Children.Add(chip);
            }
            container.Children.Add(presetGrid);

            slider = new Slider
            {
                Minimum = 0, Maximum = 100,
                Value = Math.Round(WidgetSettings.ClampLiquidTransparency(settings.LiquidTransparency) * 100),
                SmallChange = 1, LargeChange = 5, TickFrequency = 1, IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true, IsEnabled = !SystemParameters.HighContrast
            };
            AutomationProperties.SetName(slider, "Liquid Glass yüzdesi");
            slider.ValueChanged += (_, __) =>
            {
                if (syncingSlider) return;
                double pct = Math.Round(slider.Value);
                double next = pct / 100.0;
                settings.LiquidTransparency = next;
                valueText.Text = "%" + pct;
                updatePresetHighlight(next);
                ThemePalette.ApplySurface(settings.Style, settings.LiquidTransparency, settings.Opacity, settings.GlassTint);
                dirty = true;
                apply(false);
            };
            slider.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, __) => Commit()), true);
            slider.PreviewKeyUp += (_, __) => Commit();
            slider.LostMouseCapture += (_, __) => { if (Mouse.LeftButton == MouseButtonState.Released) Commit(); };
            container.Children.Add(slider);

            updatePresetHighlight(settings.LiquidTransparency);
            container.IsEnabled = !SystemParameters.HighContrast;
            Card(container, 14);
        }

        private void CapsuleControls()
        {
            Choice("Konum", "Otomatik konum, yatay görev çubuğunun karşı kenarıdır.", new[] { "Otomatik", "Üst kenar", "Alt kenar" }, (int)settings.Dock,
                value => { settings.Dock = (DockPreference)value; apply(true); });
            var mode = Labels("Kapalı görünüm", "Dinamik ada ekran kenarından ayrı durur.");
            mode.Children.Add(SettingsChoices.Create("Kapalı görünüm", new[] { "Kapsül", "İnce çizgi", "Otomatik gizle", "Dinamik ada" }, (int)settings.DisplayMode,
                value => { settings.DisplayMode = (DisplayMode)value; apply(true); }, "display", Palette)); Card(mode);
            Toggle("Fare üzerine gelince aç", "İnce çizgi görünümünde her zaman etkindir.", settings.OpenOnHover, value => settings.OpenOnHover = value);
            Toggle("Panel sabitleme butonunu göster", "Açık panelin üst çubuğunda sabitleme iğnesini gösterir.", settings.ShowPinButton, value => settings.ShowPinButton = value);

            Border peekCard = null;
            Action updatePeekState = () =>
            {
                if (peekCard == null) return;
                peekCard.IsEnabled = settings.PeekTrackChanges;
                peekCard.Opacity = settings.PeekTrackChanges ? 1.0 : 0.52;
            };
            Toggle("Parça değişimini göster", "İnce çizgi ve otomatik gizlemede yeni parça kısa süre kapsülde görünür.", settings.PeekTrackChanges,
                value => { settings.PeekTrackChanges = value; updatePeekState(); });
            Choice("Mini bildirim süresi", "Üzerinde beklerken kapanmaz; fare ayrılınca kalan süre devam eder.", new[] { "2 saniye", "4 saniye", "6 saniye" }, settings.PeekSeconds / 2 - 1,
                value => { settings.PeekSeconds = (value + 1) * 2; apply(true); });
            peekCard = (Border)page.Children[page.Children.Count - 1];
            updatePeekState();

            Advanced("Gelişmiş davranış ayarları", () =>
            {
                Range("Açılma gecikmesi", "İmleç geçerken yanlış açılmayı azaltır.", 0, 1000, settings.HoverDelayMs, value => settings.HoverDelayMs = (int)Math.Round(value), true, "ms");
                Range("Kapsül genişliği", "Medya çalarken kapalı kapsül genişliği.", 150, 280, settings.CompactWidth, value => settings.CompactWidth = (int)Math.Round(value), true, "px");
                Toggle("Boştayken gizle", "Medya veya raf öğesi yoksa kapsül gizlenir.", settings.HideWhenIdle, value => settings.HideWhenIdle = value);
                Toggle("Uzun başlıkları kaydır", "Görünür kapsülde medya çalarken uzun başlığı kaydırır.", settings.ScrollTitles, value => settings.ScrollTitles = value);
                Toggle("Windows bildirim durumuna uy", "Sunum veya meşgul durumundayken mini bildirimi gizler.", settings.RespectQuietState, value => settings.RespectQuietState = value);
            });
        }

        private void MediaControls()
        {
            SectionTitle("Oynatma");
            Border resumeCard = null;
            Action updateResumeState = () =>
            {
                if (resumeCard == null) return;
                resumeCard.IsEnabled = settings.AutoPauseOthers;
                resumeCard.Opacity = settings.AutoPauseOthers ? 1.0 : 0.52;
            };
            Toggle("Yeni medya başlayınca diğerini duraklat", "Çalan diğer Windows medya oturumlarını otomatik duraklatır.", settings.AutoPauseOthers,
                value => { settings.AutoPauseOthers = value; updateResumeState(); });
            Toggle("Araya giren medya kapanınca müziğe dön", "Morf'un duraklattığı önceki müziği güvenli şekilde devam ettirir.", settings.ResumeInterrupted, value => settings.ResumeInterrupted = value);
            resumeCard = (Border)page.Children[page.Children.Count - 1];
            updateResumeState();
            Toggle("Süre çubuğunu göster", "Oynatıcı destekliyorsa tek tıkla veya sürükleyerek konum seçin.", settings.ShowTimeline, value => settings.ShowTimeline = value);

            SectionTitle("Ses");
            Border volumeTargetCard = null, volumeAreaCard = null;
            Action updateVolumeState = () =>
            {
                bool on = settings.ScrollVolume;
                if (volumeTargetCard != null) { volumeTargetCard.IsEnabled = on; volumeTargetCard.Opacity = on ? 1.0 : 0.52; }
                if (volumeAreaCard != null) { volumeAreaCard.IsEnabled = on; volumeAreaCard.Opacity = on ? 1.0 : 0.52; }
            };
            Toggle("Windows ses denetimi", "Kapsül üzerinde tekerlekle ve kaydırıcıyla ses ayarı.", settings.ScrollVolume,
                value => { settings.ScrollVolume = value; updateVolumeState(); });
            Choice("Ses hedefi", "Oynatıcı sesi yalnızca seçili medya uygulamasını etkiler.", new[] { "Sistem sesi", "Oynatıcı sesi" }, settings.PlayerVolume ? 1 : 0,
                value => { settings.PlayerVolume = value == 1; apply(true); });
            volumeTargetCard = (Border)page.Children[page.Children.Count - 1];
            Choice("Ses tekerleği alanı", "Fare tekerleğinin sesi değiştireceği bölge.", new[] { "Tüm kapsül", "Yalnızca hoparlör" }, settings.ScrollVolumeOnWholeIsland ? 0 : 1,
                value => { settings.ScrollVolumeOnWholeIsland = value == 0; apply(true); });
            volumeAreaCard = (Border)page.Children[page.Children.Count - 1];
            updateVolumeState();

            SectionTitle("Pencere içinde video");
            PictureInPictureControls();

            SectionTitle("Zamanlayıcı");
            SleepControls();

            Advanced("Gelişmiş medya ayarları", () =>
            {
                SourceRuleControls(false);
                ActionRow("Önceki müziğe dönüş", "", "Önceki müziğe dön", async () =>
                {
                    if (actions.ResumePrevious != null) await actions.ResumePrevious();
                    RefreshRuntimeStatus();
                }, out mediaStatus);
            });
        }

        private void WindowsControls()
        {
            var startup = Toggle("Windows ile başlat", "Yalnızca bu seçeneği açtığınızda Windows başlangıcına eklenir.", settings.StartWithWindows, null);
            startup.Click += async (_, __) =>
            {
                startup.IsEnabled = false;
                try
                {
                    bool enabled = startup.IsChecked == true;
                    bool applied = actions.ConfigureStartupAsync != null ? await actions.ConfigureStartupAsync(enabled) : configureStartup != null && configureStartup(enabled);
                    if (applied) apply(true); else startup.IsChecked = settings.StartWithWindows;
                }
                finally { startup.IsEnabled = true; }
            };
            Toggle("Bildirim alanı simgesi", "Aç, ayarlar, 15 dakika gizle ve çıkış seçeneklerine erişim sağlar.", settings.ShowTrayIcon, value => settings.ShowTrayIcon = value);
            Toggle("Oyunlarda gizle", "Algılanan oyunlarda kısayolla da ekran önüne gelmez.", settings.HideInGames, value => settings.HideInGames = value);
            Toggle("Tüm masaüstlerinde göster", "Masaüstü değiştiğinde kapsül sizi izler.", settings.FollowDesktops, value => settings.FollowDesktops = value);
            ActionRow("Geçici gizleme", "15 dakika boyunca ana hap ve mini bildirim görünmez. Kısayolla iptal edilebilir.", "15 dakika gizle",
                () => { if (actions.HideTemporarily != null) actions.HideTemporarily(); });

            Advanced("Gelişmiş sistem ayarları", () =>
            {
                MonitorChoice();
                Choice("Hafif mod", "Otomatik: pilde veya tasarrufta hareketi azaltır.", new[] { "Otomatik (varsayılan)", "Her zaman", "Kapalı" }, (int)settings.Lightweight,
                    value => { settings.Lightweight = (LightweightMode)value; apply(true); });
                Toggle("Diğer tam ekran pencerelerde de gizle", "Tarayıcı ve video gibi tam ekran pencereler için ayrı tercih.", settings.HideInFullscreen, value => settings.HideInFullscreen = value);
                RulesControls();
            });
        }

        private void Commit() { if (!dirty) return; dirty = false; apply(true); }

        private void GlassColorControls()
        {
            var card = Labels("Renk", "Tek tip bir yüzey rengi seçin veya kendi HEX kodunuzu girin.");
            var swatches = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var input = StyledTextBox(settings.GlassTint ?? "", 7);
            input.Width = 104;
            input.Padding = new Thickness(8, 6, 8, 6);
            input.VerticalContentAlignment = VerticalAlignment.Center;
            input.Margin = new Thickness(0, 0, 8, 4);
            AutomationProperties.SetName(input, "Yüzey rengi HEX kodu");

            var labels = new[] { "Okyanus", "Adaçayı", "Leylak", "Kehribar", "Gül", "Arduvaz" };
            var colors = new[] { "#5078BA", "#52846C", "#896DB7", "#B88746", "#BA6786", "#465166" };
            var swatchRings = new Border[colors.Length];
            Action<string> updateSwatches = current =>
            {
                string norm = WidgetSettings.NormalizeGlassTint(current);
                for (int i = 0; i < colors.Length; i++)
                    if (swatchRings[i] != null)
                        swatchRings[i].BorderBrush = string.Equals(norm, colors[i], StringComparison.OrdinalIgnoreCase) ? Palette.Accent : Brushes.Transparent;
            };
            Action<string> select = value =>
            {
                string tint = WidgetSettings.NormalizeGlassTint(value);
                if (!string.IsNullOrWhiteSpace(value) && tint.Length == 0)
                {
                    SetNotice("Altı haneli bir renk kodu girin. Örnek #5078BA");
                    return;
                }
                input.Text = tint;
                settings.GlassTint = tint;
                updateSwatches(tint);
                ThemePalette.ApplySurface(settings.Style, settings.LiquidTransparency, settings.Opacity, settings.GlassTint);
                apply(true);
                SetNotice("");
            };
            for (int index = 0; index < colors.Length; index++)
            {
                string hex = colors[index];
                string name = labels[index];
                var dot = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) };
                var ring = swatchRings[index] = new Border { CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2),
                    BorderBrush = Brushes.Transparent, Padding = new Thickness(2), Child = dot };
                var swatch = SettingsButton(name, () => select(hex), navigation: true);
                swatch.Content = ring;
                swatch.Padding = new Thickness(3);
                swatch.Margin = new Thickness(0, 0, 6, 4);
                swatch.ToolTip = name;
                AutomationProperties.SetName(swatch, name);
                swatches.Children.Add(swatch);
            }
            updateSwatches(settings.GlassTint);
            controls.Children.Add(input);
            var applyColor = SettingsButton("Uygula", () => select(input.Text));
            applyColor.Margin = new Thickness(0, 0, 8, 4);
            controls.Children.Add(applyColor);
            var resetColor = SettingsButton("Varsayılan", () => select(""));
            resetColor.Margin = new Thickness(0, 0, 0, 4);
            controls.Children.Add(resetColor);
            input.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { select(input.Text); e.Handled = true; } };
            card.Children.Add(swatches);
            card.Children.Add(controls);
            card.IsEnabled = !SystemParameters.HighContrast;
            Card(card);
        }

        private void TaskbarIslandControls()
        {
            var taskbar = Toggle("Görev Adası", "Altta Morf görev çubuğu açar ve uygunsa Windows görev çubuğunun yerini alır.",
                settings.TaskbarIsland, null);
            var winStatusToggle = Toggle("Windows görev çubuğu gizliyken durum özeti",
                "Görev Adası kapalıyken Windows görev çubuğu otomatik gizlenirse alt ortada özet gösterir.",
                settings.WindowsTaskbarHiddenStatus, value => settings.WindowsTaskbarHiddenStatus = value);
            var winStatusCard = (Border)page.Children[page.Children.Count - 1];
            Action updateWinStatusCard = () =>
            {
                bool active = !settings.TaskbarIsland;
                winStatusToggle.IsEnabled = active;
                winStatusCard.Opacity = active ? 1.0 : 0.52;
            };
            updateWinStatusCard();

            var optionsHost = new StackPanel();
            page.Children.Add(optionsHost);

            Action renderOptions = () =>
            {
                optionsHost.Children.Clear();
                updateWinStatusCard();
                if (!settings.TaskbarIsland) return;
                var previousTarget = cardTarget;
                cardTarget = optionsHost;
                try
                {
                    CheckBox hiddenStatusToggle = null;
                    Border hiddenStatusCard = null;
                    Action updateHiddenStatusState = () =>
                    {
                        bool smartHide = !settings.TaskbarReserveSpace;
                        if (hiddenStatusToggle != null) hiddenStatusToggle.IsEnabled = smartHide;
                        if (hiddenStatusCard != null) hiddenStatusCard.Opacity = smartHide ? 1 : 0.52;
                    };
                    var placementCard = Labels("Pencere yerleşimi", "Akıllı gizleme çakışan pencerelerde alt kenardan açılır. Çubuğa yer ayır, pencereleri üstünde tutar.");
                    placementCard.Children.Add(SettingsChoices.Create("Pencere yerleşimi", new[] { "Akıllı gizleme", "Çubuğa yer ayır" },
                        settings.TaskbarReserveSpace ? 1 : 0, value => { settings.TaskbarReserveSpace = value == 1; updateHiddenStatusState(); apply(true); }, palette: Palette));
                    Card(placementCard);
                    hiddenStatusToggle = Toggle("Gizliyken durum özeti", "Akıllı gizleme çubuğu sakladığında pil, saat ve bağlantıyı alt ortada gösterir.",
                        settings.TaskbarHiddenStatus, value => settings.TaskbarHiddenStatus = value);
                    hiddenStatusCard = (Border)optionsHost.Children[optionsHost.Children.Count - 1];
                    updateHiddenStatusState();
                    Choice("Görev Adası panelleri", "Başlat, Hızlı Ayarlar, bildirimler ve takvim için panel görünümü.",
                        new[] { "Windows panelleri", "Morf cam panelleri" }, settings.TaskbarUseNativeFlyouts ? 0 : 1,
                        value => { settings.TaskbarUseNativeFlyouts = value == 0; apply(true); });

                    // Grouped single card for the 5 taskbar element visibility switches
                    var elements = new StackPanel();
                    var groupTitle = Text("Görev çubuğu öğeleri", 13, true);
                    groupTitle.Margin = new Thickness(0, 0, 0, 6);
                    elements.Children.Add(groupTitle);
                    AddGroupedToggle(elements, "Arama düğmesi", "Seçtiğiniz panelde aramayı açar.", settings.TaskbarShowSearch, value => settings.TaskbarShowSearch = value, first: true);
                    AddGroupedToggle(elements, "Görev Görünümü düğmesi", "Açık pencereleri ve sanal masaüstlerini (Win+Tab) gösterir.", settings.TaskbarShowTaskView, value => settings.TaskbarShowTaskView = value);
                    AddGroupedToggle(elements, "Gizli simgeler", "Windows bildirim alanındaki gizli uygulamaları gösterir.", settings.TaskbarShowTrayOverflow, value => settings.TaskbarShowTrayOverflow = value);
                    AddGroupedToggle(elements, "Hızlı Ayarlar (Wi-Fi, Ses, Parlaklık, Pil)", "Tek tıkla Hızlı Ayarlar'ı, sağ tıkla Ses Karıştırıcısı'nı açar.", settings.TaskbarShowQuickSettings, value => settings.TaskbarShowQuickSettings = value);
                    AddGroupedToggle(elements, "Saat, tarih ve bildirimler", "Tıklayınca Bildirim Merkezi ve Takvim'i açar.", settings.TaskbarShowClock, value => settings.TaskbarShowClock = value);
                    Card(elements);

                    if (actions.SyncTaskbarPins != null)
                    {
                        ActionRow("Windows sabit uygulamaları", "Windows'taki sabit uygulamaları Morf listenize ekler.", "Windows'tan içe aktar", () =>
                        {
                            SetNotice(actions.SyncTaskbarPins()
                                ? "Windows sabit uygulamaları listenize eklendi."
                                : "Sabit uygulamalar kaydedilemedi.");
                        });
                    }
                }
                finally { cardTarget = previousTarget; }
            };

            renderOptions();
            taskbar.Click += (_, __) =>
            {
                if (actions.ConfigureTaskbarIsland != null)
                    SetNotice(actions.ConfigureTaskbarIsland(taskbar.IsChecked == true));
                else
                {
                    settings.TaskbarIsland = taskbar.IsChecked == true;
                    apply(true);
                }
                taskbar.IsChecked = settings.TaskbarIsland;
                renderOptions();
            };
        }

        private void AddGroupedToggle(StackPanel parent, string title, string detail, bool enabled, Action<bool> change, bool first = false)
        {
            if (!first)
                parent.Children.Add(new Border { Height = 1, Background = Palette.Stroke, Margin = new Thickness(0, 10, 0, 10) });
            var check = new CheckBox { IsChecked = enabled, Width = 40, Height = 24, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            AutomationProperties.SetName(check, title);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = Labels(title, detail);
            labels.Margin = new Thickness(0, 0, 18, 0);
            row.Children.Add(labels);
            Grid.SetColumn(check, 1);
            row.Children.Add(check);
            if (change != null) check.Click += (_, __) => { change(check.IsChecked == true); apply(true); };
            parent.Children.Add(row);
        }

        private void PictureInPictureControls()
        {
            var toggle = Toggle("Pencere içinde video · PiP", "Videoyu çalışırken üstte tutun ve Morf ile eşleyin.", settings.PictureInPicture, null);
            var options = new StackPanel();
            var previousTarget = cardTarget;
            cardTarget = options;
            Border seekCard = null;
            Action updateSeek = () => seekCard.Visibility = settings.PictureInPictureMode == PipMode.Standard ? Visibility.Collapsed : Visibility.Visible;
            try
            {
                Choice("Video penceresi", "Değişiklik sonraki PiP açılışında uygulanır.",
                    new[] { "Standart PiP", "Çerçevesiz (Morf)", "Tarayıcı + Morf" }, (int)settings.PictureInPictureMode,
                    value => { settings.PictureInPictureMode = (PipMode)value; updateSeek(); apply(true); });
                Choice("PiP sarma süresi", "İleri ve geri sarma düğmeleri.",
                    new[] { "10 saniye", "5 saniye", "15 saniye" }, settings.PictureInPictureSeekSeconds == 5 ? 1 : settings.PictureInPictureSeekSeconds == 15 ? 2 : 0,
                    value => { settings.PictureInPictureSeekSeconds = value == 1 ? 5 : value == 2 ? 15 : 10; apply(true); });
                seekCard = (Border)options.Children[options.Children.Count - 1];
                ActionRow("Tarayıcı uzantısı", "", "Uzantıyı kur",
                    () => { if (actions.SetupPictureInPicture != null) actions.SetupPictureInPicture(); }, out pipStatus);
            }
            finally { cardTarget = previousTarget; }
            page.Children.Add(options);
            updateSeek();
            options.Visibility = settings.PictureInPicture ? Visibility.Visible : Visibility.Collapsed;
            toggle.Click += (_, __) =>
            {
                settings.PictureInPicture = toggle.IsChecked == true;
                options.Visibility = settings.PictureInPicture ? Visibility.Visible : Visibility.Collapsed;
                apply(true);
                RefreshPictureInPictureStatus();
            };
        }

        internal void RefreshPictureInPictureStatus()
        {
            if (pipStatus == null) return;
            string status = actions.PictureInPictureStatus == null ? "" : actions.PictureInPictureStatus();
            pipStatus.Text = status;
            pipStatus.Visibility = string.IsNullOrWhiteSpace(status) ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void RefreshRuntimeStatus()
        {
            RefreshPictureInPictureStatus();
            if (notificationStatus != null)
            {
                string status = !settings.WindowsNotifications ? "Kapalı" : (actions.NotificationStatus == null ? "Bağlı değil" : actions.NotificationStatus());
                notificationStatus.Text = status;
                notificationStatus.Visibility = string.IsNullOrWhiteSpace(status) ? Visibility.Collapsed : Visibility.Visible;
            }
            if (notificationConnect != null) notificationConnect.IsEnabled = settings.WindowsNotifications && actions.NotificationAvailable != null && actions.NotificationAvailable();
            shortcuts.Text = settings.PanelHotkey + " · Aç / kapat\nEsc · Paneli kapat";
            if (mediaStatus != null)
            {
                string status = actions.MediaStatus == null ? "Medya durumu kullanılamıyor." : actions.MediaStatus();
                mediaStatus.Text = status;
                mediaStatus.Visibility = string.IsNullOrWhiteSpace(status) ? Visibility.Collapsed : Visibility.Visible;
            }
            if (sleepStart != null) sleepStart.Content = actions.SleepActive != null && actions.SleepActive() ? "Değiştir" : "Başlat";
            if (sleepStatus != null) sleepStatus.Text = actions.SleepStatus == null ? "Kapalı" : actions.SleepStatus();
        }

        private void MonitorChoice()
        {
            var monitors = MonitorCatalog.All(); var labels = new System.Collections.Generic.List<string> { "Ana ekran (varsayılan)" };
            var devices = new System.Collections.Generic.List<string> { "" }; int selected = 0;
            foreach (var monitor in monitors) { labels.Add(monitor.ToString()); devices.Add(monitor.Device); }
            if (!string.IsNullOrEmpty(settings.MonitorDevice) && !devices.Contains(settings.MonitorDevice))
            { labels.Add("Bağlı değil · " + settings.MonitorDevice.Replace("\\\\.\\", "")); devices.Add(settings.MonitorDevice); }
            selected = devices.IndexOf(settings.MonitorDevice ?? "");
            Choice("Ekran", "Seçili ekran çıkarılırsa otomatik olarak ana ekrana dönülür.", labels.ToArray(), Math.Max(0, selected),
                value => { settings.MonitorDevice = devices[value]; apply(true); });
        }

        private void RulesControls()
        {
            var card = Labels("Uygulama kuralları", "Seçtiğiniz uygulamalarda Morf'u gizleyin veya tam ekranda bile görünür bırakın. En fazla 32 uygulama.");
            var add = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            add.ColumnDefinitions.Add(new ColumnDefinition()); add.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var picker = new ComboBox { MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = Palette.Text, FontSize = 12 };
            IslandWindow.StyleSessionPicker(picker, false, Palette); AutomationProperties.SetName(picker, "Kural için uygulama seç");
            picker.Items.Add(new ComboBoxItem { Content = "Açık uygulamalardan seç…" }); picker.SelectedIndex = 0; add.Children.Add(picker);
            var addButton = SettingsButton("Ekle", () =>
            {
                var selected = picker.SelectedItem as ComboBoxItem;
                if (selected != null && selected.Tag is string) AddApplicationRule((string)selected.Tag);
            });
            addButton.IsEnabled = false;
            addButton.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(addButton, 1); add.Children.Add(addButton);
            picker.SelectionChanged += (_, __) => { var item = picker.SelectedItem as ComboBoxItem; addButton.IsEnabled = item != null && item.Tag is string; };
            bool loaded = false, loading = false;
            Func<Task> refresh = async () =>
            {
                if (loading) return;
                loading = true;
                try
                {
                    string[] names = await Task.Run(() => ApplicationCatalog.OpenProcessNames());
                    picker.Items.Clear();
                    picker.Items.Add(new ComboBoxItem { Content = names.Length == 0 ? "Açık uygulama bulunamadı" : "Uygulama seç…" });
                    foreach (string name in names) picker.Items.Add(new ComboBoxItem { Content = name + ".exe", Tag = name });
                    picker.SelectedIndex = 0;
                    loaded = true;
                }
                catch { SetNotice("Uygulama listesi okunamadı. Dosyadan seçim yapabilir veya yeniden deneyebilirsiniz."); }
                finally { loading = false; }
            };
            picker.DropDownOpened += async (_, __) => { if (!loaded) await refresh(); };
            card.Children.Add(add);
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
            var pickFile = SettingsButton("Dosyadan seç…", SelectApplicationFile); pickFile.Margin = new Thickness(0, 0, 8, 6);
            var refreshList = SettingsButton("Listeyi yenile", async () => await refresh()); refreshList.Margin = new Thickness(0, 0, 0, 6);
            buttons.Children.Add(pickFile);
            buttons.Children.Add(refreshList); card.Children.Add(buttons);
            ApplicationRules rules; ApplicationRules.TryParse(settings.AppRules, out rules);
            if (rules.Entries.Length == 0)
            {
                var emptyRules = Text("Henüz özel kural yok. Eklenen uygulama ilk olarak gizlenir.", 11);
                emptyRules.Foreground = Palette.Muted;
                card.Children.Add(emptyRules);
            }
            foreach (var entry in rules.Entries)
            {
                string process = entry.Key;
                var item = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Tag = process };
                var title = new DockPanel(); var remove = SettingsButton("Kaldır", () => ChangeApplicationRule(process, null));
                AutomationProperties.SetName(remove, process + " kuralını kaldır"); DockPanel.SetDock(remove, Dock.Right); title.Children.Add(remove);
                title.Children.Add(Text(process + ".exe", 12, true)); item.Children.Add(title);
                item.Children.Add(SettingsChoices.Create(process + " kuralı", new[] { "Gizle", "Göster" }, entry.Value ? 0 : 1,
                    value => ChangeApplicationRule(process, value == 0), palette: Palette));
                card.Children.Add(item);
            }
            Card(card);
        }

        private void AddApplicationRule(string process)
        {
            ApplicationRules rules; ApplicationRules.TryParse(settings.AppRules, out rules);
            if (rules.Hidden(process).HasValue) { SetNotice("Bu uygulama için zaten bir kural var; mevcut seçimi değiştirebilirsiniz."); return; }
            SetNotice("");
            ChangeApplicationRule(process, true);
        }

        private void ChangeApplicationRule(string process, bool? hidden)
        {
            ApplicationRules rules; ApplicationRules.TryParse(settings.AppRules, out rules);
            var entries = rules.Entries.Where(item => !item.Key.Equals(process, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.Key + ".exe = " + (item.Value ? "gizle" : "göster")).ToList();
            if (hidden.HasValue) entries.Add(process + ".exe = " + (hidden.Value ? "gizle" : "göster"));
            if (!ApplicationRules.TryParse(string.Join("\n", entries), out rules)) { SetNotice("Kural eklenemedi. En fazla 32 geçerli uygulama seçilebilir."); return; }
            SetNotice("");
            settings.AppRules = rules.Text; apply(true); SelectPage(3);
            var advanced = page.Children.OfType<Expander>().Last(); advanced.IsExpanded = true;
            var group = (StackPanel)advanced.Content;
            var card = ((Border)group.Children[group.Children.Count - 1]).Child as StackPanel;
            var edited = card.Children.OfType<StackPanel>().FirstOrDefault(item => string.Equals(item.Tag as string, process, StringComparison.OrdinalIgnoreCase));
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => (edited ?? card).BringIntoView()));
        }

        private void SelectApplicationFile()
        {
            try
            {
                var picker = new OpenFileDialog { Title = "Kural için uygulama seç", Filter = "Windows uygulaması (*.exe)|*.exe", CheckFileExists = true, Multiselect = false };
                if (picker.ShowDialog(this) == true && System.IO.Path.GetExtension(picker.FileName).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                    AddApplicationRule(System.IO.Path.GetFileNameWithoutExtension(picker.FileName));
            }
            catch { SetNotice("Uygulama seçilemedi. Yeniden deneyebilirsiniz."); }
        }

        private void HotkeyControls()
        {
            string[] titles = HotkeySet.Titles;
            var inputs = new TextBox[titles.Length];
            string[] values = settings.Hotkeys;
            for (int i = 0; i < inputs.Length; i++)
            {
                bool isPanelHotkey = i == 0;
                var card = new Grid();
                card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
                card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var labels = Labels(titles[i], isPanelHotkey ? "Varsayılan: Ctrl+Alt+M" : "İsteğe bağlı");
                labels.VerticalAlignment = VerticalAlignment.Center; labels.Margin = new Thickness(0, 0, 10, 0); card.Children.Add(labels);
                var input = inputs[i] = Editor(values[i], 40);
                input.Tag = "ShortcutCapture";
                input.IsReadOnly = true; input.TextWrapping = TextWrapping.NoWrap;
                input.Margin = new Thickness(0); input.VerticalAlignment = VerticalAlignment.Center;
                input.ToolTip = "Tıklayın ve tuşlara basın. Sil: temizle · Esc: vazgeç";
                AutomationProperties.SetName(input, titles[i] + " kısayolu");
                input.PreviewKeyDown += (_, e) => CaptureShortcut(input, e, isPanelHotkey);
                Grid.SetColumn(input, 1); card.Children.Add(input);
                string fallback = isPanelHotkey ? "Ctrl+Alt+M" : "";
                var clear = SettingsButton(isPanelHotkey ? "↺" : "×", () => input.Text = fallback);
                clear.ToolTip = isPanelHotkey ? "Varsayılana dön" : "Temizle";
                AutomationProperties.SetName(clear, titles[i] + " · " + clear.ToolTip);
                clear.Width = 34; clear.Height = 34; clear.Padding = new Thickness(0); clear.VerticalAlignment = VerticalAlignment.Center;
                clear.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(clear, 2); card.Children.Add(clear); Card(card);
            }
            var applyButton = SettingsButton("Kısayolları uygula", () =>
            {
                if (actions.ConfigureHotkeys == null) { SetNotice("Kısayollar bu görünümde değiştirilemiyor."); return; }
                SetNotice("");
                if (actions.ConfigureHotkeys(inputs.Select(input => input.Text).ToArray()))
                {
                    if (string.IsNullOrEmpty(notice.Text)) SetNotice("Kısayollar uygulandı.");
                    SelectPage(4);
                }
            });
            applyButton.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(applyButton);
        }

        private void CaptureShortcut(TextBox input, KeyEventArgs e, bool isPanelHotkey)
        {
            if (e.Key == Key.Tab) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { Keyboard.ClearFocus(); return; }
            if (e.Key == Key.Back || e.Key == Key.Delete) { input.Text = isPanelHotkey ? "Ctrl+Alt+M" : ""; return; }
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt
                || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;
            var modifiers = Keyboard.Modifiers;
            string name = key >= Key.D0 && key <= Key.D9 ? ((int)(key - Key.D0)).ToString()
                : key >= Key.NumPad0 && key <= Key.NumPad9 ? ((int)(key - Key.NumPad0)).ToString() : key.ToString();
            string text = ((modifiers & ModifierKeys.Control) != 0 ? "Ctrl+" : "")
                + ((modifiers & ModifierKeys.Alt) != 0 ? "Alt+" : "") + ((modifiers & ModifierKeys.Shift) != 0 ? "Shift+" : "") + name;
            HotkeyBinding binding;
            if ((modifiers & ModifierKeys.Windows) == 0 && HotkeyBinding.TryParse(text, out binding))
            { input.Text = binding.Text; SetNotice(""); }
            else SetNotice("Ctrl veya Alt ile bir harf, sayı ya da F tuşu seçin. F12 kullanılamaz.");
        }

        private void SleepControls()
        {
            var card = new Grid(); card.ColumnDefinitions.Add(new ColumnDefinition()); card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var labels = Labels("Uyku zamanlayıcısı", "Süre sonunda çalan medya duraklatılır; bilgisayar kapanmaz.");
            labels.Margin = new Thickness(0, 0, 14, 0); card.Children.Add(labels);
            sleepStatus = Text("", 11); sleepStatus.Foreground = Palette.Muted; sleepStatus.Margin = new Thickness(0, 6, 0, 0); labels.Children.Add(sleepStatus);
            int minutes = actions.SleepMinutes == null ? 30 : actions.SleepMinutes();
            int selected = minutes == 15 ? 0 : minutes == 60 ? 2 : 1;
            var controls = new StackPanel { Width = 224, VerticalAlignment = VerticalAlignment.Center };
            var choices = SettingsChoices.Create("Uyku süresi", new[] { "15 dk", "30 dk", "60 dk" }, selected, value => selected = value, palette: Palette);
            choices.Margin = new Thickness(-3.5, 0, -3.5, -7);
            controls.Children.Add(choices);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            sleepStart = SettingsButton("Başlat", () => { if (actions.StartSleep != null) actions.StartSleep(new[] { 15, 30, 60 }[selected]); RefreshRuntimeStatus(); });
            sleepStart.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(sleepStart);
            row.Children.Add(SettingsButton("İptal et", () => { if (actions.CancelSleep != null) actions.CancelSleep(); RefreshRuntimeStatus(); }));
            controls.Children.Add(row); Grid.SetColumn(controls, 1); card.Children.Add(controls);
            card.SizeChanged += (_, __) =>
            {
                bool narrow = card.ActualWidth < 400;
                Grid.SetColumnSpan(labels, narrow ? 2 : 1); Grid.SetColumn(controls, narrow ? 0 : 1);
                Grid.SetColumnSpan(controls, narrow ? 2 : 1); Grid.SetRow(controls, narrow ? 1 : 0);
                controls.Width = narrow ? double.NaN : 224;
                controls.Margin = narrow ? new Thickness(0, 10, 0, 0) : new Thickness(0);
            };
            Card(card);
        }

        private void MaintenanceControls()
        {
            Card(Labels("Morf " + BuildInfo.Version, "Tüm ayarlar ve dosya rafı yerel olarak cihazınızda tutulur; otomatik veri gönderimi yoktur."));

            ActionRow("Varsayılan ayarlar", "Tüm tercihler varsayılana döner; geçici raftaki dosyaların asılları korunur.", "Varsayılanlara dön…", ShowResetConfirmation);

            Advanced("Yerel tanılama", () =>
            {
                var card = Labels("Tanılama raporu", "Yalnızca bu bölüm açıldığında veya Yenile'ye basıldığında okunur.");
                var report = Editor("", 10000); report.IsReadOnly = true; report.Height = 200; report.AcceptsReturn = true;
                report.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; AutomationProperties.SetName(report, "Yerel tanılama raporu");
                Action refresh = () => { try { report.Text = actions.Diagnostics == null ? "Tanılama bu görünümde kullanılamıyor." : actions.Diagnostics(); } catch { report.Text = "Tanılama okunamadı. Yeniden deneyebilirsiniz."; } };
                refresh(); card.Children.Add(report);
                var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                var refreshBtn = SettingsButton("Yenile", () => refresh()); refreshBtn.Margin = new Thickness(0, 0, 8, 4);
                var copyBtn = SettingsButton("Tanılamayı kopyala", () => { if (actions.CopyDiagnostics != null) actions.CopyDiagnostics(report.Text); }); copyBtn.Margin = new Thickness(0, 0, 0, 4);
                buttons.Children.Add(refreshBtn);
                buttons.Children.Add(copyBtn);
                card.Children.Add(buttons);
                Card(card);
            });
        }

        private void ShowResetConfirmation()
        {
            if (resetConfirmation != null) return;
            Commit();
            var content = Labels("Varsayılan ayarlara dönülsün mü?", "Bu işlem tercihlerinizin üzerine yazar. Windows ile başlat kapatılır. Raf öğeleri kaldırılmaz.");
            var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var cancel = SettingsButton("Vazgeç", CancelReset); cancel.IsDefault = true; cancel.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(cancel);
            Button reset = null;
            reset = SettingsButton("Evet, varsayılanlara dön", async () =>
            {
                reset.IsEnabled = false;
                try
                {
                    bool applied = actions.ResetAsync != null ? await actions.ResetAsync() : actions.Reset != null && actions.Reset();
                    if (applied) { CancelReset(); SelectPage(5); }
                    else if (actions.Reset == null && actions.ResetAsync == null) SetNotice("Sıfırlama bu görünümde kullanılamıyor.");
                }
                finally { reset.IsEnabled = true; }
            });
            reset.Margin = new Thickness(0, 0, 0, 6);
            row.Children.Add(reset);
            content.Children.Add(row);
            resetConfirmation = new Border { Child = content, Background = Palette.Card, BorderBrush = Palette.Accent, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12) };
            page.Children.Add(resetConfirmation); resetConfirmation.BringIntoView(); cancel.Focus();
        }

        private void CancelReset() { if (resetConfirmation != null) { page.Children.Remove(resetConfirmation); resetConfirmation = null; } }

        internal void RequestExitConfirmation()
        {
            if (exitOverlay != null) return;
            Commit(); CancelReset();
            int count = actions.ShelfCount == null ? 0 : actions.ShelfCount();
            var content = Labels("Morf'tan çıkmak istediğinize emin misiniz?", count > 0
                ? "Raftaki " + count + " öğenin geçici listesi boşalacak. Dosyaların asılları korunur. Müzik kendi uygulamasında devam eder."
                : "Morf kapanacak. Müzik kendi uygulamasında çalmaya devam eder.");
            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var cancel = SettingsButton("Vazgeç", DismissExitConfirmation); cancel.IsDefault = true; cancel.IsCancel = true; cancel.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(cancel); row.Children.Add(SettingsButton("Evet, Morf'tan çık", () => { DismissExitConfirmation(); if (actions.Exit != null) actions.Exit(); }, true)); content.Children.Add(row);
            var card = new Border { Child = content, Background = Palette.TooltipSurface, BorderBrush = Palette.PopupBorder,
                BorderThickness = new Thickness(1), Padding = new Thickness(24), CornerRadius = new CornerRadius(20),
                MaxWidth = 420, Margin = new Thickness(16), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            exitOverlay = new Border { Background = new SolidColorBrush(Color.FromArgb(145, 0, 0, 0)), CornerRadius = root.CornerRadius, Child = card };
            Grid.SetColumnSpan(exitOverlay, 2); Panel.SetZIndex(exitOverlay, 100);
            KeyboardNavigation.SetTabNavigation(exitOverlay, KeyboardNavigationMode.Cycle);
            sidebar.IsEnabled = body.IsEnabled = false;
            layout.Children.Add(exitOverlay); cancel.Focus();
        }

        private void DismissExitConfirmation()
        {
            if (exitOverlay == null) return;
            layout.Children.Remove(exitOverlay); exitOverlay = null;
            sidebar.IsEnabled = body.IsEnabled = true;
            (compactExit.Visibility == Visibility.Visible ? compactExit : navigation[SelectedPage]).Focus();
        }

        private async Task RefreshApplicationAsync()
        {
            if (refreshingApplication || actions.RefreshApplication == null) return;
            refreshingApplication = true; refreshButton.IsEnabled = compactRefresh.IsEnabled = false;
            SetNotice("Görünüm ve bağlantılar yenileniyor…");
            try { Commit(); SetNotice(await actions.RefreshApplication()); RefreshRuntimeStatus(); }
            catch (Exception) { SetNotice("Yenileme tamamlanamadı. Raf ve ayarlar korundu; yeniden deneyebilirsiniz."); }
            finally { refreshingApplication = false; refreshButton.IsEnabled = compactRefresh.IsEnabled = true; }
        }

        private TextBox StyledTextBox(string value, int maximum)
        {
            var box = new TextBox { Text = value ?? "", MaxLength = maximum, Padding = new Thickness(9, 7, 9, 7), FontSize = 12 };
            box.SetResourceReference(StyleProperty, "MorfTextBox");
            return box;
        }

        private TextBox Editor(string value, int maximum)
        {
            var box = StyledTextBox(value, maximum);
            box.Margin = new Thickness(0, 10, 0, 0);
            box.TextWrapping = TextWrapping.Wrap;
            return box;
        }

        private void SectionTitle(string title)
        {
            var label = Text(title, 11.5, true);
            label.Foreground = Palette.Muted;
            label.Margin = new Thickness(4, (cardTarget ?? page).Children.Count == 0 ? 0 : 6, 4, 8);
            (cardTarget ?? page).Children.Add(label);
        }

        private CheckBox Toggle(string title, string detail, bool enabled, Action<bool> change)
        {
            var check = new CheckBox { IsChecked = enabled, Width = 40, Height = 24, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            AutomationProperties.SetName(check, title);
            var row = new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = Labels(title, detail); labels.Margin = new Thickness(0, 0, 18, 0); labels.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(labels);
            Grid.SetColumn(check, 1); row.Children.Add(check); Card(row);
            if (change != null) check.Click += (_, __) => { change(check.IsChecked == true); apply(true); };
            return check;
        }

        private void Choice(string title, string detail, string[] choices, int selected, Action<int> change)
        {
            var picker = new ComboBox
            {
                ItemsSource = choices, SelectedIndex = selected, MinWidth = 152, MaxWidth = 212, MinHeight = 34,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = Palette.Text, FontSize = 12
            };
            AutomationProperties.SetName(picker, title);
            IslandWindow.StyleSessionPicker(picker, false, Palette);
            picker.SelectionChanged += (_, __) => { if (picker.SelectedIndex >= 0) change(picker.SelectedIndex); };
            TextBlock ignored;
            HorizontalControlRow(title, detail, picker, out ignored);
        }

        private Button ActionRow(string title, string detail, string buttonLabel, Action onClick)
        {
            TextBlock ignored;
            return ActionRow(title, detail, buttonLabel, onClick, out ignored);
        }

        private Button ActionRow(string title, string detail, string buttonLabel, Action onClick, out TextBlock detailText)
        {
            var button = SettingsButton(buttonLabel, onClick);
            button.MinWidth = 116;
            button.Padding = new Thickness(14, 8, 14, 8);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.HorizontalAlignment = HorizontalAlignment.Right;
            HorizontalControlRow(title, detail, button, out detailText);
            return button;
        }

        private void HorizontalControlRow(string title, string detail, FrameworkElement control, out TextBlock detailText)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var labels = Labels(title, detail);
            detailText = (TextBlock)labels.Children[1];
            labels.Margin = new Thickness(0, 0, 16, 0);
            labels.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(labels);
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            row.SizeChanged += (_, __) =>
            {
                bool narrow = row.ActualWidth > 0 && row.ActualWidth < 360;
                Grid.SetColumnSpan(labels, narrow ? 2 : 1);
                Grid.SetColumn(control, narrow ? 0 : 1);
                Grid.SetColumnSpan(control, narrow ? 2 : 1);
                Grid.SetRow(control, narrow ? 1 : 0);
                control.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                control.Margin = narrow ? new Thickness(0, 10, 0, 0) : new Thickness(0);
            };
            Card(row);
        }

        private Slider Range(string title, string detail, double minimum, double maximum, double value, Action<double> change, bool enabled, string unit = "%")
        {
            Func<double, string> format = amount => unit == "%" ? "%" + Math.Round(amount) : Math.Round(amount) + " " + unit;
            var card = new StackPanel();
            var header = new DockPanel();
            var readout = Text(format(value), 12, true);
            readout.Foreground = Palette.Muted;
            DockPanel.SetDock(readout, Dock.Right);
            header.Children.Add(readout);
            header.Children.Add(Text(title, 13, true));
            card.Children.Add(header);
            if (!string.IsNullOrWhiteSpace(detail))
            {
                var desc = Text(detail, 11);
                desc.Foreground = Palette.Muted;
                desc.Margin = new Thickness(0, 5, 0, 0);
                card.Children.Add(desc);
            }
            var slider = new Slider
            {
                Minimum = minimum, Maximum = maximum, Value = value,
                SmallChange = unit == "ms" ? 50 : 5, LargeChange = unit == "ms" ? 100 : 10,
                IsMoveToPointEnabled = true, IsEnabled = enabled, Margin = new Thickness(0, 8, 0, 0),
                TickFrequency = unit == "ms" ? 50 : 5, IsSnapToTickEnabled = unit != "%"
            };
            AutomationProperties.SetName(slider, title);
            slider.ValueChanged += (_, __) => { readout.Text = format(slider.Value); change(slider.Value); dirty = true; apply(false); };
            slider.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, __) => Commit()), true);
            slider.PreviewKeyUp += (_, __) => Commit();
            slider.LostMouseCapture += (_, __) => { if (Mouse.LeftButton == MouseButtonState.Released) Commit(); };
            card.Children.Add(slider);
            Card(card, 14);
            return slider;
        }

        private void Advanced(string title, Action create)
        {
            var expander = new Expander { Header = title, Foreground = Palette.Text, Margin = new Thickness(0, 4, 0, 12) };
            bool created = false;
            expander.Expanded += (_, __) =>
            {
                if (created) return;
                created = true; var target = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; expander.Content = target;
                var previous = cardTarget; cardTarget = target;
                try { create(); } finally { cardTarget = previous; }
            };
            (cardTarget ?? page).Children.Add(expander);
        }

        private void Card(UIElement content, double bottomPadding = 15)
        {
            (cardTarget ?? page).Children.Add(new Border
            {
                Child = content, Background = Palette.Card, BorderBrush = Palette.PopupBorder,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
                Padding = new Thickness(17, 15, 17, bottomPadding), Margin = new Thickness(0, 0, 0, 12)
            });
        }

        private static StackPanel Labels(string title, string detail)
        {
            var panel = new StackPanel(); panel.Children.Add(Text(title, 13, true));
            var description = Text(detail, 11); description.Foreground = Palette.Muted; description.Margin = new Thickness(0, 5, 0, 0);
            description.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;
            panel.Children.Add(description); return panel;
        }

        private static TextBlock Text(string value, double size, bool bold = false)
        {
            return new TextBlock
            {
                Text = value, FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Palette.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static Button SettingsButton(string label, Action action, bool danger = false, bool navigation = false, bool accentTile = false)
        {
            return Button(label, action, danger, navigation, accentTile, Palette);
        }

        internal static Button Button(string label, Action action, bool danger = false, bool navigation = false, bool accentTile = false, UiPalette palette = null)
        {
            var p = palette ?? ThemePalette.Global;
            var focusTemplate = new ControlTemplate();
            var focusRect = new FrameworkElementFactory(typeof(Border));
            focusRect.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            focusRect.SetValue(Border.BorderBrushProperty, p.Accent);
            focusRect.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
            focusRect.SetValue(UIElement.IsHitTestVisibleProperty, false);
            focusTemplate.VisualTree = focusRect;
            var focusStyle = new Style();
            focusStyle.Setters.Add(new Setter(Control.TemplateProperty, focusTemplate));

            var button = new Button
            {
                Content = label, Padding = new Thickness(12, 10, 12, 10), Foreground = danger ? p.DangerInk : p.Text,
                Background = danger ? p.Danger : Brushes.Transparent,
                BorderBrush = navigation || danger ? Brushes.Transparent : p.ControlBorder,
                BorderThickness = new Thickness(0), Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Center,
                FocusVisualStyle = focusStyle
            };
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border)); border.Name = "Surface";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(navigation || danger ? 0 : 1));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            if (navigation)
            {
                var grid = new FrameworkElementFactory(typeof(Grid)); grid.AppendChild(border);
                var marker = new FrameworkElementFactory(typeof(Border)); marker.Name = "SelectionMark";
                marker.SetValue(Border.BackgroundProperty, p.Accent);
                marker.SetValue(FrameworkElement.WidthProperty, 3.0);
                marker.SetValue(FrameworkElement.HeightProperty, 16.0);
                marker.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
                marker.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
                marker.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));
                marker.SetValue(UIElement.IsHitTestVisibleProperty, false);
                marker.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
                grid.AppendChild(marker); template.VisualTree = grid;
                var selected = new Trigger { Property = FrameworkElement.TagProperty, Value = true };
                selected.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SelectionMark"));
                template.Triggers.Add(selected);
            }
            else template.VisualTree = border;
            var mouseOver = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            mouseOver.Setters.Add(new Setter(Border.BackgroundProperty, danger ? p.DangerHover : p.Hover, "Surface"));
            template.Triggers.Add(mouseOver);
            if (accentTile)
            {
                var activeHover = new MultiTrigger();
                activeHover.Conditions.Add(new System.Windows.Condition(UIElement.IsMouseOverProperty, true));
                activeHover.Conditions.Add(new System.Windows.Condition(FrameworkElement.TagProperty, true));
                activeHover.Setters.Add(new Setter(Border.BackgroundProperty, p.AccentDark, "Surface"));
                if (!navigation) activeHover.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1.5), "Surface"));
                template.Triggers.Add(activeHover);
            }
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45)); template.Triggers.Add(disabled);
            button.Template = template; button.Click += (_, __) => action(); PopupTheme.DelayTooltip(button); return button;
        }
    }
}
