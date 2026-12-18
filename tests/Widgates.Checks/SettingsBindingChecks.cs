using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Widgates
{
    internal static class SettingsBindingChecks
    {
        internal static void Run()
        {
            var model = new WidgetSettings(); int commits = 0;
            var dialog = new SettingsWindow(model, save => { if (save) commits++; }, _ => true, _ => false, () => { });
            try
            {
                dialog.SelectPage(1);
                ExpandAdvanced(dialog);
                var choices = Toggles(dialog);
                foreach (var choice in choices) Click(choice);
                Check(!model.EdgeOnly && !model.HideWhenIdle && !model.AutoHide && !model.OpenOnHover && model.ShowPinButton && !model.ScrollTitles && !model.PeekTrackChanges && !model.RespectQuietState && commits == 6,
                    "Behavior page switches update their own preferences once per click");
                dialog.SelectPage(2);
                ExpandAdvanced(dialog);
                var mediaRoot = (StackPanel)typeof(SettingsWindow).GetField("page", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(dialog);
                var expanded = Descendants(mediaRoot).OfType<Expander>().First(item => item.IsExpanded);
                foreach (var choice in Toggles(dialog).Where(choice => !Descendants(expanded).Contains(choice))) Click(choice);
                Check(!model.AutoPauseOthers && !model.ResumeInterrupted && !model.ShowTimeline && !model.ScrollVolume && model.PictureInPicture && commits == 11,
                    "Media and sound switches preserve the playback, timeline and volume bindings");
                Check(Descendants(mediaRoot).Contains(expanded) && expanded.IsExpanded, "PiP toggle preserves the current settings page and its expanded section");
                dialog.SelectPage(3);
                ExpandAdvanced(dialog);
                choices = Toggles(dialog);
                foreach (var choice in choices.Where(choice => AutomationProperties.GetName(choice) != "Windows ile başlat")) Click(choice);
                Check(!model.ShowTrayIcon && !model.HideInGames && model.HideInFullscreen && !model.FollowDesktops && commits == 15,
                    "System page switches preserve game, fullscreen and desktop preferences");
                var startup = choices.Single(choice => AutomationProperties.GetName(choice) == "Windows ile başlat");
                Click(startup);
                Check(startup.IsChecked == false && !model.StartWithWindows && commits == 15,
                    "Denied startup changes restore the switch without saving an incorrect preference");
                model.StartWithWindows = true; dialog.SelectPage(3);
                startup = Toggles(dialog).Single(choice => AutomationProperties.GetName(choice) == "Windows ile başlat");
                Click(startup);
                Check(startup.IsChecked == true && model.StartWithWindows && commits == 15,
                    "Denied startup removal preserves the previously enabled switch without saving");
            }
            finally { dialog.Close(); }

            var surfaceModel = new WidgetSettings { Opacity = 0.8, LiquidTransparency = 0.4 };
            var surfaceDialog = new SettingsWindow(surfaceModel, _ => { }, _ => true, _ => false, () => { });
            try
            {
                surfaceDialog.SelectPage(0);
                var root = (StackPanel)typeof(SettingsWindow).GetField("page", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(surfaceDialog);
                var controls = Descendants(root).ToArray();
                var liquidClear = controls.OfType<Button>().Single(item => AutomationProperties.GetName(item) == "Liquid Glass seviyesi · Saydam");
                var liquidTinted = controls.OfType<Button>().Single(item => AutomationProperties.GetName(item) == "Liquid Glass seviyesi · Hafif Renkli");
                var liquidSlider = controls.OfType<Slider>().Single(item => AutomationProperties.GetName(item) == "Liquid Glass yüzdesi");
                var opacity = controls.OfType<Slider>().Single(item => AutomationProperties.GetName(item) == "Yüzey opaklığı");
                var liquidCard = (Border)LogicalTreeHelper.GetParent(LogicalTreeHelper.GetParent(liquidSlider));
                var opacityCard = (Border)LogicalTreeHelper.GetParent(LogicalTreeHelper.GetParent(opacity));
                Check(liquidCard.Visibility == Visibility.Visible && opacityCard.Visibility == Visibility.Collapsed,
                    "Default Liquid Glass reveals its level slider and presets while hiding Gradyan opacity");
                liquidClear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(Math.Abs(surfaceModel.LiquidTransparency - MaterialSurface.TransparencyForLevel(0)) < 0.001 && surfaceModel.Opacity == 0.8,
                    "Saydam Liquid Glass preset updates its own saved value without changing Gradyan opacity");
                liquidTinted.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(Math.Abs(surfaceModel.LiquidTransparency - MaterialSurface.TransparencyForLevel(2)) < 0.001 && surfaceModel.Opacity == 0.8,
                    "Hafif Renkli Liquid Glass preset updates its own saved value without changing Gradyan opacity");
                liquidSlider.Value = 37;
                Check(Math.Abs(surfaceModel.LiquidTransparency - 0.37) < 0.001 && surfaceModel.Opacity == 0.8,
                    "Liquid Glass percentage slider adjusts transparency continuously to custom values");
                controls.OfType<RadioButton>().Single(item => AutomationProperties.GetName(item) == "Yüzey · Gradyan").IsChecked = true;
                Check(liquidCard.Visibility == Visibility.Collapsed && opacityCard.Visibility == Visibility.Visible
                    && Math.Abs(surfaceModel.LiquidTransparency - 0.37) < 0.001,
                    "Switching to Gradyan reveals opacity controls and preserves the custom Liquid Glass percentage");
                var colorInput = controls.OfType<TextBox>().Single(item => AutomationProperties.GetName(item) == "Yüzey rengi HEX kodu");
                colorInput.Text = "#5078ba";
                controls.OfType<Button>().Single(button => Equals(button.Content, "Uygula")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(surfaceModel.GlassTint == "#5078BA" && Math.Abs(surfaceModel.LiquidTransparency - 0.37) < 0.001,
                    "The uniform Gradyan color editor stores a normalized color and preserves the Liquid Glass level");

                surfaceDialog.SelectPage(7);
                var toggles = Toggles(surfaceDialog);
                Check(AutomationProperties.GetName(toggles[0]) == "Görev Adası"
                    && AutomationProperties.GetName(toggles[1]) == "Windows görev çubuğu gizliyken durum özeti"
                    && toggles[0].IsChecked == false && toggles[1].IsEnabled,
                    "Taskbar Island leads the page with the independent Windows summary toggle active beneath while off");
                Click(toggles[1]);
                Check(surfaceModel.WindowsTaskbarHiddenStatus && !surfaceModel.TaskbarIsland,
                    "Enabling the Windows summary preserves the disabled Taskbar Island preference");
                Click(toggles[0]);
                Check(surfaceModel.TaskbarIsland && surfaceModel.WindowsTaskbarHiddenStatus && !toggles[1].IsEnabled,
                    "Switching on Taskbar Island preserves the Windows summary preference and dims the fallback row");
                var modes = Descendants(root).OfType<RadioButton>().Where(item => AutomationProperties.GetName(item).StartsWith("Pencere yerleşimi")).ToArray();
                Check(modes.Length == 2 && modes[0].IsChecked == true, "Taskbar settings expose smart hide as the default and reserve space as an option");
                modes[1].IsChecked = true;
                Check(surfaceModel.TaskbarReserveSpace, "Selecting reserve space updates the active taskbar preference");
                modes[0].IsChecked = true;
                Check(!surfaceModel.TaskbarReserveSpace, "Switching back to smart hide releases the taskbar preference");
            }
            finally { surfaceDialog.Close(); }
        }
        private static void Click(CheckBox toggle) { toggle.IsChecked = !toggle.IsChecked; toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        private static void ExpandAdvanced(SettingsWindow dialog)
        {
            var root = (StackPanel)typeof(SettingsWindow).GetField("page", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(dialog);
            foreach (var expander in Descendants(root).OfType<Expander>().ToArray()) expander.IsExpanded = true;
        }
        private static CheckBox[] Toggles(SettingsWindow dialog)
        {
            var root = (StackPanel)typeof(SettingsWindow).GetField("page", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(dialog);
            return Descendants(root).OfType<CheckBox>().ToArray();
        }
        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }
        private static void Check(bool condition, string label) { if (!condition) throw new InvalidOperationException(label); Console.WriteLine("PASS " + label); }
    }
}
