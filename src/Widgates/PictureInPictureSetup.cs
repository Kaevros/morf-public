using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Widgates
{
    internal sealed class PictureInPictureSetup
    {
        private string name, executable, page;
        public override string ToString() { return name; }

        private static void Find(List<PictureInPictureSetup> choices, string name, string relative, string page)
        {
            var paths = new List<string>();
            string key = @"\Software\Microsoft\Windows\CurrentVersion\App Paths\" + Path.GetFileName(relative);
            foreach (string hive in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
            {
                try { paths.Add((Registry.GetValue(hive + key, "", "") as string ?? "").Trim('"')); }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
            }
            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
                paths.Add(Path.Combine(Environment.GetFolderPath(folder), relative));
            foreach (string path in paths)
                if (Path.IsPathRooted(path) && File.Exists(path) && string.Equals(Path.GetFileName(path), Path.GetFileName(relative), StringComparison.OrdinalIgnoreCase))
                { choices.Add(new PictureInPictureSetup { name = name, executable = path, page = page }); break; }
        }

        internal static PictureInPictureSetup Choose(Window owner)
        {
            var choices = new List<PictureInPictureSetup>();
            Find(choices, "Brave", @"BraveSoftware\Brave-Browser\Application\brave.exe", "brave://extensions/");
            Find(choices, "Google Chrome", @"Google\Chrome\Application\chrome.exe", "chrome://extensions/");
            Find(choices, "Microsoft Edge", @"Microsoft\Edge\Application\msedge.exe", "edge://extensions/");
            Find(choices, "Vivaldi", @"Vivaldi\Application\vivaldi.exe", "vivaldi://extensions/");
            Find(choices, "Opera", @"Programs\Opera\opera.exe", "opera://extensions/");
            choices.Add(new PictureInPictureSetup { name = "Diğer Chromium tarayıcısı" });
            var palette = ThemePalette.Settings;
            var dialog = new Window { Title = "Morf · PiP eklentisi", SizeToContent = SizeToContent.Height, Width = 386,
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Icon = BrandAssets.WindowIcon, UseLayoutRounding = true,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
                WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner };
            System.Windows.Media.TextOptions.SetTextFormattingMode(dialog, System.Windows.Media.TextFormattingMode.Display);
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
            var layers = new Grid(); root.Child = layers;
            var panel = new StackPanel { Margin = new Thickness(20) };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Background = System.Windows.Media.Brushes.Transparent };
            var heading = new TextBlock { Text = "PiP eklentisi kurulumu", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = palette.Text, VerticalAlignment = VerticalAlignment.Center };
            header.Children.Add(heading);
            header.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) { try { dialog.DragMove(); } catch (InvalidOperationException) { } } };
            panel.Children.Add(header);
            var picker = new ComboBox { ItemsSource = choices, SelectedIndex = 0, MinHeight = 34, Foreground = palette.Text };
            IslandWindow.StyleSessionPicker(picker, false, palette);
            AutomationProperties.SetName(picker, "Tarayıcı");
            panel.Children.Add(picker);
            panel.Children.Add(new TextBlock { Text = "Uzantılar sayfasında Geliştirici modu’nu açın. “Paketlenmemiş öğe yükle” ile açılan extension klasörünü seçin.",
                TextWrapping = TextWrapping.Wrap, Foreground = palette.Text, Margin = new Thickness(0, 12, 0, 14) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = SettingsWindow.Button("Şimdi değil", () => dialog.DialogResult = false, palette: palette); cancel.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(cancel);
            buttons.Children.Add(SettingsWindow.Button("Kurulumu aç", () => dialog.DialogResult = true, palette: palette));
            panel.Children.Add(buttons);
            layers.Children.Add(panel);
            dialog.Content = root;
            dialog.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && !picker.IsDropDownOpen) { dialog.DialogResult = false; e.Handled = true; } };
            using (GlassBackdrop.Attach(dialog, root, () => palette.IsLiquidGlass, () => palette.LiquidBlurIntensity))
                return dialog.ShowDialog() == true ? (PictureInPictureSetup)picker.SelectedItem : null;
        }

        internal bool Open()
        {
            if (executable == null) return false;
            try { using (Process.Start(new ProcessStartInfo(executable, page) { UseShellExecute = false })) { } return true; }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }
}
