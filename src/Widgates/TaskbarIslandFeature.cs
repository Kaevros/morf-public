using System;
using System.Threading.Tasks;

namespace Widgates
{
    internal sealed class TaskbarIslandFeature
    {
        internal const string RestoreNotice = "Windows görev çubuğunun geri döndüğü doğrulanamadı. Morf sonraki açılışta tekrar deneyecek.";
        private readonly TaskbarAutoHideSession autoHide = new TaskbarAutoHideSession();
        private readonly Action openSettings, openMixer, onSystemVolumeChanged;
        private readonly Func<bool> saveQuickTileOrder;
        private readonly AppNotificationListener notifications;
        private readonly Func<AppMessage, Task<string>> openNotification;
        private TaskbarIslandWindow window;
        private WindowsTaskbarStatus windowsStatus;
        private string notice;

        internal TaskbarIslandFeature(Action openSettings, Action openMixer, AppNotificationListener notifications,
            Func<AppMessage, Task<string>> openNotification, Action onSystemVolumeChanged = null, Func<bool> saveQuickTileOrder = null)
        {
            this.openSettings = openSettings;
            this.openMixer = openMixer;
            this.notifications = notifications;
            this.openNotification = openNotification;
            this.onSystemVolumeChanged = onSystemVolumeChanged;
            this.saveQuickTileOrder = saveQuickTileOrder;
        }

        internal bool Enabled { get { return window != null; } }
        internal bool ReplacementActive { get { return window != null && window.ReplacementActive; } }
        internal string Configure(bool enabled, WidgetSettings settings, bool available, bool fullscreen)
        {
            if (!enabled) return Close() ? "" : RestoreNotice;
            StopWindowsStatus();
            if (!Enabled)
                window = new TaskbarIslandWindow(openSettings, openMixer, SetReplacement,
                    autoHide.RevealTray, autoHide.FinishTrayReveal, notifications: notifications,
                    openNotification: openNotification, onSystemVolumeChanged: onSystemVolumeChanged, saveQuickTileOrder: saveQuickTileOrder);
            ApplySurface(settings);
            SetAvailable(available, fullscreen);
            return notice ?? "";
        }

        private bool SetReplacement(bool replace, bool shellRecreated, bool freeWorkArea)
        {
            if (!replace)
            {
                notice = autoHide.Disable() ? "" : RestoreNotice;
                return false;
            }
            bool hidden = shellRecreated && autoHide.Active ? autoHide.ReapplyHidden(freeWorkArea) : autoHide.Enable(freeWorkArea);
            notice = hidden ? "" : "Windows görev çubuğu gizlenemedi. Görev Adası ayrı olarak gösteriliyor.";
            return hidden;
        }

        internal void ApplySurface(WidgetSettings settings)
        {
            if (window != null) window.ApplySurface(settings);
            if (window != null || settings.TaskbarIsland || !settings.WindowsTaskbarHiddenStatus)
            {
                StopWindowsStatus();
                return;
            }
            if (windowsStatus == null) windowsStatus = new WindowsTaskbarStatus();
            windowsStatus.SetMonitor(settings.MonitorDevice);
        }

        private void StopWindowsStatus()
        {
            if (windowsStatus == null) return;
            windowsStatus.Dispose();
            windowsStatus = null;
        }

        internal void SetAvailable(bool available, bool fullscreen)
        {
            if (window != null) window.SetAvailable(available, fullscreen);
            if (windowsStatus != null) windowsStatus.SetAvailable(available && !fullscreen);
        }

        internal bool SyncPins()
        {
            return window != null && window.SyncPinsFromWindows();
        }

        internal void RefreshNotifications()
        {
            if (window != null) window.RefreshNotifications();
        }

        internal void RefreshGeometry()
        {
            if (window != null) window.RefreshGeometry();
            if (windowsStatus != null) windowsStatus.QueueUpdate();
        }

        internal void RevealFromShortcut()
        {
            if (window != null) window.RevealFromShortcut();
        }

        internal void OnDesktopChanged()
        {
            if (window != null) window.OnDesktopChanged();
            if (windowsStatus != null) windowsStatus.QueueUpdate();
        }

        internal void NotifySystemVolumeChanged()
        {
            if (window != null) window.NotifySystemVolumeChanged();
        }

        internal bool Close()
        {
            bool restored;
            try
            {
                StopWindowsStatus();
                if (window != null) window.Close();
            }
            finally
            {
                window = null;
                notice = null;
                restored = autoHide.Disable();
            }
            return restored;
        }
    }
}
