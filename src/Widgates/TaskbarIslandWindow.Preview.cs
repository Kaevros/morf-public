using System;
using System.Windows;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed partial class TaskbarIslandWindow
    {
        private DispatcherTimer previewDelay, previewDismiss;
        private TaskbarPreviewWindow previewWindow;
        private AppSlot pendingPreview, visiblePreview;
        private IntPtr previewForeground;

        private void InitializePreviews()
        {
            previewDelay = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(425) };
            previewDelay.Tick += (_, __) => OpenPendingPreview();
            previewDismiss = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(225) };
            previewDismiss.Tick += (_, __) =>
            {
                previewDismiss.Stop();
                if (previewWindow != null && previewWindow.Pinned) return;
                if (visiblePreview != null && !visiblePreview.Button.IsMouseOver && !previewWindow.IsMouseOver) ClosePreview();
            };
        }

        private void PreviewEntered(AppSlot slot)
        {
            if (previewWindow != null && previewWindow.Pinned) return;
            if (visiblePreview == slot) { previewDismiss.Stop(); return; }
            ClosePreview();
            if (slot.Windows.Length == 0 || InFullscreen || closed) return;
            pendingPreview = slot;
            previewDelay.Start();
        }

        private void PreviewLeft(AppSlot slot)
        {
            if (pendingPreview == slot)
            {
                pendingPreview = null;
                previewDelay.Stop();
            }
            if (previewWindow != null && previewWindow.Pinned) return;
            if (visiblePreview == slot) previewDismiss.Start();
        }

        private void EnsurePreviewWindow()
        {
            if (previewWindow != null) return;
            previewWindow = new TaskbarPreviewWindow();
            previewWindow.MouseEnter += (_, __) => previewDismiss.Stop();
            previewWindow.MouseLeave += (_, __) => { if (!previewWindow.Pinned) previewDismiss.Start(); };
            previewWindow.IsVisibleChanged += (_, __) => ScheduleEdgeHide();
            previewWindow.Dismissed += () =>
            {
                visiblePreview = null;
                ScheduleEdgeHide();
            };
        }

        private void OpenPendingPreview()
        {
            previewDelay.Stop();
            var slot = pendingPreview;
            pendingPreview = null;
            if (slot == null || !slot.Button.IsMouseOver || !IsVisible || InFullscreen || cloaked || monitor == null || menu != null
                || startMenu.IsVisible || quickSettings.IsVisible || calendar.IsVisible
                || trayRequest != null || (trayPanel != null && trayPanel.IsVisible)) return;
            ShowSlotPreview(slot, pinned: false);
        }

        private void OpenPinnedPreview(AppSlot slot)
        {
            if (slot == null || slot.Windows.Length == 0 || !IsVisible || InFullscreen || cloaked || monitor == null) return;
            previewDelay.Stop();
            previewDismiss.Stop();
            pendingPreview = null;
            if (previewWindow != null && previewWindow.Pinned && visiblePreview == slot)
            {
                ClosePreview();
                return;
            }
            if (previewWindow != null && previewWindow.RecentlyClosedFor(slot.Key)) return;
            if (previewWindow != null && previewWindow.IsVisible && visiblePreview == slot && !previewWindow.Pinned)
            {
                previewWindow.PromoteToPinned(slot.Key);
                return;
            }
            ShowSlotPreview(slot, pinned: true);
        }

        private void ShowSlotPreview(AppSlot slot, bool pinned)
        {
            EnsurePreviewWindow();
            previewForeground = TaskbarNativeShell.ForegroundWindow;
            visiblePreview = slot;
            previewWindow.ShowAt(new TaskbarPanelPlacement(monitor, slot.Button, false, centered: true), slot.Windows, slot.Image.Source, entry =>
            {
                ClosePreview();
                ActivateWindow(entry, slot.Button);
            }, entry =>
            {
                bool keepOpen = previewWindow != null && previewWindow.Pinned && slot.Windows.Length > 1;
                if (!keepOpen) ClosePreview();
                TaskbarWindows.CloseWindow(entry);
                if (keepOpen) QueueRefresh();
            }, pinned: pinned, activeWindow: lastActiveWindow, slotKey: slot.Key);
            if (!previewWindow.IsVisible) visiblePreview = null;
        }

        private void ReconcilePreview(bool reposition)
        {
            if (visiblePreview == null || previewWindow == null || !previewWindow.IsVisible) return;
            bool pinned = previewWindow.Pinned;
            if (cloaked || !slots.ContainsKey(visiblePreview.Key) || visiblePreview.Windows.Length == 0)
            {
                ClosePreview();
                return;
            }
            if (pinned)
            {
                if (!previewWindow.UpdateEntries(visiblePreview.Windows))
                    ShowSlotPreview(visiblePreview, pinned: true);
                else if (reposition && monitor != null)
                    previewWindow.RepositionAt(new TaskbarPanelPlacement(monitor, visiblePreview.Button, false, centered: true));
                return;
            }
            IntPtr foreground = TaskbarNativeShell.ForegroundWindow;
            if (reposition
                || (foreground != previewForeground && !TaskbarWindows.IsOwnProcess(foreground))
                || !previewWindow.UpdateEntries(visiblePreview.Windows))
                ClosePreview();
        }

        private void ClosePreview()
        {
            if (previewDelay == null) return;
            previewDelay.Stop();
            previewDismiss.Stop();
            pendingPreview = visiblePreview = null;
            if (previewWindow != null && previewWindow.IsVisible) previewWindow.Dismiss();
        }
    }
}
