using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Widgates
{
    internal sealed class TaskbarTrayWindow : Window
    {
        private const int CellSize = 40;
        private readonly MaterialSurface material = new MaterialSurface();
        private readonly Border surface;
        private readonly GlassBackdrop backdrop;
        private readonly StackPanel entries = new StackPanel();
        private readonly TextBlock status;
        private WidgetSettings currentSettings;
        private TaskbarPanelPlacement placement;
        private long closedAtTick, openedAtTick, nativeMenuOpenedTick;
        private IntPtr handoffForeground;
        private bool showing, closed;
        private bool handoffBounceRecovered;
        private bool nativeContextOpening, rightClickPending;
        private IntPtr nativeMenuForeground;
        private uint nativeMenuProcessId;
        private IntPtr nativeMenuHook, nativeMenuPopupHook;
        private readonly WinEvent onNativeMenuEvent;
        private bool keepOpenForNativeMenu, nativeMenuPopupActive, nativeMenuSeen;
        private static readonly uint OwnProcessId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        private const int TransparentInput = 0x20;

        internal bool RecentlyClosed { get { return closedAtTick > 0 && ClockTools.GetTickCount64() - closedAtTick < 200; } }

        internal TaskbarTrayWindow()
        {
            Title = "Morf Gizli Simgeler";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            PopupTheme.ApplyControls(Resources);
            PopupTheme.ApplyTooltips(Resources);

            var root = new Grid { Margin = new Thickness(6) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            status = new TextBlock { Foreground = ThemePalette.Muted, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(4, 5, 4, 5) };
            root.Children.Add(status);
            var viewport = new ScrollViewer { Content = entries, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Grid.SetRow(viewport, 1);
            root.Children.Add(viewport);
            surface = new Border { Background = ThemePalette.PopupSurface, BorderBrush = ThemePalette.PopupBorder,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), ClipToBounds = true, Child = root };
            Content = surface;
            backdrop = GlassBackdrop.Attach(this, surface, () => !closed && IsVisible && ThemePalette.HasBackdrop);
            onNativeMenuEvent = OnNativeMenuEvent;
            Deactivated += (_, __) =>
            {
                if (showing || nativeContextOpening || keepOpenForNativeMenu || rightClickPending) return;
                if (ClockTools.GetTickCount64() - openedAtTick < 350)
                {
                    IntPtr foreground = TaskbarNativeShell.ForegroundWindow;
                    bool transientBounce = foreground == IntPtr.Zero
                        || TaskbarNativeShell.IsNativeShellHost(foreground)
                        || TaskbarWindows.IsOwnProcess(foreground)
                        || (!handoffBounceRecovered && handoffForeground != IntPtr.Zero && foreground == handoffForeground);
                    if (transientBounce)
                    {
                        if (handoffForeground != IntPtr.Zero && foreground == handoffForeground) handoffBounceRecovered = true;
                        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
                        {
                            if (!closed && IsVisible && !nativeContextOpening && !keepOpenForNativeMenu) Activate();
                        }));
                        return;
                    }
                }
                Dismiss();
            };
            Activated += (_, __) =>
            {
                if (!nativeContextOpening && !rightClickPending
                    && (!keepOpenForNativeMenu || ClockTools.GetTickCount64() - nativeMenuOpenedTick > 250))
                    StopNativeMenuWatch();
            };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
            SizeChanged += (_, __) => { if (IsVisible && placement != null) { placement.Position(this, ActualHeight); backdrop.Refresh(true); } };
            ThemePalette.SurfaceChanged += OnSurfaceChanged;
            Closed += (_, __) =>
            {
                closed = true;
                StopNativeMenuWatch();
                ThemePalette.SurfaceChanged -= OnSurfaceChanged;
                backdrop.Dispose();
            };
        }

        internal int ItemCount { get; private set; }

        internal void ApplySurface(WidgetSettings settings)
        {
            currentSettings = settings;
            if (closed || settings == null) return;
            material.Update(settings, SystemParameters.HighContrast);
            surface.Background = material.Background;
            surface.BorderBrush = material.Edge;
            backdrop.Refresh();
        }

        private void OnSurfaceChanged()
        {
            if (!closed && !Dispatcher.HasShutdownStarted && currentSettings != null)
                ApplySurface(currentSettings);
        }

        internal void ShowAt(TaskbarPanelPlacement anchor, TaskbarNativeShell.TrayItem[] icons, Action<TaskbarNativeShell.TrayItem> invoke,
            Action<TaskbarNativeShell.TrayItem, Point> context, IntPtr previousExternalForeground = default(IntPtr))
        {
            placement = anchor;
            StopNativeMenuWatch();
            handoffForeground = previousExternalForeground;
            handoffBounceRecovered = false;
            int maxColumns = Math.Max(1, Math.Min(5, (int)((anchor.WorkWidth - 40) / CellSize)));
            int rows = Math.Max(1, (icons.Length + maxColumns - 1) / maxColumns);
            int columns = Math.Max(1, (icons.Length + rows - 1) / rows);
            double preferredHeight = rows * CellSize + 14;
            double scrollSpace = preferredHeight > Math.Min(anchor.AvailableHeight, 350) ? 16 : 0;
            placement.Fit(this, icons.Length == 0 ? 240 : columns * CellSize + 14 + scrollSpace, 350);
            entries.Children.Clear();
            ItemCount = icons.Length;
            status.Text = icons.Length == 0 ? "Windows erişilebilir bir gizli simge bildirmedi." : "";
            status.Visibility = icons.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Button first = null;
            StackPanel row = null;
            for (int index = 0; index < icons.Length; index++)
            {
                if (index % columns == 0)
                {
                    row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                    entries.Children.Add(row);
                }
                var icon = icons[index];
                var item = SettingsWindow.Button(icon.Label, () => invoke(icon), navigation: true);
                item.Content = icon.Icon == null
                    ? (object)new TextBlock { Text = System.Globalization.StringInfo.GetNextTextElement(icon.Label), FontSize = 15,
                        FontWeight = FontWeights.SemiBold, Foreground = ThemePalette.Muted }
                    : new Image { Source = icon.Icon, Width = 28, Height = 28, Stretch = Stretch.Uniform };
                item.Width = item.Height = CellSize;
                item.Padding = new Thickness(0);
                item.ToolTip = TaskbarIslandWindow.PlaceTooltip(new ToolTip { Content = icon.Label }, item, (FrameworkElement)Content);
                PopupTheme.DelayTooltip(item);
                AutomationProperties.SetName(item, icon.Label);
                item.PreviewMouseRightButtonDown += (_, __) => { rightClickPending = true; };
                item.PreviewMouseRightButtonUp += (_, e) =>
                {
                    rightClickPending = false;
                    e.Handled = true;
                    context(icon, item.PointToScreen(e.GetPosition(item)));
                };
                item.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key != Key.Apps && (e.Key != Key.F10 || Keyboard.Modifiers != ModifierKeys.Shift)) return;
                    e.Handled = true;
                    context(icon, item.PointToScreen(new Point(item.ActualWidth / 2, item.ActualHeight / 2)));
                };
                row.Children.Add(item);
                if (first == null) first = item;
            }
            showing = true;
            openedAtTick = ClockTools.GetTickCount64();
            try
            {
                new WindowInteropHelper(this).EnsureHandle();
                surface.Measure(new Size(Width, MaxHeight));
                placement.Position(this, surface.DesiredSize.Height);
                Show();
                UpdateLayout();
                placement.Position(this, ActualHeight);
                TaskbarPanelPlacement.RaiseTopmost(this);
                Activate();
                if (first != null) first.Focus();
                backdrop.Refresh(true);
            }
            finally { showing = false; }
            if (!IsActive)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
                {
                    if (!closed && IsVisible && !nativeContextOpening && !keepOpenForNativeMenu && !IsActive) Activate();
                }));
        }

        internal void BeginNativeContext()
        {
            rightClickPending = false;
            nativeContextOpening = true;
            StopNativeMenuWatch();
            CloseItemTooltips();
            // Install menu hooks BEFORE sending the native right-click so MENUPOPUPSTART and
            // target-app foreground handoffs are captured even if they arrive immediately.
            keepOpenForNativeMenu = true;
            nativeMenuPopupActive = false;
            nativeMenuSeen = false;
            nativeMenuForeground = IntPtr.Zero;
            nativeMenuProcessId = 0;
            nativeMenuOpenedTick = ClockTools.GetTickCount64();
            const uint foregroundChanged = 0x0003, menuPopupStart = 0x0006, menuPopupEnd = 0x0007;
            nativeMenuHook = SetWinEventHook(foregroundChanged, foregroundChanged, IntPtr.Zero, onNativeMenuEvent, 0, 0, 0);
            nativeMenuPopupHook = SetWinEventHook(menuPopupStart, menuPopupEnd, IntPtr.Zero, onNativeMenuEvent, 0, 0, 0);
            SetClickThrough(true);
        }

        internal void EndNativeContext(bool opened)
        {
            nativeContextOpening = false;
            rightClickPending = false;
            if (!IsVisible) { StopNativeMenuWatch(); return; }
            SetClickThrough(false);
            if (opened)
            {
                nativeMenuOpenedTick = ClockTools.GetTickCount64();
                IntPtr own = new WindowInteropHelper(this).Handle;
                IntPtr current = TaskbarNativeShell.ForegroundWindow;
                if (current != IntPtr.Zero && current != own && current != handoffForeground
                    && !TaskbarNativeShell.IsNativeShellHost(current) && !TaskbarWindows.IsOwnProcess(current))
                {
                    uint currentPid = ProcessIdOf(current);
                    if (currentPid != 0 && currentPid != OwnProcessId)
                    {
                        nativeMenuForeground = current;
                        nativeMenuProcessId = currentPid;
                        nativeMenuSeen = true;
                    }
                }
                return;
            }
            StopNativeMenuWatch();
            if (!IsActive) Activate();
        }

        private void CloseItemTooltips()
        {
            foreach (var child in entries.Children)
            {
                var rowPanel = child as StackPanel;
                if (rowPanel == null) continue;
                foreach (var entry in rowPanel.Children)
                {
                    var button = entry as Button;
                    var tip = button == null ? null : button.ToolTip as ToolTip;
                    if (tip != null && tip.IsOpen) tip.IsOpen = false;
                }
            }
        }

        private void OnNativeMenuEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (!keepOpenForNativeMenu || (hook != nativeMenuHook && hook != nativeMenuPopupHook)) return;
            if (kind == 0x0006)
            {
                nativeMenuPopupActive = true;
                nativeMenuSeen = true;
                if (window != IntPtr.Zero)
                {
                    uint popupPid = ProcessIdOf(window);
                    if (popupPid != 0 && popupPid != OwnProcessId && window != handoffForeground)
                    {
                        nativeMenuProcessId = popupPid;
                        nativeMenuForeground = window;
                    }
                }
                return;
            }
            if (kind == 0x0007)
            {
                nativeMenuPopupActive = false;
                return;
            }
            if (kind != 0x0003 || window == IntPtr.Zero || window != TaskbarNativeShell.ForegroundWindow) return;
            if (nativeContextOpening) return;
            IntPtr own = new WindowInteropHelper(this).Handle;
            long elapsed = ClockTools.GetTickCount64() - nativeMenuOpenedTick;
            if (window == own || TaskbarWindows.IsOwnProcess(window))
            {
                if (window == own && elapsed > 250 && !rightClickPending) StopNativeMenuWatch();
                return;
            }
            if (TaskbarNativeShell.IsNativeShellHost(window)) return;
            uint pid = ProcessIdOf(window);
            if (nativeMenuPopupActive)
            {
                if (window != handoffForeground && pid != 0 && pid != OwnProcessId)
                {
                    nativeMenuForeground = window;
                    nativeMenuProcessId = pid;
                    nativeMenuSeen = true;
                }
                return;
            }
            if (window == nativeMenuForeground || (nativeMenuProcessId != 0 && pid == nativeMenuProcessId))
            {
                nativeMenuForeground = window;
                nativeMenuSeen = true;
                return;
            }
            // Ignore transient Explorer-hide foreground bounce back to the previously active window
            // while the target tray app is still creating its context menu.
            if (window == handoffForeground && elapsed < 500) return;
            if (elapsed < 1200 && !nativeMenuSeen && window != handoffForeground)
            {
                nativeMenuForeground = window;
                nativeMenuProcessId = pid;
                nativeMenuSeen = true;
                return;
            }
            Dismiss();
        }

        private static uint ProcessIdOf(IntPtr window)
        {
            if (window == IntPtr.Zero) return 0;
            uint pid;
            return GetWindowThreadProcessId(window, out pid) != 0 ? pid : 0;
        }

        private void StopNativeMenuWatch()
        {
            keepOpenForNativeMenu = false;
            nativeMenuPopupActive = false;
            nativeMenuSeen = false;
            nativeMenuForeground = IntPtr.Zero;
            nativeMenuProcessId = 0;
            if (nativeMenuHook != IntPtr.Zero)
            {
                UnhookWinEvent(nativeMenuHook);
                nativeMenuHook = IntPtr.Zero;
            }
            if (nativeMenuPopupHook != IntPtr.Zero)
            {
                UnhookWinEvent(nativeMenuPopupHook);
                nativeMenuPopupHook = IntPtr.Zero;
            }
        }

        private void SetClickThrough(bool enable)
        {
            IntPtr window = new WindowInteropHelper(this).Handle;
            if (window == IntPtr.Zero) return;
            int style = GetWindowLong(window, -20);
            SetWindowLong(window, -20, enable ? style | TransparentInput : style & ~TransparentInput);
            SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, 0x0037);
        }

        internal void RepositionAt(TaskbarPanelPlacement anchor)
        {
            if (closed || !IsVisible || anchor == null) return;
            placement = anchor;
            placement.Position(this, ActualHeight);
            backdrop.Refresh(true);
        }

        internal void Dismiss()
        {
            if (!IsVisible) return;
            showing = false;
            nativeContextOpening = false;
            rightClickPending = false;
            StopNativeMenuWatch();
            SetClickThrough(false);
            closedAtTick = ClockTools.GetTickCount64();
            Hide();
            backdrop.Refresh();
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr window, int index, int style);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        private delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    }
}
