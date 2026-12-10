using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class TaskbarPreviewWindow : Window
    {
        private const double CardWidth = 238;
        private const double PreviewHeight = 220;
        private readonly UniformGrid cards = new UniformGrid();
        private readonly List<PreviewCard> content = new List<PreviewCard>();
        private IntPtr handle;
        private int regionWidth, regionHeight, regionDiameter, lastCapacity = 4;
        internal int LiveCount { get { return content.FindAll(card => card.Thumbnail != IntPtr.Zero).Count; } }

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
            Background = ThemePalette.Surface;
            Content = new Border { BorderThickness = new Thickness(1), BorderBrush = ThemePalette.Stroke,
                CornerRadius = new CornerRadius(TaskbarPanelPlacement.PanelRadius), Padding = new Thickness(5), Child = cards };
            SourceInitialized += (_, __) =>
            {
                handle = new WindowInteropHelper(this).Handle;
                int style = GetWindowLong(handle, -20);
                SetWindowLong(handle, -20, style | 0x08000080); // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW.
            };
            SizeChanged += (_, __) => { if (IsVisible) UpdateSurface(); };
            DpiChanged += (_, __) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (IsVisible) UpdateSurface(); }));
            Closed += (_, __) => ReleaseThumbnails();
        }

        internal void ShowAt(TaskbarPanelPlacement placement, IEnumerable<TaskbarEntry> entries, ImageSource icon,
            Action<TaskbarEntry> activate, Action<TaskbarEntry> close)
        {
            Dismiss();
            if (placement.AvailableHeight < 68 || placement.WorkWidth < 110) return;
            int capacity = Math.Max(1, Math.Min(4, (int)((placement.WorkWidth - 26) / CardWidth)));
            lastCapacity = capacity;
            foreach (var entry in entries)
            {
                if (content.Count >= capacity) break;
                if (!TaskbarWindows.IsCurrent(entry)) continue;
                var title = new TextBlock { Text = entry.Title, Foreground = ThemePalette.Text, FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                UIElement placeholder;
                if (icon != null)
                {
                    var placeholderImage = new Image { Source = icon, Width = 28, Height = 28 };
                    RenderOptions.SetBitmapScalingMode(placeholderImage, BitmapScalingMode.HighQuality);
                    placeholder = placeholderImage;
                }
                else
                {
                    var glyph = TaskbarIslandWindow.StrokeGlyph("M 2,3 H 14 V 13 H 2 Z M 2,6 H 14", 16);
                    glyph.Stroke = ThemePalette.Muted;
                    glyph.HorizontalAlignment = HorizontalAlignment.Center;
                    glyph.VerticalAlignment = VerticalAlignment.Center;
                    placeholder = glyph;
                }
                var image = new Border { Background = ThemePalette.Card, CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = placeholder };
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
                button.Template = PreviewButtonTemplate();
                AutomationProperties.SetName(button, entry.Title);
                layout.Children.Add(button);
                cards.Children.Add(layout);
                content.Add(new PreviewCard { Entry = entry, Title = title, Area = image, Placeholder = placeholder });
            }
            if (content.Count == 0) return;
            cards.Columns = content.Count;
            placement.Fit(this, content.Count * CardWidth + 10, PreviewHeight);
            new WindowInteropHelper(this).EnsureHandle();
            double contentWidth = Width / content.Count - 24;
            double height = 0;
            foreach (var card in content)
            {
                NativeSize size;
                if (ReadThumbnailSize(card, out size))
                    height = Math.Max(height, contentWidth * size.Height / size.Width);
            }
            Height = Math.Min(MaxHeight, height > 0 ? Math.Max(72, 49 + height) : 145);
            placement.Position(this, Height);
            Show();
            UpdateLayout();
            placement.Position(this, Height);
            UpdateSurface();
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
                card.Title.Text = current.Title;
            }
            return content.Count > 0;
        }

        internal void Dismiss()
        {
            ReleaseThumbnails();
            if (IsVisible) Hide();
            cards.Children.Clear();
            content.Clear();
        }

        private void DrawThumbnails()
        {
            var origin = new NativePoint();
            if (handle == IntPtr.Zero || !ClientToScreen(handle, ref origin)) return;
            foreach (var card in content)
            {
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
