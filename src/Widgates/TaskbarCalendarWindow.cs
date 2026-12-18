using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Widgates
{
    internal sealed class TaskbarCalendarWindow : Window
    {
        private const double PopupWidth = 392;
        private static readonly string[] DayHeaders = new[] { "Pt", "Sa", "Ça", "Pe", "Cu", "Ct", "Pz" };
        private readonly MaterialSurface material = new MaterialSurface();
        private readonly Border surface;
        private readonly GlassBackdrop backdrop;
        private readonly TextBlock monthTitle, dateSubtitle;
        private readonly UniformGrid daysGrid;
        private double daySize = 30;
        private readonly StackPanel notificationItems;
        private readonly ScrollViewer notificationScroll;
        private readonly TextBlock notificationStatus;
        private readonly Button clearNotifications;
        private readonly AppNotificationListener notifications;
        private readonly Func<AppMessage, Task<string>> openNotification;
        private readonly HashSet<string> dismissedNotifications = new HashSet<string>(StringComparer.Ordinal);
        private WidgetSettings currentSettings;
        private DateTime displayedMonth;
        private TaskbarPanelPlacement placement;
        private long closedAtTick;
        private bool closed;

        internal bool RecentlyClosed { get { return closedAtTick > 0 && ClockTools.GetTickCount64() - closedAtTick < 220; } }

        internal TaskbarCalendarWindow(AppNotificationListener notifications, Func<AppMessage, Task<string>> openNotification)
        {
            this.notifications = notifications;
            this.openNotification = openNotification;
            Title = "Morf Bildirimler ve Takvim";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = PopupWidth;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            PopupTheme.ApplyControls(Resources);
            PopupTheme.ApplyTooltips(Resources);

            var root = new Grid { Margin = new Thickness(16, 14, 16, 14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var calendar = new StackPanel();

            var notificationHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            clearNotifications = SettingsWindow.Button("Temizle", () =>
            {
                foreach (var notification in VisibleNotifications()) dismissedNotifications.Add(notification.Key);
                RefreshNotifications();
            });
            clearNotifications.ToolTip = "Morf görünümünü temizle";
            clearNotifications.Padding = new Thickness(9, 4, 9, 4);
            DockPanel.SetDock(clearNotifications, Dock.Right);
            notificationHeader.Children.Add(clearNotifications);
            notificationHeader.Children.Add(new TextBlock { Text = "Bildirimler", FontSize = 13, FontWeight = FontWeights.SemiBold,
                Foreground = ThemePalette.Text, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(notificationHeader);
            notificationStatus = new TextBlock { Foreground = ThemePalette.Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(notificationStatus, 1);
            root.Children.Add(notificationStatus);
            notificationItems = new StackPanel();
            notificationScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = notificationItems };
            Grid.SetRow(notificationScroll, 2);
            root.Children.Add(notificationScroll);
            var settingsRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var notifSettings = SettingsWindow.Button("Bildirim ayarları", () => { Dismiss(); TaskbarWindows.Launch("ms-settings:notifications"); }, navigation: true);
            notifSettings.Padding = new Thickness(6, 3, 6, 3);
            var focusSettings = SettingsWindow.Button("Odak ayarları", () => { Dismiss(); TaskbarWindows.Launch("ms-settings:quiethours"); }, navigation: true);
            focusSettings.Padding = new Thickness(6, 3, 6, 3);
            focusSettings.Margin = new Thickness(6, 0, 0, 0);
            settingsRow.Children.Add(notifSettings);
            settingsRow.Children.Add(focusSettings);
            calendar.Children.Add(settingsRow);
            calendar.Children.Add(new Border { Height = 1, Background = ThemePalette.Stroke, Margin = new Thickness(0, 10, 0, 10) });

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var navPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            navPanel.Children.Add(NavButton("‹", "Önceki ay", () => ShiftMonth(-1)));
            navPanel.Children.Add(NavButton("›", "Sonraki ay", () => ShiftMonth(1)));
            DockPanel.SetDock(navPanel, Dock.Right);
            header.Children.Add(navPanel);

            var titleStack = new StackPanel();
            monthTitle = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = ThemePalette.Text };
            dateSubtitle = new TextBlock { FontSize = 11.5, Foreground = ThemePalette.Muted, Margin = new Thickness(0, 1, 0, 0) };
            titleStack.Children.Add(monthTitle);
            titleStack.Children.Add(dateSubtitle);
            header.Children.Add(titleStack);
            calendar.Children.Add(header);

            var weekdayRow = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 6) };
            foreach (string day in DayHeaders)
            {
                weekdayRow.Children.Add(new TextBlock
                {
                    Text = day, FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                    Foreground = ThemePalette.Muted, HorizontalAlignment = HorizontalAlignment.Center
                });
            }
            calendar.Children.Add(weekdayRow);

            daysGrid = new UniformGrid { Columns = 7 };
            calendar.Children.Add(daysGrid);
            Grid.SetRow(calendar, 3);
            root.Children.Add(calendar);

            surface = new Border { CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), BorderThickness = new Thickness(1), ClipToBounds = true,
                Child = root };
            Content = surface;
            backdrop = GlassBackdrop.Attach(this, surface, () => !closed && IsVisible && ThemePalette.HasBackdrop);

            SizeChanged += (_, __) => { if (IsVisible) PositionPopup(); };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
            Deactivated += (_, __) => Dismiss();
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
            if (IsVisible) RefreshNotifications();
            backdrop.Refresh();
        }

        internal void ToggleAt(TaskbarPanelPlacement anchor)
        {
            if (IsVisible) { Dismiss(); return; }
            FitToAnchor(anchor);
            DateTime today = DateTime.Today;
            displayedMonth = new DateTime(today.Year, today.Month, 1);
            RenderCalendar();
            RenderNotifications();
            notificationScroll.ScrollToTop();
            PositionPopup();
            Show();
            UpdateLayout();
            PositionPopup();
            TaskbarPanelPlacement.RaiseTopmost(this);
            Activate();
            backdrop.Refresh(true);
        }

        private void FitToAnchor(TaskbarPanelPlacement anchor)
        {
            placement = anchor;
            placement.Fit(this, Math.Max(PopupWidth, Math.Min(468, placement.WorkWidth * 0.32)),
                Math.Max(475, Math.Min(752, placement.AvailableHeight * 0.88)));
            Height = MaxHeight;
            daySize = Math.Max(20, Math.Min(32, Math.Min((Width - 36) / 7 - 4, (MaxHeight - 180) / 8)));
        }

        internal void RepositionAt(TaskbarPanelPlacement anchor)
        {
            if (closed || !IsVisible) return;
            double previousDay = daySize;
            FitToAnchor(anchor);
            if (Math.Abs(previousDay - daySize) > 0.5) RenderCalendar();
            RenderNotifications();
            PositionPopup();
        }

        private void PositionPopup()
        {
            if (placement == null) return;
            placement.Position(this, Height);
            backdrop.Refresh(true);
        }

        internal void RefreshNotifications()
        {
            if (notifications != null) dismissedNotifications.IntersectWith(notifications.CenterMessages.Select(item => item.Key));
            if (IsVisible) RenderNotifications();
        }

        private IEnumerable<AppMessage> VisibleNotifications()
        {
            if (notifications == null || currentSettings == null || !currentSettings.WindowsNotifications)
                return Enumerable.Empty<AppMessage>();
            var rules = SourceRules.Parse(currentSettings.NotificationRules);
            return notifications.CenterMessages.Where(item => rules.Get(item.AppId) != 2 && !dismissedNotifications.Contains(item.Key));
        }

        private void RenderNotifications()
        {
            notificationItems.Children.Clear();
            var visible = VisibleNotifications().ToArray();
            if (placement != null)
            {
                double preferred = visible.Length == 0 ? 490 : 530 + Math.Min(4, visible.Length - 1) * 64;
                Height = Math.Min(MaxHeight, preferred);
            }
            clearNotifications.IsEnabled = visible.Length > 0;
            notificationStatus.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            notificationStatus.Text = currentSettings != null && !currentSettings.WindowsNotifications
                ? "Morf ayarlarında bildirimler kapalı."
                : (notifications == null || !notifications.ReadingReady
                    ? (notifications == null ? "Windows bildirimleri bu oturumda kullanılamıyor." : notifications.Status)
                    : "Gösterilecek bildirim yok.");
            var rules = SourceRules.Parse(currentSettings == null ? "" : currentSettings.NotificationRules);
            foreach (var item in visible)
            {
                bool show = currentSettings.NotificationContent && rules.Get(item.AppId) != 1;
                var text = new StackPanel();
                var application = NotificationText(item.AppName, 11, ThemePalette.Muted);
                application.Margin = new Thickness(0, 0, 0, 2);
                text.Children.Add(application);
                var title = NotificationText(item.DisplayTitle(show), 12, ThemePalette.Text);
                title.FontWeight = FontWeights.SemiBold;
                title.TextWrapping = TextWrapping.Wrap;
                title.LineHeight = 16;
                title.MaxHeight = 32;
                text.Children.Add(title);
                if (show && !string.IsNullOrWhiteSpace(item.Body))
                    text.Children.Add(NotificationText(AppMessage.Clean(item.Body, 180), 11, ThemePalette.Muted));
                var badge = new Grid { Width = 28, Height = 28, Margin = new Thickness(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Top };
                var fallback = new TextBlock { Text = "\uEA8F", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 14, Foreground = ThemePalette.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var icon = new Image { Width = 22, Height = 22, Stretch = Stretch.Uniform };
                badge.Children.Add(fallback);
                badge.Children.Add(icon);
                var row = new DockPanel();
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                row.Children.Add(text);
                var button = SettingsWindow.Button(item.AppName, async () =>
                {
                    if (openNotification == null) return;
                    Dismiss();
                    await openNotification(item);
                });
                button.Content = row;
                button.Background = ThemePalette.Card;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Padding = new Thickness(10, 7, 10, 7);
                button.Margin = new Thickness(0, 0, 0, 5);
                System.Windows.Automation.AutomationProperties.SetName(button, item.AppName + " " + item.DisplayTitle(show));
                notificationItems.Children.Add(button);
                LoadNotificationIcon(item, icon, fallback);
            }
        }

        private async void LoadNotificationIcon(AppMessage message, Image icon, UIElement fallback)
        {
            try
            {
                var logo = await MediaAppIcon.GetNotificationAsync(message);
                if (closed || logo == null) return;
                icon.Source = logo;
                fallback.Visibility = Visibility.Collapsed;
            }
            catch (Exception) { }
        }

        private static TextBlock NotificationText(string text, double size, Brush color)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = color, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        internal void Dismiss()
        {
            if (!IsVisible) return;
            closedAtTick = ClockTools.GetTickCount64();
            Hide();
            backdrop.Refresh();
        }

        private void ShiftMonth(int delta)
        {
            displayedMonth = displayedMonth.AddMonths(delta);
            RenderCalendar();
        }

        private void RenderCalendar()
        {
            DateTime today = DateTime.Today;
            var culture = CultureInfo.GetCultureInfo("tr-TR");
            string monthText = displayedMonth.ToString("MMMM yyyy", culture);
            monthTitle.Text = monthText.Length > 0 ? char.ToUpper(monthText[0], culture) + monthText.Substring(1) : monthText;
            string sub = today.ToString("dddd, d MMMM", culture);
            dateSubtitle.Text = sub.Length > 0 ? char.ToUpper(sub[0], culture) + sub.Substring(1) : sub;

            daysGrid.Children.Clear();
            int firstDow = ((int)displayedMonth.DayOfWeek + 6) % 7; // Monday = 0
            DateTime start = displayedMonth.AddDays(-firstDow);
            for (int i = 0; i < 42; i++)
            {
                DateTime day = start.AddDays(i);
                bool inMonth = day.Month == displayedMonth.Month;
                bool isToday = day.Date == today;
                var cell = new Border
                {
                    Width = daySize, Height = daySize, Margin = new Thickness(2),
                    CornerRadius = new CornerRadius(daySize / 2),
                    Background = isToday ? ThemePalette.Accent : Brushes.Transparent,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var label = new TextBlock
                {
                    Text = day.Day.ToString(CultureInfo.InvariantCulture),
                    FontSize = daySize < 24 ? 10 : 11.5,
                    FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = isToday ? ThemePalette.AccentInk : (inMonth ? ThemePalette.Text : ThemePalette.Muted),
                    Opacity = isToday ? 1.0 : (inMonth ? 0.94 : 0.38),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                cell.Child = label;
                daysGrid.Children.Add(cell);
            }
        }

        private void OnSurfaceChanged()
        {
            if (!closed && !Dispatcher.HasShutdownStarted && currentSettings != null)
                ApplySurface(currentSettings);
        }

        private static Button NavButton(string text, string accessibleName, Action click)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = text, FontSize = 15, Foreground = ThemePalette.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Width = 26, Height = 26, Cursor = Cursors.Hand, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                ToolTip = accessibleName
            };
            PopupTheme.DelayTooltip(button);
            System.Windows.Automation.AutomationProperties.SetName(button, accessibleName);
            button.SetResourceReference(FocusVisualStyleProperty, "RoundedFocusVisual");
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "Cell");
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(13));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            template.VisualTree = border;
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemePalette.Hover, "Cell"));
            template.Triggers.Add(hover);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, ThemePalette.Pressed, "Cell"));
            template.Triggers.Add(pressed);
            button.Template = template;
            button.Click += (_, __) => click();
            return button;
        }
    }
}
