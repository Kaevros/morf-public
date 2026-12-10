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
                if (visiblePreview != null && !visiblePreview.Button.IsMouseOver && !previewWindow.IsMouseOver) ClosePreview();
            };
        }

        private void PreviewEntered(AppSlot slot)
        {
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
            if (visiblePreview == slot) previewDismiss.Start();
        }

        private void OpenPendingPreview()
        {
            previewDelay.Stop();
            var slot = pendingPreview;
            pendingPreview = null;
            if (slot == null || !slot.Button.IsMouseOver || !IsVisible || InFullscreen || cloaked || monitor == null || menu != null
                || startMenu.IsVisible || quickSettings.IsVisible || calendar.IsVisible
                || trayRequest != null || (trayPanel != null && trayPanel.IsVisible)) return;
            if (previewWindow == null)
            {
                previewWindow = new TaskbarPreviewWindow();
                previewWindow.MouseEnter += (_, __) => previewDismiss.Stop();
                previewWindow.MouseLeave += (_, __) => previewDismiss.Start();
                previewWindow.IsVisibleChanged += (_, __) => ScheduleEdgeHide();
            }
            previewForeground = TaskbarNativeShell.ForegroundWindow;
            visiblePreview = slot;
            previewWindow.ShowAt(new TaskbarPanelPlacement(monitor, slot.Button, false, centered: true), slot.Windows, slot.Image.Source, entry =>
            {
                ClosePreview();
                ActivateWindow(entry, slot.Button);
            }, entry =>
            {
                ClosePreview();
                TaskbarWindows.CloseWindow(entry);
            });
            if (!previewWindow.IsVisible) visiblePreview = null;
        }

        private void ReconcilePreview(bool reposition)
        {
            if (visiblePreview == null) return;
            IntPtr foreground = TaskbarNativeShell.ForegroundWindow;
            if (reposition || cloaked || !slots.ContainsKey(visiblePreview.Key)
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
