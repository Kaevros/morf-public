using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Widgates
{
    // Public Win32 / Shell / UIAutomation bridge to Windows 11's own native taskbar flyouts and high-DPI icons.
    internal static partial class TaskbarNativeShell
    {
        private const ushort VkLWin = 0x5B, VkTab = 0x09;
        private const ushort VkA = 0x41, VkN = 0x4E, VkR = 0x52, VkS = 0x53;
        private const uint InputKeyboard = 1, KeyEventKeyUp = 0x0002;
        private const uint SiigbfResizeToFit = 0x00, SiigbfBiggerSizeOk = 0x01, SiigbfIconOnly = 0x04;
        private static readonly Guid IidShellItemImageFactory = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
        private static readonly object ShellIconLock = new object();
        private static readonly Dictionary<string, BitmapSource> ShellIconCache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        internal static bool OpenStartMenu() { return SendKeyTap(VkLWin); }
        internal static bool OpenRunDialog() { return SendWinChord(VkR); }
        internal static bool OpenSearch() { return SendWinChord(VkS); }
        internal static bool OpenTaskView() { return SendWinChord(VkTab); }
        internal static IntPtr ForegroundWindow { get { return GetForegroundWindow(); } }

        internal static bool IsTaskViewWindow(IntPtr window)
        {
            if (window == IntPtr.Zero) return false;
            var windowClass = new StringBuilder(96);
            GetClassName(window, windowClass, windowClass.Capacity);
            string name = windowClass.ToString();
            if (name != "MultitaskingViewFrame" && name != "TaskViewFrame" && name != "XamlExplorerHostIslandWindow") return false;
            return IsNativeShellHost(window);
        }
        internal static bool OpenQuickSettings() { return SendWinChord(VkA); }
        internal static bool OpenCast() { return SendWinChord(0x4B); }
        internal static bool OpenProject() { return SendWinChord(0x50); }
        internal static bool OpenNotificationCenter()
        {
            return SendWinChord(Environment.OSVersion.Version.Build >= 22000 ? VkN : VkA);
        }

        internal static bool ToggleDesktop()
        {
            object shell = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                ComDispatch.Call(shell, "ToggleDesktop");
                return true;
            }
            catch (COMException) { return false; }
            catch (System.Reflection.TargetInvocationException) { return false; }
            catch (MissingMethodException) { return false; }
            finally { ComDispatch.Release(shell); }
        }

        private static async Task<IntPtr> OpenOverflowWindowAsync(Func<IntPtr> revealTray, Action placeCover, CancellationToken cancellation)
        {
            IntPtr visible = FindVisibleOverflow();
            if (visible != IntPtr.Zero) return visible;
            uint process;
            IntPtr tray = TaskbarAutoHideSession.GetTaskbarWindow(out process);
            if (tray == IntPtr.Zero) return IntPtr.Zero;
            IntPtr overflow = IsWindowVisible(tray)
                ? await InvokeAndWaitForOverflowAsync(tray, placeCover, cancellation)
                : IntPtr.Zero;
            if (overflow == IntPtr.Zero)
            {
                cancellation.ThrowIfCancellationRequested();
                bool wasVisible = IsWindowVisible(tray);
                tray = revealTray();
                if (tray != IntPtr.Zero)
                {
                    placeCover();
                    // Windows 11's XAML taskbar InputSite can take 80-200ms to hydrate its UIA tree after reveal.
                    int[] waits = wasVisible ? new[] { 0, 110 } : new[] { 70, 120, 180 };
                    for (int attempt = 0; attempt < waits.Length && overflow == IntPtr.Zero; attempt++)
                    {
                        if (waits[attempt] > 0)
                        {
                            await Task.Delay(waits[attempt], cancellation);
                            placeCover();
                        }
                        overflow = await InvokeAndWaitForOverflowAsync(tray, placeCover, cancellation);
                        if (overflow == IntPtr.Zero && attempt + 1 < waits.Length)
                        {
                            tray = revealTray();
                            if (tray == IntPtr.Zero) break;
                            placeCover();
                        }
                    }
                }
            }
            return overflow;
        }

        internal static bool IsNativeShellHost(IntPtr window)
        {
            uint shell, process;
            TaskbarAutoHideSession.GetTaskbarWindow(out shell);
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out process) == 0 || process == 0) return false;
            if (shell == process) return true;
            try
            {
                using (var candidate = Process.GetProcessById((int)process))
                {
                    string name = candidate.ProcessName;
                    if (!string.Equals(name, "ShellHost", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(name, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase)) return false;
                    if (candidate.MainModule == null) return false;
                    string path = candidate.MainModule.FileName;
                    string systemApps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps") + Path.DirectorySeparatorChar;
                    return path.StartsWith(systemApps, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(path, Path.Combine(Environment.SystemDirectory, name + ".exe"), StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Win32Exception) { return false; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        internal static bool LaunchApp(string launchPath, string executablePath)
        {
            if (string.IsNullOrWhiteSpace(launchPath)) return false;
            try
            {
                if (launchPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    var info = new ProcessStartInfo("explorer.exe", launchPath) { UseShellExecute = true };
                    using (Process.Start(info)) { }
                    return true;
                }
                if (File.Exists(launchPath))
                {
                    var info = new ProcessStartInfo(launchPath) { UseShellExecute = true };
                    using (Process.Start(info)) { }
                    return true;
                }
                if (!string.IsNullOrWhiteSpace(executablePath) && File.Exists(executablePath))
                {
                    var info = new ProcessStartInfo(executablePath) { UseShellExecute = true };
                    using (Process.Start(info)) { }
                    return true;
                }
            }
            catch (Win32Exception) { }
            catch (InvalidOperationException) { }
            catch (FileNotFoundException) { }
            return false;
        }

        internal static bool CanResolveShellItem(string parsingName)
        {
            if (string.IsNullOrWhiteSpace(parsingName)) return false;
            IntPtr itemPtr = IntPtr.Zero;
            Guid iid = IidShellItemImageFactory;
            int hr = SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out itemPtr);
            if (hr == 0 && itemPtr != IntPtr.Zero)
            {
                Marshal.Release(itemPtr);
                return true;
            }
            return false;
        }

        internal static bool TryGetCachedShellItemIcon(string parsingName, int sizePx, out BitmapSource icon)
        {
            icon = null;
            if (string.IsNullOrWhiteSpace(parsingName)) return false;
            string cacheKey = sizePx + ":" + parsingName;
            lock (ShellIconLock)
            {
                return ShellIconCache.TryGetValue(cacheKey, out icon);
            }
        }

        internal static BitmapSource LoadShellItemIcon(string parsingName, int sizePx)
        {
            if (string.IsNullOrWhiteSpace(parsingName)) return null;
            string cacheKey = sizePx + ":" + parsingName;
            lock (ShellIconLock)
            {
                BitmapSource cached;
                if (ShellIconCache.TryGetValue(cacheKey, out cached)) return cached;
            }
            BitmapSource loaded = ExtractShellItemBitmap(parsingName, sizePx);
            lock (ShellIconLock)
            {
                if (ShellIconCache.Count >= 512)
                {
                    var remove = new List<string>();
                    int half = ShellIconCache.Count / 2;
                    foreach (var key in ShellIconCache.Keys)
                    {
                        remove.Add(key);
                        if (remove.Count >= half) break;
                    }
                    foreach (var key in remove) ShellIconCache.Remove(key);
                }
                ShellIconCache[cacheKey] = loaded;
            }
            return loaded;
        }

        private static BitmapSource ExtractShellItemBitmap(string parsingName, int sizePx)
        {
            IntPtr itemPtr = IntPtr.Zero;
            IShellItemImageFactory factory = null;
            IntPtr hBitmap = IntPtr.Zero;
            try
            {
                Guid iid = IidShellItemImageFactory;
                int hr = SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out itemPtr);
                if (hr != 0 || itemPtr == IntPtr.Zero) return null;
                factory = (IShellItemImageFactory)Marshal.GetObjectForIUnknown(itemPtr);
                var size = new NativeSize { Width = sizePx, Height = sizePx };
                hr = factory.GetImage(size, SiigbfIconOnly | SiigbfBiggerSizeOk, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero)
                    hr = factory.GetImage(size, SiigbfResizeToFit | SiigbfBiggerSizeOk, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero) return null;
                var bmp = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                return bmp;
            }
            catch (COMException) { return null; }
            catch (ArgumentException) { return null; }
            catch (Win32Exception) { return null; }
            finally
            {
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                if (factory != null && Marshal.IsComObject(factory)) Marshal.ReleaseComObject(factory);
                if (itemPtr != IntPtr.Zero) Marshal.Release(itemPtr);
            }
        }

        private static IntPtr FindVisibleOverflow() { return FindOverflow(true); }

        private static IntPtr FindOverflow(bool visibleOnly)
        {
            foreach (string name in new[] { "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" })
            {
                IntPtr window = IntPtr.Zero;
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    window = FindWindowEx(IntPtr.Zero, window, name, IntPtr.Zero);
                    if (window == IntPtr.Zero) break;
                    if ((!visibleOnly || IsWindowVisible(window)) && IsNativeShellHost(window)) return window;
                }
            }
            return IntPtr.Zero;
        }

        private static async Task<IntPtr> InvokeAndWaitForOverflowAsync(IntPtr tray, Action placeCover, CancellationToken cancellation)
        {
            const uint show = 0x8002;
            IntPtr alreadyOpen = FindVisibleOverflow();
            if (alreadyOpen != IntPtr.Zero) return alreadyOpen;
            var opened = new TaskCompletionSource<IntPtr>(TaskCreationOptions.RunContinuationsAsynchronously);
            WinEvent callback = (_, kind, window, objectId, childId, thread, time) =>
            {
                if (objectId == 0 && childId == 0 && window != IntPtr.Zero && (window == tray || IsOverflowWindow(window)))
                {
                    placeCover();
                    if (window != tray)
                    {
                        var current = Volatile.Read(ref opened);
                        if (current != null) current.TrySetResult(window);
                    }
                }
            };
            IntPtr hook = SetWinEventHook(show, show, IntPtr.Zero, callback, 0, 0, 0);
            try
            {
                if (!await Task.Run(() => TryInvokeSystemTrayOverflow(tray, cancellation), cancellation))
                    return IntPtr.Zero;
                cancellation.ThrowIfCancellationRequested();
                IntPtr overflow = FindVisibleOverflow();
                if (overflow != IntPtr.Zero || hook == IntPtr.Zero) return overflow;
                await Task.WhenAny(opened.Task, Task.Delay(350, cancellation));
                cancellation.ThrowIfCancellationRequested();
                overflow = FindVisibleOverflow();
                if (overflow != IntPtr.Zero) return overflow;
                // A previous SWP_HIDEWINDOW can leave Explorer's chevron logically open so the first invoke resets it.
                var retryWait = new TaskCompletionSource<IntPtr>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref opened, retryWait);
                if (await Task.Run(() => TryInvokeSystemTrayOverflow(tray, cancellation), cancellation))
                {
                    cancellation.ThrowIfCancellationRequested();
                    overflow = FindVisibleOverflow();
                    if (overflow != IntPtr.Zero) return overflow;
                    await Task.WhenAny(retryWait.Task, Task.Delay(650, cancellation));
                    cancellation.ThrowIfCancellationRequested();
                }
                return FindVisibleOverflow();
            }
            finally
            {
                if (hook != IntPtr.Zero) UnhookWinEvent(hook);
                GC.KeepAlive(callback);
            }
        }

        private static bool TryInvokeSystemTrayOverflow(IntPtr tray, CancellationToken cancellation)
        {
            try
            {
                uint pid;
                if (cancellation.IsCancellationRequested || tray != TaskbarAutoHideSession.GetTaskbarWindow(out pid)) return false;
                var roots = new List<IntPtr>();
                EnumChildWindows(tray, (window, _) =>
                {
                    var name = new StringBuilder(96);
                    GetClassName(window, name, name.Capacity);
                    if (name.ToString() == "Windows.UI.Input.InputSite.WindowClass" || name.ToString() == "TrayNotifyWnd")
                        roots.Add(window);
                    return roots.Count < 15;
                }, IntPtr.Zero);
                roots.Add(tray);
                var condition = new OrCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "ShowHiddenIcons"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "NotificationChevron"),
                    new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.ChevronIconView"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox));
                foreach (IntPtr handle in roots)
                {
                    if (cancellation.IsCancellationRequested) return false;
                    try
                    {
                        var root = AutomationElement.FromHandle(handle);
                        if (root == null) continue;
                        var matches = root.FindAll(TreeScope.Descendants, condition);
                        for (int index = 0; index < Math.Min(matches.Count, 220); index++)
                        {
                            if (cancellation.IsCancellationRequested) return false;
                            try
                            {
                                if (TryInvokeOverflowButton(matches[index], cancellation)) return true;
                            }
                            catch (ElementNotAvailableException) { }
                            catch (InvalidOperationException) { }
                            catch (COMException) { }
                            catch (UnauthorizedAccessException) { }
                        }
                    }
                    catch (ElementNotAvailableException) { }
                    catch (InvalidOperationException) { }
                    catch (COMException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }

        private static bool TryInvokeOverflowButton(AutomationElement element, CancellationToken cancellation)
        {
            string id = element.Current.AutomationId, name = element.Current.Name ?? "", className = element.Current.ClassName ?? "";
            string label = name.Split(',')[0].Trim();
            var control = element.Current.ControlType;
            if (className == "SystemTray.ChevronIconView" && control != ControlType.Button && control != ControlType.CheckBox)
            {
                var nested = element.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                if (nested != null) element = nested;
            }
            else if ((control != ControlType.Button && control != ControlType.CheckBox)
                || !IsTrayOverflowButton(id, className, label))
                return false;
            if (!element.Current.IsEnabled || cancellation.IsCancellationRequested) return false;
            object pattern;
            if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
            {
                var expand = (ExpandCollapsePattern)pattern;
                if (expand.Current.ExpandCollapseState != ExpandCollapseState.Collapsed && FindVisibleOverflow() == IntPtr.Zero)
                {
                    expand.Collapse();
                    for (int step = 0; step < 4 && expand.Current.ExpandCollapseState != ExpandCollapseState.Collapsed; step++)
                    {
                        Thread.Sleep(30);
                        if (cancellation.IsCancellationRequested) return false;
                    }
                }
                expand.Expand();
            }
            else if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern))
            {
                var toggle = (TogglePattern)pattern;
                if (toggle.Current.ToggleState == ToggleState.On && FindVisibleOverflow() == IntPtr.Zero)
                {
                    toggle.Toggle();
                    for (int step = 0; step < 4 && toggle.Current.ToggleState == ToggleState.On; step++)
                    {
                        Thread.Sleep(30);
                        if (cancellation.IsCancellationRequested) return false;
                    }
                }
                if (FindVisibleOverflow() == IntPtr.Zero) toggle.Toggle();
            }
            else if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                ((InvokePattern)pattern).Invoke();
            else return false;
            return true;
        }

        internal static bool IsTrayOverflowButton(string id, string className, string label)
        {
            return className == "SystemTray.ChevronIconView"
                || id == "ShowHiddenIcons" || id == "SystemTray.Overflow" || id == "SystemTray.ChevronIconView" || id == "NotificationChevron"
                || ((string.IsNullOrEmpty(id) || id == "OverflowButton" || id == "OverflowChevron" || id == "SystemTrayIcon"
                        || className == "SystemTray.OmniButton")
                    && (string.Equals(label, "Show hidden icons", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(label, "Gizli simgeleri göster", StringComparison.OrdinalIgnoreCase)));
        }

        private static bool SendKeyTap(ushort vk)
        {
            var inputs = new[]
            {
                KeyInput(vk, 0),
                KeyInput(vk, KeyEventKeyUp)
            };
            return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(NativeInput))) == inputs.Length;
        }

        private static bool SendWinChord(ushort vk)
        {
            var inputs = new[]
            {
                KeyInput(VkLWin, 0),
                KeyInput(vk, 0),
                KeyInput(vk, KeyEventKeyUp),
                KeyInput(VkLWin, KeyEventKeyUp)
            };
            return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(NativeInput))) == inputs.Length;
        }

        private static NativeInput KeyInput(ushort vk, uint flags)
        {
            return new NativeInput
            {
                Type = InputKeyboard,
                Data = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Flags = flags } }
            };
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(NativeSize size, uint flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize { internal int Width; internal int Height; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeInput { internal uint Type; internal InputUnion Data; }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] internal MouseInput Mouse;
            [FieldOffset(0)] internal KeyboardInput Keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput { internal int Dx, Dy; internal uint MouseData, Flags, Time; internal IntPtr ExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput { internal ushort Vk, Scan; internal uint Flags, Time; internal IntPtr ExtraInfo; }

        private delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time);
        private delegate bool EnumWindow(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, IntPtr title);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, EnumWindow callback, IntPtr parameter);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IntPtr ppv);
    }
}
