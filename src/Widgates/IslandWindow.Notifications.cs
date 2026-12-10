using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;

namespace Widgates
{
    internal sealed partial class IslandWindow
    {
        private const double NotificationIconSize = 34;
        private const double NotificationIconGap = 11;
        private const double NotificationAppLineHeight = 14;
        private const double NotificationTitleLineHeight = 18;
        private const double NotificationBodyLineHeight = 16;
        private AppNotificationListener appNotifications;
        private NotificationBannerRouting bannerRouting;
        private bool routingMasterPreference;
        private AppMessagePeek messages;
        private AppMessage pendingNotification;
        private Grid messageView;
        private Button messageOpen, messageDismiss;
        private TextBlock messageAppName, messageSender, messageBody;
        private Border messageProgressFill;
        private ScaleTransform messageProgressScale;
        private Image messageAppIcon;
        private FrameworkElement messageIconFallback;
        private string renderedIconApp;
        private int notificationIconRevision;
        private bool notificationInline;
        private string lastMediaPreviewIdentity;
        private string notificationActionNotice;
        private int notificationInsetRevision;
        private string renderedMessage;
        private bool openingMessage;
        private bool hidingMessage;
        private Thickness notificationInset;
        private ScrollViewer messageScroll;
        private Grid messageIcon;
        private bool messageShowsTrackPreview;
        private Point? notificationDragStart;
        private string notificationDragKey;
        private bool notificationDragging;
        private readonly TranslateTransform notificationTranslation = new TranslateTransform();
        private bool MessageAllowed { get { return !SettingsOpen && MessageContextAllowed; } }
        private bool MessageContextAllowed
        {
            get { return !closed && mixerWindow == null && !AudioOutputsOpen && IsVisible && !temporaryHide.Active && !Suppressed && !draggingOut && !isDragOver
                && !scrubbing && !trackSwipe.Active && !sourceDrawerOpen
                && (placement == null || (placement.OnCurrentDesktop && !(settings.HideInFullscreen && !placement.RuleShown && placement.Fullscreen)))
                && (power == null || power.State.RenderAllowed) && (!settings.RespectQuietState || NotificationPolicy.AllowsPeek()); }
        }
        private void InitializeNotifications()
        {
            messages = new AppMessagePeek(Dispatcher);
            appNotifications = new AppNotificationListener(Dispatcher);
            appNotifications.Changed += () => { UpdateNotificationRouting(); if (settingsWindow != null) settingsWindow.RefreshRuntimeStatus(); };
            appNotifications.Received += OfferNotification;
            appNotifications.Snapshot += keys => { messages.Retain(keys); if (pendingNotification != null && !keys.Contains(pendingNotification.Key)) pendingNotification = null; };
            messages.Changed += () =>
            {
                if (closed) return;
                if (messages.Active) peek.Cancel(false);
                UpdateState(true);
                if (messages.Active && IsPointerOverIsland) { messages.Hold(); PauseNotificationProgress(); }
                if (!messages.Active && !pinned && !IsPointerOverIsland) collapse.Start();
            };
            messageView = new Grid { Visibility = Visibility.Collapsed, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            var content = new Grid(); content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); content.ColumnDefinitions.Add(new ColumnDefinition());
            content.RenderTransform = notificationTranslation;
            messageIcon = new Grid { Width = NotificationIconSize, Height = NotificationIconSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, NotificationIconGap, 0) };
            messageIconFallback = SourceIcon(null, "M 4 11 L 4 6 A 4 4 0 0 1 12 6 L 12 11 L 14 13 L 2 13 Z M 6 15 L 10 15", 22);
            messageAppIcon = new Image { Width = NotificationIconSize, Height = NotificationIconSize, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
            RenderOptions.SetBitmapScalingMode(messageAppIcon, BitmapScalingMode.HighQuality); RoundImage(messageAppIcon, 8);
            messageIcon.Children.Add(messageIconFallback); messageIcon.Children.Add(messageAppIcon); content.Children.Add(messageIcon);
            var labels = new Grid { VerticalAlignment = VerticalAlignment.Center };
            labels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            labels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            labels.RowDefinitions.Add(new RowDefinition());
            messageAppName = Label("", 10, Muted, true);
            messageAppName.Opacity = 0.78;
            messageAppName.LineHeight = NotificationAppLineHeight;
            messageAppName.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            messageAppName.Margin = new Thickness(0, 0, 20, 1);
            messageAppName.Visibility = Visibility.Collapsed;
            messageSender = Label("", 13, ThemePalette.Text, true);
            messageSender.TextWrapping = TextWrapping.Wrap;
            messageSender.LineHeight = NotificationTitleLineHeight;
            messageSender.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            messageSender.Margin = new Thickness(0, 0, 20, 0);
            messageBody = Label("", 11, Muted); messageBody.TextWrapping = TextWrapping.Wrap; messageBody.TextTrimming = TextTrimming.None;
            messageBody.LineHeight = NotificationBodyLineHeight;
            messageBody.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            // Give text runs a new brush on palette changes so their cached glyphs also refresh.
            messageAppName.SetBinding(TextBlock.ForegroundProperty, new Binding("Color") { Source = Muted, Converter = NotificationTextBrush.Instance });
            messageSender.SetBinding(TextBlock.ForegroundProperty, new Binding("Color") { Source = ThemePalette.Text, Converter = NotificationTextBrush.Instance });
            messageBody.SetBinding(TextBlock.ForegroundProperty, new Binding("Color") { Source = Muted, Converter = NotificationTextBrush.Instance });
            Grid.SetRow(messageAppName, 0); labels.Children.Add(messageAppName);
            Grid.SetRow(messageSender, 1); labels.Children.Add(messageSender);
            messageScroll = new ScrollViewer { Content = messageBody, Margin = new Thickness(0, 2, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            AutomationProperties.SetName(messageScroll, "Bildirim içeriği");
            Grid.SetRow(messageScroll, 2); labels.Children.Add(messageScroll);
            Grid.SetColumn(labels, 1); content.Children.Add(labels);
            // A single interactive surface: no nested button background, hover card or tooltip.
            messageOpen = new Button { Content = content, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(14, 11, 14, 12), Cursor = System.Windows.Input.Cursors.Hand,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null };
            var buttonTemplate = new ControlTemplate(typeof(Button));
            var hitArea = new FrameworkElementFactory(typeof(Grid)); hitArea.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            hitArea.AppendChild(presenter); buttonTemplate.VisualTree = hitArea; messageOpen.Template = buttonTemplate;
            System.Windows.Controls.ToolTipService.SetIsEnabled(messageOpen, false);
            messageOpen.Click += async (_, __) => await OpenNotificationAsync();
            messageOpen.PreviewMouseLeftButtonDown += (_, e) => { if (!messages.Active) return; notificationDragStart = e.GetPosition(this); notificationDragKey = messages.Current.Key; notificationDragging = false; };
            messageOpen.PreviewMouseMove += (_, e) =>
            {
                if (!notificationDragStart.HasValue || e.LeftButton != MouseButtonState.Pressed || !messages.Active || messages.Current.Key != notificationDragKey) return;
                var delta = e.GetPosition(this) - notificationDragStart.Value;
                if (!notificationDragging && Math.Abs(delta.X) >= 8 && Math.Abs(delta.X) > Math.Abs(delta.Y)) { notificationDragging = true; messages.Hold(); PauseNotificationProgress(); messageOpen.CaptureMouse(); }
                if (notificationDragging) { notificationTranslation.X = delta.X; e.Handled = true; }
            };
            messageOpen.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (!notificationDragStart.HasValue) return;
                bool dragged = notificationDragging; double distance = notificationTranslation.X;
                notificationDragStart = null; notificationDragging = false;
                if (!dragged) return;
                e.Handled = true; messageOpen.ReleaseMouseCapture();
                if (messages.Active && messages.Current.Key == notificationDragKey && Math.Abs(distance) >= 52) DismissNotificationSwipe(distance);
                else { notificationTranslation.X = 0; if (messages.Active && !IsPointerOverIsland) { messages.Release(); ResumeNotificationProgress(); } }
            };
            messageOpen.LostMouseCapture += (_, __) => { if (notificationDragging) { notificationDragging = false; notificationDragStart = null; notificationTranslation.X = 0; if (messages.Active && !IsPointerOverIsland) { messages.Release(); ResumeNotificationProgress(); } } };
            messageOpen.IsKeyboardFocusWithinChanged += (_, __) =>
            {
                if (messages.Active && !expanded) shell.BorderBrush = NotificationOutline;
            };
            messageView.Children.Add(messageOpen);

            var dismissGlyph = TransportIcon("M 4 4 L 12 12 M 12 4 L 4 12");
            dismissGlyph.Width = dismissGlyph.Height = 9;
            messageDismiss = CreateCustomButton(dismissGlyph, () => { if (messages.Active) messages.Expire(); },
                "Bildirimi kapat", "Bildirimi kapat", 22, 22, subtle: true);
            messageDismiss.HorizontalAlignment = HorizontalAlignment.Right;
            messageDismiss.VerticalAlignment = VerticalAlignment.Top;
            messageDismiss.Margin = new Thickness(0, 6, 7, 0);
            messageDismiss.Opacity = 0;
            messageDismiss.IsHitTestVisible = false;
            messageDismiss.IsKeyboardFocusWithinChanged += (_, __) => UpdateNotificationDismissVisibility();
            messageView.MouseEnter += (_, __) => UpdateNotificationDismissVisibility();
            messageView.MouseLeave += (_, __) => UpdateNotificationDismissVisibility();
            messageView.Children.Add(messageDismiss);

            messageProgressScale = new ScaleTransform(1, 1);
            messageProgressFill = new Border
            {
                Height = 2,
                CornerRadius = new CornerRadius(1),
                Background = Accent,
                Opacity = 0.52,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(18, 0, 18, 2),
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = messageProgressScale,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            messageView.Children.Add(messageProgressFill);
        }
        private void UpdateNotificationDismissVisibility()
        {
            if (messageDismiss == null) return;
            bool show = messages.Active && !messageShowsTrackPreview && (messageView.IsMouseOver || messageDismiss.IsKeyboardFocusWithin);
            messageDismiss.Visibility = messageShowsTrackPreview ? Visibility.Collapsed : Visibility.Visible;
            messageDismiss.Opacity = show ? 0.85 : 0;
            messageDismiss.IsHitTestVisible = show;
        }
        private void StartNotificationProgress()
        {
            if (messageProgressFill == null || messageProgressScale == null) return;
            messageProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            bool allow = messages.Active && !messageShowsTrackPreview && SystemParameters.ClientAreaAnimation && !LightMode && (power == null || power.State.RenderAllowed) && messages.TotalDuration > TimeSpan.Zero;
            if (!allow)
            {
                messageProgressFill.Visibility = Visibility.Collapsed;
                messageProgressScale.ScaleX = 1;
                return;
            }
            messageProgressFill.Visibility = Visibility.Visible;
            double fraction = Math.Max(0, Math.Min(1, messages.RemainingDuration.TotalMilliseconds / messages.TotalDuration.TotalMilliseconds));
            messageProgressScale.ScaleX = fraction;
            if (messages.Held || messages.RemainingDuration <= TimeSpan.Zero) return;
            var anim = new DoubleAnimation(fraction, 0, messages.RemainingDuration) { FillBehavior = FillBehavior.HoldEnd };
            Timeline.SetDesiredFrameRate(anim, 24);
            messageProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        }
        private void PauseNotificationProgress()
        {
            if (messageProgressFill == null || messageProgressScale == null || !messages.Active || messages.TotalDuration <= TimeSpan.Zero) return;
            double fraction = Math.Max(0, Math.Min(1, messages.RemainingDuration.TotalMilliseconds / messages.TotalDuration.TotalMilliseconds));
            messageProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            messageProgressScale.ScaleX = fraction;
        }
        private void ResumeNotificationProgress()
        {
            if (!messages.Active) return;
            StartNotificationProgress();
        }
        private void StopNotificationProgress()
        {
            if (messageProgressScale != null)
            {
                messageProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                messageProgressScale.ScaleX = 1;
            }
            if (messageProgressFill != null) messageProgressFill.Visibility = Visibility.Collapsed;
        }
        private bool RenderNotificationContent()
        {
            hidingMessage = false;
            bool fresh = renderedMessage != messages.Current.Key;
            if (fresh)
            {
                notificationActionNotice = null;
                notificationTranslation.BeginAnimation(TranslateTransform.XProperty, null);
                notificationTranslation.X = 0;
            }
            renderedMessage = messages.Current.Key;
            if (fresh) messageScroll.ScrollToTop();
            string appName = string.IsNullOrWhiteSpace(messages.Current.AppName) ? "Bildirim" : messages.Current.AppName;
            bool showContent = settings.NotificationContent && SourceRules.Parse(settings.NotificationRules).Get(messages.Current.AppId) != 1;
            messageSender.Text = messages.Current.DisplayTitle(showContent);
            messageBody.Text = messages.Current.DisplayBody(showContent);
            bool matchedMedia = MatchesCurrentMedia(messages.Current);
            if (matchedMedia)
            {
                messages.Current.MediaTrackIdentity = media.TrackIdentity;
                lastMediaPreviewIdentity = media.TrackIdentity;
            }
            bool mediaContent = showContent && matchedMedia && !expanded;
            bool layoutChanged = messageShowsTrackPreview != mediaContent;
            messageShowsTrackPreview = mediaContent;
            messageIcon.Visibility = mediaContent ? Visibility.Collapsed : Visibility.Visible;
            messageOpen.Padding = mediaContent ? new Thickness(16, 0, 16, 0) : new Thickness(14, 11, 14, 12);
            messageSender.Margin = mediaContent ? new Thickness(0) : new Thickness(0, 0, 20, 0);
            messageSender.TextAlignment = mediaContent ? TextAlignment.Center : TextAlignment.Left;
            messageSender.TextWrapping = mediaContent ? TextWrapping.NoWrap : TextWrapping.Wrap;
            messageSender.TextTrimming = mediaContent ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            if (mediaContent)
            {
                messageSender.MaxHeight = double.PositiveInfinity;
                messageSender.Text = TrackPreviewText(media.Title);
                messageBody.Text = "";
            }
            bool showAppLabel = showContent && !mediaContent && !string.IsNullOrWhiteSpace(messages.Current.AppName)
                && !string.Equals(messages.Current.AppName.Trim(), (messageSender.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
            messageAppName.Text = showAppLabel ? messages.Current.AppName.Trim() : "";
            messageAppName.Visibility = showAppLabel ? Visibility.Visible : Visibility.Collapsed;
            if (!mediaContent && !string.IsNullOrEmpty(notificationActionNotice)) messageBody.Text = notificationActionNotice;
            messageScroll.Visibility = string.IsNullOrWhiteSpace(messageBody.Text) ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(messageOpen, messages.Current.Sample ? "Örnek bildirimi kapat" : appName + " · " + messageSender.Text);
            AutomationProperties.SetHelpText(messageOpen, messageBody.Text + (AppMessage.IsWhatsApp(messages.Current.AppId)
                ? "\nWhatsApp'ı açar; sohbet uygulama içinden seçilir." : ""));
            Task iconUpdate = UpdateNotificationIconAsync(messages.Current.AppId, showContent && !mediaContent);
            messageOpen.IsHitTestVisible = true;
            messageView.Visibility = Visibility.Visible; messageView.IsHitTestVisible = true;
            UpdateNotificationDismissVisibility();
            if (fresh || layoutChanged) StartNotificationProgress();
            return fresh || layoutChanged;
        }

        private Brush NotificationOutline
        {
            get { return messageOpen.IsKeyboardFocusWithin ? Accent : material.Edge; }
        }

        private double MeasureNotificationHeight(double width, double heightLimit)
        {
            var padding = messageOpen.Padding;
            var margin = messageView.Margin;
            double verticalInsets = padding.Top + padding.Bottom + margin.Top + margin.Bottom;
            // Allow for physical-pixel rounding in the shell and the adjoining columns.
            double textWidth = Math.Max(1, Math.Floor(width - margin.Left - margin.Right - padding.Left - padding.Right - NotificationIconSize - NotificationIconGap) - 1);
            var availableText = new Size(textWidth, double.PositiveInfinity);
            var availableTopText = new Size(Math.Max(1, textWidth - 20), double.PositiveInfinity);
            bool hasAppLabel = messageAppName.Visibility == Visibility.Visible;
            double appHeight = 0;
            if (hasAppLabel)
            {
                messageAppName.Measure(availableTopText);
                appHeight = NotificationAppLineHeight + messageAppName.Margin.Bottom;
            }
            bool hasBody = messageScroll.Visibility == Visibility.Visible;
            double bodyGap = hasBody ? messageScroll.Margin.Top : 0;
            double textLimit = Math.Max(0, heightLimit - verticalInsets - appHeight);
            double titleLimit = Math.Max(0, textLimit - (hasBody ? NotificationBodyLineHeight + bodyGap : 0));
            messageSender.MaxHeight = Math.Min(4, Math.Floor(titleLimit / NotificationTitleLineHeight)) * NotificationTitleLineHeight;
            messageSender.Measure(availableTopText);
            double titleHeight = messageSender.DesiredSize.Height;
            double bodyLimit = Math.Max(0, textLimit - titleHeight - bodyGap);
            double bodyHeight = 0;
            if (hasBody)
            {
                messageBody.Measure(availableText);
                bodyHeight = messageBody.DesiredSize.Height;
            }
            bool overflow = bodyHeight > bodyLimit;
            messageScroll.MaxHeight = overflow ? Math.Floor(bodyLimit / NotificationBodyLineHeight) * NotificationBodyLineHeight : double.PositiveInfinity;
            messageScroll.VerticalScrollBarVisibility = overflow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            messageScroll.Focusable = overflow;
            messageOpen.InvalidateMeasure();
            messageView.InvalidateMeasure();
            messageView.Measure(new Size(width, double.PositiveInfinity));
            double contentHeight = hasBody ? Math.Min(messageScroll.MaxHeight, bodyHeight) : 0;
            double fittedHeight = verticalInsets + Math.Max(NotificationIconSize, appHeight + titleHeight + bodyGap + contentHeight);
            return Math.Min(heightLimit, Math.Ceiling(Math.Max(fittedHeight, messageView.DesiredSize.Height)));
        }

        private double RenderInlineNotification()
        {
            notificationInline = true;
            RenderNotificationContent();
            expandedLayout.IsHitTestVisible = true;
            SetNotificationInset(dockEdge == DockEdge.Top ? new Thickness(0, NormalIslandGap, 0, 0) : new Thickness(0, 0, 0, NormalIslandGap), false);
            Grid.SetRow(messageView, 1); Grid.SetRowSpan(messageView, 1);
            messageView.Margin = new Thickness(8, 0, 8, 8);
            messageView.BeginAnimation(UIElement.OpacityProperty, null); messageView.Opacity = 1;
            messageView.RenderTransform = Transform.Identity;
            Size available = placement == null ? new Size(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height) : placement.AvailableSize;
            double width = PanelSizing.Fit(new Size(380, 1), available).Width;
            return MeasureNotificationHeight(Math.Max(1, width - 2), Math.Min(184, available.Height / 4));
        }
        private void RenderNotification(bool animate)
        {
            notificationInline = false;
            bool fresh = RenderNotificationContent();
            Grid.SetRow(messageView, 0); Grid.SetRowSpan(messageView, 2);
            messageView.Margin = new Thickness(0);
            bool motion = animate && SystemParameters.ClientAreaAnimation && !LightMode && (power == null || power.State.RenderAllowed);
            Size available = placement == null ? new Size(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height) : placement.AvailableSize;
            double width = TrackPreviewWidth;
            double height = CompactHeight;
            double gap = TrackPreviewGap;
            if (!messageShowsTrackPreview)
            {
                messageAppName.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                messageSender.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                messageBody.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double topWidth = Math.Max(messageAppName.Visibility == Visibility.Visible ? messageAppName.DesiredSize.Width + 20 : 0, messageSender.DesiredSize.Width + 20);
                double contentWidth = Math.Max(topWidth, messageBody.DesiredSize.Width);
                double horizontalInsets = messageOpen.Padding.Left + messageOpen.Padding.Right + NotificationIconSize + NotificationIconGap + 4;
                width = Math.Min(Math.Min(available.Width, HostWidth), Math.Max(190, Math.Min(380, Math.Ceiling(contentWidth + horizontalInsets))));
                gap = Math.Min(8, Math.Max(0, available.Height - 64));
                double maxHeight = Math.Max(1, Math.Min(320, available.Height - gap));
                height = Math.Min(maxHeight, MeasureNotificationHeight(Math.Max(1, width - 2), Math.Max(1, maxHeight - 2)) + 2);
            }
            SetNotificationInset(dockEdge == DockEdge.Top ? new Thickness(0, gap, 0, 0) : new Thickness(0, 0, 0, gap), motion);
            bool liquidBanner = settings.Style == SurfaceStyle.LiquidGlass && !SystemParameters.HighContrast;
            shell.Background = material.Background;
            shell.BorderBrush = messageShowsTrackPreview && !messageOpen.IsKeyboardFocusWithin ? material.Edge : NotificationOutline;
            shell.Opacity = 1;
            shell.CornerRadius = new CornerRadius(Math.Min(22, height / 2));
            var bannerInset = InsetCornerRadius(shell.CornerRadius, 1);
            bevel.CornerRadius = bannerInset; sheen.CornerRadius = bannerInset;
            shell.BorderThickness = new Thickness(messageShowsTrackPreview && settings.Style == SurfaceStyle.Solid
                && !SystemParameters.HighContrast && !messageOpen.IsKeyboardFocusWithin ? 0 : 1);
            bevel.BorderBrush = liquidBanner ? material.BevelGlow : Brushes.Transparent;
            bevel.BorderThickness = new Thickness(liquidBanner ? 3.5 : 0);
            bevel.Visibility = liquidBanner ? Visibility.Visible : Visibility.Collapsed;
            sheen.Background = liquidBanner || messageShowsTrackPreview ? material.Highlight : Brushes.Transparent;
            sheen.BorderBrush = liquidBanner ? material.InnerRim : Brushes.Transparent;
            sheen.BorderThickness = new Thickness(liquidBanner ? 1 : 0);
            sheen.Visibility = liquidBanner || messageShowsTrackPreview ? Visibility.Visible : Visibility.Collapsed;
            shell.ToolTip = null; AutomationProperties.SetName(shell, (messages.Current.AppName ?? "Uygulama") + " bildirimi");
            compact.BeginAnimation(UIElement.OpacityProperty, null); panel.BeginAnimation(UIElement.OpacityProperty, null);
            compact.Opacity = panel.Opacity = 0; compact.IsHitTestVisible = expandedLayout.IsHitTestVisible = false;
            compact.Visibility = panel.Visibility = Visibility.Collapsed;
            trackPreviewTitle.Visibility = Visibility.Collapsed;
            messageView.Visibility = Visibility.Visible; messageView.IsHitTestVisible = true;
            bool resize = motion && fresh && messageShowsTrackPreview;
            double fromWidth = Math.Min(width, shell.Width), fromHeight = Math.Min(height, shell.Height);
            // Multiline notifications are measured at their final size. A single line can trim as the capsule opens.
            if (!motion || !messageShowsTrackPreview || fresh || stateWidth != width || stateHeight != height)
            {
                shell.BeginAnimation(FrameworkElement.WidthProperty, null); shell.BeginAnimation(FrameworkElement.HeightProperty, null);
                shell.Width = width; shell.Height = height;
                if (resize)
                {
                    string key = renderedMessage;
                    var duration = TimeSpan.FromMilliseconds(220);
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    var widthAnim = new DoubleAnimation(fromWidth, width, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                    var heightAnim = new DoubleAnimation(fromHeight, height, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                    heightAnim.Completed += (_, __) =>
                    {
                        if (closed || !messages.Active || !messageShowsTrackPreview || renderedMessage != key) return;
                        shell.BeginAnimation(FrameworkElement.WidthProperty, null);
                        shell.BeginAnimation(FrameworkElement.HeightProperty, null);
                    };
                    Timeline.SetDesiredFrameRate(widthAnim, 60); Timeline.SetDesiredFrameRate(heightAnim, 60);
                    shell.BeginAnimation(FrameworkElement.WidthProperty, widthAnim); shell.BeginAnimation(FrameworkElement.HeightProperty, heightAnim);
                }
            }
            stateWidth = width; stateHeight = height; stateExpanded = expanded;
            stateTrackPreview = messageShowsTrackPreview;
            UpdateRimOverlay(width, height, shell.CornerRadius);
            if (backdrop != null) backdrop.Refresh(true);
            if (!motion)
            {
                messageView.BeginAnimation(UIElement.OpacityProperty, null); messageView.Opacity = 1;
                var previousScale = messageView.RenderTransform as ScaleTransform;
                if (previousScale != null) { previousScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); previousScale.BeginAnimation(ScaleTransform.ScaleYProperty, null); previousScale.ScaleX = previousScale.ScaleY = 1; }
            }
            if (fresh)
            {
                messageView.BeginAnimation(UIElement.OpacityProperty, null); messageView.Opacity = 1;
                var scale = new ScaleTransform(1, 1); messageView.RenderTransform = scale;
                if (motion)
                {
                    var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { FillBehavior = FillBehavior.Stop }; Timeline.SetDesiredFrameRate(fade, 30);
                    string key = renderedMessage;
                    fade.Completed += (_, __) => { if (messages.Active && renderedMessage == key) messageView.BeginAnimation(UIElement.OpacityProperty, null); };
                    messageView.BeginAnimation(UIElement.OpacityProperty, fade);
                    if (!messageShowsTrackPreview)
                    {
                        var grow = new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
                        grow.Completed += (_, __) => { if (ReferenceEquals(messageView.RenderTransform, scale)) { scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); } };
                        Timeline.SetDesiredFrameRate(grow, 30);
                        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                    }
                }
            }
            UpdateLiveVisuals();
        }
        private void HideNotificationView(bool animate, double gap)
        {
            SetNotificationInset(dockEdge == DockEdge.Top ? new Thickness(0, gap, 0, 0) : new Thickness(0, 0, 0, gap),
                animate && SystemParameters.ClientAreaAnimation && !LightMode && (power == null || power.State.RenderAllowed));
            compact.IsHitTestVisible = expandedLayout.IsHitTestVisible = true;
            if (messageView.Visibility != Visibility.Visible) return;
            messageView.IsHitTestVisible = false;
            if (animate && !notificationInline && !expanded && SystemParameters.ClientAreaAnimation && !LightMode)
            {
                if (hidingMessage) return;
                hidingMessage = true;
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)); Timeline.SetDesiredFrameRate(fade, 30);
                fade.Completed += (_, __) => { if (!messages.Active) { hidingMessage = false; messageView.Visibility = Visibility.Collapsed; ClearNotificationContent(); messageView.BeginAnimation(UIElement.OpacityProperty, null); } };
                messageView.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            else { hidingMessage = false; messageView.BeginAnimation(UIElement.OpacityProperty, null); messageView.Opacity = 0; messageView.Visibility = Visibility.Collapsed; ClearNotificationContent(); }
            notificationInline = false;
        }
        private void ClearNotificationContent()
        {
            StopNotificationProgress();
            notificationDragStart = null; notificationDragging = false; notificationTranslation.BeginAnimation(TranslateTransform.XProperty, null); notificationTranslation.X = 0;
            renderedMessage = renderedIconApp = notificationActionNotice = null;
            messageShowsTrackPreview = false;
            notificationIconRevision++;
            messageAppName.Text = messageSender.Text = messageBody.Text = "";
            messageAppName.Visibility = Visibility.Collapsed;
            UpdateNotificationDismissVisibility();
            AutomationProperties.SetHelpText(messageOpen, "");
            messageAppIcon.Source = null; messageAppIcon.Visibility = Visibility.Collapsed; messageIconFallback.Visibility = Visibility.Visible;
        }
        private void DismissNotificationSwipe(double distance)
        {
            string key = notificationDragKey;
            bool motion = SystemParameters.ClientAreaAnimation && !LightMode && (power == null || power.State.RenderAllowed);
            if (!motion) { notificationTranslation.X = 0; if (messages.Active && messages.Current.Key == key) messages.Expire(); return; }
            messageOpen.IsHitTestVisible = false;
            var slide = new DoubleAnimation(distance, Math.Sign(distance) * Math.Max(shell.ActualWidth, 80), TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            var fade = new DoubleAnimation(messageView.Opacity, 0, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop };
            slide.Completed += (_, __) => {
                notificationTranslation.BeginAnimation(TranslateTransform.XProperty, null); notificationTranslation.X = 0;
                messageView.BeginAnimation(UIElement.OpacityProperty, null); messageView.Opacity = 1; messageOpen.IsHitTestVisible = true;
                if (messages.Active && messages.Current.Key == key) messages.Expire();
            };
            Timeline.SetDesiredFrameRate(slide, 30); Timeline.SetDesiredFrameRate(fade, 30);
            notificationTranslation.BeginAnimation(TranslateTransform.XProperty, slide); messageView.BeginAnimation(UIElement.OpacityProperty, fade);
        }
        private void SetNotificationInset(Thickness target, bool animate)
        {
            if (notificationInset == target && animate) return;
            Thickness current = shell.Margin;
            notificationInset = target;
            int revision = ++notificationInsetRevision;
            shell.BeginAnimation(FrameworkElement.MarginProperty, null); shell.Margin = target;
            if (!animate || current == target) return;
            var inset = new ThicknessAnimation(current, target, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            inset.Completed += (_, __) => { if (revision == notificationInsetRevision) shell.BeginAnimation(FrameworkElement.MarginProperty, null); };
            Timeline.SetDesiredFrameRate(inset, 30); shell.BeginAnimation(FrameworkElement.MarginProperty, inset);
        }
        private void PreviewNotification()
        {
            if (closed || !MessageContextAllowed) { ShowSettingsNotice("Bildirim şu an gizleme tercihleriniz nedeniyle gösterilemiyor."); return; }
            CloseSettings();
            if (closed || !MessageAllowed) { ShowSettingsNotice("Bildirim şu an gizleme tercihleriniz nedeniyle gösterilemiyor."); return; }
            messages.Cancel(false);
            messages.Offer(new AppMessage { Key = "sample:" + Guid.NewGuid(), AppName = "Morf", Sender = "Yeni bildirim", Body = "Bildirimler burada görünür.", Created = DateTimeOffset.UtcNow, Sample = true }, true);
        }
        private async Task OpenNotificationAsync()
        {
            if (!messages.Active || openingMessage) return;
            if (messages.Current.Sample) { messages.Cancel(); return; }
            string selected = messages.Current.Key;
            openingMessage = true;
            try
            {
                messages.Hold();
                PauseNotificationProgress();
                string result = await applicationLauncher.OpenNotificationAppAsync(messages.Current.AppId, messages.Current.AppName);
                if (!closed)
                {
                    ShowSettingsNotice(result);
                    if (messages.Active && messages.Current.Key == selected)
                    {
                        if (result.Contains("iletildi")) messages.Cancel();
                        else { notificationActionNotice = "Windows bildirim merkezinden açabilirsiniz."; UpdateState(false); }
                    }
                }
            }
            finally { openingMessage = false; if (!closed && messages.Active && !IsPointerOverIsland) { messages.Release(); ResumeNotificationProgress(); } }
        }
        private async Task UpdateNotificationIconAsync(string appId, bool showContent)
        {
            appId = appId ?? "";
            if (!showContent)
            {
                notificationIconRevision++; renderedIconApp = null;
                messageAppIcon.Source = null;
                messageAppIcon.Visibility = Visibility.Collapsed;
                messageIconFallback.Visibility = Visibility.Visible;
                return;
            }
            if (renderedIconApp == appId) return;
            int revision = ++notificationIconRevision;
            renderedIconApp = appId; messageAppIcon.Source = null; messageAppIcon.Visibility = Visibility.Collapsed; messageIconFallback.Visibility = Visibility.Visible;
            try
            {
                var bitmap = await MediaAppIcon.GetAsync(appId);
                if (closed || revision != notificationIconRevision || renderedIconApp != appId || !messages.Active || (messages.Current.AppId ?? "") != appId || bitmap == null) return;
                messageAppIcon.Source = bitmap; messageAppIcon.Visibility = Visibility.Visible; messageIconFallback.Visibility = Visibility.Collapsed;
            }
            catch { /* An unavailable app icon retains the static bell. */ }
        }
        private async Task ConnectNotificationsAsync(bool request)
        {
            if (request && bannerRouting != null) bannerRouting.Retry();
            await appNotifications.RefreshAsync(request);
            if (settingsWindow != null) settingsWindow.RefreshRuntimeStatus();
        }
        private void OpenWindowsNotificationSettings() { OpenWindowsNotificationSettings(false); }
        private void OpenWindowsNotificationSettings(bool access)
        {
            try { using (var process = Process.Start(new ProcessStartInfo(access ? "ms-settings:privacy-notifications" : "ms-settings:notifications") { UseShellExecute = true })) { } }
            catch { ShowSettingsNotice("Windows bildirim ayarları açılamadı."); }
        }
        private void OfferNotification(AppMessage message)
        {
            pendingNotification = null;
            if (!settings.WindowsNotifications || message == null || !MessageContextAllowed) return;
            if (SourceRules.Parse(settings.NotificationRules).Get(message.AppId) == 2) return;
            if (bannerRouting != null && !bannerRouting.CanPresent(message.AppId)) return;
            if (MatchesCurrentMedia(message))
            {
                if (expanded || lastMediaPreviewIdentity == media.TrackIdentity) return;
                message.MediaTrackIdentity = media.TrackIdentity;
            }
            if (MessageAllowed) messages.Offer(message, true);
            else if (SettingsOpen && DateTimeOffset.UtcNow - message.Created <= TimeSpan.FromSeconds(10)) pendingNotification = message;
        }
        internal void FlushPendingNotification()
        {
            var pending = pendingNotification; pendingNotification = null;
            if (settings.WindowsNotifications && MessageAllowed && pending != null && SourceRules.Parse(settings.NotificationRules).Get(pending.AppId) != 2
                && (bannerRouting == null || bannerRouting.CanPresent(pending.AppId))
                && !(MatchesCurrentMedia(pending) && (expanded || lastMediaPreviewIdentity == media.TrackIdentity))) messages.Offer(pending, true);
        }
        private bool MatchesCurrentMedia(AppMessage message)
        {
            return MediaNotification.Matches(message, media.SourceId,
                media.Title, media.Artist, media.Album, media.TrackIdentity);
        }
        private bool IsMediaNotification(AppMessage message)
        {
            return message != null && (message.MediaTrackIdentity != null || MatchesCurrentMedia(message));
        }
        private void UpdateNotificationRouting()
        {
            if (bannerRouting == null || appNotifications == null) return;
            if (routingMasterPreference != settings.WindowsNotifications) { routingMasterPreference = settings.WindowsNotifications; bannerRouting.Retry(); }
            bool allowed = settings.WindowsNotifications && appNotifications.ReadingReady && !closed && mixerWindow == null && !AudioOutputsOpen && IsVisible && !temporaryHide.Active && !Suppressed
                && (placement == null || (placement.OnCurrentDesktop && !(settings.HideInFullscreen && !placement.RuleShown && placement.Fullscreen)))
                && (power == null || power.State.RenderAllowed) && (!settings.RespectQuietState || NotificationPolicy.AllowsPeek());
            bannerRouting.SetEnabled(allowed);
        }
        private string NotificationRuntimeStatus()
        {
            return settings.WindowsNotifications && appNotifications.ReadingReady && bannerRouting != null ? bannerRouting.Status : appNotifications.Status;
        }
        private sealed class NotificationTextBrush : IValueConverter
        {
            internal static readonly NotificationTextBrush Instance = new NotificationTextBrush();
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                if (!(value is Color)) return DependencyProperty.UnsetValue;
                var brush = new SolidColorBrush((Color)value); brush.Freeze(); return brush;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
        }
    }
}
