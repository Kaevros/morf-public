using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class PictureInPictureWindow : Window
    {
        private readonly PictureInPictureSurface video;
        private readonly Func<string, double, Task<bool>> command;
        private readonly Grid surface;
        private readonly Popup controls;
        private readonly Border bar;
        private readonly DispatcherTimer hide;
        private readonly Button play, previous, next, backward, forward, mute;
        private readonly Slider progress;
        private readonly TextBlock time;
        private IntPtr handle;
        private Point down;
        private bool pressed, dragging, scrubbing, updating, closing, silent, resizeQueued;
        internal bool ControlsVisible { get { return controls.IsOpen; } }
        internal bool HidePending { get { return hide.IsEnabled; } }
        internal string Session { get; private set; }
        internal event Action Returned;

        internal PictureInPictureWindow(string session, PictureInPictureSurface source, Func<string, double, Task<bool>> send, int hideMilliseconds = 3000)
        {
            Session = session; video = source; command = send;
            Title = "Morf · Video"; Width = 480; Height = 480 / (source == null ? 16.0 / 9 : source.Ratio);
            MinWidth = 280; MinHeight = 158; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize;
            Background = Brushes.Black; Topmost = true; ShowInTaskbar = false;
            UseLayoutRounding = true; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            PopupTheme.ApplyTooltips(Resources);
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(4), CornerRadius = new CornerRadius(8), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
            surface = new Grid { Background = Brushes.Black, Focusable = true }; Content = surface;
            AutomationProperties.SetName(surface, "Morf video · Denetimleri göstermek için tıklayın");
            AutomationProperties.SetAutomationId(surface, "morf-native-pip-surface");
            var ink = new SolidColorBrush(Color.FromRgb(245, 245, 248));
            var panel = new StackPanel();
            progress = new Slider { Minimum = 0, Maximum = 1, Margin = new Thickness(4, 0, 4, 2), Foreground = ink, IsEnabled = false,
                IsMoveToPointEnabled = true, SmallChange = 5, LargeChange = 15 };
            PopupTheme.ApplySlider(progress); progress.Height = 28;
            progress.Resources["MenuText"] = ink;
            progress.Resources["MenuStroke"] = new SolidColorBrush(Color.FromRgb(91, 92, 99));
            progress.Resources["MenuAccent"] = ink;
            AutomationProperties.SetName(progress, "Video konumu");
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            previous = ControlButton("Önceki video", "M6 5v14M18 5 8 12l10 7Z", () => Send("previous"));
            backward = ControlButton("10 saniye geri", "M4 10a8 8 0 1 1 0 5M4 5v5h5", () => Send("seek-backward"));
            play = ControlButton("Oynat / duraklat", "M8 5v14l11-7Z", () => Send("play-pause"));
            forward = ControlButton("10 saniye ileri", "M20 10a8 8 0 1 0 0 5M20 5v5h-5", () => Send("seek-forward"));
            next = ControlButton("Sonraki video", "M18 5v14M6 5l10 7-10 7Z", () => Send("next"));
            mute = ControlButton("Sesi kapat / aç", "M4 9h4l5-4v14l-5-4H4Zm13-1a6 6 0 0 1 0 8", () => Send("mute"));
            var back = ControlButton("Kaynak sekmeye dön", "M12 5H5v14h14v-7M14 5h5v5m0-5-8 8", async () => { await Send("return"); if (Returned != null) Returned(); CloseSilently(); });
            var close = ControlButton("PiP'yi kapat", "m6 6 12 12M18 6 6 18", RequestClose);
            row.Children.Add(previous); row.Children.Add(backward); row.Children.Add(play); row.Children.Add(forward); row.Children.Add(next); row.Children.Add(mute); row.Children.Add(back); row.Children.Add(close);
            time = new TextBlock { Foreground = ink, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
            panel.Children.Add(progress); panel.Children.Add(row); panel.Children.Add(time);
            var barRim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            barRim.GradientStops.Add(new GradientStop(Color.FromArgb(92, 255, 255, 255), 0));
            barRim.GradientStops.Add(new GradientStop(Color.FromArgb(24, 255, 255, 255), 0.5));
            barRim.GradientStops.Add(new GradientStop(Color.FromArgb(62, 255, 255, 255), 1));
            barRim.Freeze();
            var barLayers = new Grid();
            panel.Margin = new Thickness(10, 6, 10, 7);
            barLayers.Children.Add(panel);
            var barRimImage = new RimOverlayImage();
            barLayers.Children.Add(barRimImage);
            bar = new Border { Child = barLayers, CornerRadius = new CornerRadius(18), BorderBrush = barRim, BorderThickness = new Thickness(1), ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(132, 26, 26, 30)) };
            bar.SizeChanged += (_, __) => LiquidGlassRim.Update(barRimImage, bar.ActualWidth, bar.ActualHeight, bar.CornerRadius, true, !closing && ThemePalette.IsLiquidGlass);
            AutomationProperties.SetAutomationId(bar, "morf-native-pip-controls");
            controls = new Popup { Child = bar, AllowsTransparency = true, StaysOpen = true, PlacementTarget = surface, Placement = PlacementMode.Custom };
            surface.Children.Add(controls);
            GlassBackdrop.AttachPopup(controls, bar, () => !closing && ThemePalette.IsLiquidGlass);
            controls.CustomPopupPlacementCallback = (size, target, offset) => new[] { new CustomPopupPlacement(new Point(Math.Max(0, (target.Width - size.Width) / 2), Math.Max(4, target.Height - size.Height - 12)), PopupPrimaryAxis.None) };
            hide = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(hideMilliseconds) };
            hide.Tick += (_, __) => { hide.Stop(); if (!scrubbing && !bar.IsMouseCaptureWithin) HideControls(); };
            controls.Closed += (_, __) => hide.Stop();
            bar.PreviewMouseDown += (_, __) => RestartHide();
            bar.LostMouseCapture += (_, __) => RestartHide();
            bar.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { HideControls(); e.Handled = true; } else RestartHide(); };
            progress.PreviewMouseLeftButtonDown += (_, __) => { scrubbing = true; hide.Stop(); };
            progress.PreviewMouseLeftButtonUp += async (_, __) => { if (scrubbing) { scrubbing = false; await Send("seek", progress.Value); RestartHide(); } };
            progress.LostMouseCapture += (_, __) => { scrubbing = false; RestartHide(); };
            progress.ValueChanged += async (_, __) => { if (!updating && !scrubbing && progress.IsKeyboardFocusWithin) await Send("seek", progress.Value); };
            surface.MouseLeftButtonDown += (_, e) => { pressed = true; dragging = false; down = e.GetPosition(this); surface.CaptureMouse(); e.Handled = true; };
            surface.MouseMove += (_, e) => {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                Point now = e.GetPosition(this);
                if (Math.Abs(now.X - down.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = false; dragging = true; surface.ReleaseMouseCapture(); HideControls(); try { DragMove(); } catch (InvalidOperationException) { }
            };
            surface.MouseLeftButtonUp += (_, e) => {
                bool clicked = pressed && !dragging;
                pressed = false;
                surface.ReleaseMouseCapture();
                if (clicked) { if (ControlsVisible) HideControls(); else RevealControls(); }
                e.Handled = true;
            };
            surface.LostMouseCapture += (_, __) => { pressed = dragging = false; };
            PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Escape) { HideControls(); e.Handled = true; }
                else if (e.Key == Key.Space)
                {
                    if (!ControlsVisible) { RevealControls(); play.Focus(); e.Handled = true; }
                    else if (!(Keyboard.FocusedElement is ButtonBase)) { e.Handled = true; RestartHide(); await Send("play-pause"); }
                }
            };
            Deactivated += (_, __) => HideControls();
            LocationChanged += (_, __) => HideControls();
            SizeChanged += (_, __) => { HideControls(); QueueVideoResize(); };
            StateChanged += (_, __) => { HideControls(); QueueVideoResize(); };
            DpiChanged += (_, __) => QueueVideoResize();
            SourceInitialized += (_, __) => {
                if (video == null) return;
                if (double.IsNaN(Left) && double.IsNaN(Top)) MonitorCatalog.PlacePictureInPicture(this, video.Source, video.Ratio);
                handle = new WindowInteropHelper(this).Handle;
                video.Attach(handle);
            };
            Closing += async (_, e) => { if (silent) return; e.Cancel = true; await RequestClose(); };
            Closed += (_, __) => { handle = IntPtr.Zero; HideControls(); if (video != null) video.Dispose(); };
        }
        private void QueueVideoResize()
        {
            if (handle == IntPtr.Zero || resizeQueued || closing || WindowState == WindowState.Minimized) return;
            resizeQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () => {
                try
                {
                    if (handle == IntPtr.Zero || closing || WindowState == WindowState.Minimized || video.Resize(handle)) return;
                    await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                    if (handle == IntPtr.Zero || closing || WindowState == WindowState.Minimized || video.Resize(handle)) return;
                    closing = true;
                    try { await Send("native-fallback"); }
                    finally { CloseSilently(); }
                }
                finally { resizeQueued = false; }
            }));
        }
        private Button ControlButton(string label, string geometry, Func<Task> action)
        {
            var glyph = new Path { Data = Geometry.Parse(geometry), Width = 17, Height = 17, Stretch = Stretch.Uniform, Stroke = Brushes.White, StrokeThickness = 1.6, IsHitTestVisible = false };
            var button = new Button { Content = glyph, Width = 29, Height = 29, Padding = new Thickness(5), Margin = new Thickness(1), Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0), ToolTip = label, Cursor = Cursors.Hand };
            PopupTheme.DelayTooltip(button);
            var focusStyle = new Style();
            var focusTemplate = new ControlTemplate();
            var focusRing = new FrameworkElementFactory(typeof(Border));
            focusRing.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            focusRing.SetValue(Border.BorderBrushProperty, Brushes.White);
            focusRing.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
            focusRing.SetValue(FrameworkElement.MarginProperty, new Thickness(-1));
            focusTemplate.VisualTree = focusRing;
            focusStyle.Setters.Add(new Setter(Control.TemplateProperty, focusTemplate));
            button.FocusVisualStyle = focusStyle;
            AutomationProperties.SetName(button, label);
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14)); border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center); presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center); border.AppendChild(presenter); template.VisualTree = border;
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromArgb(72, 255, 255, 255)))); template.Triggers.Add(hover);
            var active = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true }; active.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)))); template.Triggers.Add(active);
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false }; disabled.Setters.Add(new Setter(OpacityProperty, 0.38)); template.Triggers.Add(disabled);
            button.Template = template;
            button.Click += async (_, __) => { RestartHide(); try { await action(); } catch (Exception) { time.Text = "Kaynak sekmeyi kontrol edin"; } };
            return button;
        }
        private async Task Send(string action, double value = 0)
        { if (command != null && !await command(action, value)) time.Text = "Video bağlantısı kullanılamıyor"; }
        private async Task RequestClose()
        {
            if (closing) return;
            closing = true;
            HideControls();
            try { await Send("close"); }
            finally { CloseSilently(); }
        }
        internal void CloseSilently() { if (silent) return; silent = true; Close(); }
        internal void RevealControls() { if (!IsVisible) return; controls.IsOpen = true; RestartHide(); }
        internal void HideControls() { hide.Stop(); controls.IsOpen = false; }
        internal void RestartHide() { if (!controls.IsOpen || scrubbing) return; hide.Stop(); hide.Start(); }
        internal void Update(PipMessage message, int seconds)
        {
            if (message == null) return;
            Title = "Morf · " + message.Title;
            AutomationProperties.SetName(play, message.Paused ? "Oynat" : "Duraklat"); play.ToolTip = message.Paused ? "Oynat" : "Duraklat";
            ((Path)play.Content).Data = Geometry.Parse(message.Paused ? "M8 5v14l11-7Z" : "M8 5v14M16 5v14");
            previous.IsEnabled = message.CanPrevious; next.IsEnabled = message.CanNext;
            backward.IsEnabled = forward.IsEnabled = message.CanSeek;
            string backwardLabel = seconds + " saniye geri", forwardLabel = seconds + " saniye ileri";
            AutomationProperties.SetName(backward, backwardLabel); backward.ToolTip = backwardLabel;
            AutomationProperties.SetName(forward, forwardLabel); forward.ToolTip = forwardLabel;
            if (!scrubbing) { updating = true; progress.Maximum = Math.Max(1, message.Duration); progress.Value = Math.Min(progress.Maximum, message.Position); updating = false; }
            progress.IsEnabled = message.CanSeek && message.Duration > 0;
            time.Text = MediaTimeline.Format(message.Position) + (message.Duration > 0 ? " / " + MediaTimeline.Format(message.Duration) : "");
            string muteLabel = message.Muted ? "Sesi aç" : "Sesi kapat";
            mute.ToolTip = muteLabel;
            AutomationProperties.SetName(mute, muteLabel);
            ((Path)mute.Content).Data = Geometry.Parse(message.Muted
                ? "M4 9h4l5-4v14l-5-4H4Zm11 1 5 5M20 10l-5 5"
                : "M4 9h4l5-4v14l-5-4H4Zm13-1a6 6 0 0 1 0 8");
        }
    }
}
