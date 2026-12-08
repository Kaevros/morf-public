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
        private const ushort VkA = 0x41, VkB = 0x42, VkN = 0x4E, VkR = 0x52, VkS = 0x53;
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
            IntPtr overflow = await InvokeAndWaitForOverflowAsync(tray, placeCover, cancellation);
            if (overflow == IntPtr.Zero)
            {
                cancellation.ThrowIfCancellationRequested();
                tray = revealTray();
                if (tray != IntPtr.Zero)
                {
                    placeCover();
                    overflow = await InvokeAndWaitForOverflowAsync(tray, placeCover, cancellation);
                    if (overflow == IntPtr.Zero && SendWinChord(VkB))
                    {
                        // Some auto-hidden shells expose the chevron only when the tray receives focus.
                        await Task.Delay(120, cancellation);
                        placeCover();
                        overflow = await InvokeAndWaitForOverflowAsync(tray, placeCover, cancellation);
                    }
                }
            }
            return overflow;
        }

        internal sealed class QuickActionResult
        {
            internal bool Invoked;
            internal bool? Enabled;
            internal IntPtr Window;
        }

        internal static async Task<QuickActionResult> InvokeQuickActionAsync(bool toggle, CancellationToken cancellation, params string[] names)
        {
            var result = new QuickActionResult();
            if (!OpenQuickSettings()) return result;
            if (Environment.OSVersion.Version.Build < 22000) return result;
            for (int attempt = 0; attempt < 7; attempt++)
            {
                await Task.Delay(attempt == 0 ? 150 : 95, cancellation);
                IntPtr foreground = GetForegroundWindow();
                if (!IsNativeShellHost(foreground)) continue;
                result = await Task.Run(() => TryQuickAction(foreground, toggle, names, cancellation), cancellation);
                if (result.Invoked) return result;
            }
            return result;
        }

        internal static void CloseQuickAction(QuickActionResult result)
        {
            if (result != null && result.Window != IntPtr.Zero && result.Window == GetForegroundWindow())
                SendKeyTap(0x1B);
        }

        private static QuickActionResult TryQuickAction(IntPtr foreground, bool toggle, string[] names, CancellationToken cancellation)
        {
            var result = new QuickActionResult();
            try
            {
                var root = AutomationElement.FromHandle(foreground);
                if (root == null || cancellation.IsCancellationRequested || foreground != GetForegroundWindow()) return result;
                var controlTypes = new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox));
                var elements = FindQuickSettingsControls(root, foreground, controlTypes);
                if (!IsQuickSettingsSurface(root.Current.Name, elements)) return result;
                result.Window = foreground;
                for (int index = 0; index < Math.Min(elements.Count, 230); index++)
                {
                    var element = elements[index];
                    if (!MatchesQuickActionName(element.Current.Name, names) && !MatchesQuickActionName(element.Current.AutomationId, names)) continue;
                    if (!element.Current.IsEnabled || cancellation.IsCancellationRequested || foreground != GetForegroundWindow()) return result;
                    object pattern;
                    if (element.Current.IsOffscreen)
                    {
                        if (!element.TryGetCurrentPattern(ScrollItemPattern.Pattern, out pattern)) continue;
                        ((ScrollItemPattern)pattern).ScrollIntoView();
                    }
                    if (cancellation.IsCancellationRequested || foreground != GetForegroundWindow()) return result;
                    if (toggle && element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern))
                    {
                        var control = (TogglePattern)pattern;
                        var previous = control.Current.ToggleState;
                        control.Toggle();
                        result.Invoked = true;
                        var current = control.Current.ToggleState;
                        if (previous != current && current != ToggleState.Indeterminate) result.Enabled = current == ToggleState.On;
                        return result;
                    }
                    if (!toggle && element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
                    {
                        ((ExpandCollapsePattern)pattern).Expand();
                        result.Invoked = true;
                        return result;
                    }
                    if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                    {
                        ((InvokePattern)pattern).Invoke();
                        result.Invoked = true;
                        return result;
                    }
                }
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            catch (COMException) { }
            return result;
        }

        private static AutomationElementCollection FindQuickSettingsControls(AutomationElement root, IntPtr foreground, System.Windows.Automation.Condition controlTypes)
        {
            var elements = root.FindAll(TreeScope.Descendants, controlTypes);
            if (elements.Count > 0) return elements;
            // The Windows 11 control center hosts its accessibility tree in an input-site child HWND.
            var children = new List<IntPtr>();
            EnumChildWindows(foreground, (window, parameter) =>
            {
                children.Add(window);
                return children.Count < 24;
            }, IntPtr.Zero);
            foreach (var window in children)
            {
                var child = AutomationElement.FromHandle(window);
                if (child == null) continue;
                var controls = child.FindAll(TreeScope.Descendants, controlTypes);
                if (controls.Count > 0 && IsQuickSettingsSurface(child.Current.Name, controls)) return controls;
            }
            return elements;
        }

        private static bool IsQuickSettingsSurface(string windowTitle, AutomationElementCollection elements)
        {
            if (MatchesQuickActionName(windowTitle, new[] { "Quick Settings", "Hızlı Ayarlar", "Control Center" })) return true;
            bool bluetooth = false, wifi = false, airplane = false;
            for (int i = 0; i < Math.Min(elements.Count, 230); i++)
            {
                string name = elements[i].Current.Name;
                string id = elements[i].Current.AutomationId;
                if (id == "Microsoft.QuickAction.Bluetooth") bluetooth = true;
                if (id == "Microsoft.QuickAction.WiFi") wifi = true;
                if (id == "Microsoft.QuickAction.AirplaneMode") airplane = true;
                bluetooth |= MatchesQuickActionName(name, new[] { "Bluetooth", "Manage Bluetooth devices", "Bluetooth cihazlarını yönet" });
                wifi |= MatchesQuickActionName(name, new[] { "Wi-Fi", "Manage Wi-Fi connections", "Wi-Fi bağlantılarını yönet" });
                airplane |= MatchesQuickActionName(name, new[] { "Airplane mode", "Uçak modu" });
                if (bluetooth && wifi || wifi && airplane || bluetooth && airplane) return true;
            }
            return false;
        }

        internal static bool MatchesQuickActionName(string observed, string[] names)
        {
            if (string.IsNullOrWhiteSpace(observed)) return false;
            foreach (string name in names)
            {
                if (string.Equals(observed, name, StringComparison.CurrentCultureIgnoreCase)) return true;
                if (observed.StartsWith(name + ",", StringComparison.CurrentCultureIgnoreCase))
                {
                    string state = observed.Substring(name.Length + 1).Trim();
                    if (string.Equals(state, "on", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(state, "off", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(state, "açık", StringComparison.CurrentCultureIgnoreCase)
                        || string.Equals(state, "kapalı", StringComparison.CurrentCultureIgnoreCase)) return true;
                }
            }
            return false;
        }

        private static bool IsNativeShellHost(IntPtr window)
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
            if (loaded != null)
            {
                lock (ShellIconLock)
                {
                    if (ShellIconCache.Count > 256) ShellIconCache.Clear();
                    ShellIconCache[cacheKey] = loaded;
                }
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
            uint process;
            if (GetWindowThreadProcessId(tray, out process) == 0) return IntPtr.Zero;
            var opened = new TaskCompletionSource<IntPtr>(TaskCreationOptions.RunContinuationsAsynchronously);
            WinEvent callback = (_, kind, window, objectId, childId, thread, time) =>
            {
                if (objectId == 0 && childId == 0 && window != IntPtr.Zero && (window == tray || IsOverflowWindow(window)))
                {
                    placeCover();
                    if (window != tray) opened.TrySetResult(window);
                }
            };
            IntPtr hook = SetWinEventHook(show, show, IntPtr.Zero, callback, process, 0, 0);
            try
            {
                if (!await Task.Run(() => TryInvokeSystemTrayOverflow(tray, cancellation), cancellation))
                    return IntPtr.Zero;
                cancellation.ThrowIfCancellationRequested();
                IntPtr overflow = FindVisibleOverflow();
                if (overflow != IntPtr.Zero || hook == IntPtr.Zero) return overflow;
                var timeout = Task.Delay(1000, cancellation);
                await Task.WhenAny(opened.Task, timeout);
                cancellation.ThrowIfCancellationRequested();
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
                var roots = new List<IntPtr> { tray };
                EnumChildWindows(tray, (window, _) =>
                {
                    var name = new StringBuilder(96);
                    GetClassName(window, name, name.Capacity);
                    if (name.ToString() == "Windows.UI.Input.InputSite.WindowClass" || name.ToString() == "TrayNotifyWnd")
                        roots.Add(window);
                    return roots.Count < 16;
                }, IntPtr.Zero);
                var condition = new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "ShowHiddenIcons"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "NotificationChevron"));
                foreach (IntPtr handle in roots)
                {
                    if (cancellation.IsCancellationRequested) return false;
                    var root = AutomationElement.FromHandle(handle);
                    if (root == null) continue;
                    var matches = root.FindAll(TreeScope.Descendants, condition);
                    for (int index = 0; index < Math.Min(matches.Count, 220); index++)
                        if (TryInvokeOverflowButton(matches[index], cancellation)) return true;
                }
            }
            catch { }
            return false;
        }

        private static bool TryInvokeOverflowButton(AutomationElement element, CancellationToken cancellation)
        {
            string id = element.Current.AutomationId, name = element.Current.Name ?? "";
            string label = name.Split(',')[0].Trim();
            bool hiddenIcons = id == "ShowHiddenIcons" || id == "SystemTray.Overflow" || id == "NotificationChevron" || id == "OverflowButton" ||
                string.Equals(label, "Show hidden icons", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(label, "Gizli simgeleri göster", StringComparison.OrdinalIgnoreCase);
            if (!hiddenIcons || !element.Current.IsEnabled || cancellation.IsCancellationRequested) return false;
            object pattern;
            if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
                ((ExpandCollapsePattern)pattern).Expand();
            else if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                ((InvokePattern)pattern).Invoke();
            else if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern))
            {
                var toggle = (TogglePattern)pattern;
                if (toggle.Current.ToggleState == ToggleState.Off) toggle.Toggle();
            }
            else
            {
                if (!element.Current.IsKeyboardFocusable || element.Current.IsOffscreen) return false;
                element.SetFocus();
                return !cancellation.IsCancellationRequested && element.Equals(AutomationElement.FocusedElement) && SendKeyTap(0x20);
            }
            return true;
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
