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
        private readonly StackPanel entries = new StackPanel();
        private readonly TextBlock status;
        private TaskbarPanelPlacement placement;
        private DateTime closedAt, openedAt;
        private bool showing;
        private bool nativeContextOpening;
        private bool keepOpenForNativeMenu;
        private const int TransparentInput = 0x20;

        internal bool RecentlyClosed { get { return (DateTime.UtcNow - closedAt).TotalMilliseconds < 200; } }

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
            Content = new Border { Background = ThemePalette.PopupSurface, BorderBrush = ThemePalette.PopupBorder,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13), Child = root };
            Deactivated += (_, __) =>
            {
                if (showing || nativeContextOpening || keepOpenForNativeMenu) return;
                if ((DateTime.UtcNow - openedAt).TotalMilliseconds < 280)
                {
                    IntPtr foreground = TaskbarNativeShell.ForegroundWindow;
                    if (foreground == IntPtr.Zero || TaskbarNativeShell.IsNativeShellHost(foreground) || TaskbarWindows.IsOwnProcess(foreground))
                    {
                        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
                        {
                            if (IsVisible && !nativeContextOpening && !keepOpenForNativeMenu) Activate();
                        }));
                        return;
                    }
                }
                Dismiss();
            };
            Activated += (_, __) => { if (!nativeContextOpening) keepOpenForNativeMenu = false; };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
            SizeChanged += (_, __) => { if (IsVisible && placement != null) placement.Position(this, ActualHeight); };
        }

        internal int ItemCount { get; private set; }

        internal void ShowAt(TaskbarPanelPlacement anchor, TaskbarNativeShell.TrayItem[] icons, Action<TaskbarNativeShell.TrayItem> invoke,
            Action<TaskbarNativeShell.TrayItem, Point> context)
        {
            placement = anchor;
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
                item.PreviewMouseRightButtonUp += (_, e) =>
                {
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
            openedAt = DateTime.UtcNow;
            try
            {
                ((FrameworkElement)Content).Measure(new Size(Width, MaxHeight));
                placement.Position(this, ((FrameworkElement)Content).DesiredSize.Height);
                Show();
                UpdateLayout();
                placement.Position(this, ActualHeight);
                Activate();
                if (first != null) first.Focus();
            }
            finally { showing = false; }
            if (!IsActive)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
                {
                    if (IsVisible && !nativeContextOpening && !keepOpenForNativeMenu && !IsActive) Activate();
                }));
        }

        internal void BeginNativeContext()
        {
            nativeContextOpening = true;
            keepOpenForNativeMenu = false;
            SetClickThrough(true);
        }

        internal void EndNativeContext(bool opened)
        {
            nativeContextOpening = false;
            if (!IsVisible) return;
            SetClickThrough(false);
            keepOpenForNativeMenu = opened && !IsActive;
        }

        private void SetClickThrough(bool enable)
        {
            IntPtr window = new WindowInteropHelper(this).Handle;
            if (window == IntPtr.Zero) return;
            int style = GetWindowLong(window, -20);
            SetWindowLong(window, -20, enable ? style | TransparentInput : style & ~TransparentInput);
        }

        internal void Dismiss()
        {
            if (!IsVisible) return;
            showing = false;
            nativeContextOpening = false;
            keepOpenForNativeMenu = false;
            SetClickThrough(false);
            closedAt = DateTime.UtcNow;
            Hide();
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr window, int index, int style);
    }
}
