using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Comp = Windows.UI.Composition;

namespace Widgates
{
    // Hardware-accelerated live Windows.UI.Composition HostBackdropBrush surface
    // positioned behind an AllowsTransparency WPF border without intercepting input or focus.
    internal sealed class GlassBackdrop : IDisposable
    {
        private const int GwlExStyle = -20;
        private const int WsPopup = unchecked((int)0x80000000);
        private const int WsExTransparent = 0x00000020;
        private const int WsExToolWindow = 0x00000080;
        private const int WsExTopmost = 0x00000008;
        private const int WsExNoRedirectionBitmap = 0x00200000;
        private const int WsExNoActivate = 0x08000000;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpShowWindow = 0x0040;
        private const uint SwpHideWindow = 0x0080;
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoZOrder = 0x0004;
        private const int WmWindowPosChanged = 0x0047;
        private const int DwmwaExcludedFromPeek = 12;
        private const int DwmwaUseHostBackdropBrush = 17;
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwaSystemBackdropType = 38;
        private static readonly IntPtr HwndTopmost = new IntPtr(-1);
        private static readonly IntPtr HwndNoTopmost = new IntPtr(-2);

        [ThreadStatic] private static IntPtr dispatcherQueueController;
        [ThreadStatic] private static Comp.Compositor sharedCompositor;
        [ThreadStatic] private static bool compositionUnavailable;
        internal static bool IsUnavailable { get { return compositionUnavailable; } }

        private readonly Window ownerWindow;
        private readonly Border targetBorder;
        private readonly Func<bool> shouldShow;
        private readonly Func<float> blurOpacityProvider;
        private HwndSource ownerSource;
        private IntPtr ownerHwnd;
        private HwndSource backdropSource;
        private IntPtr backdropHwnd;
        private Comp.Desktop.DesktopWindowTarget target;
        private Comp.ContainerVisual rootVisual;
        private Comp.SpriteVisual backdropVisual;
        private Comp.CompositionRoundedRectangleGeometry clipGeometry;
        private Comp.CompositionBackdropBrush backdropBrush;
        private bool visible;
        private bool disposed;
        private bool syncing;
        private int lastX, lastY, lastW, lastH;
        private float lastTopR = -1, lastBottomR = -1, lastBlurOpacity = -1;
        private bool lastTopmost;

        private GlassBackdrop(Window window, Border border, Func<bool> shouldShow, Func<float> blurOpacityProvider)
        {
            ownerWindow = window;
            targetBorder = border;
            this.shouldShow = shouldShow;
            this.blurOpacityProvider = blurOpacityProvider ?? (() => ThemePalette.BackdropBlurIntensity);
            ownerWindow.SourceInitialized += OnOwnerSourceInitialized;
            ownerWindow.LocationChanged += OnOwnerMoved;
            ownerWindow.SizeChanged += OnOwnerSized;
            ownerWindow.IsVisibleChanged += OnOwnerVisibilityChanged;
            ownerWindow.Activated += OnOwnerActivated;
            ownerWindow.Closed += OnOwnerClosed;
            targetBorder.LayoutUpdated += OnLayoutUpdated;
            targetBorder.SizeChanged += OnTargetSizeChanged;
            if (new WindowInteropHelper(ownerWindow).Handle != IntPtr.Zero)
                AttachOwnerHook();
        }

        private GlassBackdrop(HwndSource popupSource, Border border, Func<bool> shouldShow, Func<float> blurOpacityProvider)
        {
            ownerSource = popupSource;
            ownerHwnd = popupSource.Handle;
            targetBorder = border;
            this.shouldShow = shouldShow;
            this.blurOpacityProvider = blurOpacityProvider ?? (() => ThemePalette.BackdropBlurIntensity);
            ownerSource.AddHook(OwnerWndProc);
            targetBorder.LayoutUpdated += OnLayoutUpdated;
            targetBorder.SizeChanged += OnTargetSizeChanged;
        }

        internal static GlassBackdrop Attach(Window window, Border border, Func<bool> shouldShow, Func<float> blurOpacityProvider = null)
        {
            return new GlassBackdrop(window, border, shouldShow, blurOpacityProvider);
        }

        internal static GlassBackdrop AttachPopupSurface(HwndSource source, Border border, Func<bool> shouldShow, Func<float> blurOpacityProvider = null)
        {
            var backdrop = new GlassBackdrop(source, border, shouldShow, blurOpacityProvider);
            backdrop.Sync(true);
            return backdrop;
        }

        internal static void AttachPopup(Popup popup, Border border, Func<bool> shouldShow, Func<float> blurOpacityProvider = null)
        {
            GlassBackdrop active = null;
            popup.Opened += (_, __) =>
            {
                if (active != null) { active.Dispose(); active = null; }
                if (!shouldShow() || SystemParameters.HighContrast) return;
                var source = PresentationSource.FromVisual(border) as HwndSource;
                if (source == null || source.Handle == IntPtr.Zero) return;
                active = new GlassBackdrop(source, border, shouldShow, blurOpacityProvider);
                active.Sync(true);
            };
            popup.Closed += (_, __) =>
            {
                if (active != null) { active.Dispose(); active = null; }
            };
        }

        internal static void AttachMenu(ContextMenu menu, Func<bool> shouldShow, Func<float> blurOpacityProvider = null)
        {
            GlassBackdrop active = null;
            menu.Opened += (_, __) =>
            {
                if (active != null) { active.Dispose(); active = null; }
                if (!shouldShow() || SystemParameters.HighContrast) return;
                var border = FindVisualBorder(menu);
                var source = PresentationSource.FromVisual(border ?? (Visual)menu) as HwndSource;
                if (border == null || source == null || source.Handle == IntPtr.Zero) return;
                active = new GlassBackdrop(source, border, shouldShow, blurOpacityProvider);
                active.Sync(true);
            };
            menu.Closed += (_, __) =>
            {
                if (active != null) { active.Dispose(); active = null; }
            };
        }

        internal void Refresh(bool forceZOrder = false)
        {
            Sync(forceZOrder);
        }

        internal void ReassertDesktop()
        {
            if (disposed || backdropHwnd == IntPtr.Zero || !visible) return;
            SetWindowPos(backdropHwnd, IntPtr.Zero, 0, 0, 0, 0, SwpHideWindow | SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate);
            visible = false;
            Sync(true);
        }

        private void OnOwnerSourceInitialized(object sender, EventArgs e)
        {
            AttachOwnerHook();
            Sync(true);
        }

        private void AttachOwnerHook()
        {
            if (disposed || ownerWindow == null || ownerSource != null) return;
            ownerHwnd = new WindowInteropHelper(ownerWindow).Handle;
            if (ownerHwnd == IntPtr.Zero) return;
            ownerSource = HwndSource.FromHwnd(ownerHwnd);
            if (ownerSource != null) ownerSource.AddHook(OwnerWndProc);
        }

        private void OnOwnerMoved(object sender, EventArgs e) { Sync(false); }
        private void OnOwnerSized(object sender, SizeChangedEventArgs e) { Sync(false); }
        private void OnOwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) { Sync(true); }
        private void OnOwnerActivated(object sender, EventArgs e) { Sync(true); }
        private void OnTargetSizeChanged(object sender, SizeChangedEventArgs e) { Sync(false); }
        private void OnLayoutUpdated(object sender, EventArgs e) { Sync(false); }
        private void OnOwnerClosed(object sender, EventArgs e) { Dispose(); }

        private IntPtr OwnerWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmWindowPosChanged && !disposed)
                Sync(true);
            return IntPtr.Zero;
        }

        private void Sync(bool forceZOrder)
        {
            if (disposed || syncing) return;
            syncing = true;
            try
            {
                if (!CanDisplay())
                {
                    HideBackdrop();
                    return;
                }
                float blurOpacity = blurOpacityProvider();
                if (blurOpacity <= 0.01f)
                {
                    HideBackdrop();
                    return;
                }
                if (ownerHwnd == IntPtr.Zero)
                {
                    AttachOwnerHook();
                    if (ownerHwnd == IntPtr.Zero) { HideBackdrop(); return; }
                }
                if (!EnsureBackdrop())
                {
                    HideBackdrop();
                    return;
                }

                Point topLeft;
                Point bottomRight;
                try
                {
                    topLeft = targetBorder.PointToScreen(new Point(0, 0));
                    bottomRight = targetBorder.PointToScreen(new Point(targetBorder.ActualWidth, targetBorder.ActualHeight));
                }
                catch (InvalidOperationException)
                {
                    HideBackdrop();
                    return;
                }

                int x = (int)Math.Round(topLeft.X);
                int y = (int)Math.Round(topLeft.Y);
                int w = (int)Math.Round(bottomRight.X) - x;
                int h = (int)Math.Round(bottomRight.Y) - y;
                if (w < 4 || h < 4)
                {
                    HideBackdrop();
                    return;
                }

                var source = ownerSource ?? PresentationSource.FromVisual(targetBorder) as HwndSource;
                double scaleX = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M11 : 1.0;
                double scaleY = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M22 : 1.0;
                double scale = Math.Max(0.5, (scaleX + scaleY) * 0.5);

                CornerRadius cr = targetBorder.CornerRadius;
                float topR = (float)Math.Min(Math.Min(w, h) * 0.5, Math.Max(cr.TopLeft, cr.TopRight) * scale);
                float bottomR = (float)Math.Min(Math.Min(w, h) * 0.5, Math.Max(cr.BottomLeft, cr.BottomRight) * scale);

                bool ownerTopmost = (GetWindowLong(ownerHwnd, GwlExStyle) & WsExTopmost) != 0;
                bool boundsChanged = !visible || x != lastX || y != lastY || w != lastW || h != lastH;
                bool shapeChanged = boundsChanged || Math.Abs(topR - lastTopR) > 0.25f || Math.Abs(bottomR - lastBottomR) > 0.25f;
                bool bandChanged = ownerTopmost != lastTopmost;

                if (shapeChanged)
                {
                    UpdateVisualShape(w, h, topR, bottomR);
                    lastTopR = topR;
                    lastBottomR = bottomR;
                }
                if (backdropVisual != null && Math.Abs(blurOpacity - lastBlurOpacity) > 0.005f)
                {
                    backdropVisual.Opacity = blurOpacity;
                    lastBlurOpacity = blurOpacity;
                }

                if (boundsChanged || forceZOrder || bandChanged)
                {
                    if (bandChanged || !visible)
                    {
                        SetWindowPos(backdropHwnd, ownerTopmost ? HwndTopmost : HwndNoTopmost, x, y, w, h, SwpNoActivate | SwpNoMove | SwpNoSize);
                        lastTopmost = ownerTopmost;
                    }
                    uint flags = SwpNoActivate | (visible ? 0u : SwpShowWindow);
                    if (!boundsChanged) flags |= SwpNoMove | SwpNoSize;
                    SetWindowPos(backdropHwnd, ownerHwnd, x, y, w, h, flags);
                    lastX = x; lastY = y; lastW = w; lastH = h;
                    visible = true;
                }
            }
            catch (Exception)
            {
                HideBackdrop();
            }
            finally
            {
                syncing = false;
            }
        }

        private bool CanDisplay()
        {
            if (compositionUnavailable || SystemParameters.HighContrast) return false;
            if (shouldShow != null && !shouldShow()) return false;
            if (targetBorder == null || !targetBorder.IsVisible || targetBorder.ActualWidth < 4 || targetBorder.ActualHeight < 4) return false;
            if (targetBorder.Opacity <= 0.05) return false;
            if (ownerWindow != null)
            {
                if (!ownerWindow.IsVisible || ownerWindow.WindowState == WindowState.Minimized || ownerWindow.Opacity <= 0.05)
                    return false;
            }
            return true;
        }

        private void UpdateVisualShape(int w, int h, float topR, float bottomR)
        {
            if (rootVisual == null || backdropVisual == null || clipGeometry == null) return;
            rootVisual.Size = new Vector2(w, h);
            if (topR <= 0.5f && bottomR > 0.5f)
            {
                // Top-docked: extend rounded rect upward beyond container clip so top edge stays flat.
                backdropVisual.Offset = new Vector3(0, -bottomR, 0);
                backdropVisual.Size = new Vector2(w, h + bottomR);
                clipGeometry.Size = new Vector2(w, h + bottomR);
                clipGeometry.CornerRadius = new Vector2(bottomR, bottomR);
            }
            else if (bottomR <= 0.5f && topR > 0.5f)
            {
                // Bottom-docked: extend rounded rect downward beyond container clip so bottom edge stays flat.
                backdropVisual.Offset = Vector3.Zero;
                backdropVisual.Size = new Vector2(w, h + topR);
                clipGeometry.Size = new Vector2(w, h + topR);
                clipGeometry.CornerRadius = new Vector2(topR, topR);
            }
            else
            {
                float r = Math.Max(topR, bottomR);
                backdropVisual.Offset = Vector3.Zero;
                backdropVisual.Size = new Vector2(w, h);
                clipGeometry.Size = new Vector2(w, h);
                clipGeometry.CornerRadius = new Vector2(r, r);
            }
        }

        private bool EnsureBackdrop()
        {
            if (backdropHwnd != IntPtr.Zero && target != null) return true;
            if (compositionUnavailable) return false;
            try
            {
                var compositor = EnsureCompositor();
                if (compositor == null) return false;

                var parameters = new HwndSourceParameters("MorfGlassBackdrop")
                {
                    WindowStyle = WsPopup,
                    ExtendedWindowStyle = WsExTransparent | WsExNoActivate | WsExToolWindow | WsExNoRedirectionBitmap,
                    Width = 1,
                    Height = 1,
                    PositionX = -32000,
                    PositionY = -32000,
                    UsesPerPixelOpacity = false
                };
                backdropSource = new HwndSource(parameters);
                backdropHwnd = backdropSource.Handle;
                if (backdropHwnd == IntPtr.Zero) return false;
                if (backdropSource.CompositionTarget != null)
                    backdropSource.CompositionTarget.BackgroundColor = Colors.Transparent;

                var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                DwmExtendFrameIntoClientArea(backdropHwnd, ref margins);
                int one = 1;
                DwmSetWindowAttribute(backdropHwnd, DwmwaUseHostBackdropBrush, ref one, 4);
                DwmSetWindowAttribute(backdropHwnd, DwmwaSystemBackdropType, ref one, 4);
                DwmSetWindowAttribute(backdropHwnd, DwmwaWindowCornerPreference, ref one, 4);
                DwmSetWindowAttribute(backdropHwnd, DwmwaExcludedFromPeek, ref one, 4);

                target = CreateDesktopTarget(compositor, backdropHwnd);
                if (target == null)
                {
                    ReleaseBackdropObjects();
                    compositionUnavailable = true;
                    return false;
                }

                backdropBrush = compositor.CreateHostBackdropBrush();
                rootVisual = compositor.CreateContainerVisual();
                rootVisual.Clip = compositor.CreateInsetClip(0, 0, 0, 0);
                backdropVisual = compositor.CreateSpriteVisual();
                backdropVisual.Brush = backdropBrush;
                backdropVisual.Opacity = blurOpacityProvider();
                lastBlurOpacity = backdropVisual.Opacity;
                clipGeometry = compositor.CreateRoundedRectangleGeometry();
                backdropVisual.Clip = compositor.CreateGeometricClip(clipGeometry);
                rootVisual.Children.InsertAtTop(backdropVisual);
                target.Root = rootVisual;
                return true;
            }
            catch (Exception)
            {
                ReleaseBackdropObjects();
                compositionUnavailable = true;
                return false;
            }
        }

        private static Comp.Compositor EnsureCompositor()
        {
            if (sharedCompositor != null) return sharedCompositor;
            if (compositionUnavailable) return null;
            try
            {
                if (dispatcherQueueController == IntPtr.Zero)
                {
                    var options = new DispatcherQueueOptions
                    {
                        Size = Marshal.SizeOf(typeof(DispatcherQueueOptions)),
                        ThreadType = 2,
                        ApartmentType = 0
                    };
                    CreateDispatcherQueueController(options, out dispatcherQueueController);
                }
                sharedCompositor = new Comp.Compositor();
                return sharedCompositor;
            }
            catch (Exception)
            {
                compositionUnavailable = true;
                return null;
            }
        }

        private static Comp.Desktop.DesktopWindowTarget CreateDesktopTarget(Comp.Compositor compositor, IntPtr hwnd)
        {
#if INBOX_PREVIEW
            var interop = (ICompositorDesktopInterop)(object)compositor;
            IntPtr targetPtr;
            int hr = interop.CreateDesktopWindowTarget(hwnd, false, out targetPtr);
            if (hr != 0 || targetPtr == IntPtr.Zero) return null;
            try
            {
                return (Comp.Desktop.DesktopWindowTarget)Marshal.GetObjectForIUnknown(targetPtr);
            }
            finally
            {
                Marshal.Release(targetPtr);
            }
#else
            IntPtr nativePtr = ((WinRT.IWinRTObject)compositor).NativeObject.ThisPtr;
            object rcw = Marshal.GetObjectForIUnknown(nativePtr);
            try
            {
                var interop = (ICompositorDesktopInterop)rcw;
                IntPtr targetPtr;
                int hr = interop.CreateDesktopWindowTarget(hwnd, false, out targetPtr);
                if (hr != 0 || targetPtr == IntPtr.Zero) return null;
                try
                {
                    return Comp.Desktop.DesktopWindowTarget.FromAbi(targetPtr);
                }
                finally
                {
                    Marshal.Release(targetPtr);
                }
            }
            finally
            {
                if (rcw != null && Marshal.IsComObject(rcw))
                    Marshal.ReleaseComObject(rcw);
            }
#endif
        }

        private void HideBackdrop()
        {
            if (backdropHwnd == IntPtr.Zero || !visible) return;
            visible = false;
            SetWindowPos(backdropHwnd, IntPtr.Zero, 0, 0, 0, 0, SwpHideWindow | SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }

        private void ReleaseBackdropObjects()
        {
            visible = false;
            try { if (target != null) target.Root = null; } catch (Exception) { }
            try { if (backdropVisual != null) backdropVisual.Dispose(); } catch (Exception) { }
            try { if (clipGeometry != null) clipGeometry.Dispose(); } catch (Exception) { }
            try { if (backdropBrush != null) backdropBrush.Dispose(); } catch (Exception) { }
            try { if (rootVisual != null) rootVisual.Dispose(); } catch (Exception) { }
            try { if (target != null) target.Dispose(); } catch (Exception) { }
            backdropVisual = null;
            clipGeometry = null;
            backdropBrush = null;
            rootVisual = null;
            target = null;
            try { if (backdropSource != null) backdropSource.Dispose(); } catch (Exception) { }
            backdropSource = null;
            backdropHwnd = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (ownerWindow != null)
            {
                ownerWindow.SourceInitialized -= OnOwnerSourceInitialized;
                ownerWindow.LocationChanged -= OnOwnerMoved;
                ownerWindow.SizeChanged -= OnOwnerSized;
                ownerWindow.IsVisibleChanged -= OnOwnerVisibilityChanged;
                ownerWindow.Activated -= OnOwnerActivated;
                ownerWindow.Closed -= OnOwnerClosed;
            }
            if (targetBorder != null)
            {
                targetBorder.LayoutUpdated -= OnLayoutUpdated;
                targetBorder.SizeChanged -= OnTargetSizeChanged;
            }
            if (ownerSource != null)
            {
                try { ownerSource.RemoveHook(OwnerWndProc); } catch (Exception) { }
                ownerSource = null;
            }
            ReleaseBackdropObjects();
        }

        private static Border FindVisualBorder(DependencyObject root)
        {
            if (root == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                var border = child as Border;
                if (border != null) return border;
                var nested = FindVisualBorder(child);
                if (nested != null) return nested;
            }
            return null;
        }

        [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICompositorDesktopInterop
        {
            [PreserveSig]
            int CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out IntPtr target);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DispatcherQueueOptions
        {
            public int Size;
            public int ThreadType;
            public int ApartmentType;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Margins
        {
            public int Left, Right, Top, Bottom;
        }

        [DllImport("CoreMessaging.dll")]
        private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    }
}
