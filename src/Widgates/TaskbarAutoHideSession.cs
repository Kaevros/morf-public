using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

namespace Widgates
{
    internal sealed class TaskbarAutoHideSession
    {
        private const uint GetState = 4, GetPosition = 5, SetState = 10, AutoHide = 1, KnownFlags = 3;
        private const uint EventObjectShow = 0x8002, WinEventOutOfContext = 0x0000;
        private const int SwHide = 0, SwShowWithoutActivation = 4;
        private const uint ShowWithoutMoving = 0x0257; // SHOWWINDOW, NOACTIVATE, NOMOVE, NOSIZE, NOZORDER, NOOWNERZORDER.
        private const string JournalKey = @"Software\Morf", JournalValue = "TaskbarAutoHideRestoreV1";
        private const string HiddenJournalValue = "TaskbarHiddenRestoreV1";
        private const string PrimaryHiddenJournalValue = "TaskbarPrimaryHiddenRestoreV2";
        private const string WorkAreaJournalValue = "TaskbarWorkAreaRestoreV3";
        private delegate void WinEventDelegate(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        private static readonly object ProcessLeaseLock = new object();
        private static TaskbarAutoHideSession activeProcessOwner;
        private Mutex lease;
        private IntPtr showHook;
        private WinEventDelegate showCallback;
        private uint hookedShellProcess;
        private IntPtr cachedPrimary;
        private bool active;
        private bool hideSuspended;
        private bool recoveryPending;
        private bool releaseWorkArea;
        private bool revealedRepositioned;
        private NativeBounds revealedOriginalRect;

        internal bool Active { get { return active; } }

        internal IntPtr RevealTray()
        {
            uint process;
            IntPtr tray = GetTaskbarWindow(out process);
            if (!active || tray == IntPtr.Zero) return tray;
            hideSuspended = true;
            revealedRepositioned = false;
            bool visible = SetVisible(tray, true);
            if (visible && !IsOnDisplay(tray))
            {
                NativeBounds original;
                var display = new MonitorBounds { Size = Marshal.SizeOf(typeof(MonitorBounds)) };
                if (GetWindowRect(tray, out original) && GetMonitorInfo(MonitorFromWindow(tray, 2), ref display))
                {
                    int trayHeight = Math.Max(40, Math.Min(96, original.Bottom - original.Top));
                    int screenWidth = Math.Max(320, display.Screen.Right - display.Screen.Left);
                    int targetTop = display.Screen.Bottom - trayHeight;
                    revealedOriginalRect = original;
                    if (SetWindowPos(tray, IntPtr.Zero, display.Screen.Left, targetTop, screenWidth, trayHeight, ShowWithoutMoving & ~3u))
                        revealedRepositioned = true;
                }
            }
            return visible ? tray : IntPtr.Zero;
        }

        internal void FinishTrayReveal()
        {
            if (!hideSuspended) return;
            hideSuspended = false;
            bool repositioned = revealedRepositioned;
            revealedRepositioned = false;
            if (active) SetNativeTaskbarsVisible(false, false);
            if (repositioned)
            {
                uint process;
                IntPtr tray = GetTaskbarWindow(out process);
                int w = revealedOriginalRect.Right - revealedOriginalRect.Left;
                int h = revealedOriginalRect.Bottom - revealedOriginalRect.Top;
                if (tray != IntPtr.Zero && w > 0 && h > 0)
                    SetWindowPos(tray, IntPtr.Zero, revealedOriginalRect.Left, revealedOriginalRect.Top, w, h, 0x0214u);
            }
        }

        internal bool Enable(bool freeWorkArea)
        {
            if (active)
            {
                if (releaseWorkArea == freeWorkArea) return true;
                if (!Disable()) return false;
            }
            if (lease == null) lease = Acquire();
            if (lease == null) return false;

            bool enabled = false;
            try
            {
                if (!RestoreIfNeeded()) return false;
                if (!WriteJournal(PrimaryHiddenJournalValue, true)) return false;
                uint originalState;
                if (freeWorkArea)
                {
                    if (!TryRead(out originalState)) return false;
                    if ((originalState & AutoHide) == 0 && (!WriteJournal(WorkAreaJournalValue, true) || !ChangeState(true)))
                        return false;
                }
                releaseWorkArea = freeWorkArea;
                active = true;
                lock (ProcessLeaseLock) activeProcessOwner = this;
                if (!EnsureShowHook() || !SetNativeTaskbarsVisible(false, false))
                    return false;
                enabled = true;
                return true;
            }
            finally
            {
                if (!enabled) Disable();
            }
        }

        internal bool ReapplyHidden(bool freeWorkArea)
        {
            if (!active || releaseWorkArea != freeWorkArea) return Enable(freeWorkArea);
            hideSuspended = false;
            if ((!releaseWorkArea || ChangeState(true)) && EnsureShowHook() && SetNativeTaskbarsVisible(false, false)) return true;
            Disable();
            return false;
        }

        internal bool Disable()
        {
            active = false;
            hideSuspended = false;
            revealedRepositioned = false;
            releaseWorkArea = false;
            UnhookShow();
            lock (ProcessLeaseLock)
            {
                if (ReferenceEquals(activeProcessOwner, this)) activeProcessOwner = null;
            }
            if (lease == null && !recoveryPending) return true;
            if (lease == null) lease = Acquire();
            if (lease == null) return false;
            try
            {
                recoveryPending = !RestoreIfNeeded();
                return !recoveryPending;
            }
            finally { lease.Dispose(); lease = null; }
        }

        internal static bool RecoverCurrentProcess()
        {
            TaskbarAutoHideSession owner;
            lock (ProcessLeaseLock) owner = activeProcessOwner;
            if (owner != null)
            {
                try { owner.Disable(); }
                catch (Exception) { }
            }
            return Recover();
        }

        internal static bool Recover()
        {
            using (var guard = Acquire())
                return guard == null || RestoreIfNeeded();
        }

        private bool EnsureShowHook()
        {
            uint taskbarProcess;
            IntPtr primary = GetTaskbarWindow(out taskbarProcess);
            if (primary == IntPtr.Zero || taskbarProcess == 0) return false;
            cachedPrimary = primary;
            if (showHook != IntPtr.Zero && hookedShellProcess == taskbarProcess) return true;
            UnhookShow();
            showCallback = OnShellObjectShow;
            showHook = SetWinEventHook(EventObjectShow, EventObjectShow, IntPtr.Zero, showCallback, taskbarProcess, 0, WinEventOutOfContext);
            hookedShellProcess = showHook != IntPtr.Zero ? taskbarProcess : 0;
            return showHook != IntPtr.Zero;
        }

        private void UnhookShow()
        {
            if (showHook != IntPtr.Zero)
            {
                UnhookWinEvent(showHook);
                showHook = IntPtr.Zero;
            }
            hookedShellProcess = 0;
            cachedPrimary = IntPtr.Zero;
            showCallback = null;
        }

        private void OnShellObjectShow(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (!active || hideSuspended || hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;
            if (cachedPrimary != IntPtr.Zero && hwnd != cachedPrimary) return;
            uint process;
            IntPtr primary = GetTaskbarWindow(out process);
            cachedPrimary = primary;
            if (hwnd == primary) SetVisible(hwnd, false);
        }

        private static Mutex Acquire()
        {
            try
            {
                bool created;
                var mutex = new Mutex(false, SingleInstanceActivation.MutexName + ".Taskbar", out created);
                if (created) return mutex;
                mutex.Dispose();
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (SecurityException) { }
            return null;
        }

        private static bool RestoreIfNeeded()
        {
            return RestorePendingChanges(RestoreAutoHide, RestoreVisibility);
        }

        internal static bool RestorePendingChanges(Func<string, bool> restoreAutoHide, Func<string, bool, bool> restoreVisibility)
        {
            bool workAreaRestored = restoreAutoHide(WorkAreaJournalValue);
            bool legacyStateRestored = restoreAutoHide(JournalValue);
            bool primaryRestored = restoreVisibility(PrimaryHiddenJournalValue, false);
            bool legacyVisibilityRestored = restoreVisibility(HiddenJournalValue, true);
            return workAreaRestored && legacyStateRestored && primaryRestored && legacyVisibilityRestored;
        }

        private static bool RestoreAutoHide(string journalValue)
        {
            bool pending;
            return ReadJournal(journalValue, out pending)
                && (!pending || (ChangeState(false) && WriteJournal(journalValue, false)));
        }

        private static bool RestoreVisibility(string journalValue, bool includeSecondary)
        {
            bool pending;
            return ReadJournal(journalValue, out pending)
                && (!pending || (RestoreNativeVisibility(includeSecondary) && WriteJournal(journalValue, false)));
        }

        private static bool RestoreNativeVisibility(bool includeSecondary)
        {
            if (!SetNativeTaskbarsVisible(true, includeSecondary)) return false;
            uint state, process;
            if (!TryRead(out state)) return false;
            if ((state & AutoHide) != 0) return true;
            IntPtr primary = GetTaskbarWindow(out process);
            if (IsOnDisplay(primary)) return true;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Thread.Sleep(45);
                if (IsOnDisplay(primary)) return true;
            }
            var position = AppBarData();
            // If Explorer showed the HWND before moving it back, use its registered taskbar geometry.
            if (primary == IntPtr.Zero || position.Window != primary || SHAppBarMessage(GetPosition, ref position) == UIntPtr.Zero)
                return false;
            var display = new MonitorBounds { Size = Marshal.SizeOf(typeof(MonitorBounds)) };
            if (!GetMonitorInfo(MonitorFromWindow(primary, 2), ref display)
                || !OverlapsDisplay(position.Left, position.Top, position.Right, position.Bottom,
                    display.Screen.Left, display.Screen.Top, display.Screen.Right, display.Screen.Bottom)) return false;
            return SetWindowPos(primary, IntPtr.Zero, position.Left, position.Top, position.Right - position.Left,
                position.Bottom - position.Top, ShowWithoutMoving & ~3u) && IsOnDisplay(primary);
        }

        private static bool IsOnDisplay(IntPtr window)
        {
            if (window == IntPtr.Zero) return false;
            NativeBounds bounds;
            var display = new MonitorBounds { Size = Marshal.SizeOf(typeof(MonitorBounds)) };
            if (!GetWindowRect(window, out bounds) || !GetMonitorInfo(MonitorFromWindow(window, 2), ref display)) return false;
            return OverlapsDisplay(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
                display.Screen.Left, display.Screen.Top, display.Screen.Right, display.Screen.Bottom);
        }

        internal static bool OverlapsDisplay(int left, int top, int right, int bottom, int screenLeft, int screenTop, int screenRight, int screenBottom)
        {
            return right > left && bottom > top
                && Math.Min(right, screenRight) - Math.Max(left, screenLeft) >= (right - left) / 2.0
                && Math.Min(bottom, screenBottom) - Math.Max(top, screenTop) >= (bottom - top) / 2.0;
        }

        private static bool SetNativeTaskbarsVisible(bool visible, bool includeSecondary)
        {
            uint taskbarProcess;
            IntPtr primary = GetTaskbarWindow(out taskbarProcess);
            if (primary == IntPtr.Zero) return false;
            bool success = SetVisible(primary, visible);
            if (includeSecondary)
                foreach (IntPtr secondary in FindSecondaryTaskbars(taskbarProcess))
                    success = SetVisible(secondary, visible) && success;
            return success && primary == GetTaskbarWindow(out taskbarProcess);
        }

        private static bool SetVisible(IntPtr window, bool visible)
        {
            if (visible)
            {
                SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, ShowWithoutMoving);
                if (!IsWindowVisible(window)) ShowWindow(window, SwShowWithoutActivation);
            }
            else if (IsWindowVisible(window)) ShowWindow(window, SwHide);
            return IsWindow(window) && IsWindowVisible(window) == visible;
        }

        private static List<IntPtr> FindSecondaryTaskbars(uint shellProcess)
        {
            var list = new List<IntPtr>();
            IntPtr current = IntPtr.Zero;
            for (int i = 0; i < 16; i++)
            {
                current = FindWindowEx(IntPtr.Zero, current, "Shell_SecondaryTrayWnd", null);
                if (current == IntPtr.Zero) break;
                uint pid;
                if (GetWindowThreadProcessId(current, out pid) != 0 && pid == shellProcess)
                    list.Add(current);
            }
            return list;
        }

        private static bool ChangeState(bool autoHide)
        {
            uint current;
            if (!TryRead(out current)) return false;
            uint desired = autoHide ? current | AutoHide : current & ~AutoHide;
            if (current == desired) return true;
            var data = AppBarData();
            if (data.Window == IntPtr.Zero) return false;
            data.Parameter = new IntPtr(desired);
            SHAppBarMessage(SetState, ref data);
            uint observed;
            return TryRead(out observed) && observed == desired;
        }

        internal static bool TryRead(out uint state)
        {
            state = 0;
            var data = AppBarData();
            if (data.Window == IntPtr.Zero) return false;
            state = SHAppBarMessage(GetState, ref data).ToUInt32();
            uint process;
            return (state & ~KnownFlags) == 0 && data.Window == GetTaskbarWindow(out process);
        }

        internal static bool IsWindowsAutoHideEnabled()
        {
            uint state;
            return TryRead(out state) && (state & AutoHide) != 0;
        }

        internal static IntPtr FindTaskbarOnMonitor(DisplayMonitor monitor, IntPtr primary, uint shellProcess)
        {
            if (primary == IntPtr.Zero || monitor == null) return IntPtr.Zero;
            if (monitor.Primary) return primary;
            foreach (var taskbar in FindSecondaryTaskbars(shellProcess))
                if (MonitorFromWindow(taskbar, 2) == monitor.Handle) return taskbar;
            return IntPtr.Zero;
        }

        internal static bool TryReadTaskbarBounds(IntPtr window, out Rect bounds)
        {
            bounds = Rect.Empty;
            NativeBounds native;
            if (window == IntPtr.Zero || !IsWindowVisible(window) || !GetWindowRect(window, out native)
                || native.Right <= native.Left || native.Bottom <= native.Top) return false;
            bounds = new Rect(native.Left, native.Top, native.Right - native.Left, native.Bottom - native.Top);
            return true;
        }

        internal static bool TryGetBottomTaskbarTop(out int top)
        {
            var data = AppBarData();
            top = 0;
            if (data.Window == IntPtr.Zero || SHAppBarMessage(GetPosition, ref data) == UIntPtr.Zero
                || data.Edge != 3 || data.Right - data.Left <= data.Bottom - data.Top)
                return false;
            top = data.Top;
            return true;
        }

        private static bool ReadJournal(string valueName, out bool pending)
        {
            pending = false;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(JournalKey))
                {
                    var value = key == null ? null : key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (value == null) return true;
                    if (value is int && ((int)value == 0 || (int)value == 1))
                    {
                        pending = (int)value == 1;
                        return true;
                    }
                    return false;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }

        private static bool WriteJournal(string valueName, bool pending)
        {
            try
            {
                using (var key = pending ? Registry.CurrentUser.CreateSubKey(JournalKey) : Registry.CurrentUser.OpenSubKey(JournalKey, true))
                {
                    if (key == null) return !pending;
                    if (pending) key.SetValue(valueName, 1, RegistryValueKind.DWord);
                    else key.DeleteValue(valueName, false);
                    key.Flush();
                    return true;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }

        private static AppBar AppBarData()
        {
            uint process;
            return new AppBar { Size = (uint)Marshal.SizeOf(typeof(AppBar)), Window = GetTaskbarWindow(out process) };
        }

        internal static IntPtr GetTaskbarWindow(out uint taskbarProcess)
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            uint shellProcess;
            GetWindowThreadProcessId(taskbar, out taskbarProcess);
            GetWindowThreadProcessId(GetShellWindow(), out shellProcess);
            return taskbarProcess != 0 && taskbarProcess == shellProcess ? taskbar : IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AppBar
        {
            internal uint Size;
            internal IntPtr Window;
            internal uint Callback, Edge;
            internal int Left, Top, Right, Bottom;
            internal IntPtr Parameter;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeBounds { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorBounds { internal int Size; internal NativeBounds Screen, Work; internal uint Flags; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string title);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeBounds bounds);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint fallback);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorBounds bounds);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventDelegate callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("shell32.dll")]
        private static extern UIntPtr SHAppBarMessage(uint message, ref AppBar data);
    }
}
