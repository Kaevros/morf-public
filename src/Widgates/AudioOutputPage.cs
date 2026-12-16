using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class AudioOutputPage : StackPanel, IDisposable
    {
        private readonly AudioMirror mirror;
        private readonly HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<OutputRow> rows = new List<OutputRow>();
        private readonly CheckBox mode;
        private readonly StackPanel devices;
        private readonly TextBlock notice;
        private readonly Button back;
        private readonly Action layoutChanged;
        private readonly Func<string, bool> openSettings;
        private AudioOutputWatch watch;
        private AudioDevice primary;
        private string routingError;
        private bool disposed, applying, loaded, settingLevels;
        private int refreshQueued, refreshNeeded, levelsQueued;

        internal AudioOutputPage(AudioMirror mirror, Action close, Action layoutChanged, Func<string, bool> openSettings = null)
        {
            this.mirror = mirror;
            this.layoutChanged = layoutChanged;
            this.openSettings = openSettings ?? (uri => TaskbarWindows.Launch(uri));
            Margin = new Thickness(18, 12, 18, 14);
            PopupTheme.ApplyControls(Resources);

            var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            back = IslandWindow.CreateCustomButton(Label("‹", 24, ThemePalette.Text), close, "Geri", "Oynatıcıya dön", 32, 32, subtle: true);
            back.Margin = new Thickness(-5, 0, 7, 0);
            heading.Children.Add(back);
            var title = Label("Ses çıkışları", 16, ThemePalette.Text);
            title.FontWeight = FontWeights.SemiBold;
            heading.Children.Add(title);
            Children.Add(heading);

            var modeRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5), MinHeight = 26 };
            mode = new CheckBox
            {
                Width = 40, Height = 24, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand
            };
            AutomationProperties.SetName(mode, "Çoklu çıkış");
            mode.Click += (_, __) => ChangeMode();
            DockPanel.SetDock(mode, Dock.Right);
            modeRow.Children.Add(mode);
            var modeLabel = Label("Çoklu çıkış", 11, ThemePalette.Text);
            modeLabel.Margin = new Thickness(0, 0, 8, 0);
            modeLabel.Cursor = Cursors.Hand;
            modeLabel.MouseLeftButtonUp += (_, __) =>
            {
                if (!mode.IsEnabled) return;
                mode.IsChecked = mode.IsChecked != true;
                ChangeMode();
            };
            modeRow.Children.Add(modeLabel);
            Children.Add(modeRow);
            Children.Add(new Border { Height = 1, Background = ThemePalette.Stroke, Margin = new Thickness(0, 0, 0, 5) });
            devices = new StackPanel();
            Children.Add(devices);
            notice = Label("", 11, ThemePalette.Muted);
            notice.Margin = new Thickness(0, 5, 0, 0);
            notice.Visibility = Visibility.Collapsed;
            Children.Add(notice);
            mirror.Changed += MirrorChanged;
            mirror.LevelsChanged += SourceLevelChanged;
            UpdateRows();
        }

        internal bool IsOpen { get { return watch != null; } }
        internal void Open()
        {
            if (watch != null || disposed) return;
            if (mode.IsChecked == true && !applying && mirror.Completion.IsCompleted && selected.Count > 0)
            {
                selected.Clear();
                mode.IsChecked = false;
                UpdateRows();
            }
            watch = new AudioOutputWatch(QueueRefresh);
            QueueRefresh();
            RefreshLevels();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsOpen && back.IsVisible) back.Focus();
            }));
        }

        internal void Close()
        {
            var previous = watch;
            watch = null;
            if (previous != null) Task.Run(() => previous.Dispose());
        }

        public void Dispose()
        {
            disposed = true;
            Close();
            mirror.Changed -= MirrorChanged;
            mirror.LevelsChanged -= SourceLevelChanged;
        }

        private void QueueRefresh()
        {
            Interlocked.Exchange(ref refreshNeeded, 1);
            if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
            {
                try
                {
                    while (watch != null && Interlocked.Exchange(ref refreshNeeded, 0) != 0)
                    {
                        var current = watch;
                        var list = await Task.Run(() => current.Read());
                        if (ReferenceEquals(current, watch)) SetDevices(list);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref refreshQueued, 0);
                    if (watch != null && Volatile.Read(ref refreshNeeded) != 0) QueueRefresh();
                }
            }));
        }

        private void SetDevices(AudioDevice[] snapshot)
        {
            var list = snapshot.Where(device => !device.Input).OrderByDescending(device => device.Default)
                .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (loaded && list.Length == rows.Count && list.Zip(rows, (device, row) =>
                device.Id == row.Device.Id && device.Name == row.Device.Name && device.Default == row.Device.Default).All(same => same)) return;
            loaded = true;
            string previousPrimary = primary == null ? null : primary.Id;
            int previousSelected = selected.Count;
            primary = list.FirstOrDefault(device => device.Default);
            selected.IntersectWith(list.Where(device => !device.Default).Select(device => device.Id));
            rows.Clear();
            devices.Children.Clear();
            foreach (var device in list)
            {
                var row = new OutputRow(device, mirror.GetLevel(device.Id), () => SelectDevice(device));
                row.Level.ValueChanged += (_, __) =>
                {
                    if (!settingLevels) mirror.SetLevel(device.Id, (float)row.Level.Value / 100);
                };
                rows.Add(row);
                devices.Children.Add(row.Button);
                devices.Children.Add(row.ReadOnly);
                devices.Children.Add(row.Level);
            }
            UpdateRows();
            if (mode.IsChecked == true && (!mirror.Completion.IsCompleted || previousSelected != selected.Count)
                && ((primary == null ? null : primary.Id) != previousPrimary || previousSelected != selected.Count))
                ApplySelection();
            layoutChanged();
        }

        private void ChangeMode()
        {
            routingError = null;
            selected.Clear();
            if (mode.IsChecked != true) mirror.Stop();
            mirror.ResetLevels();
            UpdateRows();
            ApplySelection();
            layoutChanged();
        }

        private void SelectDevice(AudioDevice device)
        {
            if (disposed || device.Default) return;
            if (mode.IsChecked != true)
            {
                routingError = openSettings("ms-settings:sound") ? null : "Windows Ses ayarları açılamadı.";
                UpdateRows();
                if (IsOpen) layoutChanged();
                return;
            }
            if (primary == null) return;
            routingError = null;
            if (selected.Remove(device.Id)) mirror.ResetLevel(device.Id);
            else if (selected.Count < AudioMirror.MaximumTargets) selected.Add(device.Id);
            UpdateRows();
            ApplySelection();
            layoutChanged();
        }

        private async void ApplySelection()
        {
            if (applying || disposed) return;
            applying = true;
            try
            {
                var previous = mirror.Completion;
                if (!previous.IsCompleted)
                {
                    mirror.Stop();
                    await previous;
                }
                if (!disposed && mode.IsChecked == true && primary != null && selected.Count != 0)
                    mirror.Start(primary.Id, selected.ToArray());
            }
            finally
            {
                applying = false;
                if (!disposed) UpdateRows();
            }
        }

        private void MirrorChanged()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (disposed || applying || !mirror.Completion.IsCompleted) return;
                if (mirror.Failure != null)
                {
                    selected.Clear();
                    routingError = mode.IsChecked == true ? mirror.Failure : null;
                    UpdateRows();
                    if (IsOpen) layoutChanged();
                }
                else if (mode.IsChecked == true && selected.Count > 0)
                {
                    selected.Clear();
                    mode.IsChecked = false;
                    UpdateRows();
                    if (IsOpen) layoutChanged();
                }
            }));
        }

        private void SourceLevelChanged()
        {
            if (!IsOpen || Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref levelsQueued, 1) != 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                Interlocked.Exchange(ref levelsQueued, 0);
                if (IsOpen) RefreshLevels();
            }));
        }

        private void RefreshLevels()
        {
            settingLevels = true;
            try
            {
                bool ready = mirror.HasSourceLevel;
                foreach (var row in rows)
                {
                    if (!selected.Contains(row.Device.Id)) continue;
                    row.Level.IsEnabled = ready;
                    if (!row.Level.IsMouseCaptureWithin) row.Level.Value = mirror.GetLevel(row.Device.Id) * 100;
                }
            }
            finally { settingLevels = false; }
        }

        private void UpdateRows()
        {
            bool multi = mode.IsChecked == true;
            mode.IsEnabled = multi || (primary != null && rows.Count > 1);
            foreach (var row in rows)
            {
                bool selectable = !row.Device.Default && (!multi || primary != null);
                bool included = multi && selectable && selected.Contains(row.Device.Id);
                row.Button.Visibility = selectable ? Visibility.Visible : Visibility.Collapsed;
                row.Button.IsEnabled = !multi || included || selected.Count < AudioMirror.MaximumTargets;
                AutomationProperties.SetHelpText(row.Button, multi ? "" : "Windows Ses ayarlarını açar");
                row.ReadOnly.Visibility = selectable ? Visibility.Collapsed : Visibility.Visible;
                row.Selection.Visibility = included ? Visibility.Visible : Visibility.Collapsed;
                row.Level.Visibility = included ? Visibility.Visible : Visibility.Collapsed;
                AutomationProperties.SetItemStatus(row.Button, included ? "Seçili" : "");
            }
            RefreshLevels();
            notice.Text = routingError != null ? routingError :
                !loaded ? "Çıkışlar yükleniyor…" : rows.Count == 0 ? "Ses çıkışı bulunamadı." : "";
            notice.Visibility = notice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private static TextBlock Label(string text, double size, Brush color)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
        }

        private sealed class OutputRow
        {
            internal readonly AudioDevice Device;
            internal readonly Button Button;
            internal readonly DockPanel ReadOnly;
            internal readonly TextBlock Selection;
            internal readonly Slider Level;

            internal OutputRow(AudioDevice device, float level, Action select)
            {
                Device = device;
                Selection = Label("●", 10, ThemePalette.Accent);
                var content = Layout(device.Name, Selection, ThemePalette.Text);
                Button = IslandWindow.CreateCustomButton(content, select, null, device.Name, double.NaN, double.NaN,
                    subtle: true, stretchContent: true);
                Button.MinHeight = 37;
                Button.Padding = new Thickness(6, 4, 6, 4);

                var status = Label("Etkin", 11, ThemePalette.Accent);
                ReadOnly = Layout(device.Name, device.Default ? status : null, device.Default ? ThemePalette.Text : ThemePalette.Muted);
                ReadOnly.MinHeight = 37;
                ReadOnly.Margin = new Thickness(9, 0, 9, 0);
                ReadOnly.Focusable = true;
                ReadOnly.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "RoundedFocusVisual");
                AutomationProperties.SetName(ReadOnly, device.Default ? device.Name + " · Etkin çıkış" : device.Name);

                Level = new Slider { Maximum = 100, Value = level * 100, SmallChange = 2, LargeChange = 10,
                    MinHeight = 28, Margin = new Thickness(9, 0, 9, 4), IsMoveToPointEnabled = true };
                AutomationProperties.SetName(Level, device.Name + " ses düzeyi");
            }

            private static DockPanel Layout(string name, TextBlock status, Brush color)
            {
                var row = new DockPanel();
                if (status != null)
                {
                    status.Margin = new Thickness(10, 0, 0, 0);
                    DockPanel.SetDock(status, Dock.Right);
                    row.Children.Add(status);
                }
                row.Children.Add(Label(name, 13, color));
                return row;
            }
        }
    }
}
