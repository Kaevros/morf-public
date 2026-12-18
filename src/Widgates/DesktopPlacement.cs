using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class DesktopPlacement : IDisposable
    {
        private const uint ForegroundEvent = 0x0003;
        private const uint LocationEvent = 0x800B;
        private readonly Window window;
        private readonly HwndSource source;
        private readonly WinEventCallback desktopEvent;
        private readonly DispatcherTimer refresh;
        private readonly IntPtr foregroundHook;
        private IntPtr locationHook;
        private IntPtr watchedForeground;
        private IntPtr taskbar;
        private IntPtr taskbarHook;
        private readonly uint taskbarCreated;
        private bool fullscreen;
        private bool gameActive;
        private readonly VirtualDesktopLink desktops = new VirtualDesktopLink();
        private readonly IntPtr desktopVisibilityHook;
        private Task desktopRefresh;
        private bool desktopPending, disposed, desktopSyncNeeded;
        private bool onCurrentDesktop = true;
        private readonly uint ownProcess;
        private readonly HotkeySet hotkeys;
        private ApplicationRules rules;
        private DisplayMonitor[] monitorCache;
        private bool displayGeometryPending;

        internal event Action HotkeyPressed;
        internal event Action FullscreenChanged;
        internal event Action DockChanged;
        internal event Action DisplayGeometryChanged;
        internal event Action DesktopChanged;
        internal event Action<string> MediaHotkeyPressed;
        internal event Action SettingsHotkeyPressed, TaskbarHotkeyPressed;
        private bool trackFullscreen;
        internal bool FollowDesktops { get; set; }
        internal bool BottomBarActive { get; set; }
        internal bool TrackFullscreen
        {
            get { return trackFullscreen; }
            set
            {
                if (trackFullscreen == value) return;
                trackFullscreen = value;
                if (!value)
                {
                    if (fullscreen)
                    {
                        fullscreen = false;
                        if (FullscreenChanged != null) FullscreenChanged();
                    }
                }
                else QueueRefresh();
            }
        }
        internal bool OnCurrentDesktop { get { return onCurrentDesktop; } }
        internal DockPreference Preference { get; set; }
        internal DockEdge Edge { get; private set; }
        internal bool Fullscreen { get { return fullscreen; } }
        internal bool GameActive { get { return gameActive; } }
        internal bool HotkeyRegistered { get { return hotkeys.PanelRegistered; } }
        internal string HotkeyStatus { get { return hotkeys.Status; } }
        internal string HotkeyFailure { get { return hotkeys.Failure; } }
        internal string MonitorDevice { get; set; }
        internal string MonitorStatus { get; private set; }
        internal Size AvailableSize
        {
            get
            {
                MonitorInfo info;
                double scale;
                if (!TryGetTargetMonitor(out info, out scale)) return new Size(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
                if (scale <= 0) scale = GetDpiForWindow(source.Handle) / 96.0;
                if (scale <= 0) scale = 1;
                return new Size((info.Work.Right - info.Work.Left) / scale, (info.Work.Bottom - info.Work.Top) / scale);
            }
        }
        internal bool RuleHidden { get; private set; }
        internal bool RuleShown { get; private set; }
        internal bool OwnForeground { get; private set; }

        internal DesktopPlacement(Window window, HwndSource source, bool trackFullscreen)
        {
            this.window = window;
            this.source = source;
            gameActive = GameDetection.IsGame(GetForegroundWindow());
            this.trackFullscreen = trackFullscreen;
            fullscreen = this.trackFullscreen && IsFullscreen(GetForegroundWindow());
            FollowDesktops = true;
            taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            source.AddHook(WindowMessage);
            desktopEvent = OnDesktopEvent;
            refresh = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
            refresh.Tick += RefreshTick;
            foregroundHook = SetWinEventHook(ForegroundEvent, ForegroundEvent, IntPtr.Zero, desktopEvent, 0, 0, 0);
            GetWindowThreadProcessId(source.Handle, out ownProcess);
            desktopVisibilityHook = SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, desktopEvent, ownProcess, 0, 0); // Cloak/uncloak.
            ApplicationRules.TryParse("", out rules);
            hotkeys = new HotkeySet(new WindowsHotkeyRegistry(source.Handle));
            hotkeys.Apply(new[] { "Ctrl+Alt+M", "", "", "" });
            QueueRefresh();
        }

        internal void Reposition()
        {
            Reposition(false);
        }

        private void Reposition(bool restoreSize)
        {
            MonitorInfo monitor;
            double scale;
            if (!TryGetTargetMonitor(out monitor, out scale))
                return;

            WatchTaskbar();
            var edge = DockLayout.Resolve(Preference, BottomBarActive ? TaskbarEdge.Bottom : GetTaskbarEdge(monitor));
            if (edge != Edge)
            {
                Edge = edge;
                if (DockChanged != null) DockChanged();
            }

            if (scale <= 0)
                scale = GetDpiForWindow(source.Handle) / 96.0;
            if (scale <= 0)
                scale = 1;
            int width = (int)Math.Ceiling(window.ActualWidth * scale);
            int height = (int)Math.Ceiling(window.ActualHeight * scale);
            if (restoreSize)
            {
                // Windows may constrain the HWND during a game's display-mode switch.
                // Its current size is then no longer the intended WPF content size.
                var content = window.Content as FrameworkElement;
                width = (int)Math.Ceiling(window.Width * scale);
                if (content != null && content.DesiredSize.Height > 0) height = (int)Math.Ceiling(content.DesiredSize.Height * scale);
            }
            var position = DockLayout.Position(
                new System.Windows.Rect(monitor.Bounds.Left, monitor.Bounds.Top, monitor.Bounds.Right - monitor.Bounds.Left, monitor.Bounds.Bottom - monitor.Bounds.Top),
                new System.Windows.Rect(monitor.Work.Left, monitor.Work.Top, monitor.Work.Right - monitor.Work.Left, monitor.Work.Bottom - monitor.Work.Top),
                new Size(width, height), Edge);
            Rect current;
            int x = (int)position.X, y = (int)position.Y;
            if (!GetWindowRect(source.Handle, out current) || current.Left != x || current.Top != y
                || (restoreSize && (current.Right - current.Left != width || current.Bottom - current.Top != height)))
                SetWindowPos(source.Handle, IntPtr.Zero, x, y, width, height, restoreSize ? 0x0014u : 0x0015u); // Retain z-order and activation; normally retain size too.
        }

        private static TaskbarEdge GetTaskbarEdge(MonitorInfo monitor)
        {
            var data = new AppBarData { Size = (uint)Marshal.SizeOf(typeof(AppBarData)) };
            if (SHAppBarMessage(5, ref data) != UIntPtr.Zero)
            {
                var rect = data.Bounds;
                if (rect.Right > monitor.Bounds.Left && rect.Left < monitor.Bounds.Right
                    && rect.Bottom > monitor.Bounds.Top - 4 && rect.Top < monitor.Bounds.Bottom + 4)
                {
                    if (rect.Right - rect.Left >= rect.Bottom - rect.Top)
                        return Math.Abs(rect.Top - monitor.Bounds.Top) < Math.Abs(rect.Bottom - monitor.Bounds.Bottom)
                            ? TaskbarEdge.Top : TaskbarEdge.Bottom;
                    return Math.Abs(rect.Left - monitor.Bounds.Left) < Math.Abs(rect.Right - monitor.Bounds.Right)
                        ? TaskbarEdge.Left : TaskbarEdge.Right;
                }
            }
            return monitor.Work.Top > monitor.Bounds.Top ? TaskbarEdge.Top : TaskbarEdge.Bottom;
        }

        private void WatchTaskbar()
        {
            IntPtr current = FindWindow("Shell_TrayWnd", null);
            if (current == taskbar) return;
            if (taskbarHook != IntPtr.Zero) UnhookWinEvent(taskbarHook);
            taskbar = current;
            taskbarHook = IntPtr.Zero;
            if (taskbar == IntPtr.Zero) return;
            uint process;
            GetWindowThreadProcessId(taskbar, out process);
            if (process != 0)
                taskbarHook = SetWinEventHook(LocationEvent, LocationEvent, IntPtr.Zero, desktopEvent, process, 0, 0);
        }

        private void RefreshTick(object sender, EventArgs args)
        {
            refresh.Stop();
            IntPtr foreground = GetForegroundWindow();
            if (foreground != watchedForeground)
            {
                if (locationHook != IntPtr.Zero)
                    UnhookWinEvent(locationHook);
                watchedForeground = foreground;
                locationHook = IntPtr.Zero;
                if (foreground != IntPtr.Zero && foreground != source.Handle)
                {
                    uint process;
                    GetWindowThreadProcessId(foreground, out process);
                    if (process != 0)
                        locationHook = SetWinEventHook(LocationEvent, LocationEvent, IntPtr.Zero, desktopEvent, process, 0, 0);
                }
            }

            bool restoreSize = displayGeometryPending;
            displayGeometryPending = false;
            if (restoreSize && DisplayGeometryChanged != null) DisplayGeometryChanged();
            Reposition(restoreSize);
            // Keep the state of the last external window while the keyboard shortcut gives us focus.
            RefreshForeground(foreground);
            if (!gameActive && onCurrentDesktop && window.IsVisible && (!OwnForeground || foreground == source.Handle)) EnsureTopmost();
            if (desktopSyncNeeded)
            {
                desktopSyncNeeded = false;
                if (desktopRefresh == null || desktopRefresh.IsCompleted)
                    desktopRefresh = RefreshDesktopAsync(FollowDesktops);
                else desktopPending = true;
            }
        }

        internal void EnsureTopmost()
        {
            if (!disposed && (!gameActive || RuleShown) && !RuleHidden && onCurrentDesktop && window.IsVisible)
                SetWindowPos(source.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // Topmost, retain position/size/focus.
        }

        private async Task RefreshDesktopAsync(bool follow)
        {
            try
            {
                var result = await desktops.RefreshAsync(source.Handle, GetForegroundWindow(), follow);
                // Explorer's cloak notification can precede desktop registration.
                // Retry only this observed transition, with a strict bound and no idle timer.
                for (int attempt = 0; follow && result.Available && result.Transition && !result.OnCurrentDesktop && attempt < 2; attempt++)
                {
                    await Task.Delay(attempt == 0 ? 120 : 300);
                    if (disposed) return;
                    result = await desktops.RefreshAsync(source.Handle, GetForegroundWindow(), follow);
                }
                if (disposed) return;
                bool current = result.Available ? result.OnCurrentDesktop : !IsShellCloaked(source.Handle);
                if (current != onCurrentDesktop || result.Transition)
                {
                    onCurrentDesktop = current;
                    if (DesktopChanged != null) DesktopChanged();
                    if (current) Reposition();
                }
            }
            finally
            {
                if (desktopPending && !disposed) { desktopPending = false; desktopSyncNeeded = true; QueueRefresh(); }
            }
        }

        internal async Task<bool> EnsureCurrentDesktopAsync()
        {
            if (desktopRefresh != null) await desktopRefresh;
            if (disposed) return false;
            await RefreshDesktopAsync(true);
            return !disposed && onCurrentDesktop;
        }

        private static bool IsShellCloaked(IntPtr window)
        {
            uint cloaked;
            return DwmGetCloaked(window, 14, out cloaked, sizeof(uint)) == 0 && (cloaked & 2) != 0;
        }

        internal static bool IsWindowFullscreenOnMonitor(IntPtr foreground, DisplayMonitor monitor)
        {
            if (foreground == IntPtr.Zero || monitor == null) return false;
            return IsFullscreenOnBounds(foreground, monitor.Bounds, monitor.Work);
        }

        private bool IsFullscreen(IntPtr foreground)
        {
            MonitorInfo monitor;
            double scale;
            if (foreground == IntPtr.Zero || !TryGetTargetMonitor(out monitor, out scale))
                return false;
            return IsFullscreenOnBounds(foreground,
                new System.Windows.Rect(monitor.Bounds.Left, monitor.Bounds.Top, Math.Max(0, monitor.Bounds.Right - monitor.Bounds.Left), Math.Max(0, monitor.Bounds.Bottom - monitor.Bounds.Top)),
                new System.Windows.Rect(monitor.Work.Left, monitor.Work.Top, Math.Max(0, monitor.Work.Right - monitor.Work.Left), Math.Max(0, monitor.Work.Bottom - monitor.Work.Top)));
        }

        internal static bool IsShellOverlayWindow(string className, string processName)
        {
            switch (className)
            {
                case "Progman":
                case "WorkerW":
                case "Shell_TrayWnd":
                case "Shell_SecondaryTrayWnd":
                    return true;
            }
            if (string.IsNullOrEmpty(processName)) return false;
            string name = processName;
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            return string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "ShellHost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "SearchHost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "TextInputHost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "LockApp", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsFullscreenOnBounds(IntPtr foreground, System.Windows.Rect monitorBounds, System.Windows.Rect monitorWork)
        {
            Rect bounds;
            if (foreground == IntPtr.Zero || !GetWindowRect(foreground, out bounds))
                return false;

            var name = new StringBuilder(64);
            GetClassName(foreground, name, name.Capacity);
            string className = name.ToString();
            if (IsShellOverlayWindow(className, GameDetection.ProcessName(foreground))) return false;
            if (TaskbarNativeShell.IsTaskViewWindow(foreground)) return false;

            const int caption = 0x00C00000;
            bool isZoomed = IsZoomed(foreground);
            bool hasCaption = (GetWindowLong(foreground, -16) & caption) == caption;
            Rect frame;
            if (DwmGetWindowAttribute(foreground, 9, out frame, Marshal.SizeOf(typeof(Rect))) == 0)
                bounds = frame;

            int notificationState;
            // Only QUNS_RUNNING_D3D_FULL_SCREEN (3) indicates exclusive fullscreen; QUNS_BUSY (2) fires for normal maximized apps under auto-hide taskbar.
            bool shellFullscreen = SHQueryUserNotificationState(out notificationState) >= 0
                && notificationState == 3;

            return IsFullscreenBounds(
                new System.Windows.Rect(bounds.Left, bounds.Top, Math.Max(0, bounds.Right - bounds.Left), Math.Max(0, bounds.Bottom - bounds.Top)),
                monitorBounds, monitorWork, isZoomed, hasCaption, shellFullscreen);
        }

        internal static bool IsFullscreenBounds(System.Windows.Rect windowBounds, System.Windows.Rect monitorBounds,
            System.Windows.Rect monitorWork, bool isZoomed, bool hasCaption, bool shellReportsFullscreen)
        {
            if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0) return false;
            bool coversMonitor = windowBounds.Left <= monitorBounds.Left + 1
                && windowBounds.Top <= monitorBounds.Top + 1
                && windowBounds.Right >= monitorBounds.Right - 1
                && windowBounds.Bottom >= monitorBounds.Bottom - 1;
            if (!coversMonitor) return false;
            if (shellReportsFullscreen) return true;
            bool workMatchesBounds = Math.Abs(monitorWork.Left - monitorBounds.Left) <= 4
                && Math.Abs(monitorWork.Top - monitorBounds.Top) <= 4
                && Math.Abs(monitorWork.Right - monitorBounds.Right) <= 4
                && Math.Abs(monitorWork.Bottom - monitorBounds.Bottom) <= 4;
            // When work area is released (auto-hide taskbar), normal captioned or zoomed windows are not fullscreen.
            if (workMatchesBounds && (hasCaption || isZoomed)) return false;
            return true;
        }

        private void OnDesktopEvent(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
        {
            if (disposed) return;
            if ((hwnd == source.Handle && (kind == 0x8017 || kind == 0x8018))
                || (kind == ForegroundEvent && (!onCurrentDesktop || IsShellCloaked(source.Handle))))
                desktopSyncNeeded = true;
            if (!disposed && kind == ForegroundEvent) RefreshForeground(hwnd);
            if (kind == ForegroundEvent || (hwnd == source.Handle && (kind == 0x8017 || kind == 0x8018))
                || ((hwnd == watchedForeground || hwnd == taskbar) && objectId == 0 && childId == 0))
                QueueRefresh();
        }

        private void QueueRefresh() { if (!disposed && refresh != null) refresh.Start(); }

        private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            if (taskbarCreated != 0 && (uint)message == taskbarCreated) QueueRefresh();
            bool minimized = message == 0x0005 && wparam.ToInt32() == 1; // WM_SIZE / SIZE_MINIMIZED
            bool ownerHidden = message == 0x0018 && wparam == IntPtr.Zero && lparam.ToInt64() == 1; // WM_SHOWWINDOW / SW_PARENTCLOSING
            if ((minimized || ownerHidden) && !disposed && (!gameActive || RuleShown) && !RuleHidden && onCurrentDesktop)
            {
                window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    if (disposed || (gameActive && !RuleShown) || RuleHidden || !onCurrentDesktop || !window.IsVisible) return;
                    if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                    ShowWindow(source.Handle, 4); // SW_SHOWNOACTIVATE
                    EnsureTopmost();
                    Reposition();
                }));
            }
            switch (message)
            {
                case 0x001A: // WM_SETTINGCHANGE (including taskbar work area)
                case 0x007E: // WM_DISPLAYCHANGE
                case 0x02E0: // WM_DPICHANGED
                    InvalidateDisplayGeometry();
                    break;
                case 0x0312: // WM_HOTKEY
                    int key = wparam.ToInt32();
                    if (key < 1 || key > HotkeySet.Titles.Length) break;
                    handled = true;
                    if (key == 1) { if (HotkeyPressed != null) HotkeyPressed(); }
                    else if (key == 5) { if (SettingsHotkeyPressed != null) SettingsHotkeyPressed(); }
                    else if (key == 6) { if (TaskbarHotkeyPressed != null) TaskbarHotkeyPressed(); }
                    else if (MediaHotkeyPressed != null) MediaHotkeyPressed(new[] { "play", "previous", "next" }[key - 2]);
                    break;
            }
            return IntPtr.Zero;
        }

        private static bool TryGetPrimaryMonitor(out MonitorInfo info)
        {
            info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            return GetMonitorInfo(MonitorFromPoint(new Point(), 1), ref info);
        }

        internal bool ConfigureHotkeys(string[] values) { return hotkeys.Apply(values); }
        internal void ConfigureRules(string value)
        {
            ApplicationRules parsed;
            if (ApplicationRules.TryParse(value, out parsed)) rules = parsed;
            RefreshForeground(GetForegroundWindow());
        }
        private void RefreshForeground(IntPtr foreground)
        {
            if (foreground == IntPtr.Zero) return;
            uint process; GetWindowThreadProcessId(foreground, out process);
            OwnForeground = process != 0 && process == ownProcess;
            if (OwnForeground) return;
            string name = GameDetection.ProcessName(foreground);
            bool? rule = rules == null ? null : rules.Hidden(name);
            bool hidden = rule == true, shown = rule == false;
            bool nowGame = GameDetection.IsGame(foreground, name), nowFullscreen = TrackFullscreen && IsFullscreen(foreground);
            if (gameActive && !nowGame) InvalidateDisplayGeometry();
            bool changed = gameActive != nowGame || fullscreen != nowFullscreen || hidden != RuleHidden || shown != RuleShown;
            gameActive = nowGame; fullscreen = nowFullscreen; RuleHidden = hidden; RuleShown = shown;
            if (changed && FullscreenChanged != null) FullscreenChanged();
        }
        internal void ReconcileForeground()
        {
            monitorCache = null;
            IntPtr foreground = GetForegroundWindow();
            if (foreground != IntPtr.Zero) RefreshForeground(foreground);
            else if (gameActive || fullscreen || RuleHidden)
            {
                gameActive = false; fullscreen = false; RuleHidden = false; RuleShown = false;
                if (FullscreenChanged != null) FullscreenChanged();
            }
            QueueRefresh();
        }
        internal void RefreshDisplayGeometry() { InvalidateDisplayGeometry(); }
        private void InvalidateDisplayGeometry()
        {
            monitorCache = null;
            displayGeometryPending = true;
            QueueRefresh();
        }
        private bool TryGetTargetMonitor(out MonitorInfo info, out double scale)
        {
            scale = 0;
            if (monitorCache == null) monitorCache = MonitorCatalog.All();
            var selected = MonitorCatalog.Resolve(MonitorDevice, monitorCache);
            if (selected == null) return TryGetPrimaryMonitor(out info);
            scale = selected.Scale;
            MonitorStatus = selected.ToString() + (!string.IsNullOrEmpty(MonitorDevice) && !selected.Device.Equals(MonitorDevice, StringComparison.OrdinalIgnoreCase) ? " · Seçili ekran yok, ana ekrana dönüldü" : "");
            info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)),
                Bounds = new Rect { Left = (int)selected.Bounds.Left, Top = (int)selected.Bounds.Top, Right = (int)selected.Bounds.Right, Bottom = (int)selected.Bounds.Bottom },
                Work = new Rect { Left = (int)selected.Work.Left, Top = (int)selected.Work.Top, Right = (int)selected.Work.Right, Bottom = (int)selected.Work.Bottom } };
            return true;
        }

        public void Dispose()
        {
            disposed = true;
            refresh.Stop();
            if (foregroundHook != IntPtr.Zero)
                UnhookWinEvent(foregroundHook);
            if (locationHook != IntPtr.Zero)
                UnhookWinEvent(locationHook);
            if (taskbarHook != IntPtr.Zero)
                UnhookWinEvent(taskbarHook);
            if (desktopVisibilityHook != IntPtr.Zero) UnhookWinEvent(desktopVisibilityHook);
            hotkeys.Dispose();
            source.RemoveHook(WindowMessage);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public Rect Bounds, Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)]
        private struct AppBarData
        {
            public uint Size;
            public IntPtr Window;
            public uint CallbackMessage;
            public uint Edge;
            public Rect Bounds;
            public IntPtr Parameter;
        }
        private delegate void WinEventCallback(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int childId, uint thread, uint time);

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, uint attribute, out Rect rect, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int maxCount);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventCallback callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetCloaked(IntPtr hwnd, uint attribute, out uint value, int size);
    }
}
