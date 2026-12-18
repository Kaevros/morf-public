using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Widgates
{
    internal static class PictureInPictureSetup
    {
        // Standalone Morf PiP browser extension project URL (update to Chrome Web Store listing once published).
        internal const string ExtensionUrl = "https://github.com/Kaevros/morf-pip";

        internal static bool ShowDialog(Window owner, bool hostRegistered)
        {
            var palette = ThemePalette.Settings;
            var dialog = new Window
            {
                Title = "Morf PiP · Tarayıcı uzantısı",
                SizeToContent = SizeToContent.Height,
                Width = 412,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Icon = BrandAssets.WindowIcon,
                UseLayoutRounding = true,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
            };
            TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
            PopupTheme.ApplyControls(dialog.Resources, palette);
            PopupTheme.ApplyTooltips(dialog.Resources, palette);
            if (owner != null) dialog.Owner = owner;

            bool liquid = palette.IsLiquidGlass;
            var mat = new MaterialSurface();
            mat.Update(MaterialSurface.FixedSettingsAppearance, SystemParameters.HighContrast, 0, palette.BaseSurfaceColor, palette.Stroke.Color);
            var root = new Border
            {
                Background = liquid ? mat.Background : palette.Surface,
                BorderBrush = liquid ? mat.Edge : palette.Stroke,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(liquid ? 20 : 16),
                ClipToBounds = true
            };
            var panel = new StackPanel { Margin = new Thickness(20) };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent };
            header.Children.Add(new TextBlock
            {
                Text = "Morf PiP tarayıcı uzantısı",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = palette.Text,
                VerticalAlignment = VerticalAlignment.Center
            });
            header.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) { try { dialog.DragMove(); } catch (InvalidOperationException) { } } };
            panel.Children.Add(header);

            panel.Children.Add(new TextBlock
            {
                Text = "Morf PiP artık bağımsız bir tarayıcı uzantısı olarak çalışır. Uzantıyı kurduktan sonra tarayıcı menüsündeki “Morf ile bağla” seçeneğine tıklayarak tema eşitleme, kapsül kapağından açma ve çerçevesiz yerel pencere özelliklerini etkinleştirebilirsiniz.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = palette.Text,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 10)
            });

            panel.Children.Add(new TextBlock
            {
                Text = hostRegistered
                    ? "Yerel Morf bağlantısı (com.morf.pip) Chrome, Edge, Brave, Vivaldi ve Opera için hazır."
                    : "Yerel bağlantı henüz kaydedilemedi; PiP seçeneğini kapatıp yeniden açabilirsiniz.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = palette.Muted,
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 16)
            });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var close = SettingsWindow.Button("Kapat", () => dialog.DialogResult = false, palette: palette);
            close.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(close);
            buttons.Children.Add(SettingsWindow.Button("Uzantı sayfasını aç", () => dialog.DialogResult = true, palette: palette));
            panel.Children.Add(buttons);

            root.Child = panel;
            dialog.Content = root;
            dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; } };
            using (GlassBackdrop.Attach(dialog, root, () => palette.HasBackdrop, () => palette.BackdropBlurIntensity))
                return dialog.ShowDialog() == true;
        }

        internal static bool OpenExtensionPage()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(ExtensionUrl) { UseShellExecute = true })) { }
                return true;
            }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }
}
