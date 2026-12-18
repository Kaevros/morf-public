using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Widgates
{
    internal sealed class TaskbarPanelPlacement
    {
        private const double Inset = 8;
        internal const double PanelRadius = 10;
        private readonly Rect work, anchor;
        private readonly double scale;
        private readonly bool trailing, centered;

        internal TaskbarPanelPlacement(DisplayMonitor monitor, FrameworkElement target, bool trailing, bool centered = false)
            : this(monitor.Work, SafeAnchorPixels(monitor, target), monitor.Scale, trailing, centered)
        {
        }

        private static Rect SafeAnchorPixels(DisplayMonitor monitor, FrameworkElement target)
        {
            if (target != null && PresentationSource.FromVisual(target) != null)
            {
                try
                {
                    return new Rect(target.PointToScreen(new Point()),
                        target.PointToScreen(new Point(Math.Max(1, target.ActualWidth), Math.Max(1, target.ActualHeight))));
                }
                catch (InvalidOperationException) { }
            }
            double height = Math.Max(1, Math.Round(40 * (monitor.Scale > 0 ? monitor.Scale : 1)));
            return new Rect(monitor.Work.Left, monitor.Bounds.Bottom - height, Math.Max(1, monitor.Work.Width), height);
        }

        internal static void RaiseTopmost(Window window)
        {
            if (window == null) return;
            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
            if (handle != IntPtr.Zero)
                SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
        }

        internal TaskbarPanelPlacement(Rect workPixels, Rect anchorPixels, double scale, bool trailing, bool centered = false)
        {
            work = new Rect(workPixels.X / scale, workPixels.Y / scale, workPixels.Width / scale, workPixels.Height / scale);
            anchor = new Rect(anchorPixels.X / scale, anchorPixels.Y / scale, anchorPixels.Width / scale, anchorPixels.Height / scale);
            this.trailing = trailing;
            this.centered = centered;
            this.scale = scale;
        }

        internal void Fit(Window window, double width, double maxHeight)
        {
            window.Width = Math.Min(width, Math.Max(1, work.Width - 2 * Inset));
            window.MaxHeight = Math.Min(maxHeight, AvailableHeight);
        }

        internal double WorkWidth { get { return work.Width; } }
        internal double AvailableHeight { get { return Math.Max(1, Math.Min(work.Bottom, anchor.Top - Inset) - work.Top - Inset); } }

        internal void Position(Window window, double height)
        {
            Point position = Origin(window.Width, height);
            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
            if (handle != IntPtr.Zero)
                SetWindowPos(handle, IntPtr.Zero, (int)Math.Round(position.X * scale), (int)Math.Round(position.Y * scale), 0, 0, 0x0015);
            else
            {
                window.Left = position.X;
                window.Top = position.Y;
            }
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        internal Point Origin(double width, double height)
        {
            double left = centered ? anchor.Left + (anchor.Width - width) / 2 : (trailing ? anchor.Right - width : anchor.Left);
            return new Point(Math.Max(work.Left + Inset, Math.Min(left, work.Right - width - Inset)),
                Math.Max(work.Top + Inset, Math.Min(work.Bottom - height, anchor.Top - Inset - height)));
        }
    }
}
