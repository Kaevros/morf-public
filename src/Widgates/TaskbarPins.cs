using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace Widgates
{
    internal sealed class TaskbarPinItem
    {
        internal string Key;
        internal string Name;
        internal string LaunchPath;
        internal string ExecutablePath;
    }

    internal static class TaskbarPins
    {
        private const string StoreHeader = "#MorfTaskbarPinsV2";
        private static readonly string StorePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Morf", "taskbar-pins.txt");

        internal static List<TaskbarPinItem> Load()
        {
            string stored = null;
            try { stored = AtomicTextFile.Read(StorePath, 32768, _ => true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }

            if (stored != null && stored.StartsWith(StoreHeader, StringComparison.Ordinal))
                return Parse(stored);

            var imported = ImportWindowsTaskbarPins();
            Save(imported);
            return imported;
        }

        internal static List<TaskbarPinItem> SyncFromWindows(IEnumerable<TaskbarPinItem> existing)
        {
            var merged = Merge(existing, ImportWindowsTaskbarPins());
            return Save(merged) ? merged : null;
        }

        internal static List<TaskbarPinItem> Merge(IEnumerable<TaskbarPinItem> existing, IEnumerable<TaskbarPinItem> imported)
        {
            var merged = new List<TaskbarPinItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pin in existing.Concat(imported))
                if (seen.Add(pin.Key)) merged.Add(pin);
            return merged;
        }

        internal static bool Save(IEnumerable<TaskbarPinItem> items)
        {
            var lines = new List<string> { StoreHeader };
            foreach (var item in items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.LaunchPath)) continue;
                lines.Add(Escape(item.Key ?? item.LaunchPath) + "\t" + Escape(item.Name ?? "") + "\t" + Escape(item.LaunchPath) + "\t" + Escape(item.ExecutablePath ?? ""));
            }
            try { return AtomicTextFile.Write(StorePath, string.Join("\n", lines)); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }

        internal static List<TaskbarPinItem> LoadStartMenuApps()
        {
            var applications = LoadShellApps();
            if (applications.Count > 0)
                return applications.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var seen = new Dictionary<string, TaskbarPinItem>(StringComparer.OrdinalIgnoreCase);
            var roots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs")
            };
            foreach (string root in roots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                CollectShortcuts(root, seen, 0);
            }
            return seen.Values.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).Take(240).ToList();
        }

        private static List<TaskbarPinItem> LoadShellApps()
        {
            var result = new List<TaskbarPinItem>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object shell = null, folder = null, items = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                folder = ComDispatch.Call(shell, "NameSpace", "shell:AppsFolder");
                if (folder == null) return result;
                items = ComDispatch.Call(folder, "Items");
                if (items == null) return result;
                int count = Math.Min(512, Convert.ToInt32(ComDispatch.Get(items, "Count")));
                for (int index = 0; index < count; index++)
                {
                    object item = null;
                    try
                    {
                        item = ComDispatch.Call(items, "Item", index);
                        if (item == null) continue;
                        string name = ComDispatch.Get(item, "Name") as string;
                        string id = ComDispatch.Call(item, "ExtendedProperty", "System.AppUserModel.ID") as string;
                        if (string.IsNullOrWhiteSpace(name) || !SourceRules.ValidId(id) || !ids.Add(id)) continue;
                        string exe = ComDispatch.Call(item, "ExtendedProperty", "System.Link.TargetParsingPath") as string;
                        if (!File.Exists(exe)) exe = null;
                        result.Add(new TaskbarPinItem
                        {
                            Name = name, Key = exe != null && id.IndexOf('!') < 0 ? exe : "app:" + id,
                            LaunchPath = "shell:AppsFolder\\" + id, ExecutablePath = exe
                        });
                    }
                    catch (COMException) { }
                    catch (System.Reflection.TargetInvocationException) { }
                    finally { ComDispatch.Release(item); }
                }
            }
            catch (COMException) { }
            catch (System.Reflection.TargetInvocationException) { }
            catch (MissingMethodException) { }
            finally
            {
                ComDispatch.Release(items);
                ComDispatch.Release(folder);
                ComDispatch.Release(shell);
            }
            return result;
        }

        internal static string DownloadsPath()
        {
            IntPtr path;
            Guid folderId = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out path) != 0) return null;
            try { return Marshal.PtrToStringUni(path); }
            finally { Marshal.FreeCoTaskMem(path); }
        }

        private static void CollectShortcuts(string folder, Dictionary<string, TaskbarPinItem> seen, int depth)
        {
            if (depth > 3 || seen.Count >= 260) return;
            string[] files;
            try { files = Directory.GetFiles(folder, "*.lnk"); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            foreach (string file in files)
            {
                if (seen.Count >= 260) return;
                string name = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(name) || IsNoiseShortcut(name) || seen.ContainsKey(name)) continue;
                string target = ResolveShortcutTarget(file);
                if (!string.IsNullOrEmpty(target) && !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                seen[name] = new TaskbarPinItem
                {
                    Key = !string.IsNullOrEmpty(target) ? target : file,
                    Name = name,
                    LaunchPath = file,
                    ExecutablePath = !string.IsNullOrEmpty(target) ? target : file
                };
            }
            string[] dirs;
            try { dirs = Directory.GetDirectories(folder); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            foreach (string dir in dirs)
            {
                string dirName = Path.GetFileName(dir);
                if (string.Equals(dirName, "Startup", StringComparison.OrdinalIgnoreCase)) continue;
                CollectShortcuts(dir, seen, depth + 1);
            }
        }

        private static bool IsNoiseShortcut(string name)
        {
            string lower = name.ToLowerInvariant();
            return lower.Contains("uninstall") || lower.Contains("kaldır") || lower.Contains("readme")
                || lower.Contains("help") || lower.Contains("manual") || lower.Contains("documentation")
                || lower.Contains("license") || lower.Contains("website") || lower.Contains("tap-windows")
                || lower.Contains("add a new") || lower.Contains("delete all") || lower.Contains("driver")
                || lower.Contains("repair") || lower.Contains("update") || lower.Contains("install");
        }

        // Imports the user's exact Windows 11 Taskbar pinned apps (both Win32 .lnk and UWP/Store AppsFolder AUMIDs)
        // in their exact Windows order from HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband\Favorites.
        private static List<TaskbarPinItem> ImportWindowsTaskbarPins()
        {
            var list = new List<TaskbarPinItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband"))
                {
                    var bytes = key == null ? null : key.GetValue("Favorites") as byte[];
                    if (bytes != null)
                        ReadTaskbandFavorites(bytes, list, seen);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }

            if (list.Count > 0) return list;

            // Fallback: plain .lnk files in User Pinned\TaskBar if Taskband\Favorites is unavailable.
            string pinnedDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (!Directory.Exists(pinnedDir)) return list;
            string[] links;
            try { links = Directory.GetFiles(pinnedDir, "*.lnk"); }
            catch (IOException) { return list; }
            catch (UnauthorizedAccessException) { return list; }
            foreach (string link in links)
            {
                string name = Path.GetFileNameWithoutExtension(link);
                string target = ResolveShortcutTarget(link);
                string key = !string.IsNullOrEmpty(target) ? target : link;
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(key)) continue;
                list.Add(new TaskbarPinItem
                {
                    Key = key,
                    Name = name,
                    LaunchPath = link,
                    ExecutablePath = !string.IsNullOrEmpty(target) ? target : link
                });
                if (list.Count >= 18) break;
            }
            return list;
        }

        private static void ReadTaskbandFavorites(byte[] bytes, List<TaskbarPinItem> list, HashSet<string> seen)
        {
            int offset = 0;
            while (offset < bytes.Length && list.Count < 18)
            {
                byte marker = bytes[offset++];
                if (marker == 0xFF) break;
                if (marker != 0x00 || offset + 4 > bytes.Length) break;
                int len = BitConverter.ToInt32(bytes, offset);
                offset += 4;
                if (len <= 2 || offset + len > bytes.Length) break;

                IntPtr mem = Marshal.AllocCoTaskMem(len);
                try
                {
                    Marshal.Copy(bytes, offset, mem, len);
                    string displayName = ReadPidlName(mem, 0x00000000); // SIGDN_NORMALDISPLAY
                    string parsingName = ReadPidlName(mem, 0x80028000); // SIGDN_DESKTOPABSOLUTEPARSING
                    if (!string.IsNullOrWhiteSpace(parsingName))
                        TryAddFavorite(displayName, parsingName, list, seen);
                }
                finally { Marshal.FreeCoTaskMem(mem); }
                offset += len;
            }
        }

        private static void TryAddFavorite(string displayName, string parsingName, List<TaskbarPinItem> list, HashSet<string> seen)
        {
            // Case 1: Win32 shortcut (.lnk) or file path
            if (parsingName.Contains("\\") && File.Exists(parsingName))
            {
                string target = parsingName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    ? ResolveShortcutTarget(parsingName)
                    : parsingName;
                string key = !string.IsNullOrEmpty(target) ? target : parsingName;
                if (!seen.Add(key)) return;
                string name = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(parsingName) : displayName;
                list.Add(new TaskbarPinItem
                {
                    Key = key,
                    Name = name,
                    LaunchPath = parsingName,
                    ExecutablePath = !string.IsNullOrEmpty(target) ? target : parsingName
                });
                return;
            }

            // Case 2: UWP / MSIX Store App AUMID (e.g. 5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App)
            if (parsingName.Contains("!") && !parsingName.Contains("\\"))
            {
                string shellPath = "shell:AppsFolder\\" + parsingName;
                // Automatically skips uninstalled OEM stubs (like removed Copilot / OfficeHub)
                if (!TaskbarNativeShell.CanResolveShellItem(shellPath)) return;
                string key = "app:" + parsingName;
                if (!seen.Add(key)) return;
                list.Add(new TaskbarPinItem
                {
                    Key = key,
                    Name = string.IsNullOrWhiteSpace(displayName) ? parsingName : displayName,
                    LaunchPath = shellPath,
                    ExecutablePath = shellPath
                });
            }
        }

        private static string ReadPidlName(IntPtr pidl, uint sigdn)
        {
            IntPtr ptr;
            if (SHGetNameFromIDList(pidl, sigdn, out ptr) == 0 && ptr != IntPtr.Zero)
            {
                try { return Marshal.PtrToStringUni(ptr); }
                finally { Marshal.FreeCoTaskMem(ptr); }
            }
            return null;
        }

        internal static string ShortcutDisplayName(string source)
        {
            IntPtr item;
            uint attributes;
            if (SHParseDisplayName(source, IntPtr.Zero, out item, 0, out attributes) != 0 || item == IntPtr.Zero)
                return Path.GetFileNameWithoutExtension(source);
            try { return ReadPidlName(item, 0) ?? Path.GetFileNameWithoutExtension(source); }
            finally { Marshal.FreeCoTaskMem(item); }
        }

        private static List<TaskbarPinItem> Parse(string text)
        {
            var list = new List<TaskbarPinItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] parts = line.Split('\t');
                if (parts.Length < 3) continue;
                string key = parts[0].Trim();
                string name = parts[1].Trim();
                string launch = parts[2].Trim();
                string exe = parts.Length > 3 ? parts[3].Trim() : launch;
                bool validTarget = launch.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || File.Exists(launch);
                if (string.IsNullOrEmpty(launch) || !validTarget || !seen.Add(key)) continue;
                list.Add(new TaskbarPinItem { Key = key, Name = string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(launch) : name, LaunchPath = launch, ExecutablePath = exe });
            }
            return list;
        }

        private static string Escape(string value)
        {
            return (value ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        internal static string ResolveShortcutTarget(string shortcutPath)
        {
            if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath)) return null;
            IShellLinkW link = null;
            try
            {
                link = (IShellLinkW)new ShellLink();
                ((IPersistFile)link).Load(shortcutPath, 0);
                var target = new StringBuilder(1024);
                var data = new Win32FindDataW();
                int hr = link.GetPath(target, target.Capacity, ref data, 0);
                if (hr == 0 && target.Length > 0)
                {
                    string resolved = Environment.ExpandEnvironmentVariables(target.ToString());
                    if (File.Exists(resolved)) return resolved;
                }
            }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            finally
            {
                if (link != null && Marshal.IsComObject(link)) Marshal.ReleaseComObject(link);
            }
            return null;
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("shell32.dll")]
        private static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdn, out IntPtr ppszName);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr itemId, uint attributesIn, out uint attributesOut);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, ref Win32FindDataW pfd, uint fFlags);
            [PreserveSig] int GetIDList(out IntPtr ppidl);
            [PreserveSig] int SetIDList(IntPtr pidl);
            [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            [PreserveSig] int GetHotkey(out short pwHotkey);
            [PreserveSig] int SetHotkey(short wHotkey);
            [PreserveSig] int GetShowCmd(out int piShowCmd);
            [PreserveSig] int SetShowCmd(int iShowCmd);
            [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            [PreserveSig] int Resolve(IntPtr hwnd, uint fFlags);
            [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Win32FindDataW
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }
    }
}
