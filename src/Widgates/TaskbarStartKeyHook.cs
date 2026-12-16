using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Widgates
{
    // Intercepts only a clean standalone Windows-key tap while Morf Taskbar Island is active,
    // letting every Win+<key> system shortcut pass through untouched.
    internal sealed class TaskbarStartKeyHook : IDisposable
    {
        private const int WhKeyboardLl = 13;
        private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
        private const uint LlkhfInjected = 0x00000010;
        private const uint VkLWin = 0x5B, VkRWin = 0x5C;
        private const ushort VkNoOpMask = 0xFF;
        private const uint InputKeyboard = 1, KeyEventKeyUp = 0x0002;
        private const int VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12;

        private readonly Dispatcher dispatcher;
        private readonly Action onStartKey;
        private readonly Func<bool> shouldHandle;
        private readonly StartKeyTracker tracker = new StartKeyTracker();
        private readonly LowLevelKeyboardProc callback;
        private IntPtr hook;
        private bool disposed;

        internal TaskbarStartKeyHook(Dispatcher dispatcher, Action onStartKey, Func<bool> shouldHandle)
        {
            this.dispatcher = dispatcher;
            this.onStartKey = onStartKey;
            this.shouldHandle = shouldHandle;
            callback = HookProc;
        }

        internal bool Active { get { return hook != IntPtr.Zero; } }

        internal void SetEnabled(bool enabled)
        {
            if (disposed) enabled = false;
            if (enabled)
            {
                if (hook != IntPtr.Zero) return;
                tracker.Reset();
                hook = SetWindowsHookEx(WhKeyboardLl, callback, GetModuleHandle(null), 0);
                return;
            }
            if (hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
            tracker.Reset();
        }

        public void Dispose()
        {
            disposed = true;
            SetEnabled(false);
        }

        private IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && lParam != IntPtr.Zero)
            {
                var info = (KbdLlHookStruct)Marshal.PtrToStructure(lParam, typeof(KbdLlHookStruct));
                uint message = unchecked((uint)wParam.ToInt32());
                bool otherModifiers = (GetAsyncKeyState(VkControl) & 0x8000) != 0
                    || (GetAsyncKeyState(VkMenu) & 0x8000) != 0
                    || (GetAsyncKeyState(VkShift) & 0x8000) != 0;
                if (tracker.OnEvent(message, info.VkCode, info.Flags, otherModifiers) && shouldHandle())
                {
                    // Suppress the raw Win KeyUp and emit a no-op key before releasing Win so
                    // Windows cancels its solo Start trigger while keeping modifier state clean.
                    ReleaseWinWithoutNativeStart((ushort)info.VkCode);
                    if (!dispatcher.HasShutdownStarted)
                        dispatcher.BeginInvoke(DispatcherPriority.Input, onStartKey);
                    return new IntPtr(1);
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        private static void ReleaseWinWithoutNativeStart(ushort winVk)
        {
            var inputs = new[]
            {
                KeyInput(VkNoOpMask, 0),
                KeyInput(VkNoOpMask, KeyEventKeyUp),
                KeyInput(winVk, KeyEventKeyUp)
            };
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(NativeInput)));
        }

        private static NativeInput KeyInput(ushort vk, uint flags)
        {
            return new NativeInput
            {
                Type = InputKeyboard,
                Data = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Flags = flags } }
            };
        }

        internal sealed class StartKeyTracker
        {
            private uint activeWinVk;
            private bool standalone;

            internal bool OnEvent(uint message, uint vk, uint flags, bool otherModifiersDown)
            {
                if ((flags & LlkhfInjected) != 0) return false;
                bool isDown = message == WmKeyDown || message == WmSysKeyDown;
                bool isUp = message == WmKeyUp || message == WmSysKeyUp;
                if (!isDown && !isUp) return false;
                if (vk == VkLWin || vk == VkRWin)
                {
                    if (isDown)
                    {
                        if (activeWinVk == 0)
                        {
                            activeWinVk = vk;
                            standalone = !otherModifiersDown;
                        }
                        else if (activeWinVk != vk)
                        {
                            standalone = false;
                        }
                        return false;
                    }
                    if (vk == activeWinVk)
                    {
                        bool trigger = standalone;
                        activeWinVk = 0;
                        standalone = false;
                        return trigger;
                    }
                    standalone = false;
                    return false;
                }
                if (activeWinVk != 0 && isDown) standalone = false;
                return false;
            }

            internal void Reset()
            {
                activeWinVk = 0;
                standalone = false;
            }
        }

        private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KbdLlHookStruct
        {
            internal uint VkCode, ScanCode, Flags, Time;
            internal IntPtr ExtraInfo;
        }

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

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc callback, IntPtr module, uint threadId);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);
    }
}
