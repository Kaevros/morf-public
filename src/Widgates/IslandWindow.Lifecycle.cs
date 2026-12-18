using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Widgates
{
    internal sealed partial class IslandWindow
    {
        private TrayIcon tray;
        private TaskbarIslandFeature taskbarIsland;
        private TemporaryHide temporaryHide;
        private bool shellServices, exitConfirmed;
        internal void EnableShellServices()
        {
            shellServices = true;
            taskbarIsland = new TaskbarIslandFeature(OpenSettings, OpenAudioMixer, appNotifications,
                message => applicationLauncher.OpenNotificationAppAsync(message.AppId, message.AppName), OnTaskbarSystemVolumeChanged,
                () => settings.Save(WidgetSettings.DefaultPath));
            appNotifications.Snapshot += _ => taskbarIsland.RefreshNotifications();
            ConfigurePictureInPicture();
            bannerRouting = new NotificationBannerRouting(Dispatcher);
            bannerRouting.ConfigureRules(settings.NotificationRules);
            bannerRouting.Changed += () => { if (!closed && settingsWindow != null) settingsWindow.RefreshRuntimeStatus(); };
            UpdateNotificationRouting();
            SourceInitialized += (_, __) =>
            {
                var source = PresentationSource.FromVisual(this) as HwndSource;
                if (source == null) return;
                tray = new TrayIcon(source, OpenFromShell, OpenSettings, HideTemporarily, RequestExit);
                tray.ExplorerRestarted += () => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
                {
                    if (!closed && !settings.TaskbarIsland && !TaskbarAutoHideSession.Recover())
                        ShowSettingsNotice(TaskbarIslandFeature.RestoreNotice);
                }));
                tray.SetEnabled(settings.ShowTrayIcon);
                if (!TaskbarAutoHideSession.Recover()) ShowSettingsNotice(TaskbarIslandFeature.RestoreNotice);
            };
        }

        private void QueueTaskbarIslandStartup()
        {
            if (!shellServices || taskbarIsland == null || (!settings.TaskbarIsland && !settings.WindowsTaskbarHiddenStatus)) return;
            // Creating the taskbar HWND can dispatch shell messages while the main HWND is still being initialized.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (closed) return;
                if (!settings.TaskbarIsland)
                {
                    ApplyTaskbarIsland();
                    return;
                }
                if (taskbarIsland.Enabled) return;
                string notice = taskbarIsland.Configure(true, settings, CanShowTaskbarIsland, TaskbarSuppressedByFullscreenOrGame);
                if (placement != null) placement.RefreshDisplayGeometry();
                if (!string.IsNullOrEmpty(notice)) ShowSettingsNotice(notice);
            }));
        }

        private string ConfigureTaskbarIsland(bool enabled)
        {
            if (closed || !shellServices || placement == null) return "Görev Adası bu oturumda kullanılamıyor.";
            placement.TrackFullscreen = settings.HideInFullscreen || enabled || settings.WindowsTaskbarHiddenStatus;
            placement.BottomBarActive = enabled;
            string notice = taskbarIsland.Configure(enabled, settings, CanShowTaskbarIsland, TaskbarSuppressedByFullscreenOrGame);
            placement.RefreshDisplayGeometry();
            settings.TaskbarIsland = taskbarIsland.Enabled;
            placement.BottomBarActive = settings.TaskbarIsland;
            ApplySettings(true);
            if (!enabled && !string.IsNullOrEmpty(notice)) RetryTaskbarRestore();
            return notice;
        }

        private async void RetryTaskbarRestore()
        {
            try
            {
                // Explorer can finish its work-area transition after this settings event returns.
                foreach (int delay in new[] { 150, 400, 800 })
                {
                    await System.Threading.Tasks.Task.Delay(delay);
                    if (closed || settings.TaskbarIsland) return;
                    if (!TaskbarAutoHideSession.Recover()) continue;
                    ShowSettingsNotice("Windows görev çubuğu geri getirildi.");
                    return;
                }
            }
            catch (Exception) { }
        }
        private bool SyncTaskbarPins()
        {
            return taskbarIsland != null && taskbarIsland.SyncPins();
        }
        private void ApplyTaskbarIsland()
        {
            if (taskbarIsland == null) return;
            taskbarIsland.ApplySurface(settings);
            UpdateTaskbarIslandVisibility();
        }
        private void UpdateTaskbarIslandVisibility()
        {
            if (taskbarIsland != null)
                taskbarIsland.SetAvailable(CanShowTaskbarIsland, TaskbarSuppressedByFullscreenOrGame);
        }
        private bool CanShowTaskbarIsland { get { return power == null || power.State.RenderAllowed; } }
        private bool TaskbarSuppressedByFullscreenOrGame
        {
            get
            {
                return placement != null && (placement.Fullscreen || (settings.HideInGames && placement.GameActive));
            }
        }
        private void OnTaskbarSystemVolumeChanged()
        {
            if (closed || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(async () =>
            {
                try
                {
                    if (!closed && expanded && !settings.PlayerVolume && volumePanel != null && volumePanel.IsVisible)
                        await UseVolumeAsync(volume => volume.ReadAsync());
                }
                catch (Exception) { }
            }));
        }

        internal bool ShutdownTaskbarIsland()
        {
            return taskbarIsland == null || taskbarIsland.Close();
        }

        private bool CloseTaskbarIsland()
        {
            settings.TaskbarIsland = false;
            return taskbarIsland == null || taskbarIsland.Close();
        }
        internal void OpenFromShell()
        {
            if (closed) return;
            temporaryHide.Cancel();
            if (power != null) power.ReconcileOnActivation();
            if (placement != null) placement.ReconcileForeground();
            if (taskbarIsland != null)
            {
                UpdateTaskbarIslandVisibility();
                taskbarIsland.RefreshGeometry();
            }
            UpdateVisibility();
            if (Suppressed) return;
            OpenPinned();
        }
        private void HideTemporarily()
        {
            CloseSettings(); peek.Cancel(false); SetExpanded(false); temporaryHide.Start();
        }
        private void RequestExit()
        {
            OpenSettings(true);
        }
        private async System.Threading.Tasks.Task<string> RefreshApplicationAsync()
        {
            if (closed) return "Morf kapanıyor.";
            hover.Cancel(); collapse.Stop();
            OnDisplayGeometryChanged(); placement.RefreshDisplayGeometry();
            if (taskbarIsland != null) taskbarIsland.RefreshGeometry();
            await media.RefreshConnectionAsync();
            if (closed) return "Morf kapandı.";
            await ConnectNotificationsAsync(false);
            UpdateMedia(); UpdateShelf();
            return media.Ready ? "Görünüm ve bağlantılar yenilendi. Raf ve ayarlar korundu." : "Görünüm yenilendi; Windows medya bağlantısı kurulamadı. Raf ve ayarlar korundu.";
        }
        internal void AllowSessionExit()
        {
            SaveStopwatch(ClockTools.GetTickCount64());
            exitConfirmed = true;
        }
        private void ApplyPlayerWidth(double width)
        {
            bool narrow = width < 320;
            bool empty = media.Active == null && string.IsNullOrWhiteSpace(media.Title);
            bool hasVolume = settings.ScrollVolume && expanded;
            bool sideBySide = !narrow && !empty && hasVolume;

            if (volumeDivider != null)
                volumeDivider.Visibility = hasVolume && (empty || narrow) ? Visibility.Visible : Visibility.Collapsed;

            if (sideBySide)
            {
                controlsRow.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                controlsRow.ColumnDefinitions[1].Width = GridLength.Auto;
                Grid.SetRow(volumePanel, 0);
                Grid.SetColumn(volumePanel, 0);
                Grid.SetColumnSpan(volumePanel, 1);
                volumePanel.Margin = new Thickness(0, 0, 12, 0);
                volumePanel.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(playbackControls, 0);
                Grid.SetColumn(playbackControls, 1);
                Grid.SetColumnSpan(playbackControls, 1);
                playbackControls.HorizontalAlignment = HorizontalAlignment.Right;
                if (extraControls != null) extraControls.HorizontalAlignment = HorizontalAlignment.Right;
            }
            else
            {
                controlsRow.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                controlsRow.ColumnDefinitions[1].Width = GridLength.Auto;
                Grid.SetRow(playbackControls, 0);
                Grid.SetColumn(playbackControls, 0);
                Grid.SetColumnSpan(playbackControls, 2);
                playbackControls.HorizontalAlignment = HorizontalAlignment.Center;
                if (extraControls != null) extraControls.HorizontalAlignment = HorizontalAlignment.Center;
                Grid.SetRow(volumePanel, empty ? 0 : 1);
                Grid.SetColumn(volumePanel, 0);
                Grid.SetColumnSpan(volumePanel, 2);
                volumePanel.Margin = new Thickness(0, empty ? 0 : 6, 0, 0);
                volumePanel.VerticalAlignment = VerticalAlignment.Center;
            }
        }
    }
}
