using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;

namespace Widgates
{
    internal static class TaskbarStartLayout
    {
        // The Windows 11 exporter reads the current user's actual Start layout.
        // Its temporary file is removed after the data has been read.
        private const string ExportCommand =
            "$ErrorActionPreference='Stop';$p=$env:MORF_START_LAYOUT_EXPORT;" +
            "try {Export-StartLayout -Path $p; [Console]::OutputEncoding=[Text.Encoding]::UTF8; [Console]::Write([IO.File]::ReadAllText($p))}" +
            "finally {if ([IO.File]::Exists($p)) {[IO.File]::Delete($p)}}";

        internal static async Task<List<TaskbarPinItem>> ReadAsync(IReadOnlyList<TaskbarPinItem> catalog)
        {
            if (Environment.OSVersion.Version.Build < 22000) return null;
            string executable = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(executable)) return null;
            string exportPath = Path.Combine(Path.GetTempPath(), "Morf-Start-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var info = new ProcessStartInfo(executable, "-NoLogo -NoProfile -NonInteractive -Command \"" + ExportCommand + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
                };
                info.EnvironmentVariables["MORF_START_LAYOUT_EXPORT"] = exportPath;
                using (var process = Process.Start(info))
                {
                    if (process == null) return null;
                    Task<string> output = process.StandardOutput.ReadToEndAsync();
                    using (var timeout = new System.Threading.CancellationTokenSource())
                    {
                        Task delay = Task.Delay(5000, timeout.Token);
                        Task completed = await Task.WhenAny(output, delay);
                        if (completed != output)
                        {
                            try { if (!process.HasExited) process.Kill(); }
                            catch (InvalidOperationException) { }
                            catch (System.ComponentModel.Win32Exception) { }
                            ObserveFault(output);
                            return null;
                        }
                        timeout.Cancel();
                        return Parse(await output, catalog);
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (IOException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            finally
            {
                try { File.Delete(exportPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void ObserveFault(Task task)
        {
            task.ContinueWith(completed => { if (completed.Exception != null) return; }, TaskContinuationOptions.OnlyOnFaulted);
        }

        internal static List<TaskbarPinItem> Parse(string json, IReadOnlyList<TaskbarPinItem> catalog)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 65536) return null;
            StartLayout layout;
            try
            {
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    layout = (StartLayout)new DataContractJsonSerializer(typeof(StartLayout)).ReadObject(stream);
            }
            catch (SerializationException) { return null; }
            catch (System.Xml.XmlException) { return null; }
            if (layout == null || layout.Items == null) return null;
            var results = new List<TaskbarPinItem>();
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in layout.Items.Take(96))
            {
                if (entry == null) continue;
                string id = entry.PackagedId ?? entry.DesktopId;
                if (SourceRules.ValidId(id))
                {
                    var match = catalog.FirstOrDefault(item => string.Equals(item.LaunchPath, @"shell:AppsFolder\" + id, StringComparison.OrdinalIgnoreCase));
                    if (match == null && entry.PackagedId != null) match = StorePin(entry.PackagedId);
                    if (match != null && found.Add(match.Key)) results.Add(match);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(entry.Link)) continue;
                string shortcut = Environment.ExpandEnvironmentVariables(entry.Link);
                if (!shortcut.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(shortcut)) continue;
                string target = TaskbarPins.ResolveShortcutTarget(shortcut);
                string key = !string.IsNullOrEmpty(target) ? target : shortcut;
                var catalogMatch = !string.IsNullOrEmpty(target)
                    ? catalog.FirstOrDefault(item => string.Equals(item.ExecutablePath, target, StringComparison.OrdinalIgnoreCase))
                    : null;
                var pin = catalogMatch ?? new TaskbarPinItem { Key = key, Name = TaskbarPins.ShortcutDisplayName(shortcut),
                    LaunchPath = shortcut, ExecutablePath = target };
                if (found.Add(pin.Key)) results.Add(pin);
            }
            return results;
        }

        private static TaskbarPinItem StorePin(string appId)
        {
            int separator = appId.IndexOf('!');
            if (separator <= 0) return null;
            string family = appId.Substring(0, separator);
            if (family.Any(character => !char.IsLetterOrDigit(character) && character != '.' && character != '_' && character != '-')) return null;
            int publisher = family.LastIndexOf('_');
            if (publisher < 1) return null;
            string name = family.Substring(0, publisher);
            int qualifier = name.LastIndexOf('.');
            if (qualifier >= 0) name = name.Substring(qualifier + 1);
            if (name.EndsWith("forWindows", StringComparison.OrdinalIgnoreCase) && name.Length > 10)
                name = name.Substring(0, name.Length - 10);
            return new TaskbarPinItem { Key = "app:" + appId, Name = name,
                LaunchPath = "ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(family) };
        }

        [DataContract]
        private sealed class StartLayout
        {
            [DataMember(Name = "pinnedList")] public StartEntry[] Items { get; set; }
        }

        [DataContract]
        private sealed class StartEntry
        {
            [DataMember(Name = "packagedAppId", IsRequired = false)] public string PackagedId { get; set; }
            [DataMember(Name = "desktopAppId", IsRequired = false)] public string DesktopId { get; set; }
            [DataMember(Name = "desktopAppLink", IsRequired = false)] public string Link { get; set; }
        }
    }
}
