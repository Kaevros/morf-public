using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class TaskbarPreviewWindow : Window
    {
        private const double DefaultCardWidth = 238;
        private const double MinCardWidth = 168;
        private const double MaxRowHeight = 205;
        private const int ExNoActivate = 0x08000000;
        private const int ExToolWindow = 0x00000080;
        private readonly UniformGrid cards = new UniformGrid();
        private readonly List<PreviewCard> content = new List<PreviewCard>();
        private readonly ControlTemplate previewButtonTemplate;
        private IntPtr handle;
        private int regionWidth, regionHeight, regionDiameter, lastCapacity = 12;
        private bool pinnedMode, showing;
        private long closedAtTick;
        private string lastSlotKey;
        private TaskbarPanelPlacement placement;
        internal int LiveCount { get { return content.FindAll(card => card.Thumbnail != IntPtr.Zero).Count; } }
        internal bool Pinned { get { return pinnedMode && IsVisible; } }
        internal event Action Dismissed;

        internal bool RecentlyClosedFor(string slotKey)
        {
            return !string.IsNullOrEmpty(slotKey) && string.Equals(lastSlotKey, slotKey, StringComparison.OrdinalIgnoreCase)
                && closedAtTick > 0 && ClockTools.GetTickCount64() - closedAtTick < 240;
        }

        internal TaskbarPreviewWindow()
        {
            Title = "Morf Pencere Önizlemesi";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            PopupTheme.ApplyTooltips(Resources);
            previewButtonTemplate = PreviewButtonTemplate();
            Background = ThemePalette.Surface;
            Content = new Border { BorderThickness = new Thickness(1), BorderBrush = ThemePalette.Stroke,
                CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), Padding = new Thickness(5), Child = cards };
            SourceInitialized += (_, __) =>
            {
                handle = new WindowInteropHelper(this).Handle;
                ApplyActivationStyle(pinnedMode);
            };
            Deactivated += (_, __) =>
            {
                if (pinnedMode && !showing && IsVisible) Dismiss();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (!pinnedMode) return;
                if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; }
            };
            SizeChanged += (_, __) => { if (IsVisible) UpdateSurface(); };
            DpiChanged += (_, __) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (IsVisible) UpdateSurface(); }));
            Closed += (_, __) => ReleaseThumbnails();
        }

        internal void PromoteToPinned(string slotKey)
        {
            if (!IsVisible) return;
            pinnedMode = true;
            lastSlotKey = slotKey;
            ApplyActivationStyle(true);
            TaskbarPanelPlacement.RaiseTopmost(this);
            Activate();
            if (content.Count > 0 && content[0].Button != null) content[0].Button.Focus();
        }

        internal void RepositionAt(TaskbarPanelPlacement anchor)
        {
            if (!IsVisible || anchor == null) return;
            placement = anchor;
            placement.Position(this, Height);
            TaskbarPanelPlacement.RaiseTopmost(this);
            UpdateSurface();
        }

        internal void ShowAt(TaskbarPanelPlacement anchor, IEnumerable<TaskbarEntry> entries, ImageSource icon,
            Action<TaskbarEntry> activate, Action<TaskbarEntry> close, bool pinned = false, IntPtr activeWindow = default(IntPtr), string slotKey = null)
        {
            DismissSilent();
            placement = anchor;
            pinnedMode = pinned;
            lastSlotKey = slotKey;
            if (placement.AvailableHeight < 68 || placement.WorkWidth < 110) return;

            var currentEntries = new List<TaskbarEntry>();
            foreach (var entry in entries)
                if (TaskbarWindows.IsCurrent(entry)) currentEntries.Add(entry);
            if (currentEntries.Count == 0) return;

            double maxWindowWidth = Math.Max(110, placement.WorkWidth - 24);
            int maxColumnsFit = Math.Max(1, (int)((maxWindowWidth - 10) / MinCardWidth));
            int preferredCols = Math.Max(1, (int)((maxWindowWidth - 10) / DefaultCardWidth));
            int columns = currentEntries.Count <= preferredCols
                ? currentEntries.Count
                : Math.Min(maxColumnsFit, Math.Min(6, currentEntries.Count));
            int maxRows = Math.Max(1, Math.Min(3, (int)((placement.AvailableHeight - 10) / 118)));
            int capacity = Math.Max(1, columns * maxRows);
            lastCapacity = capacity;
            double cardWidth = Math.Max(MinCardWidth, Math.Min(DefaultCardWidth, (maxWindowWidth - 10) / columns));

            for (int i = 0; i < currentEntries.Count && content.Count < capacity; i++)
            {
                var entry = currentEntries[i];
                bool minimized = entry.Minimized || IsIconic(entry.Handle);
                bool isActive = activeWindow != IntPtr.Zero && entry.Handle == activeWindow;
                var title = new TextBlock { Text = entry.Title, Foreground = ThemePalette.Text, FontSize = 11,
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };

                var placeholderStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (icon != null)
                {
                    var placeholderImage = new Image { Source = icon, Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Center };
                    RenderOptions.SetBitmapScalingMode(placeholderImage, BitmapScalingMode.HighQuality);
                    placeholderStack.Children.Add(placeholderImage);
                }
                else
                {
                    var glyph = TaskbarIslandWindow.StrokeGlyph("M 2,3 H 14 V 13 H 2 Z M 2,6 H 14", 18);
                    glyph.Stroke = ThemePalette.Muted;
                    glyph.HorizontalAlignment = HorizontalAlignment.Center;
                    placeholderStack.Children.Add(glyph);
                }
                if (minimized)
                {
                    placeholderStack.Children.Add(new TextBlock
                    {
                        Text = "Küçültülmüş", Foreground = ThemePalette.Muted, FontSize = 10,
                        HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0)
                    });
                }

                var image = new Border
                {
                    Background = ThemePalette.Card,
                    BorderBrush = isActive ? ThemePalette.Accent : Brushes.Transparent,
                    BorderThickness = new Thickness(isActive ? 1.5 : 0),
                    CornerRadius = new CornerRadius(6),
                    ClipToBounds = true,
                    Child = placeholderStack
                };
                var layout = new DockPanel { LastChildFill = true };
                var heading = new DockPanel { Margin = new Thickness(7, 0, 4, 1), Height = 24 };
                var closeButton = SettingsWindow.Button("Pencereyi kapat", () => close(entry), navigation: true);
                closeButton.Content = "×";
                closeButton.Width = 24;
                closeButton.Padding = new Thickness(0);
                closeButton.FontSize = 16;
                AutomationProperties.SetName(closeButton, "Pencereyi kapat: " + entry.Title);
                DockPanel.SetDock(closeButton, Dock.Right);
                heading.Children.Add(closeButton);
                if (icon != null)
                {
                    var appIcon = new Image { Source = icon, Width = 13, Height = 13, Margin = new Thickness(0, 0, 6, 0) };
                    RenderOptions.SetBitmapScalingMode(appIcon, BitmapScalingMode.HighQuality);
                    DockPanel.SetDock(appIcon, Dock.Left);
                    heading.Children.Add(appIcon);
                }
                heading.Children.Add(title);
                DockPanel.SetDock(heading, Dock.Top);
                layout.Children.Add(heading);
                var button = SettingsWindow.Button(entry.Title, () => activate(entry), navigation: true);
                button.Content = image;
                button.Padding = new Thickness(5);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalContentAlignment = VerticalAlignment.Stretch;
                // Use the card's entire arranged area for the desktop thumbnail.
                button.Template = previewButtonTemplate;
                AutomationProperties.SetName(button, entry.Title);
                layout.Children.Add(button);
                cards.Children.Add(layout);
                content.Add(new PreviewCard { Entry = entry, Title = title, Area = image, Placeholder = placeholderStack, Button = button, Minimized = minimized });
            }
            if (content.Count == 0) return;

            int actualCols = Math.Min(columns, content.Count);
            int rows = (content.Count + actualCols - 1) / actualCols;
            cards.Columns = actualCols;
            cards.Rows = rows;
            double maxTotalHeight = Math.Min(placement.AvailableHeight, rows * MaxRowHeight + 14);
            placement.Fit(this, actualCols * cardWidth + 10, maxTotalHeight);
            handle = new WindowInteropHelper(this).EnsureHandle();
            ApplyActivationStyle(pinnedMode);
            double contentWidth = Math.Max(48, Width / actualCols - 24);
            double singleRowHeight = 0;
            foreach (var card in content)
            {
                if (card.Minimized) continue;
                NativeSize size;
                if (ReadThumbnailSize(card, out size))
                    singleRowHeight = Math.Max(singleRowHeight, contentWidth * size.Height / size.Width);
            }
            double perRow = singleRowHeight > 0 ? Math.Max(96, Math.Min(MaxRowHeight, 46 + singleRowHeight)) : 142;
            Height = Math.Min(MaxHeight, perRow * rows + 10);
            regionWidth = regionHeight = regionDiameter = 0;
            placement.Position(this, Height);
            showing = true;
            try
            {
                ShowActivated = pinnedMode;
                Show();
                UpdateLayout();
                placement.Position(this, Height);
                TaskbarPanelPlacement.RaiseTopmost(this);
                UpdateSurface();
                if (pinnedMode)
                {
                    Activate();
                    if (content.Count > 0 && content[0].Button != null) content[0].Button.Focus();
                }
            }
            finally { showing = false; }
        }

        internal bool UpdateEntries(IReadOnlyList<TaskbarEntry> entries)
        {
            int eligible = 0;
            foreach (var entry in entries)
            {
                if (!TaskbarWindows.IsCurrent(entry)) continue;
                eligible++;
                if (eligible >= lastCapacity) break;
            }
            if (eligible != content.Count) return false;
            foreach (var card in content)
            {
                TaskbarEntry current = null;
                foreach (var entry in entries)
                    if (entry.Handle == card.Entry.Handle && entry.ProcessId == card.Entry.ProcessId) { current = entry; break; }
                if (current == null || !TaskbarWindows.IsCurrent(current)) return false;
                bool nowMinimized = current.Minimized || IsIconic(current.Handle);
                if (nowMinimized != card.Minimized) return false;
                card.Title.Text = current.Title;
            }
            return content.Count > 0;
        }

        internal void Dismiss()
        {
            bool wasVisible = IsVisible;
            if (pinnedMode && wasVisible) closedAtTick = ClockTools.GetTickCount64();
            DismissSilent();
            if (wasVisible && Dismissed != null) Dismissed();
        }

        private void DismissSilent()
        {
            pinnedMode = false;
            ReleaseThumbnails();
            if (IsVisible) Hide();
            cards.Children.Clear();
            content.Clear();
        }

        private void ApplyActivationStyle(bool interactive)
        {
            if (handle == IntPtr.Zero) return;
            int style = GetWindowLong(handle, -20);
            int target = interactive
                ? (style | ExToolWindow) & ~ExNoActivate
                : style | ExNoActivate | ExToolWindow;
            if (target != style) SetWindowLong(handle, -20, target);
        }

        private void DrawThumbnails()
        {
            var origin = new NativePoint();
            if (handle == IntPtr.Zero || !ClientToScreen(handle, ref origin)) return;
            foreach (var card in content)
            {
                if (card.Minimized)
                {
                    ReleaseThumbnail(card);
                    continue;
                }
                if (card.Area.ActualWidth <= 1 || card.Area.ActualHeight <= 1) continue;
                NativeSize size;
                if (!ReadThumbnailSize(card, out size)) continue;
                Point first = card.Area.PointToScreen(new Point());
                Point last = card.Area.PointToScreen(new Point(card.Area.ActualWidth, card.Area.ActualHeight));
                var fit = FitThumbnail(new Rect(first.X - origin.X, first.Y - origin.Y, Math.Max(0, last.X - first.X),
                    Math.Max(0, last.Y - first.Y)), size.Width, size.Height);
                var properties = new ThumbnailProperties
                {
                    Flags = 1 | 4 | 8, Opacity = 255, Visible = true,
                    Destination = new NativeRect { Left = (int)Math.Round(fit.Left), Top = (int)Math.Round(fit.Top),
                        Right = (int)Math.Round(fit.Right), Bottom = (int)Math.Round(fit.Bottom) }
                };
                if (DwmUpdateThumbnailProperties(card.Thumbnail, ref properties) < 0) ReleaseThumbnail(card);
                else card.Placeholder.Visibility = Visibility.Hidden;
            }
        }

        private bool ReadThumbnailSize(PreviewCard card, out NativeSize size)
        {
            size = new NativeSize();
            if (card.Minimized) return false;
            if (card.Thumbnail == IntPtr.Zero && DwmRegisterThumbnail(handle, card.Entry.Handle, out card.Thumbnail) < 0) return false;
            if (DwmQueryThumbnailSourceSize(card.Thumbnail, out size) >= 0 && size.Width > 0 && size.Height > 0) return true;
            ReleaseThumbnail(card);
            return false;
        }

        private void UpdateSurface()
        {
            NativeRect size;
            if (handle != IntPtr.Zero && GetClientRect(handle, out size) && size.Right > 0 && size.Bottom > 0)
            {
                int diameter = Math.Max(2, (int)Math.Round(TaskbarPanelPlacement.PanelRadius * 2 * VisualTreeHelper.GetDpi(this).DpiScaleX));
                if (size.Right != regionWidth || size.Bottom != regionHeight || diameter != regionDiameter)
                {
                    IntPtr region = CreateRoundRectRgn(0, 0, size.Right + 1, size.Bottom + 1, diameter, diameter);
                    if (region != IntPtr.Zero)
                    {
                        if (SetWindowRgn(handle, region, true) == 0) DeleteObject(region);
                        else
                        {
                            regionWidth = size.Right;
                            regionHeight = size.Bottom;
                            regionDiameter = diameter;
                        }
                    }
                }
            }
            DrawThumbnails();
        }

        internal static Rect FitThumbnail(Rect area, int width, int height)
        {
            double scale = Math.Min(area.Width / width, area.Height / height);
            double fittedWidth = width * scale, fittedHeight = height * scale;
            return new Rect(area.Left + (area.Width - fittedWidth) / 2, area.Top + (area.Height - fittedHeight) / 2,
                fittedWidth, fittedHeight);
        }

        private void ReleaseThumbnails()
        {
            foreach (var card in content) ReleaseThumbnail(card);
        }

        private static void ReleaseThumbnail(PreviewCard card)
        {
            if (card.Thumbnail != IntPtr.Zero)
            {
                DwmUnregisterThumbnail(card.Thumbnail);
                card.Thumbnail = IntPtr.Zero;
            }
            card.Placeholder.Visibility = Visibility.Visible;
        }

        private static ControlTemplate PreviewButtonTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "Card");
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            border.AppendChild(presenter);
            template.VisualTree = border;
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemePalette.Hover, "Card"));
            template.Triggers.Add(hover);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, ThemePalette.Pressed, "Card"));
            template.Triggers.Add(pressed);
            return template;
        }

        private sealed class PreviewCard
        {
            internal TaskbarEntry Entry;
            internal TextBlock Title;
            internal Border Area;
            internal UIElement Placeholder;
            internal Button Button;
            internal bool Minimized;
            internal IntPtr Thumbnail;
        }

        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { internal int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct NativeSize { internal int Width, Height; }
        [StructLayout(LayoutKind.Sequential)] private struct ThumbnailProperties
        {
            internal uint Flags;
            internal NativeRect Destination, Source;
            internal byte Opacity;
            [MarshalAs(UnmanagedType.Bool)] internal bool Visible;
            [MarshalAs(UnmanagedType.Bool)] internal bool ClientAreaOnly;
        }
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr window, int index, int style);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
        [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
        [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out NativeSize size);
        [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);
        [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    }
}
