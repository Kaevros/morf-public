using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Imaging;

namespace Widgates
{
    internal static partial class TaskbarNativeShell
    {
        internal sealed class TrayItem
        {
            internal string Name, AutomationId;
            internal BitmapSource Icon;
            internal string Label
            {
                get
                {
                    string clean = new string((Name ?? "").Where(character => !char.IsControl(character)
                        && char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
                    return clean.Length > 120 ? clean.Substring(0, 117) + "…" : clean;
                }
            }
        }

        internal static async Task<TrayItem[]> ReadTrayIconsAsync(Func<IntPtr> reveal, Action finishReveal, CancellationToken cancellation)
        {
            return await UseTrayOverflowAsync(reveal, finishReveal, cancellation, window =>
            {
                var actions = TrayActions(window, cancellation);
                if (actions.Count > 0) CopyTrayIcons(window, actions, cancellation);
                return actions.Select(action => action.Item).ToArray();
            }, new TrayItem[0], captureIcons: true);
        }

        internal static async Task<bool> InvokeTrayIconAsync(TrayItem target, Func<IntPtr> reveal, Action finishReveal, CancellationToken cancellation)
        {
            return await UseTrayOverflowAsync(reveal, finishReveal, cancellation, window =>
            {
                var actions = TrayActions(window, cancellation).Where(action => action.Item.Name == target.Name
                    && action.Item.AutomationId == target.AutomationId).ToArray();
                if (actions.Length != 1 || cancellation.IsCancellationRequested) return false;
                try { actions[0].Invoke(); return true; }
                catch (ElementNotAvailableException) { return false; }
                catch (InvalidOperationException) { return false; }
                catch (COMException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }, false);
        }

        internal static async Task<bool> OpenTrayContextAsync(TrayItem target, Point anchor, Func<IntPtr> reveal, Action finishReveal,
            CancellationToken cancellation)
        {
            TrayPoint initial = new TrayPoint();
            if (!GetCursorPos(out initial)) return false;
            IntPtr foregroundAtRequest = GetForegroundWindow();
            return await UseTrayOverflowAsync(reveal, finishReveal, cancellation, window =>
            {
                var matches = TrayActions(window, cancellation).Where(action => action.Item.Name == target.Name
                    && action.Item.AutomationId == target.AutomationId).ToArray();
                if (matches.Length != 1 || cancellation.IsCancellationRequested) return false;
                NativeTrayRect old;
                if (!GetTrayWindowRect(window, out old)) return false;
                var bounds = matches[0].Bounds;
                if (bounds.IsEmpty || bounds.Width < 4 || bounds.Height < 4) return false;
                int x = (int)Math.Round(anchor.X), y = (int)Math.Round(anchor.Y);
                int dx = x - (int)Math.Round(bounds.X + bounds.Width / 2);
                int dy = y - (int)Math.Round(bounds.Y + bounds.Height / 2);
                if (!SetTrayWindowPos(window, IntPtr.Zero, old.Left + dx, old.Top + dy, 0, 0, 0x0215)) return false;
                var point = new TrayPoint { X = x, Y = y };
                TrayPoint current;
                if (cancellation.IsCancellationRequested || !GetCursorPos(out current)
                    || Math.Abs(current.X - initial.X) > 8 || Math.Abs(current.Y - initial.Y) > 8
                    || GetAncestor(WindowFromPoint(point), 2) != window) return false;
                var positioned = TrayActions(window, cancellation).Where(action => action.Item.Name == target.Name
                    && action.Item.AutomationId == target.AutomationId).ToArray();
                if (positioned.Length != 1 || !positioned[0].Bounds.Contains(new Point(x, y)) || cancellation.IsCancellationRequested)
                    return false;
                IntPtr foreground = GetForegroundWindow();
                if (foreground != foregroundAtRequest && foreground != window) return false;
                return SendTrayRightClick(point);
            }, false, contextAnchor: anchor);
        }

        private static async Task<T> UseTrayOverflowAsync<T>(Func<IntPtr> reveal, Action finishReveal, CancellationToken cancellation,
            Func<IntPtr, T> use, T unavailable, Point? contextAnchor = null, bool captureIcons = false)
        {
            IntPtr existing = FindVisibleOverflow();
            IntPtr window = IntPtr.Zero;
            NativeTrayRect original = new NativeTrayRect();
            TrayCaptureCover cover = null, contextCover = null;
            bool opened = false, positioned = false;
            bool restoreExisting = contextAnchor.HasValue && existing != IntPtr.Zero && GetTrayWindowRect(existing, out original);
            try
            {
                window = existing != IntPtr.Zero ? existing : FindOverflow(false);
                bool cached = existing == IntPtr.Zero && window != IntPtr.Zero && GetTrayWindowRect(window, out original);
                if ((existing == IntPtr.Zero && (captureIcons || !cached)) || contextAnchor.HasValue)
                {
                    var monitors = MonitorCatalog.All();
                    var primary = monitors.FirstOrDefault();
                    if (primary == null) return unavailable;
                    cover = TrayCaptureCover.TryShow(primary.Bounds);
                    if (contextAnchor.HasValue && !primary.Bounds.Contains(contextAnchor.Value))
                    {
                        var target = monitors.FirstOrDefault(monitor => monitor.Bounds.Contains(contextAnchor.Value));
                        if (target == null) return unavailable;
                        contextCover = TrayCaptureCover.TryShow(target.Bounds);
                        if (contextCover != null) await contextCover.PresentAsync();
                    }
                    if (cover != null) await cover.PresentAsync();
                    if (existing == IntPtr.Zero && (captureIcons || !cached))
                    {
                        var revealed = await OpenOverflowWindowAsync(reveal, () => { if (cover != null) cover.Raise(); }, cancellation);
                        if (revealed != IntPtr.Zero) { window = revealed; cached = false; }
                        else if (!cached) window = IntPtr.Zero;
                    }
                }
                if (window == IntPtr.Zero) return unavailable;
                opened = existing == IntPtr.Zero;
                if (opened && IsOverflowWindow(window) && (cached || GetTrayWindowRect(window, out original)))
                {
                    if (captureIcons)
                        positioned = ShowOverflowForCapture(window, original, cached);
                    else
                    {
                        int x = GetSystemMetrics(76) - Math.Max(300, original.Right - original.Left) - 48;
                        positioned = SetTrayWindowPos(window, IntPtr.Zero, x, original.Top, 0, 0, cached ? 0x0255u : 0x0215u);
                    }
                    if (cover != null) cover.Raise();
                    if (contextCover != null) contextCover.Raise();
                    if (cached && (!positioned || !IsWindowVisible(window))) return unavailable;
                    await Task.Delay(captureIcons ? 60 : 110, cancellation);
                }
                var result = await Task.Run(() => use(window), cancellation);
                var icons = result as TrayItem[];
                if (captureIcons && icons != null && icons.Length > 0 && icons.Any(item => item.Icon == null) && IsWindowVisible(window))
                {
                    await Task.Delay(75, cancellation);
                    var retry = await Task.Run(() => use(window), cancellation) as TrayItem[];
                    if (retry != null)
                        foreach (var item in icons.Where(item => item.Icon == null))
                        {
                            var matches = retry.Where(other => other.Name == item.Name && other.AutomationId == item.AutomationId).ToArray();
                            if (matches.Length == 1) item.Icon = matches[0].Icon;
                        }
                }
                // Let the native notification area's mouse handler receive the enqueued pair first.
                if (contextAnchor.HasValue && result is bool && (bool)(object)result) await Task.Delay(150);
                return result;
            }
            finally
            {
                try
                {
                    IntPtr transient = opened ? window : (existing == IntPtr.Zero && cancellation.IsCancellationRequested ? FindVisibleOverflow() : IntPtr.Zero);
                    if (transient != IntPtr.Zero && IsOverflowWindow(transient))
                        SetTrayWindowPos(transient, IntPtr.Zero, original.Left, original.Top, 0, 0, positioned ? 0x0295u : 0x0297u);
                    else if (restoreExisting && IsOverflowWindow(existing))
                        SetTrayWindowPos(existing, IntPtr.Zero, original.Left, original.Top, 0, 0, 0x0215);
                }
                finally
                {
                    try { finishReveal(); }
                    finally
                    {
                        if (contextCover != null) contextCover.Dispose();
                        if (cover != null) cover.Dispose();
                    }
                }
            }
        }

        private static bool ShowOverflowForCapture(IntPtr window, NativeTrayRect bounds, bool cached)
        {
            var nearest = MonitorCatalog.All().OrderBy(item => Math.Abs(item.Bounds.Right - bounds.Right)
                + Math.Abs(item.Bounds.Bottom - bounds.Bottom)).FirstOrDefault();
            if (nearest == null) return false;
            double width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
            if (width <= 0 || height <= 0 || width > nearest.Bounds.Width || height > nearest.Bounds.Height) return false;
            int x = (int)Math.Max(nearest.Bounds.Left, Math.Min(bounds.Left, nearest.Bounds.Right - width));
            int y = (int)Math.Max(nearest.Bounds.Top, Math.Min(bounds.Top, nearest.Bounds.Bottom - height));
            if (!cached && x == bounds.Left && y == bounds.Top) return false;
            return SetTrayWindowPos(window, IntPtr.Zero, x, y, 0, 0, cached ? 0x0255u : 0x0215u);
        }

        private static List<TrayAction> TrayActions(IntPtr window, CancellationToken cancellation)
        {
            var empty = new List<TrayAction>();
            if (!IsOverflowWindow(window) || cancellation.IsCancellationRequested) return empty;
            var roots = new List<IntPtr> { window };
            EnumChildWindows(window, (child, _) =>
            {
                var name = new StringBuilder(96);
                GetClassName(child, name, name.Capacity);
                if (name.ToString() == "Windows.UI.Input.InputSite.WindowClass" || name.ToString() == "ToolbarWindow32")
                    roots.Add(child);
                return roots.Count < 12;
            }, IntPtr.Zero);
            var icons = new OrCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            try
            {
                foreach (IntPtr root in roots)
                {
                    if (cancellation.IsCancellationRequested || !IsOverflowWindow(window)) return empty;
                    var element = AutomationElement.FromHandle(root);
                    if (element == null) continue;
                    var children = element.FindAll(TreeScope.Descendants, icons);
                    var result = new List<TrayAction>();
                    for (int i = 0; i < Math.Min(children.Count, 100) && !cancellation.IsCancellationRequested; i++)
                    {
                        var item = children[i];
                        string id = item.Current.AutomationId, name = item.Current.Name;
                        if (item.Current.ControlType == ControlType.MenuItem && id != "SystemTrayIcon") continue;
                        if (string.IsNullOrWhiteSpace(name) || !item.Current.IsEnabled) continue;
                        Action invoke = AccessibleTrayAction(item);
                        if (invoke == null) continue;
                        var identity = new TrayItem { Name = name, AutomationId = id };
                        if (identity.Label.Length > 0)
                            result.Add(new TrayAction { Item = identity, Invoke = invoke, Bounds = item.Current.BoundingRectangle });
                    }
                    if (result.Count > 0) return result;
                }
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            return empty;
        }

        private static Action AccessibleTrayAction(AutomationElement item)
        {
            object pattern;
            if (item.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return ((InvokePattern)pattern).Invoke;
            if (item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern)) return ((ExpandCollapsePattern)pattern).Expand;
            if (item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern)) return ((SelectionItemPattern)pattern).Select;
            return null;
        }

        private static bool IsOverflowWindow(IntPtr window)
        {
            if (!IsNativeShellHost(window)) return false;
            var name = new StringBuilder(96);
            GetClassName(window, name, name.Capacity);
            return name.ToString() == "TopLevelWindowForOverflowXamlIsland" || name.ToString() == "NotifyIconOverflowWindow";
        }

        private sealed class TrayAction
        {
            internal TrayItem Item;
            internal Action Invoke;
            internal Rect Bounds;
        }

        private static bool SendTrayRightClick(TrayPoint point)
        {
            int width = GetSystemMetrics(78), height = GetSystemMetrics(79);
            if (width < 2 || height < 2) return false;
            int x = point.X - GetSystemMetrics(76), y = point.Y - GetSystemMetrics(77);
            if (x < 0 || x >= width || y < 0 || y >= height) return false;
            var inputs = new[]
            {
                new NativeInput { Data = new InputUnion { Mouse = new MouseInput {
                    Dx = (int)((x * 65536L + 32768) / width), Dy = (int)((y * 65536L + 32768) / height), Flags = 0xc001 } } },
                new NativeInput { Data = new InputUnion { Mouse = new MouseInput { Flags = 0x0008 } } },
                new NativeInput { Data = new InputUnion { Mouse = new MouseInput { Flags = 0x0010 } } }
            };
            return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(NativeInput))) == inputs.Length;
        }

        [StructLayout(LayoutKind.Sequential)] private struct TrayPoint { internal int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out TrayPoint point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(TrayPoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [StructLayout(LayoutKind.Sequential)] private struct NativeTrayRect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll", EntryPoint = "GetWindowRect")] private static extern bool GetTrayWindowRect(IntPtr window, out NativeTrayRect rect);
        [DllImport("user32.dll", EntryPoint = "SetWindowPos")] private static extern bool SetTrayWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    }
}
