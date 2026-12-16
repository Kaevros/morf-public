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
        private const double NotificationIconSize = 22;
        private const double NotificationIconGap = 8;
        private const double NotificationTitleLineHeight = 16;
        private const double NotificationBodyLineHeight = 15;
        private AppNotificationListener appNotifications;
        private NotificationBannerRouting bannerRouting;
        private bool routingMasterPreference;
        private AppMessagePeek messages;
        private AppMessage pendingNotification;
        private Grid messageView;
        private Button messageOpen, messageDismiss;
        private TextBlock messageSender, messageBody;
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
        private Grid messageTrackMark;
        private Image messageTrackArtwork;
        private FrameworkElement messageTrackGlyph;
        private StackPanel messageTrackWave;
        private Border[] messageTrackBars;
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
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.RenderTransform = notificationTranslation;
            messageIcon = new Grid { Width = NotificationIconSize, Height = NotificationIconSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, NotificationIconGap, 0) };
            messageIconFallback = SourceIcon(null, "M 4 11 L 4 6 A 4 4 0 0 1 12 6 L 12 11 L 14 13 L 2 13 Z M 6 15 L 10 15", 16);
            messageAppIcon = new Image { Width = NotificationIconSize, Height = NotificationIconSize, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
            RenderOptions.SetBitmapScalingMode(messageAppIcon, BitmapScalingMode.HighQuality); RoundImage(messageAppIcon, 7);
            messageIcon.Children.Add(messageIconFallback); messageIcon.Children.Add(messageAppIcon); content.Children.Add(messageIcon);
            messageTrackMark = CreateTrackPreviewArtwork(out messageTrackArtwork, out messageTrackGlyph);
            messageTrackMark.Visibility = Visibility.Collapsed;
            content.Children.Add(messageTrackMark);
            var labels = new Grid { VerticalAlignment = VerticalAlignment.Center };
            labels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            labels.RowDefinitions.Add(new RowDefinition());
            messageSender = Label("", TrackPreviewFontSize, ThemePalette.Text, true);
            messageSender.LineHeight = NotificationTitleLineHeight;
            messageSender.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            messageSender.Margin = new Thickness(0, 0, 14, 0);
            messageBody = Label("", 11, Muted); messageBody.TextWrapping = TextWrapping.Wrap; messageBody.TextTrimming = TextTrimming.None;
            messageBody.LineHeight = NotificationBodyLineHeight;
            messageBody.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            // Give text runs a new brush on palette changes so their cached glyphs also refresh.
            messageSender.SetBinding(TextBlock.ForegroundProperty, new Binding("Color") { Source = ThemePalette.Text, Converter = NotificationTextBrush.Instance });
            messageBody.SetBinding(TextBlock.ForegroundProperty, new Binding("Color") { Source = Muted, Converter = NotificationTextBrush.Instance });
            labels.Children.Add(messageSender);
            messageScroll = new ScrollViewer { Content = messageBody, Margin = new Thickness(0, 1, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            AutomationProperties.SetName(messageScroll, "Bildirim içeriği");
            Grid.SetRow(messageScroll, 1); labels.Children.Add(messageScroll);
            Grid.SetColumn(labels, 1); content.Children.Add(labels);
            messageTrackWave = CreateTrackPreviewWave(out messageTrackBars);
            messageTrackWave.Visibility = Visibility.Collapsed;
            Grid.SetColumn(messageTrackWave, 2);
            content.Children.Add(messageTrackWave);
            // A single interactive surface: no nested button background, hover card or tooltip.
            messageOpen = new Button { Content = content, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 7, 10, 8), Cursor = System.Windows.Input.Cursors.Hand,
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
            dismissGlyph.Width = dismissGlyph.Height = 8;
            messageDismiss = CreateCustomButton(dismissGlyph, () => { if (messages.Active) messages.Expire(); },
                "Bildirimi kapat", "Bildirimi kapat", 20, 20, subtle: true);
            messageDismiss.HorizontalAlignment = HorizontalAlignment.Right;
            messageDismiss.VerticalAlignment = VerticalAlignment.Top;
            messageDismiss.Margin = new Thickness(0, 2, 3, 0);
            messageDismiss.Opacity = 0;
            messageDismiss.IsHitTestVisible = false;
            messageDismiss.IsKeyboardFocusWithinChanged += (_, __) => UpdateNotificationDismissVisibility();
            messageView.MouseEnter += (_, __) => UpdateNotificationDismissVisibility();
            messageView.MouseLeave += (_, __) => UpdateNotificationDismissVisibility();
            messageView.Children.Add(messageDismiss);

            messageProgressScale = new ScaleTransform(1, 1);
            messageProgressFill = new Border
            {
                Height = 1.5,
                CornerRadius = new CornerRadius(0.75),
                Background = Accent,
                Opacity = 0.36,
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
            bool screenshot = showContent && messages.Current.IsScreenshotCapture;
            messageSender.Text = screenshot ? "Ekran görüntüsü" : messages.Current.DisplayTitle(showContent);
            messageBody.Text = showContent && !screenshot ? messages.Current.DisplayBody(true) : "";
            if (string.Equals(messageSender.Text, messageBody.Text, StringComparison.OrdinalIgnoreCase)) messageBody.Text = "";
            bool matchedMedia = MatchesCurrentMedia(messages.Current);
            if (matchedMedia)
            {
                messages.Current.MediaTrackIdentity = media.TrackIdentity;
                lastMediaPreviewIdentity = media.TrackIdentity;
            }
            bool mediaContent = showContent && matchedMedia && MediaPreviewAllowed;
            bool layoutChanged = messageShowsTrackPreview != mediaContent;
            messageShowsTrackPreview = mediaContent;
            messageIcon.Visibility = mediaContent ? Visibility.Collapsed : Visibility.Visible;
            messageTrackMark.Visibility = mediaContent ? Visibility.Visible : Visibility.Collapsed;
            messageTrackWave.Visibility = mediaContent ? Visibility.Visible : Visibility.Collapsed;
            UpdateTrackPreviewArtwork(messageTrackArtwork, messageTrackGlyph, mediaContent);
            messageOpen.Padding = mediaContent ? new Thickness(9, 0, 11, 0) : new Thickness(10, 6, 10, 6);
            messageSender.Margin = mediaContent ? new Thickness(0) : new Thickness(0, 0, 14, 0);
            if (mediaContent)
            {
                string artist = TrackPreviewArtistText();
                messageSender.Text = TrackPreviewText(media.Title);
                messageSender.FontSize = artist.Length > 0 ? 11.5 : 12.5;
                messageSender.LineHeight = 14;
                messageBody.Text = artist;
                messageBody.FontSize = 10;
                messageBody.LineHeight = 12;
                messageBody.TextWrapping = TextWrapping.NoWrap;
                messageBody.TextTrimming = TextTrimming.CharacterEllipsis;
                messageScroll.Margin = new Thickness(0);
                messageScroll.MaxHeight = 12;
                messageScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                UpdateEqualizerColor();
            }
            else
            {
                messageSender.FontSize = 12;
                messageSender.LineHeight = NotificationTitleLineHeight;
                messageBody.FontSize = 11;
                messageBody.LineHeight = NotificationBodyLineHeight;
                messageBody.TextWrapping = TextWrapping.Wrap;
                messageBody.TextTrimming = TextTrimming.None;
                messageScroll.Margin = new Thickness(0, 1, 0, 0);
            }
            if (!mediaContent && !string.IsNullOrEmpty(notificationActionNotice)) messageBody.Text = notificationActionNotice;
            messageScroll.Visibility = string.IsNullOrWhiteSpace(messageBody.Text) ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(messageOpen, messages.Current.Sample ? "Örnek bildirimi kapat" : appName + " · " + messageSender.Text);
            AutomationProperties.SetHelpText(messageOpen, messageBody.Text + (AppMessage.IsWhatsApp(messages.Current.AppId)
                ? "\nWhatsApp'ı açar; sohbet uygulama içinden seçilir." : ""));
            Task iconUpdate = UpdateNotificationIconAsync(messages.Current, showContent && !mediaContent);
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
            bool hasBody = messageScroll.Visibility == Visibility.Visible;
            double bodyGap = hasBody ? messageScroll.Margin.Top : 0;
            if (hasBody) messageBody.Measure(availableText);
            double bodyLines = Math.Max(0, Math.Floor((heightLimit - verticalInsets - NotificationTitleLineHeight - bodyGap) / NotificationBodyLineHeight));
            messageScroll.MaxHeight = Math.Min(2, bodyLines) * NotificationBodyLineHeight;
            bool overflow = hasBody && messageBody.DesiredSize.Height > messageScroll.MaxHeight;
            // Keep the reading area compact while preserving the full text for scrolling and accessibility.
            messageScroll.VerticalScrollBarVisibility = overflow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            messageScroll.Focusable = overflow && bodyLines > 0;
            messageOpen.InvalidateMeasure();
            messageView.InvalidateMeasure();
            messageView.Measure(new Size(width, double.PositiveInfinity));
            return Math.Min(heightLimit, Math.Ceiling(messageView.DesiredSize.Height));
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
                messageSender.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double contentWidth = messageSender.DesiredSize.Width;
                if (messageScroll.Visibility == Visibility.Visible)
                {
                    messageBody.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    contentWidth = Math.Max(contentWidth, messageBody.DesiredSize.Width);
                }
                // Leave room for the shell outline, dismiss clearance and text rounding at fractional display scales.
                double horizontalInsets = messageOpen.Padding.Left + messageOpen.Padding.Right + NotificationIconSize + NotificationIconGap + 14 + 8;
                width = Math.Min(Math.Min(available.Width, HostWidth), Math.Max(160, Math.Min(288, Math.Ceiling(contentWidth + horizontalInsets))));
                gap = Math.Min(8, Math.Max(0, available.Height - 64));
                double maxHeight = Math.Max(1, available.Height - gap);
                height = Math.Min(maxHeight, MeasureNotificationHeight(Math.Max(1, width - 2), Math.Max(1, maxHeight - 2)) + 2);
            }
            SetNotificationInset(dockEdge == DockEdge.Top ? new Thickness(0, gap, 0, 0) : new Thickness(0, 0, 0, gap), motion);
            bool liquidBanner = settings.Style == SurfaceStyle.LiquidGlass && !SystemParameters.HighContrast;
            bool attachedTrackCapsule = messageShowsTrackPreview && !FloatingMode;
            shell.Background = material.Background;
            shell.BorderBrush = messageShowsTrackPreview && !messageOpen.IsKeyboardFocusWithin ? material.Edge : NotificationOutline;
            shell.Opacity = 1;
            shell.CornerRadius = attachedTrackCapsule ? DockLayout.Corners(dockEdge, 18) : new CornerRadius(Math.Min(20, height / 2));
            var bannerInset = InsetCornerRadius(shell.CornerRadius, 1);
            bevel.CornerRadius = bannerInset; sheen.CornerRadius = bannerInset;
            shell.BorderThickness = attachedTrackCapsule && !messageOpen.IsKeyboardFocusWithin
                ? DockLayout.Outline(dockEdge)
                : new Thickness(messageShowsTrackPreview && settings.Style == SurfaceStyle.Solid
                    && !SystemParameters.HighContrast && !messageOpen.IsKeyboardFocusWithin ? 0 : 1);
            bevel.BorderBrush = liquidBanner ? material.BevelGlow : Brushes.Transparent;
            bevel.BorderThickness = !liquidBanner ? new Thickness(0)
                : (attachedTrackCapsule ? new Thickness(3.5, dockEdge == DockEdge.Top ? 0 : 3.5, 3.5, dockEdge == DockEdge.Bottom ? 0 : 3.5) : new Thickness(3.5));
            bevel.Visibility = liquidBanner ? Visibility.Visible : Visibility.Collapsed;
            sheen.Background = liquidBanner || messageShowsTrackPreview ? material.Highlight : Brushes.Transparent;
            sheen.BorderBrush = liquidBanner ? material.InnerRim : Brushes.Transparent;
            sheen.BorderThickness = new Thickness(liquidBanner ? 1 : 0);
            sheen.Visibility = liquidBanner || messageShowsTrackPreview ? Visibility.Visible : Visibility.Collapsed;
            shell.ToolTip = null; AutomationProperties.SetName(shell, (messages.Current.AppName ?? "Uygulama") + " bildirimi");
            compact.BeginAnimation(UIElement.OpacityProperty, null); panel.BeginAnimation(UIElement.OpacityProperty, null);
            compact.Opacity = panel.Opacity = 0; compact.IsHitTestVisible = expandedLayout.IsHitTestVisible = false;
            compact.Visibility = panel.Visibility = Visibility.Collapsed;
            trackPreviewContent.Visibility = Visibility.Collapsed;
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
            messageSender.Text = messageBody.Text = "";
            messageTrackMark.Visibility = Visibility.Collapsed;
            messageTrackWave.Visibility = Visibility.Collapsed;
            UpdateTrackPreviewArtwork(messageTrackArtwork, messageTrackGlyph, false);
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
        private async Task UpdateNotificationIconAsync(AppMessage message, bool showContent)
        {
            string appId = message == null ? "" : (message.AppId ?? "");
            if (!showContent)
            {
                notificationIconRevision++; renderedIconApp = null;
                messageAppIcon.Source = null;
                messageAppIcon.Visibility = Visibility.Collapsed;
                messageIconFallback.Visibility = Visibility.Visible;
                return;
            }
            string cacheKey = appId + (message != null && message.DisplayInfo != null ? "|live" : "");
            if (renderedIconApp == cacheKey) return;
            int revision = ++notificationIconRevision;
            renderedIconApp = cacheKey; messageAppIcon.Source = null; messageAppIcon.Visibility = Visibility.Collapsed; messageIconFallback.Visibility = Visibility.Visible;
            try
            {
                var bitmap = message != null ? await MediaAppIcon.GetNotificationAsync(message) : await MediaAppIcon.GetAsync(appId);
                if (closed || revision != notificationIconRevision || renderedIconApp != cacheKey || !messages.Active || (messages.Current.AppId ?? "") != appId || bitmap == null) return;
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
                if (!MediaPreviewAllowed || lastMediaPreviewIdentity == media.TrackIdentity) return;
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
                && (!IsMediaNotification(pending) || (MediaPreviewAllowed && pending.MediaTrackIdentity == media.TrackIdentity
                    && lastMediaPreviewIdentity != media.TrackIdentity))) messages.Offer(pending, true);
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
