using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Widgates
{
    internal sealed partial class SettingsWindow
    {
        private TextBlock notificationStatus;
        private Button notificationConnect;
        private Border notificationDrawer;
        private StackPanel notificationDetails;
        private bool notificationDrawerBuilt;
        private int notificationDrawerRevision;

        private void ApplicationsControls()
        {
            var headerRow = new Grid();
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = IslandWindow.SourceIcon(null, "M 4 11 L 4 6 A 4 4 0 0 1 12 6 L 12 11 L 14 13 L 2 13 Z M 6 15 L 10 15", 24, fallbackStroke: Palette.Muted);
            icon.Margin = new Thickness(0, 0, 12, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            headerRow.Children.Add(icon);

            var labels = Labels("Windows bildirimlerini Morf'ta göster", "");
            labels.Margin = new Thickness(0, 0, 16, 0);
            labels.VerticalAlignment = VerticalAlignment.Center;
            notificationStatus = (TextBlock)labels.Children[1];
            Grid.SetColumn(labels, 1);
            headerRow.Children.Add(labels);

            var enabled = new CheckBox { IsChecked = settings.WindowsNotifications, Width = 40, Height = 24, VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
            AutomationProperties.SetName(enabled, "Windows bildirimlerini Morf'ta göster");
            Grid.SetColumn(enabled, 2);
            headerRow.Children.Add(enabled);
            Card(headerRow);

            notificationDetails = new StackPanel();
            notificationDrawer = new Border { Child = notificationDetails, ClipToBounds = true, Height = 0, Opacity = 0, Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(notificationDrawer, "Bildirim ayarları");
            page.Children.Add(notificationDrawer);

            enabled.Click += async (_, __) =>
            {
                settings.WindowsNotifications = enabled.IsChecked == true;
                apply(true);
                if (!settings.WindowsNotifications && notificationDrawer.IsKeyboardFocusWithin) enabled.Focus();
                UpdateApplicationsDrawer(true);
                RefreshRuntimeStatus();
                if (settings.WindowsNotifications && actions.ConnectNotifications != null
                    && actions.NotificationAvailable != null && actions.NotificationAvailable())
                {
                    await actions.ConnectNotifications();
                    RefreshRuntimeStatus();
                }
            };
            UpdateApplicationsDrawer(false);
        }

        private void BuildNotificationDetails()
        {
            if (notificationDrawerBuilt) return;
            notificationDrawerBuilt = true;
            var previousTarget = cardTarget;
            cardTarget = notificationDetails;
            try
            {
                ActionRow("Örnek bildirim", "Morf bildirim görünümünü hemen test edin.", "Örnek göster",
                    () => { if (actions.PreviewNotification != null) actions.PreviewNotification(); });

                Choice("Gösterim süresi", "Bildirimin ekranda kalma süresi.",
                    new[] { "3 saniye", "5 saniye", "8 saniye" },
                    settings.NotificationSeconds == 3 ? 0 : settings.NotificationSeconds == 8 ? 2 : 1,
                    index => { settings.NotificationSeconds = new[] { 3, 5, 8 }[index]; apply(true); });

                Choice("İçerik", "Bildirimde mesaj metninin görünüp görünmeyeceğini seçin.",
                    new[] { "Başlık ve içerik", "Yalnızca uygulama" },
                    settings.NotificationContent ? 0 : 1,
                    index => { settings.NotificationContent = index == 0; apply(true); });

                var rules = new Expander { Header = "Uygulama tercihleri", Foreground = Palette.Text, Margin = new Thickness(0, 4, 0, 12) };
                rules.Expanded += (_, __) =>
                {
                    if (rules.Content != null) return;
                    var content = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
                    var prev = cardTarget; cardTarget = content;
                    try { SourceRuleControls(true); }
                    finally { cardTarget = prev; }
                    rules.Content = content;
                };
                notificationDetails.Children.Add(rules);

                var connectionDetails = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
                var connectionCard = new StackPanel();
                var connections = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                var connect = notificationConnect = SettingsButton("Windows iznini bağla", async () =>
                {
                    if (actions.ConnectNotifications != null) await actions.ConnectNotifications();
                    RefreshRuntimeStatus();
                });
                connect.IsEnabled = actions.NotificationAvailable != null && actions.NotificationAvailable();
                connect.Margin = new Thickness(0, 0, 8, 6);
                connections.Children.Add(connect);
                var windows = SettingsButton("Windows bildirim ayarları", () => { if (actions.OpenNotificationSettings != null) actions.OpenNotificationSettings(); });
                windows.Margin = new Thickness(0, 0, 8, 6);
                connections.Children.Add(windows);
                if (actions.OpenNotificationAccess != null)
                {
                    var access = SettingsButton("Bildirim erişim izinleri", () => actions.OpenNotificationAccess());
                    access.Margin = new Thickness(0, 0, 0, 6);
                    connections.Children.Add(access);
                }
                connectionCard.Children.Add(connections);
                var explanation = Text("Morf kapatıldığında önceki Windows bildirim tercihleri geri yüklenir.", 11);
                explanation.Foreground = Palette.Muted;
                connectionCard.Children.Add(explanation);
                var prevConn = cardTarget; cardTarget = connectionDetails;
                try { Card(connectionCard); }
                finally { cardTarget = prevConn; }
                notificationDetails.Children.Add(new Expander { Header = "Windows bağlantısı", Content = connectionDetails, Foreground = Palette.Text, Margin = new Thickness(0, 0, 0, 12) });
            }
            finally { cardTarget = previousTarget; }
        }

        private void UpdateApplicationsDrawer(bool animate)
        {
            bool open = settings.WindowsNotifications;
            if (open)
            {
                BuildNotificationDetails();
                RefreshRuntimeStatus();
            }
            if (!open) CloseApplicationsPickers();
            if (!animate || (!IsVisible && Visibility != Visibility.Visible) || !SystemParameters.ClientAreaAnimation || settings.Lightweight == LightweightMode.Always
                || (actions.MotionAllowed != null && !actions.MotionAllowed())) { FinishApplicationsMotion(); return; }
            double from = notificationDrawer.ActualHeight, opacity = notificationDrawer.Opacity;
            notificationDrawer.BeginAnimation(FrameworkElement.HeightProperty, null); notificationDrawer.BeginAnimation(UIElement.OpacityProperty, null);
            notificationDrawer.Visibility = Visibility.Visible;
            notificationDrawer.IsEnabled = notificationDrawer.IsHitTestVisible = open;
            notificationDetails.Measure(new Size(Math.Max(1, page.ActualWidth), double.PositiveInfinity));
            double target = open ? notificationDetails.DesiredSize.Height : 0;
            notificationDrawer.Height = target; notificationDrawer.Opacity = open ? 1 : 0;
            int revision = ++notificationDrawerRevision;
            var height = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(220))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            height.Completed += (_, __) => { if (revision == notificationDrawerRevision) FinishApplicationsMotion(); };
            var fade = new DoubleAnimation(opacity, open ? 1 : 0, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop };
            Timeline.SetDesiredFrameRate(height, 60); Timeline.SetDesiredFrameRate(fade, 60);
            notificationDrawer.BeginAnimation(FrameworkElement.HeightProperty, height); notificationDrawer.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        internal void FinishApplicationsMotion()
        {
            notificationDrawerRevision++;
            if (notificationDrawer == null) return;
            notificationDrawer.BeginAnimation(FrameworkElement.HeightProperty, null); notificationDrawer.BeginAnimation(UIElement.OpacityProperty, null);
            bool open = settings.WindowsNotifications;
            notificationDrawer.Height = open ? double.NaN : 0;
            notificationDrawer.Opacity = open ? 1 : 0;
            notificationDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            notificationDrawer.IsEnabled = notificationDrawer.IsHitTestVisible = open;
        }

        private void ResetApplicationsDrawer()
        {
            CloseApplicationsPickers(); FinishApplicationsMotion(); notificationDrawer = null; notificationDetails = null; notificationDrawerBuilt = false;
        }

        private void CloseApplicationsPickers()
        {
            if (notificationDetails == null) return;
            ClosePickers(notificationDetails);
        }

        private static void ClosePickers(DependencyObject rootElement)
        {
            var picker = rootElement as ComboBox;
            if (picker != null) { picker.IsDropDownOpen = false; return; }
            foreach (var child in LogicalTreeHelper.GetChildren(rootElement).OfType<DependencyObject>()) ClosePickers(child);
        }
    }
}
