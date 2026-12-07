using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace Widgates
{
    internal sealed class TaskbarAppBar
    {
        private const uint New = 0, Remove = 1, QueryPosition = 2, SetPosition = 3;
        private IntPtr registered;
        private Rect reserved = Rect.Empty;
        internal int? Bottom { get { return reserved.IsEmpty ? (int?)null : (int)reserved.Bottom; } }

        internal void Subscribe(IntPtr window, uint callback, bool explorerRestarted)
        {
            if (explorerRestarted)
            {
                registered = IntPtr.Zero;
                reserved = Rect.Empty;
            }
            if (registered != IntPtr.Zero || window == IntPtr.Zero || callback == 0) return;
            var registration = Data(window);
            registration.Callback = callback;
            if (SHAppBarMessage(New, ref registration) != UIntPtr.Zero) registered = window;
        }

        internal void UpdateReservation(IntPtr window, uint callback, Rect monitor, int height, bool reserve)
        {
            if (!reserve)
            {
                if (reserved.IsEmpty) return;
                Release();
                Subscribe(window, callback, false);
                return;
            }
            if (registered != window || monitor.IsEmpty || height <= 0) return;
            var data = Data(window);
            data.Edge = 3;
            data.Left = (int)monitor.Left;
            data.Right = (int)monitor.Right;
            data.Bottom = (int)monitor.Bottom;
            data.Top = data.Bottom - height;
            SHAppBarMessage(QueryPosition, ref data);
            data.Top = data.Bottom - height;
            if (data.Right <= data.Left || data.Top < monitor.Top) return;
            var proposed = new Rect(new Point(data.Left, data.Top), new Point(data.Right, data.Bottom));
            if (proposed == reserved || SHAppBarMessage(SetPosition, ref data) == UIntPtr.Zero) return;
            if (data.Right > data.Left && data.Bottom > data.Top)
                reserved = new Rect(new Point(data.Left, data.Top), new Point(data.Right, data.Bottom));
        }

        internal void Release()
        {
            if (registered == IntPtr.Zero) return;
            var data = Data(registered);
            SHAppBarMessage(Remove, ref data);
            registered = IntPtr.Zero;
            reserved = Rect.Empty;
        }

        private static AppBarData Data(IntPtr window)
        {
            return new AppBarData { Size = (uint)Marshal.SizeOf(typeof(AppBarData)), Window = window };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AppBarData
        {
            internal uint Size;
            internal IntPtr Window;
            internal uint Callback, Edge;
            internal int Left, Top, Right, Bottom;
            internal IntPtr Parameter;
        }

        [DllImport("shell32.dll")]
        private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
    }
}
