using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace Widgates
{
    internal static class TaskbarPower
    {
        private const string ExplorerPolicy = @"Software\Policies\Microsoft\Windows\Explorer";
        private const string StartPolicy = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        private const string Flyout = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FlyoutMenuSettings";

        internal struct Options
        {
            internal bool Power, Lock, Sleep, Hibernate;
        }

        internal static Options Read()
        {
            PowerCapabilities hardware;
            bool read = GetPwrCapabilities(out hardware);
            bool sleep = read && (hardware.Standby1 != 0 || hardware.Standby2 != 0 || hardware.Standby3 != 0 || hardware.ModernStandby != 0);
            bool hibernate = read && hardware.Hibernate != 0 && hardware.HibernateFile != 0 && hardware.HibernateFileType != 1;
            bool power = ReadValue(Registry.CurrentUser, StartPolicy, "NoClose") != true
                && ReadValue(Registry.LocalMachine, StartPolicy, "NoClose") != true;
            return new Options
            {
                Power = power,
                Lock = ReadValue(Registry.LocalMachine, Flyout, "ShowLockOption") ?? true,
                Sleep = power && sleep && ShowOption("ShowSleepOption", true),
                Hibernate = power && hibernate && ShowOption("ShowHibernateOption", false)
            };
        }

        private static bool ShowOption(string name, bool fallback)
        {
            return ReadValue(Registry.LocalMachine, ExplorerPolicy, name) ?? ReadValue(Registry.LocalMachine, Flyout, name) ?? fallback;
        }

        private static bool? ReadValue(RegistryKey root, string path, string name)
        {
            try
            {
                using (var key = root.OpenSubKey(path))
                {
                    object value = key == null ? null : key.GetValue(name);
                    return value is int ? (bool?)((int)value != 0) : null;
                }
            }
            catch (SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        internal static bool Shutdown(string arguments)
        {
            try
            {
                var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var process = Process.Start(command))
                    return process != null && (!process.WaitForExit(1500) || process.ExitCode == 0);
            }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        internal static bool Sleep()
        {
            return WithShutdownPrivilege(() => SetSuspendState(false, false, false));
        }

        internal static bool Hibernate()
        {
            return WithShutdownPrivilege(() => SetSuspendState(true, false, false)) || Shutdown("/h");
        }

        internal static bool PowerOff()
        {
            const uint ewxPowerOff = 0x00000008, ewxHybridShutdown = 0x00400000, reasonPlanned = 0x80000000;
            return WithShutdownPrivilege(() =>
                ExitWindowsEx(ewxPowerOff | ewxHybridShutdown, reasonPlanned)
                || ExitWindowsEx(ewxPowerOff, reasonPlanned))
                || Shutdown("/s /t 0");
        }

        internal static bool Restart()
        {
            const uint ewxReboot = 0x00000002, reasonPlanned = 0x80000000;
            return WithShutdownPrivilege(() => ExitWindowsEx(ewxReboot, reasonPlanned))
                || Shutdown("/r /t 0");
        }

        private static bool WithShutdownPrivilege(Func<bool> operation)
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), 0x28, out token)) return false; // TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY
            try
            {
                long luid;
                if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out luid)) return false;
                var request = new TokenPrivileges { Count = 1, Luid = luid, Attributes = 2 };
                TokenPrivileges old;
                int size = Marshal.SizeOf(typeof(TokenPrivileges)), returned;
                if (!AdjustTokenPrivileges(token, false, ref request, size, out old, out returned) || Marshal.GetLastWin32Error() != 0)
                    return false;
                try { return operation(); }
                finally
                {
                    if (old.Count != 0) AdjustTokenPrivileges(token, false, ref old, size, out request, out returned);
                }
            }
            finally { CloseHandle(token); }
        }

        // SYSTEM_POWER_CAPABILITIES from the Windows SDK. BOOLEAN fields occupy one byte.
        [StructLayout(LayoutKind.Explicit, Size = 76)]
        private struct PowerCapabilities
        {
            [FieldOffset(3)] internal byte Standby1;
            [FieldOffset(4)] internal byte Standby2;
            [FieldOffset(5)] internal byte Standby3;
            [FieldOffset(6)] internal byte Hibernate;
            [FieldOffset(8)] internal byte HibernateFile;
            [FieldOffset(20)] internal byte ModernStandby;
            [FieldOffset(22)] internal byte HibernateFileType;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct TokenPrivileges
        {
            internal uint Count;
            internal long Luid;
            internal uint Attributes;
        }

        [DllImport("powrprof.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool GetPwrCapabilities(out PowerCapabilities capabilities);
        [DllImport("powrprof.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate,
            [MarshalAs(UnmanagedType.U1)] bool forceCritical, [MarshalAs(UnmanagedType.U1)] bool disableWakeEvent);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ExitWindowsEx(uint flags, uint reason);
        [DllImport("user32.dll")] internal static extern bool LockWorkStation();
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges privileges,
            int size, out TokenPrivileges old, out int returned);
    }
}
