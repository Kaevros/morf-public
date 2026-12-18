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
            internal int Occurrence;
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
            return await UseTrayOverflowAsync(reveal, finishReveal, cancellation, (window, _) =>
            {
                var actions = TrayActions(window, cancellation);
                if (actions.Count > 0) CopyTrayIcons(window, actions, cancellation);
                return actions.Select(action => action.Item).ToArray();
            }, new TrayItem[0], captureIcons: true);
        }

        internal static async Task<bool> InvokeTrayIconAsync(TrayItem target, Func<IntPtr> reveal, Action finishReveal, CancellationToken cancellation)
        {
            Func<IntPtr, Action, bool> invoke = (window, _) =>
            {
                var action = FindTrayAction(TrayActions(window, cancellation), target);
                if (action == null || cancellation.IsCancellationRequested) return false;
                try { action.Invoke(); return true; }
                catch (ElementNotAvailableException) { return false; }
                catch (InvalidOperationException) { return false; }
                catch (COMException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            };
            if (await UseTrayOverflowAsync(reveal, finishReveal, cancellation, invoke, false))
                return true;
            if (cancellation.IsCancellationRequested) return false;
            return await UseTrayOverflowAsync(reveal, finishReveal, cancellation, invoke, false, forceOpen: true);
        }

        internal static async Task<bool> OpenTrayContextAsync(TrayItem target, Point anchor, Func<IntPtr> reveal, Action finishReveal,
            CancellationToken cancellation)
        {
            TrayPoint initial = new TrayPoint();
            if (!GetCursorPos(out initial)) return false;
            IntPtr foregroundAtRequest = GetForegroundWindow();
            Func<IntPtr, Action, bool> openMenu = (window, raiseCover) =>
            {
                var match = FindTrayAction(TrayActions(window, cancellation), target);
                if (match == null || cancellation.IsCancellationRequested) return false;
                NativeTrayRect old;
                if (!GetTrayWindowRect(window, out old)) return false;
                var bounds = match.Bounds;
                if (bounds.IsEmpty || bounds.Width < 4 || bounds.Height < 4) return false;
                int x = (int)Math.Round(anchor.X), y = (int)Math.Round(anchor.Y);
                int dx = x - (int)Math.Round(bounds.X + bounds.Width / 2);
                int dy = y - (int)Math.Round(bounds.Y + bounds.Height / 2);
                if (!SetTrayWindowPos(window, new IntPtr(-1), old.Left + dx, old.Top + dy, 0, 0, 0x0211u)) return false;
                raiseCover();
                Thread.Sleep(35);
                var point = new TrayPoint { X = x, Y = y };
                TrayPoint current;
                if (cancellation.IsCancellationRequested || !GetCursorPos(out current)
                    || Math.Abs(current.X - initial.X) > 8 || Math.Abs(current.Y - initial.Y) > 8
                    || GetAncestor(WindowFromPoint(point), 2) != window) return false;
                var positioned = FindTrayAction(TrayActions(window, cancellation), target);
                if (positioned == null || !positioned.Bounds.Contains(new Point(x, y)) || !IsTrayCellVisible(window, positioned.Bounds))
                    return false;
                IntPtr foreground = GetForegroundWindow();
                if (foreground != foregroundAtRequest && foreground != window && !IsNativeShellHost(foreground) && !TaskbarWindows.IsOwnProcess(foreground)) return false;
                if (cancellation.IsCancellationRequested || !GetCursorPos(out current)
                    || Math.Abs(current.X - initial.X) > 8 || Math.Abs(current.Y - initial.Y) > 8
                    || GetAncestor(WindowFromPoint(point), 2) != window) return false;
                return SendTrayRightClick(point);
            };
            if (await UseTrayOverflowAsync(reveal, finishReveal, cancellation, openMenu, false, contextAnchor: anchor, forceOpen: true))
                return true;
            if (cancellation.IsCancellationRequested) return false;
            TrayPoint after;
            if (!GetCursorPos(out after) || Math.Abs(after.X - initial.X) > 8 || Math.Abs(after.Y - initial.Y) > 8) return false;
            foregroundAtRequest = GetForegroundWindow();
            return await UseTrayOverflowAsync(reveal, finishReveal, cancellation, openMenu, false, contextAnchor: anchor, forceOpen: true);
        }

        private static TrayAction FindTrayAction(List<TrayAction> actions, TrayItem target)
        {
            var exact = actions.Where(action => action.Item.Name == target.Name
                && action.Item.AutomationId == target.AutomationId).ToArray();
            if (exact.Length == 1) return exact[0];
            if (exact.Length > 1 && target.Occurrence >= 0 && target.Occurrence < exact.Length)
                return exact[target.Occurrence];
            return null;
        }

        internal static Rect TrayCoverBounds(Rect monitorBounds)
        {
            if (monitorBounds.IsEmpty || monitorBounds.Width < 8 || monitorBounds.Height < 8) return monitorBounds;
            // Keep strictly shorter than the full monitor so Explorer never mistakes the cover for a fullscreen app.
            double maxHeight = Math.Max(1, monitorBounds.Height - 40);
            double height = Math.Min(maxHeight, Math.Max(420, Math.Round(monitorBounds.Height * 0.55)));
            return new Rect(monitorBounds.Left, monitorBounds.Bottom - height, monitorBounds.Width, height);
        }

        private static async Task<T> UseTrayOverflowAsync<T>(Func<IntPtr> reveal, Action finishReveal, CancellationToken cancellation,
            Func<IntPtr, Action, T> use, T unavailable, Point? contextAnchor = null, bool captureIcons = false, bool forceOpen = false)
        {
            IntPtr existing = FindVisibleOverflow();
            IntPtr window = IntPtr.Zero;
            NativeTrayRect original = new NativeTrayRect();
            TrayCaptureCover cover = null, contextCover = null;
            bool opened = false, positioned = false;
            bool restoreNonTopmost = false;
            bool restoreExisting = contextAnchor.HasValue && existing != IntPtr.Zero && GetTrayWindowRect(existing, out original);
            Action raiseCovers = () =>
            {
                if (cover != null) cover.Raise();
                if (contextCover != null) contextCover.Raise();
            };
            try
            {
                window = existing != IntPtr.Zero ? existing : FindOverflow(false);
                bool cached = existing == IntPtr.Zero && window != IntPtr.Zero && GetTrayWindowRect(window, out original)
                    && original.Right > original.Left && original.Bottom > original.Top;
                bool needsReveal = existing == IntPtr.Zero && (captureIcons || forceOpen || !cached);
                if (existing == IntPtr.Zero || contextAnchor.HasValue)
                {
                    var monitors = MonitorCatalog.All();
                    var primary = monitors.FirstOrDefault(item => item.Primary) ?? monitors.FirstOrDefault();
                    if (primary == null) return unavailable;
                    cover = TrayCaptureCover.TryShow(TrayCoverBounds(primary.Bounds));
                    if (contextAnchor.HasValue && !primary.Bounds.Contains(contextAnchor.Value))
                    {
                        var target = monitors.FirstOrDefault(monitor => monitor.Bounds.Contains(contextAnchor.Value));
                        if (target == null) return unavailable;
                        contextCover = TrayCaptureCover.TryShow(TrayCoverBounds(target.Bounds));
                        if (contextCover != null) await contextCover.PresentAsync();
                    }
                    if (cover != null) await cover.PresentAsync();
                    if (needsReveal)
                    {
                        var revealed = await OpenOverflowWindowAsync(reveal, raiseCovers, cancellation);
                        if (revealed != IntPtr.Zero) { window = revealed; cached = false; }
                        else { window = IntPtr.Zero; cached = false; }
                    }
                }
                if (window == IntPtr.Zero) return unavailable;
                opened = existing == IntPtr.Zero;
                if (opened && IsOverflowWindow(window) && (cached || GetTrayWindowRect(window, out original)))
                {
                    if (captureIcons || forceOpen || (cached && !contextAnchor.HasValue))
                    {
                        bool topmost = (GetTrayWindowStyle(window, -20) & 8) != 0;
                        if (original.Right <= original.Left || original.Bottom <= original.Top)
                        {
                            await Task.Delay(70, cancellation);
                            raiseCovers();
                            GetTrayWindowRect(window, out original);
                        }
                        if (original.Right > original.Left && original.Bottom > original.Top)
                            positioned = ShowOverflowForCapture(window,
                                new Rect(original.Left, original.Top, original.Right - original.Left, original.Bottom - original.Top), cached);
                        restoreNonTopmost = positioned && !topmost;
                    }
                    else
                    {
                        int x = GetSystemMetrics(76) - Math.Max(300, original.Right - original.Left) - 48;
                        positioned = SetTrayWindowPos(window, IntPtr.Zero, x, original.Top, 0, 0, cached ? 0x0255u : 0x0215u);
                    }
                    raiseCovers();
                    if (cached && (!positioned || !IsWindowVisible(window)))
                    {
                        if (!captureIcons) return unavailable;
                        var fresh = await OpenOverflowWindowAsync(reveal, raiseCovers, cancellation);
                        if (fresh == IntPtr.Zero) return unavailable;
                        window = fresh;
                        cached = false;
                        if (GetTrayWindowRect(window, out original) && original.Right > original.Left && original.Bottom > original.Top)
                        {
                            bool topmost = (GetTrayWindowStyle(window, -20) & 8) != 0;
                            positioned = ShowOverflowForCapture(window,
                                new Rect(original.Left, original.Top, original.Right - original.Left, original.Bottom - original.Top), false);
                            restoreNonTopmost = positioned && !topmost;
                            raiseCovers();
                        }
                    }
                    await Task.Delay(captureIcons ? 70 : 50, cancellation);
                }
                var result = await Task.Run(() => use(window, raiseCovers), cancellation);
                var icons = result as TrayItem[];
                if (captureIcons && icons != null && icons.Length == 0)
                {
                    // Explorer's XAML overflow island can emit EVENT_OBJECT_SHOW before populating its icon buttons,
                    // or show a stale hidden HWND before hydrating. Re-invoke if still empty.
                    int[] emptyWaits = new[] { 100, 160, 220 };
                    for (int attempt = 0; attempt < emptyWaits.Length && icons.Length == 0; attempt++)
                    {
                        await Task.Delay(emptyWaits[attempt], cancellation);
                        raiseCovers();
                        if (!IsOverflowWindow(window) || !IsWindowVisible(window) || attempt >= 1)
                        {
                            if (attempt >= 1 && IsOverflowWindow(window) && IsWindowVisible(window))
                                SetTrayWindowPos(window, IntPtr.Zero, original.Left, original.Top, 0, 0, 0x0297u);
                            var reopened = await OpenOverflowWindowAsync(reveal, raiseCovers, cancellation);
                            if (reopened == IntPtr.Zero) break;
                            window = reopened;
                            positioned = false;
                        }
                        if (!positioned && GetTrayWindowRect(window, out original) && original.Right > original.Left && original.Bottom > original.Top)
                        {
                            bool topmost = (GetTrayWindowStyle(window, -20) & 8) != 0;
                            positioned = ShowOverflowForCapture(window,
                                new Rect(original.Left, original.Top, original.Right - original.Left, original.Bottom - original.Top), false);
                            restoreNonTopmost = positioned && !topmost;
                            raiseCovers();
                        }
                        var retry = await Task.Run(() => use(window, raiseCovers), cancellation) as TrayItem[];
                        if (retry == null) break;
                        icons = retry;
                        result = (T)(object)retry;
                    }
                }
                if (captureIcons && icons != null && icons.Length > 0 && IsWindowVisible(window))
                {
                    for (int attempt = 0; attempt < 2 && icons.Any(item => item.Icon == null) && IsWindowVisible(window); attempt++)
                    {
                        await Task.Delay(80, cancellation);
                        var retry = await Task.Run(() => use(window, raiseCovers), cancellation) as TrayItem[];
                        if (retry == null) break;
                        foreach (var item in icons.Where(item => item.Icon == null))
                        {
                            var matches = retry.Where(other => other.Name == item.Name && other.AutomationId == item.AutomationId).ToArray();
                            if (matches.Length == 1) item.Icon = matches[0].Icon;
                            else if (matches.Length > 1 && item.Occurrence >= 0 && item.Occurrence < matches.Length)
                                item.Icon = matches[item.Occurrence].Icon;
                        }
                    }
                }
                // Keep covers in place until finally hides Explorer's overflow and taskbar so neither flashes uncovered.
                if (result is bool && (bool)(object)result)
                {
                    try { await Task.Delay(contextAnchor.HasValue ? 140 : 70, cancellation); }
                    catch (OperationCanceledException) { }
                }
                return result;
            }
            finally
            {
                try
                {
                    IntPtr transient = opened ? window : (existing == IntPtr.Zero ? FindVisibleOverflow() : IntPtr.Zero);
                    if (transient != IntPtr.Zero && IsOverflowWindow(transient))
                    {
                        if (!contextAnchor.HasValue)
                            PostTrayMessage(transient, 0x001Fu, IntPtr.Zero, IntPtr.Zero); // WM_CANCELMODE
                        SetTrayWindowPos(transient, restoreNonTopmost ? new IntPtr(-2) : IntPtr.Zero,
                            original.Left, original.Top, 0, 0, restoreNonTopmost ? 0x0291u : positioned ? 0x0295u : 0x0297u);
                    }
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

        internal static bool ShowOverflowForCapture(IntPtr window, Rect bounds, bool cached)
        {
            if (bounds.IsEmpty) return false;
            var nearest = MonitorCatalog.All().OrderBy(item => Math.Abs(item.Bounds.Right - bounds.Right)
                + Math.Abs(item.Bounds.Bottom - bounds.Bottom)).FirstOrDefault();
            if (nearest == null) return false;
            double width = bounds.Width, height = bounds.Height;
            if (width <= 0 || height <= 0 || width > nearest.Bounds.Width || height > nearest.Bounds.Height) return false;
            int x = (int)Math.Max(nearest.Bounds.Left, Math.Min(bounds.Left, nearest.Bounds.Right - width));
            int y = (int)Math.Max(nearest.Bounds.Top, Math.Min(bounds.Top, nearest.Bounds.Bottom - height));
            // Showing a cached Explorer window can leave it behind another topmost window.
            // Raise it without activation so ownership checks and capture see the same tray cells.
            return SetTrayWindowPos(window, new IntPtr(-1), x, y, 0, 0, cached ? 0x0251u : 0x0211u);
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
            foreach (IntPtr root in roots)
            {
                if (cancellation.IsCancellationRequested || !IsOverflowWindow(window)) return empty;
                try
                {
                    var element = AutomationElement.FromHandle(root);
                    if (element == null) continue;
                    var children = element.FindAll(TreeScope.Descendants, icons);
                    var result = new List<TrayAction>();
                    var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int i = 0; i < Math.Min(children.Count, 100) && !cancellation.IsCancellationRequested; i++)
                    {
                        try
                        {
                            var item = children[i];
                            string id = item.Current.AutomationId, name = item.Current.Name;
                            if (item.Current.ControlType == ControlType.MenuItem && id != "SystemTrayIcon") continue;
                            if (string.IsNullOrWhiteSpace(name) || !item.Current.IsEnabled) continue;
                            Action invoke = AccessibleTrayAction(item);
                            if (invoke == null) continue;
                            string key = (id ?? "") + "\0" + name;
                            int occurrence;
                            counts.TryGetValue(key, out occurrence);
                            counts[key] = occurrence + 1;
                            var identity = new TrayItem { Name = name, AutomationId = id, Occurrence = occurrence };
                            if (identity.Label.Length > 0)
                                result.Add(new TrayAction { Item = identity, Invoke = invoke, Bounds = item.Current.BoundingRectangle });
                        }
                        catch (ElementNotAvailableException) { }
                        catch (InvalidOperationException) { }
                        catch (COMException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    if (result.Count > 0) return result;
                }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }
                catch (COMException) { }
                catch (UnauthorizedAccessException) { }
            }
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
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetTrayWindowStyle(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowPos")] private static extern bool SetTrayWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostTrayMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    }
}
