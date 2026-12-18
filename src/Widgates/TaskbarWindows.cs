using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Widgates
{
    internal sealed class TaskbarEntry
    {
        internal IntPtr Handle;
        internal uint ProcessId;
        internal long ProcessStarted;
        internal string Application, ExecutablePath, Title;
        internal bool Minimized;
    }

    internal sealed class TaskbarWindows : IDisposable
    {
        private const uint ForegroundEvent = 0x0003;
        private const uint DestroyEvent = 0x8001;
        private const uint NameEvent = 0x800C;
        private const uint LocationEvent = 0x800B;
        private const uint ContentScrolledEvent = 0x8015, ScrollingEndEvent = 0x0013;
        private const int ToolWindow = 0x80, AppWindow = 0x40000;
        private const uint WmGetIcon = 0x007F;
        private const uint WmClose = 0x0010;
        private const uint SmtoAbortIfHung = 0x0002;
        private const uint ShgfiIcon = 0x000000100;
        private const uint ShgfiLargeIcon = 0x000000000;

        private readonly WinEvent callback;
        private readonly List<IntPtr> hooks = new List<IntPtr>();
        private readonly Action changed, activeContentScrolled;
        private readonly uint ownProcess = GetCurrentProcessId();
        private readonly HashSet<IntPtr> knownWindows = new HashSet<IntPtr>();
        private readonly Dictionary<uint, ProcessIdentity> processes = new Dictionary<uint, ProcessIdentity>();
        private static readonly object IconLock = new object();
        private static readonly Dictionary<string, BitmapSource> FileIconCache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private bool disposed;

        internal TaskbarWindows(Action changed, Action activeContentScrolled)
        {
            this.changed = changed;
            this.activeContentScrolled = activeContentScrolled;
            callback = OnEvent;
            Watch(ForegroundEvent, ForegroundEvent);
            Watch(0x0016, 0x0017); // Minimize start and end.
            Watch(DestroyEvent, 0x8003); // Destroy, show and hide.
            Watch(LocationEvent, NameEvent);
            Watch(ContentScrolledEvent, ContentScrolledEvent);
            Watch(ScrollingEndEvent, ScrollingEndEvent);
            Watch(0x8017, 0x8018); // Cloak and uncloak.
        }

        private void Watch(uint first, uint last)
        {
            const uint outOfContextSkipOwnProcess = 2;
            IntPtr hook = SetWinEventHook(first, last, IntPtr.Zero, callback, 0, 0, outOfContextSkipOwnProcess);
            if (hook != IntPtr.Zero) hooks.Add(hook);
        }

        internal List<TaskbarEntry> Read()
        {
            var entries = new List<TaskbarEntry>();
            var activeProcesses = new HashSet<uint>();
            IntPtr shell = GetShellWindow();
            knownWindows.Clear();
            EnumWindows((window, data) =>
            {
                if (window == shell || !IsCandidate(window)) return true;
                uint process;
                if (GetWindowThreadProcessId(window, out process) == 0 || process == ownProcess) return true;
                var title = new StringBuilder(260);
                if (GetWindowText(window, title, title.Capacity) == 0) return true;
                string displayTitle = DisplayTitle(title);
                if (displayTitle.Length == 0) return true;
                if (IsCloaked(window)) return true;

                ProcessIdentity identity;
                if (!processes.TryGetValue(process, out identity))
                {
                    identity = ReadProcessIdentity(process);
                    processes.Add(process, identity);
                }
                long processStarted = identity.IsUwpHost ? 0 : identity.Started;
                if (identity.IsUwpHost)
                {
                    uint childPid = FindUwpChildProcess(window, process);
                    if (childPid != 0)
                    {
                        ProcessIdentity childIdentity;
                        if (!processes.TryGetValue(childPid, out childIdentity))
                        {
                            childIdentity = ReadProcessIdentity(childPid);
                            processes.Add(childPid, childIdentity);
                        }
                        activeProcesses.Add(childPid);
                        identity = childIdentity;
                    }
                }
                activeProcesses.Add(process);
                knownWindows.Add(window);
                entries.Add(new TaskbarEntry
                {
                    Handle = window,
                    ProcessId = process,
                    ProcessStarted = processStarted,
                    Title = displayTitle,
                    ExecutablePath = identity.ExecutablePath,
                    Application = identity.Key ?? ("window:" + window.ToInt64()),
                    Minimized = IsIconic(window)
                });
                return entries.Count < 256;
            }, IntPtr.Zero);
            foreach (uint process in new List<uint>(processes.Keys))
                if (!activeProcesses.Contains(process)) processes.Remove(process);
            return entries;
        }

        private static string DisplayTitle(StringBuilder title)
        {
            var display = new StringBuilder(title.Length);
            for (int index = 0; index < title.Length; index++)
            {
                char value = title[index];
                if (!char.IsControl(value) && char.GetUnicodeCategory(value) != UnicodeCategory.Format)
                    display.Append(value);
            }
            return display.ToString().Trim();
        }

        internal static bool IsCloaked(IntPtr window)
        {
            uint cloaked;
            return DwmGetWindowAttribute(window, 14, out cloaked, sizeof(uint)) == 0 && cloaked != 0;
        }

        private static bool IsCandidate(IntPtr window)
        {
            if (!IsWindowVisible(window) || GetAncestor(window, 2) != window) return false;
            int style = GetWindowLong(window, -20);
            if ((style & AppWindow) == 0 && ((style & ToolWindow) != 0 || GetWindow(window, 4) != IntPtr.Zero))
                return false;
            var className = new StringBuilder(64);
            if (GetClassName(window, className, className.Capacity) > 0)
            {
                string cls = className.ToString();
                if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" || cls == "Progman" || cls == "WorkerW" || cls == "Windows.UI.Core.CoreWindow")
                    return false;
            }
            return true;
        }

        private void OnEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (disposed || window == IntPtr.Zero || childId != 0) return;
            if (kind == ContentScrolledEvent || kind == ScrollingEndEvent)
            {
                if (GetAncestor(window, 2) == GetForegroundWindow()) activeContentScrolled();
                return;
            }
            if (objectId != 0) return;
            if (kind == LocationEvent && window != ActiveWindow) return;
            if (kind == ForegroundEvent || knownWindows.Contains(window) || (kind != DestroyEvent && IsCandidate(window)))
                changed();
        }

        private static ProcessIdentity ReadProcessIdentity(uint processId)
        {
            IntPtr process = OpenProcess(0x1000, false, processId);
            if (process == IntPtr.Zero) return new ProcessIdentity { Key = "pid:" + processId };
            try
            {
                string executable = null;
                int capacity = 1024;
                var path = new StringBuilder(capacity);
                if (QueryFullProcessImageName(process, 0, path, ref capacity))
                    executable = path.ToString();

                int length = 256;
                long started = CreationTime(process);
                var identity = new StringBuilder(length);
                if (GetApplicationUserModelId(process, ref length, identity) == 0 && identity.Length > 0)
                    return new ProcessIdentity { Key = "app:" + identity, ExecutablePath = executable, Started = started };

                if (string.IsNullOrEmpty(executable))
                    return new ProcessIdentity { Key = "pid:" + processId };

                var name = Path.GetFileName(executable);
                if (string.Equals(name, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "WWAHost.exe", StringComparison.OrdinalIgnoreCase))
                    return new ProcessIdentity { Key = null, ExecutablePath = executable, IsUwpHost = true };

                return new ProcessIdentity { Key = executable, ExecutablePath = executable, Started = started };
            }
            finally { CloseHandle(process); }
        }

        internal static bool IsOwnProcess(IntPtr window)
        {
            if (window == IntPtr.Zero) return false;
            uint pid;
            return GetWindowThreadProcessId(window, out pid) != 0 && pid == GetCurrentProcessId();
        }

        internal static IntPtr ActiveWindow
        {
            get
            {
                IntPtr foreground = GetForegroundWindow();
                return IsCandidate(foreground) ? foreground : GetAncestor(foreground, 3);
            }
        }

        internal static bool OverlapsTaskbar(IntPtr window, Rect taskbar)
        {
            if (taskbar.IsEmpty || !IsCandidate(window) || IsIconic(window) || IsCloaked(window)) return false;
            WindowBounds bounds;
            if (ReadFrameBounds(window, 9, out bounds, Marshal.SizeOf(typeof(WindowBounds))) != 0
                && !GetWindowRect(window, out bounds)) return false;
            if (bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) return false;
            var overlap = Rect.Intersect(new Rect(new Point(bounds.Left, bounds.Top), new Point(bounds.Right, bounds.Bottom)), taskbar);
            return !overlap.IsEmpty && overlap.Width > 0 && overlap.Height > 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowBounds { internal int Left, Top, Right, Bottom; }

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int ReadFrameBounds(IntPtr window, uint attribute, out WindowBounds bounds, int size);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out WindowBounds bounds);

        internal static bool Activate(TaskbarEntry entry)
        {
            if (entry == null) return false;
            uint process;
            IntPtr window = entry.Handle;
            if (GetWindowThreadProcessId(window, out process) == 0 || process != entry.ProcessId || !IsCandidate(window)) return false;
            IntPtr popup = GetLastActivePopup(window);
            if (popup != window && GetWindowThreadProcessId(popup, out process) != 0 && process == entry.ProcessId && IsWindowVisible(popup))
                window = popup;
            if (IsIconic(entry.Handle) && !ShowWindowAsync(entry.Handle, 9)) return false; // SW_RESTORE
            return SetForegroundWindow(window);
        }

        internal static bool ToggleOrActivate(TaskbarEntry entry, IntPtr currentActive)
        {
            if (entry == null) return false;
            if (!IsIconic(entry.Handle) && entry.Handle == currentActive)
            {
                uint process;
                return GetWindowThreadProcessId(entry.Handle, out process) != 0 && process == entry.ProcessId
                    && ShowWindowAsync(entry.Handle, 6); // SW_MINIMIZE
            }
            return Activate(entry);
        }

        internal static void Minimize(TaskbarEntry entry)
        {
            if (entry == null) return;
            uint process;
            if (GetWindowThreadProcessId(entry.Handle, out process) != 0 && process == entry.ProcessId)
                ShowWindowAsync(entry.Handle, 6);
        }

        internal static void CloseWindow(TaskbarEntry entry)
        {
            if (entry == null) return;
            uint process;
            if (GetWindowThreadProcessId(entry.Handle, out process) != 0 && process == entry.ProcessId)
                PostMessage(entry.Handle, WmClose, IntPtr.Zero, IntPtr.Zero);
        }

        internal static bool IsCurrent(TaskbarEntry entry)
        {
            uint process;
            return entry != null && GetWindowThreadProcessId(entry.Handle, out process) != 0 && process == entry.ProcessId
                && IsCandidate(entry.Handle) && !IsCloaked(entry.Handle);
        }

        internal static bool CanEndTask(TaskbarEntry entry)
        {
            return entry != null && entry.ProcessId != 0 && entry.ProcessId != GetCurrentProcessId()
                && entry.ProcessStarted != 0 && IsEndTaskPath(entry.ExecutablePath);
        }

        internal static bool IsEndTaskPath(string path)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
            return !string.IsNullOrEmpty(path) && !path.StartsWith(windows, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool EndTask(TaskbarEntry entry)
        {
            if (!CanEndTask(entry) || !IsCurrent(entry)) return false;
            IntPtr process = OpenProcess(0x1001, false, entry.ProcessId); // QUERY_LIMITED_INFORMATION | TERMINATE.
            if (process == IntPtr.Zero) return false;
            try
            {
                bool critical;
                int length = 1024;
                var path = new StringBuilder(length);
                return CreationTime(process) == entry.ProcessStarted && IsProcessCritical(process, out critical) && !critical
                    && QueryFullProcessImageName(process, 0, path, ref length)
                    && string.Equals(path.ToString(), entry.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                    && IsCurrent(entry) && TerminateProcess(process, 1);
            }
            finally { CloseHandle(process); }
        }

        private static long CreationTime(IntPtr process)
        {
            long created, exited, kernel, user;
            return GetProcessTimes(process, out created, out exited, out kernel, out user) ? created : 0;
        }

        internal static bool Launch(string target, string arguments = null, string verb = null)
        {
            if (string.IsNullOrWhiteSpace(target)) return false;
            try
            {
                var info = new ProcessStartInfo(target) { UseShellExecute = true };
                if (!string.IsNullOrWhiteSpace(arguments)) info.Arguments = arguments;
                if (!string.IsNullOrWhiteSpace(verb)) info.Verb = verb;
                using (Process.Start(info)) { }
                return true;
            }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (FileNotFoundException) { return false; }
        }

        internal static BitmapSource ReadIcon(TaskbarEntry entry)
        {
            if (entry == null) return null;
            if (!string.IsNullOrEmpty(entry.Application) && entry.Application.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
            {
                var uwpIcon = TaskbarNativeShell.LoadShellItemIcon("shell:AppsFolder\\" + entry.Application.Substring(4), 48);
                if (uwpIcon != null) return uwpIcon;
            }
            uint process;
            if (GetWindowThreadProcessId(entry.Handle, out process) != 0 && process == entry.ProcessId)
            {
                IntPtr icon = QueryWindowIcon(entry.Handle);
                if (icon != IntPtr.Zero)
                {
                    var fromWindow = FromHIconCopy(icon);
                    if (fromWindow != null) return fromWindow;
                }
            }
            if (!string.IsNullOrEmpty(entry.ExecutablePath))
                return ReadFileIcon(entry.ExecutablePath);
            return null;
        }

        internal static bool TryGetCachedFileIcon(string path, out BitmapSource icon)
        {
            icon = null;
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                return TaskbarNativeShell.TryGetCachedShellItemIcon(path, 48, out icon);
            lock (IconLock)
            {
                if (FileIconCache.TryGetValue(path, out icon)) return true;
            }
            return TaskbarNativeShell.TryGetCachedShellItemIcon(path, 48, out icon);
        }

        internal static BitmapSource ReadFileIcon(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                return TaskbarNativeShell.LoadShellItemIcon(path, 48);
            lock (IconLock)
            {
                BitmapSource cached;
                if (FileIconCache.TryGetValue(path, out cached)) return cached;
            }
            BitmapSource loaded = null;
            string iconSource = path;
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                int customIndex;
                string customIcon = TaskbarPins.ResolveShortcutIconLocation(path, out customIndex);
                if (!string.IsNullOrEmpty(customIcon) && File.Exists(customIcon))
                {
                    if (customIcon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                        loaded = TaskbarNativeShell.LoadShellItemIcon(customIcon, 48) ?? ExtractIndexedIcon(customIcon, customIndex);
                    else
                        loaded = ExtractIndexedIcon(customIcon, customIndex);
                }
                if (loaded == null)
                {
                    string resolved = TaskbarPins.ResolveShortcutTarget(path);
                    if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
                        iconSource = resolved;
                }
            }
            if (loaded == null)
                loaded = TaskbarNativeShell.LoadShellItemIcon(iconSource, 48) ?? ExtractShellIcon(iconSource);
            lock (IconLock)
            {
                if (FileIconCache.Count >= 512)
                {
                    var remove = new List<string>();
                    int half = FileIconCache.Count / 2;
                    foreach (var key in FileIconCache.Keys)
                    {
                        remove.Add(key);
                        if (remove.Count >= half) break;
                    }
                    foreach (var key in remove) FileIconCache.Remove(key);
                }
                FileIconCache[path] = loaded;
            }
            return loaded;
        }

        private static BitmapSource ExtractIndexedIcon(string filePath, int iconIndex)
        {
            IntPtr large = IntPtr.Zero;
            IntPtr small = IntPtr.Zero;
            try
            {
                uint count = ExtractIconEx(filePath, iconIndex, ref large, ref small, 1);
                IntPtr chosen = large != IntPtr.Zero ? large : small;
                if (count > 0 && chosen != IntPtr.Zero) return FromHIconCopy(chosen);
                return null;
            }
            catch (Exception) { return null; }
            finally
            {
                if (large != IntPtr.Zero) DestroyIcon(large);
                if (small != IntPtr.Zero) DestroyIcon(small);
            }
        }

        private static uint FindUwpChildProcess(IntPtr hostWindow, uint hostProcess)
        {
            uint found = 0;
            EnumChildWindows(hostWindow, (child, _) =>
            {
                uint pid;
                if (GetWindowThreadProcessId(child, out pid) != 0 && pid != 0 && pid != hostProcess)
                {
                    found = pid;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static IntPtr QueryWindowIcon(IntPtr hwnd)
        {
            IntPtr result;
            if (SendMessageTimeout(hwnd, WmGetIcon, new IntPtr(1), IntPtr.Zero, SmtoAbortIfHung, 80, out result) != IntPtr.Zero && result != IntPtr.Zero)
                return result;
            if (SendMessageTimeout(hwnd, WmGetIcon, new IntPtr(2), IntPtr.Zero, SmtoAbortIfHung, 80, out result) != IntPtr.Zero && result != IntPtr.Zero)
                return result;
            IntPtr cls = ClassIcon(hwnd, -14); // GCLP_HICON (large)
            if (cls != IntPtr.Zero) return cls;
            return ClassIcon(hwnd, -34); // GCLP_HICONSM (small)
        }

        private static BitmapSource ExtractShellIcon(string path)
        {
            var info = new ShFileInfo();
            IntPtr result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(typeof(ShFileInfo)), ShgfiIcon | ShgfiLargeIcon);
            if (result == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            catch (ArgumentException) { return null; }
            catch (Win32Exception) { return null; }
            finally { DestroyIcon(info.Icon); }
        }

        private static BitmapSource FromHIconCopy(IntPtr icon)
        {
            IntPtr copy = CopyIcon(icon);
            if (copy == IntPtr.Zero) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(copy, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            catch (ArgumentException) { return null; }
            catch (Win32Exception) { return null; }
            finally { DestroyIcon(copy); }
        }

        private static IntPtr ClassIcon(IntPtr window, int index)
        {
            return IntPtr.Size == 8 ? GetClassIcon64(window, index) : new IntPtr(unchecked((int)GetClassIcon32(window, index)));
        }

        public void Dispose()
        {
            disposed = true;
            foreach (IntPtr hook in hooks) UnhookWinEvent(hook);
            hooks.Clear();
        }

        private struct ProcessIdentity
        {
            internal string Key;
            internal string ExecutablePath;
            internal bool IsUwpHost;
            internal long Started;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileInfo
        {
            internal IntPtr Icon;
            internal int IconIndex;
            internal uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            internal string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            internal string TypeName;
        }

        private delegate bool EnumWindow(IntPtr window, IntPtr data);
        private delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder className, int capacity);
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassIcon64(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "GetClassLongW")] private static extern uint GetClassIcon32(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern IntPtr CopyIcon(IntPtr icon);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder title, int capacity);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out uint value, int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string file, int index, ref IntPtr large, ref IntPtr small, uint count);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll")] private static extern bool IsProcessCritical(IntPtr process, [MarshalAs(UnmanagedType.Bool)] out bool critical);
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr process, uint exitCode);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int length);
        [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int GetApplicationUserModelId(IntPtr process, ref int length, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder identity);
    }
}
