using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed partial class TaskbarIslandWindow
    {
        private Window revealEdge;
        private TaskbarStatusWindow statusPeek;
        private readonly DispatcherTimer edgeDwell = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        private readonly DispatcherTimer hideAfterLeave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private Rect barPixels = Rect.Empty;
        private Rect revealPixels = Rect.Empty;
        private bool foregroundOverlaps, revealedFromEdge;

        private void InitializeAutoHide()
        {
            edgeDwell.Tick += (_, __) =>
            {
                edgeDwell.Stop();
                if (revealEdge == null || (!revealEdge.IsMouseOver && !IsPointerOnRevealEdge()) || !foregroundOverlaps || InFullscreen) return;
                revealedFromEdge = true;
                UpdateAutoHide();
                ScheduleEdgeHide();
            };
            hideAfterLeave.Tick += (_, __) =>
            {
                hideAfterLeave.Stop();
                if (IsPointerOnBar() || IsKeyboardFocusWithin || HasTaskbarPanel) return;
                revealedFromEdge = false;
                UpdateAutoHide();
            };
            MouseEnter += (_, __) => hideAfterLeave.Stop();
            MouseLeave += (_, __) => ScheduleEdgeHide();
            Deactivated += (_, __) => ScheduleEdgeHide();
            startMenu.IsVisibleChanged += (_, __) => ScheduleEdgeHide();
            calendar.IsVisibleChanged += (_, __) => ScheduleEdgeHide();
            quickSettings.IsVisibleChanged += (_, __) => ScheduleEdgeHide();
        }

        private bool IsPointerOnBar()
        {
            if (IsMouseOver) return true;
            if (!IsVisible || barPixels.IsEmpty) return false;
            NativeCursorPoint cursor;
            return GetCursorPos(out cursor) && barPixels.Contains(new Point(cursor.X, cursor.Y));
        }

        private bool IsPointerOnRevealEdge()
        {
            if (revealPixels.IsEmpty) return false;
            NativeCursorPoint cursor;
            return GetCursorPos(out cursor) && revealPixels.Contains(new Point(cursor.X, cursor.Y));
        }

        private bool HasTaskbarPanel
        {
            get { return startMenu.IsVisible || calendar.IsVisible || quickSettings.IsVisible
                || trayRequest != null
                || (trayPanel != null && trayPanel.IsVisible) || (menu != null && menu.IsOpen)
                || (previewWindow != null && previewWindow.IsVisible); }
        }

        private void ScheduleEdgeHide()
        {
            hideAfterLeave.Stop();
            if (!closed && foregroundOverlaps && (revealedFromEdge || IsVisible)) hideAfterLeave.Start();
        }

        private void UpdateAutoHide()
        {
            if (closed || tracker == null || monitor == null || InFullscreen || cloaked)
            {
                StopAutoHide();
                return;
            }
            // Freeze overlap / reveal state while Explorer is transiently opened for hidden-tray capture.
            if (trayRequest != null)
            {
                ApplyAutoHideVisibility();
                return;
            }
            IntPtr foreground = TaskbarNativeShell.ForegroundWindow;
            bool smart = currentSettings != null && !currentSettings.TaskbarReserveSpace;
            bool skipOverlapUpdate = smart && (TaskbarWindows.IsOwnProcess(foreground)
                || (HasTaskbarPanel && TaskbarNativeShell.IsNativeShellHost(foreground)));
            if (!skipOverlapUpdate)
                foregroundOverlaps = smart && !showingDesktop && !KeepTaskbarDuringTaskView()
                    && TaskbarWindows.OverlapsTaskbar(TaskbarWindows.ActiveWindow, barPixels);
            ApplyAutoHideVisibility();
        }

        private void ApplyAutoHideVisibility()
        {
            if (!foregroundOverlaps)
            {
                revealedFromEdge = false;
                hideAfterLeave.Stop();
            }
            if (foregroundOverlaps && !revealedFromEdge && !IsPointerOnBar() && !HasTaskbarPanel)
            {
                if (IsVisible)
                {
                    CloseActionNotice();
                    ClosePreview();
                    clockTimer.Stop();
                    Hide();
                    backdrop.Refresh();
                }
                ShowRevealEdge();
                UpdateHiddenStatus();
                return;
            }
            if (foregroundOverlaps && IsPointerOnBar()) revealedFromEdge = true;
            HideRevealEdge();
            if (statusPeek != null) statusPeek.Dismiss(animate: true);
            if (IsVisible)
            {
                if (replacementActive && source != null)
                    SetWindowPos(source.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
                return;
            }
            Show();
            if (replacementActive && source != null)
                SetWindowPos(source.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
            if (!clockTimer.IsEnabled) UpdateClockAndStatus();
            backdrop.Refresh(true);
        }

        private void ShowRevealEdge()
        {
            if (barPixels.IsEmpty || monitor == null) return;
            if (revealEdge == null)
            {
                revealEdge = new Window
                {
                    Title = "Morf Görev Adası Kenarı", ShowInTaskbar = false, ShowActivated = false, Topmost = true,
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
                    WindowStartupLocation = WindowStartupLocation.Manual, Focusable = false,
                    Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
                };
                revealEdge.MouseEnter += (_, __) => edgeDwell.Start();
                revealEdge.MouseMove += (_, __) => { if (!edgeDwell.IsEnabled) edgeDwell.Start(); };
                revealEdge.MouseLeave += (_, __) => edgeDwell.Stop();
                revealEdge.SourceInitialized += (_, __) =>
                {
                    IntPtr native = new WindowInteropHelper(revealEdge).Handle;
                    const int exStyle = -20;
                    SetWindowLong(native, exStyle, GetWindowLong(native, exStyle) | 0x08000080);
                };
            }
            int stripHeight = Math.Max(4, (int)Math.Ceiling(3 * monitor.Scale));
            double bottom = Math.Max(barPixels.Bottom, monitor.Bounds.Bottom);
            var bounds = new Rect(monitor.Bounds.Left, bottom - stripHeight, monitor.Bounds.Width, stripHeight);
            bool changed = !revealEdge.IsVisible || bounds != revealPixels;
            if (!changed)
            {
                IntPtr existing = new WindowInteropHelper(revealEdge).Handle;
                if (existing != IntPtr.Zero) SetWindowPos(existing, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
                if (IsPointerOnRevealEdge() && !edgeDwell.IsEnabled) edgeDwell.Start();
                return;
            }
            revealEdge.Width = bounds.Width / monitor.Scale;
            revealEdge.Height = bounds.Height / monitor.Scale;
            revealEdge.Left = bounds.Left / monitor.Scale;
            revealEdge.Top = bounds.Top / monitor.Scale;
            if (!revealEdge.IsVisible) revealEdge.Show();
            SetWindowPos(new WindowInteropHelper(revealEdge).Handle, new IntPtr(-1), (int)bounds.Left, (int)bounds.Top, (int)bounds.Width, stripHeight, 0x0010);
            revealPixels = bounds;
            if (IsPointerOnRevealEdge() && !edgeDwell.IsEnabled) edgeDwell.Start();
        }

        private void HideRevealEdge()
        {
            edgeDwell.Stop();
            if (revealEdge != null && revealEdge.IsVisible) revealEdge.Hide();
        }

        private void StopAutoHide()
        {
            foregroundOverlaps = revealedFromEdge = false;
            hideAfterLeave.Stop();
            HideRevealEdge();
            if (statusPeek != null) statusPeek.Dismiss();
        }

        private bool ShowHiddenStatus { get { return currentSettings != null && currentSettings.TaskbarHiddenStatus; } }

        internal void RevealFromShortcut()
        {
            if (closed || tracker == null || InFullscreen || cloaked) return;
            revealedFromEdge = true;
            UpdateAutoHide();
            if (!IsVisible) return;
            Activate();
            start.Focus();
            ScheduleEdgeHide();
        }

        private void UpdateHiddenStatus()
        {
            if (!ShowHiddenStatus || IsVisible || !foregroundOverlaps || InFullscreen || barPixels.IsEmpty || monitor == null)
            {
                if (statusPeek != null) statusPeek.Dismiss();
                return;
            }
            if (statusPeek == null) statusPeek = new TaskbarStatusWindow();
            statusPeek.Present(barPixels, monitor.Scale);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeCursorPoint { internal int X, Y; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativeCursorPoint point);
    }
}
