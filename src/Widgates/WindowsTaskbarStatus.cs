using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class WindowsTaskbarStatus : IDisposable
    {
        private const uint EventObjectShow = 0x8002, EventObjectHide = 0x8003, EventObjectLocationChange = 0x800B;
        private const uint EventSystemForeground = 3, EventSystemScrollingEnd = 0x0013, EventObjectContentScrolled = 0x8015;
        private const uint WinEventSkipOwnProcess = 2;
        private readonly TaskbarAppBar appBar = new TaskbarAppBar();
        private readonly HwndSource source;
        private readonly DispatcherTimer refresh;
        private readonly WinEvent onWinEvent;
        private readonly uint callback = RegisterWindowMessage("Morf.WindowsTaskbarStatus");
        private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        private TaskbarStatusWindow summary;
        private IntPtr taskbar, visibilityHook, locationHook, foregroundHook, scrollingHook, contentScrolledHook;
        private uint explorerProcess;
        private string monitorDevice;
        private DisplayMonitor activeMonitor;
        private bool available, disposed;

        internal WindowsTaskbarStatus()
        {
            refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(55) };
            refresh.Tick += (_, __) => { refresh.Stop(); Update(); };
            onWinEvent = OnWinEvent;
            source = new HwndSource(new HwndSourceParameters("Morf Windows taskbar status")
            {
                WindowStyle = unchecked((int)0x80000000), Width = 1, Height = 1
            });
            source.AddHook(WindowMessage);
            appBar.Subscribe(source.Handle, callback, false);
        }

        internal void SetMonitor(string device)
        {
            if (string.Equals(device, monitorDevice, StringComparison.OrdinalIgnoreCase)) return;
            monitorDevice = device;
            QueueUpdate();
        }

        internal void SetAvailable(bool allowed)
        {
            if (available == allowed) return;
            available = allowed;
            if (allowed) QueueUpdate();
            else
            {
                refresh.Stop();
                if (summary != null) summary.Dismiss();
            }
        }

        internal void QueueUpdate()
        {
            if (!disposed && available) refresh.Start();
        }

        private void Update()
        {
            uint process;
            IntPtr primary = TaskbarAutoHideSession.GetTaskbarWindow(out process);
            activeMonitor = MonitorCatalog.Resolve(monitorDevice, MonitorCatalog.All());
            taskbar = TaskbarAutoHideSession.FindTaskbarOnMonitor(activeMonitor, primary, process);
            UpdateTaskbarHooks(taskbar == IntPtr.Zero ? 0 : process);
            Rect bounds = Rect.Empty;
            bool autoHide = available && activeMonitor != null && TaskbarAutoHideSession.IsWindowsAutoHideEnabled()
                && TaskbarAutoHideSession.TryReadTaskbarBounds(taskbar, out bounds);
            ApplyVisibility(activeMonitor, autoHide, bounds);
        }

        private void ApplyVisibility(DisplayMonitor monitor, bool autoHide, Rect bounds)
        {
            if (available && monitor != null && autoHide && IsHidden(bounds, monitor.Bounds, monitor.Scale))
            {
                if (summary == null) summary = new TaskbarStatusWindow();
                summary.Present(monitor.Bounds, monitor.Scale);
            }
            else if (summary != null) summary.Dismiss();
        }

        internal static bool IsHidden(Rect taskbarBounds, Rect screen, double scale)
        {
            if (taskbarBounds.IsEmpty || screen.IsEmpty) return false;
            double edge = Math.Max(3, 5 * scale);
            var visible = Rect.Intersect(taskbarBounds, screen);
            if (taskbarBounds.Width >= screen.Width / 2 && taskbarBounds.Width > taskbarBounds.Height)
                return visible.IsEmpty ? Math.Abs(taskbarBounds.Top - screen.Bottom) <= edge || Math.Abs(taskbarBounds.Bottom - screen.Top) <= edge
                    : visible.Height <= edge && visible.Width >= screen.Width / 2;
            if (taskbarBounds.Height >= screen.Height / 2 && taskbarBounds.Height > taskbarBounds.Width)
                return visible.IsEmpty ? Math.Abs(taskbarBounds.Left - screen.Right) <= edge || Math.Abs(taskbarBounds.Right - screen.Left) <= edge
                    : visible.Width <= edge && visible.Height >= screen.Height / 2;
            return false;
        }

        private void UpdateTaskbarHooks(uint process)
        {
            if (explorerProcess == process) return;
            RemoveHook(ref visibilityHook);
            RemoveHook(ref locationHook);
            RemoveHook(ref foregroundHook);
            RemoveHook(ref scrollingHook);
            RemoveHook(ref contentScrolledHook);
            explorerProcess = process;
            if (process == 0) return;
            visibilityHook = SetWinEventHook(EventObjectShow, EventObjectHide, IntPtr.Zero, onWinEvent, process, 0, 0);
            locationHook = SetWinEventHook(EventObjectLocationChange, EventObjectLocationChange, IntPtr.Zero, onWinEvent, process, 0, 0);
            foregroundHook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, onWinEvent, 0, 0, WinEventSkipOwnProcess);
            scrollingHook = SetWinEventHook(EventSystemScrollingEnd, EventSystemScrollingEnd, IntPtr.Zero, onWinEvent, 0, 0, WinEventSkipOwnProcess);
            contentScrolledHook = SetWinEventHook(EventObjectContentScrolled, EventObjectContentScrolled, IntPtr.Zero, onWinEvent, 0, 0, WinEventSkipOwnProcess);
        }

        private static void RemoveHook(ref IntPtr hook)
        {
            if (hook == IntPtr.Zero) return;
            UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }

        private void OnWinEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (!available || disposed || window == IntPtr.Zero || childId != 0) return;
            if (kind == EventObjectContentScrolled || kind == EventSystemScrollingEnd)
            {
                if (summary != null && summary.Active && GetAncestor(window, 2) == TaskbarNativeShell.ForegroundWindow)
                    summary.RefreshContrast();
                return;
            }
            if (objectId != 0) return;
            if (window == taskbar)
            {
                Rect bounds;
                // Explorer owns the reveal animation. Clear the overlapping overlay on its first visible position.
                if (summary != null && summary.Active && activeMonitor != null
                    && TaskbarAutoHideSession.TryReadTaskbarBounds(taskbar, out bounds)
                    && !IsHidden(bounds, activeMonitor.Bounds, activeMonitor.Scale))
                    summary.Dismiss();
                QueueUpdate();
            }
            else if (kind == EventSystemForeground && summary != null && summary.Active)
                summary.RefreshContrast();
        }

        private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (taskbarCreated != 0 && message == taskbarCreated)
            {
                appBar.Subscribe(window, callback, true);
                UpdateTaskbarHooks(0);
            }
            if (message == taskbarCreated || message == callback || message == 0x001A || message == 0x007E || message == 0x02E0) QueueUpdate();
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            refresh.Stop();
            UpdateTaskbarHooks(0);
            if (summary != null) summary.Close();
            source.RemoveHook(WindowMessage);
            appBar.Release();
            source.Dispose();
        }

        private delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint start, uint end, IntPtr dll, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    }
}
