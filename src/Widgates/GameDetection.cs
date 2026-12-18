using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Widgates
{
    internal static class GameDetection
    {
        internal static bool KnownGame(string process)
        {
            string name = (process ?? "").ToLowerInvariant();
            if (name.EndsWith(".exe")) name = name.Substring(0, name.Length - 4);
            return name == "cs2" || name == "csgo" || name == "dota2" || name == "hl2"
                || name == "valorant-win64-shipping" || name == "fortniteclient-win64-shipping"
                || name == "overwatch" || name == "league of legends"
                || name.EndsWith("-win64-shipping") || name.EndsWith("-wingdk-shipping");
        }

        internal static bool IsGame(IntPtr foreground)
        {
            return IsGame(foreground, null);
        }

        internal static bool IsGame(IntPtr foreground, string knownName)
        {
            string resolvedName = knownName ?? ProcessName(foreground);
            if (foreground != IntPtr.Zero && IsShellForeground(foreground, resolvedName)) return false;
            int state;
            if (SHQueryUserNotificationState(out state) >= 0 && state == 3) return true;
            return KnownGame(resolvedName);
        }

        private static bool IsShellForeground(IntPtr window, string processName)
        {
            var className = new System.Text.StringBuilder(64);
            GetClassName(window, className, className.Capacity);
            return DesktopPlacement.IsShellOverlayWindow(className.ToString(), processName);
        }

        internal static string ProcessName(IntPtr window)
        {
            uint id; GetWindowThreadProcessId(window, out id);
            if (id == 0) return "";
            try { using (var process = Process.GetProcessById((int)id)) return process.ProcessName; }
            catch (ArgumentException) { return ""; } catch (InvalidOperationException) { return ""; } catch (System.ComponentModel.Win32Exception) { return ""; }
        }

        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int maxCount);
    }
}
