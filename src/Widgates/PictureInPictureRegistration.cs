using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;

namespace Widgates
{
    internal static class PictureInPictureRegistration
    {
        internal const string HostName = "com.morf.pip";
        internal static string DirectoryPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Morf", "PiP"); }
        }

        // Registers the current-user native messaging host manifest for the standalone
        // Morf PiP browser extension (distributed separately via Chrome Web Store / morf-pip).
        internal static bool Ensure(out string failure)
        {
            failure = null;
            try
            {
                string executable = StartupRegistration.ExecutablePath();
                if (!string.Equals(Path.GetFileNameWithoutExtension(executable), "WindowsWidgates", StringComparison.OrdinalIgnoreCase))
                { failure = "PiP bağlantısı Morf uygulamasından hazırlanmalıdır."; return false; }
                Directory.CreateDirectory(DirectoryPath);
                string chromium = Path.Combine(DirectoryPath, "chromium-host.json");
                WriteManifest(chromium, new HostManifest
                {
                    Name = HostName,
                    Description = "Morf video controls",
                    Path = executable,
                    Type = "stdio",
                    Origins = PictureInPictureHost.AllowedOrigins()
                });
                foreach (string browser in new[] { @"Google\Chrome", @"Microsoft\Edge", @"Chromium", @"BraveSoftware\Brave-Browser", @"Vivaldi", @"Opera Software" })
                    Register(@"Software\" + browser + @"\NativeMessagingHosts\" + HostName, chromium);
                return true;
            }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is System.Security.SecurityException)
                    && !(error is System.ComponentModel.Win32Exception)) throw;
                failure = "PiP tarayıcı bağlantısı hazırlanamadı. Windows erişimini kontrol edip yeniden deneyebilirsiniz.";
                return false;
            }
        }

        private static void Register(string key, string path)
        {
            using (var registration = Registry.CurrentUser.CreateSubKey(key)) registration.SetValue("", path, RegistryValueKind.String);
        }

        private static void WriteManifest(string path, HostManifest manifest)
        {
            using (var stream = File.Create(path)) new DataContractJsonSerializer(typeof(HostManifest)).WriteObject(stream, manifest);
        }

        [DataContract]
        private sealed class HostManifest
        {
            [DataMember(Name = "name")] public string Name;
            [DataMember(Name = "description")] public string Description;
            [DataMember(Name = "path")] public string Path;
            [DataMember(Name = "type")] public string Type;
            [DataMember(Name = "allowed_origins", EmitDefaultValue = false)] public string[] Origins;
        }
    }
}
