using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Widgates
{
    internal static class TaskbarBluetooth
    {
        internal const string IsDeviceConnected = "System.Devices.Aep.IsConnected";
        internal const string DeviceAddress = "System.Devices.Aep.DeviceAddress";
        internal const string DeviceContainer = "System.Devices.ContainerId";

        private static readonly Guid IidDeviceTopology = new Guid("2A07407E-6497-4A18-9787-32F79BD0D98F");
        private static readonly Guid IidKsControl = new Guid("28F54685-06FD-11D2-B27A-00A0C9223196");
        private static readonly Guid KsPropSetBtAudio = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
        private const uint KsPropertyOneShotReconnect = 0;
        private const uint KsPropertyOneShotDisconnect = 1;
        private const uint KsPropertyTypeGet = 1;

        private static readonly object SessionLock = new object();
        private static readonly Dictionary<string, List<IDisposable>> ActiveSessions = new Dictionary<string, List<IDisposable>>(StringComparer.OrdinalIgnoreCase);

        internal sealed class DeviceEntry
        {
            internal string Key, Name;
            internal bool Connected;
            internal Guid[] Containers;
            internal string[] Addresses;
            internal DeviceInformation Primary;
            internal DeviceInformation[] Endpoints;
        }

        internal sealed class ActionResult
        {
            internal bool Succeeded;
            internal bool NeedsWindowsSettings;
            internal string Message;
        }

        internal sealed class PairingCandidate
        {
            internal string Key { get; set; }
            internal string Name { get; set; }
            internal string Address { get; set; }
            internal Guid Container { get; set; }
            internal bool Connected { get; set; }
            internal bool Classic { get; set; }
        }

        internal static DeviceEntry[] GroupPaired(IEnumerable<DeviceInformation> devices)
        {
            var items = devices.Where(device => device != null && !string.IsNullOrWhiteSpace(device.Name)).ToArray();
            var buckets = new List<List<DeviceInformation>>();
            var byContainer = new Dictionary<Guid, List<DeviceInformation>>();
            var byAddress = new Dictionary<string, List<DeviceInformation>>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, List<DeviceInformation>>(StringComparer.CurrentCultureIgnoreCase);

            foreach (var device in items)
            {
                string safeName = SanitizeName(device.Name);
                Guid container = ReadContainer(device);
                string address = NormalizeAddress(ReadAddress(device), device.Id);

                List<DeviceInformation> bucket = null;
                if (container != Guid.Empty) byContainer.TryGetValue(container, out bucket);
                if (bucket == null && address.Length > 0) byAddress.TryGetValue(address, out bucket);
                if (bucket == null) byName.TryGetValue(safeName, out bucket);
                if (bucket == null)
                {
                    bucket = new List<DeviceInformation>();
                    buckets.Add(bucket);
                }
                bucket.Add(device);
                if (container != Guid.Empty && !byContainer.ContainsKey(container)) byContainer[container] = bucket;
                if (address.Length > 0 && !byAddress.ContainsKey(address)) byAddress[address] = bucket;
                if (!byName.ContainsKey(safeName)) byName[safeName] = bucket;
            }

            var entries = new List<DeviceEntry>();
            foreach (var bucket in buckets)
            {
                var ordered = bucket.OrderByDescending(IsConnected)
                    .ThenByDescending(IsClassicEndpoint)
                    .ThenBy(device => device.Id, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var primary = ordered[0];
                var containers = ordered.Select(ReadContainer).Where(id => id != Guid.Empty).Distinct().ToArray();
                var addresses = ordered.Select(device => NormalizeAddress(ReadAddress(device), device.Id))
                    .Where(addr => addr.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                string name = SanitizeName(primary.Name);
                string key = containers.Length > 0 ? containers[0].ToString()
                    : (addresses.Length > 0 ? "bt:" + addresses[0] : "name:" + name);
                entries.Add(new DeviceEntry
                {
                    Key = key,
                    Name = name,
                    Connected = ordered.Any(IsConnected),
                    Containers = containers,
                    Addresses = addresses,
                    Primary = primary,
                    Endpoints = ordered
                });
            }

            return entries.OrderByDescending(entry => entry.Connected)
                .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }

        internal static PairingCandidate[] DeduplicateCandidates(IEnumerable<PairingCandidate> candidates)
        {
            var buckets = new List<List<PairingCandidate>>();
            var byContainer = new Dictionary<Guid, List<PairingCandidate>>();
            var byAddress = new Dictionary<string, List<PairingCandidate>>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, List<PairingCandidate>>(StringComparer.CurrentCultureIgnoreCase);

            foreach (var item in candidates.Where(candidate => candidate != null && !string.IsNullOrWhiteSpace(candidate.Name)))
            {
                string safeName = SanitizeName(item.Name);
                string address = NormalizeAddress(item.Address, item.Key);
                List<PairingCandidate> bucket = null;
                if (item.Container != Guid.Empty) byContainer.TryGetValue(item.Container, out bucket);
                if (bucket == null && address.Length > 0) byAddress.TryGetValue(address, out bucket);
                if (bucket == null) byName.TryGetValue(safeName, out bucket);
                if (bucket == null)
                {
                    bucket = new List<PairingCandidate>();
                    buckets.Add(bucket);
                }
                bucket.Add(item);
                if (item.Container != Guid.Empty && !byContainer.ContainsKey(item.Container)) byContainer[item.Container] = bucket;
                if (address.Length > 0 && !byAddress.ContainsKey(address)) byAddress[address] = bucket;
                if (!byName.ContainsKey(safeName)) byName[safeName] = bucket;
            }

            return buckets.Select(bucket => bucket.OrderByDescending(item => item.Connected)
                    .ThenByDescending(item => item.Classic).First())
                .OrderByDescending(item => item.Connected)
                .ThenBy(item => SanitizeName(item.Name), StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }

        internal static string DeviceGlyph(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "\uE702";
            string lower = name.ToLowerInvariant();
            if (lower.Contains("airpods") || lower.Contains("buds") || lower.Contains("kulakl")
                || lower.Contains("headphone") || lower.Contains("headset") || lower.Contains("earbud")
                || lower.Contains("wh-1000") || lower.Contains("wf-1000") || lower.Contains("soundcore")
                || lower.Contains("bose") || lower.Contains("jbl"))
                return "\uE7F6";
            if (lower.Contains("keyboard") || lower.Contains("klavye") || lower.Contains("keys") || lower.Contains("k380"))
                return "\uE765";
            if (lower.Contains("mouse") || lower.Contains("fare") || lower.Contains("master") || lower.Contains("anywhere"))
                return "\uE962";
            if (lower.Contains("matepad") || lower.Contains("ipad") || lower.Contains("iphone")
                || lower.Contains("galaxy") || lower.Contains("pixel") || lower.Contains("phone") || lower.Contains("telefon"))
                return "\uE8EA";
            return "\uE702";
        }

        internal static string NormalizeAddress(string rawAddress, string deviceId)
        {
            string source = rawAddress;
            if (string.IsNullOrWhiteSpace(source) && !string.IsNullOrWhiteSpace(deviceId))
            {
                int dash = deviceId.LastIndexOf('-');
                if (dash >= 0 && dash + 1 < deviceId.Length) source = deviceId.Substring(dash + 1);
            }
            if (string.IsNullOrWhiteSpace(source)) return "";
            var hex = new string(source.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
            return hex.Length == 12 ? hex : "";
        }

        internal static async Task<ActionResult> ConnectAsync(DeviceEntry entry, CancellationToken cancellation)
        {
            if (entry == null || entry.Endpoints == null || entry.Endpoints.Length == 0)
                return new ActionResult { Message = "Cihaz bilgisi bulunamadı." };

            bool attempted = false;
            try
            {
                if (await Task.Run(() => TryAudioTopologyAction(entry, reconnect: true), cancellation))
                    attempted = true;

                if (await IsEntryConnectedAsync(entry, cancellation))
                    return new ActionResult { Succeeded = true, Message = entry.Name + " bağlandı." };

                if (await TryAudioPlaybackConnectionAsync(entry, cancellation))
                    attempted = true;

                if (await IsEntryConnectedAsync(entry, cancellation))
                    return new ActionResult { Succeeded = true, Message = entry.Name + " bağlandı." };

                foreach (var endpoint in entry.Endpoints)
                {
                    if (cancellation.IsCancellationRequested) break;
                    if (IsClassicEndpoint(endpoint))
                    {
                        if (await TryProbeClassicAsync(endpoint.Id, cancellation)) attempted = true;
                    }
                    else
                    {
                        if (await TryConnectLeAsync(entry.Key, endpoint.Id, cancellation)) attempted = true;
                    }
                    if (await IsEntryConnectedAsync(entry, cancellation))
                        return new ActionResult { Succeeded = true, Message = entry.Name + " bağlandı." };
                }

                if (attempted && await WaitForConnectionStateAsync(entry, true, cancellation))
                    return new ActionResult { Succeeded = true, Message = entry.Name + " bağlandı." };
            }
            catch (OperationCanceledException)
            {
                return new ActionResult { Message = "Bağlantı isteği iptal edildi." };
            }
            catch (Exception) { }

            return new ActionResult
            {
                Succeeded = false,
                Message = entry.Name + " bağlanamadı. Cihazın açık ve kapsama alanında olduğundan emin olun."
            };
        }

        internal static async Task<ActionResult> DisconnectAsync(DeviceEntry entry, CancellationToken cancellation)
        {
            if (entry == null || entry.Endpoints == null || entry.Endpoints.Length == 0)
                return new ActionResult { Message = "Cihaz bilgisi bulunamadı." };

            try
            {
                ReleaseSessions(entry.Key);
                await Task.Run(() => TryAudioTopologyAction(entry, reconnect: false), cancellation);

                if (await WaitForConnectionStateAsync(entry, false, cancellation))
                    return new ActionResult { Succeeded = true, Message = entry.Name + " bağlantısı kesildi." };
            }
            catch (OperationCanceledException)
            {
                return new ActionResult { Message = "Bağlantı kesme isteği iptal edildi." };
            }
            catch (Exception) { }

            return new ActionResult
            {
                Succeeded = false,
                NeedsWindowsSettings = true,
                Message = entry.Name + " bağlantısı Windows Bluetooth Ayarları'ndan kesilebilir."
            };
        }

        private static async Task<bool> WaitForConnectionStateAsync(DeviceEntry entry, bool desiredConnected, CancellationToken cancellation)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (await IsEntryConnectedAsync(entry, cancellation) == desiredConnected) return true;
                await Task.Delay(350, cancellation);
            }
            return await IsEntryConnectedAsync(entry, cancellation) == desiredConnected;
        }

        private static async Task<bool> IsEntryConnectedAsync(DeviceEntry entry, CancellationToken cancellation)
        {
            var props = new[] { IsDeviceConnected };
            foreach (var endpoint in entry.Endpoints)
            {
                if (cancellation.IsCancellationRequested) return false;
                try
                {
                    var refreshed = await Complete(DeviceInformation.CreateFromIdAsync(endpoint.Id, props, DeviceInformationKind.AssociationEndpoint), 2000, cancellation);
                    if (refreshed != null && IsConnected(refreshed)) return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        private static async Task<bool> TryProbeClassicAsync(string deviceId, CancellationToken cancellation)
        {
            BluetoothDevice device = null;
            try
            {
                device = await Complete(BluetoothDevice.FromIdAsync(deviceId), 3500, cancellation);
                if (device == null) return false;
                if (device.ConnectionStatus == BluetoothConnectionStatus.Connected) return true;
                var services = await Complete(device.GetRfcommServicesAsync(BluetoothCacheMode.Uncached), 4000, cancellation);
                return services != null && (services.Services.Count > 0 || device.ConnectionStatus == BluetoothConnectionStatus.Connected);
            }
            catch (Exception) { return false; }
            finally
            {
                if (device != null)
                    try { device.Dispose(); } catch (Exception) { }
            }
        }

        private static async Task<bool> TryConnectLeAsync(string entryKey, string deviceId, CancellationToken cancellation)
        {
            BluetoothLEDevice device = null;
            try
            {
                device = await Complete(BluetoothLEDevice.FromIdAsync(deviceId), 3500, cancellation);
                if (device == null) return false;
                var result = await Complete(device.GetGattServicesAsync(BluetoothCacheMode.Uncached), 4000, cancellation);
                if (device.ConnectionStatus == BluetoothConnectionStatus.Connected
                    || (result != null && result.Status == Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success))
                {
                    TrackSession(entryKey, device);
                    device = null;
                    return true;
                }
                return false;
            }
            catch (Exception) { return false; }
            finally
            {
                if (device != null)
                    try { device.Dispose(); } catch (Exception) { }
            }
        }

        private static async Task<bool> TryAudioPlaybackConnectionAsync(DeviceEntry entry, CancellationToken cancellation)
        {
            try
            {
                var type = Type.GetType("Windows.Media.Audio.AudioPlaybackConnection, Windows.Media, ContentType=WindowsRuntime");
                if (type == null) return false;
                var selectorMethod = type.GetMethod("GetDeviceSelector", BindingFlags.Public | BindingFlags.Static);
                var createMethod = type.GetMethod("TryCreateFromId", BindingFlags.Public | BindingFlags.Static);
                if (selectorMethod == null || createMethod == null) return false;
                var selector = selectorMethod.Invoke(null, null) as string;
                if (string.IsNullOrWhiteSpace(selector)) return false;

                var devices = await Complete(DeviceInformation.FindAllAsync(selector, new[] { DeviceContainer }), 3000, cancellation);
                if (devices == null || devices.Count == 0) return false;
                DeviceInformation match = null;
                foreach (var candidate in devices)
                {
                    Guid container = ReadContainer(candidate);
                    if ((container != Guid.Empty && entry.Containers.Contains(container))
                        || string.Equals(SanitizeName(candidate.Name), entry.Name, StringComparison.CurrentCultureIgnoreCase))
                    {
                        match = candidate;
                        break;
                    }
                }
                if (match == null) return false;

                var connection = createMethod.Invoke(null, new object[] { match.Id }) as IDisposable;
                if (connection == null) return false;
                try
                {
                    var startMethod = type.GetMethod("StartAsync", BindingFlags.Public | BindingFlags.Instance);
                    var openMethod = type.GetMethod("OpenAsync", BindingFlags.Public | BindingFlags.Instance);
                    if (startMethod != null) await CompleteAction(startMethod.Invoke(connection, null), 3000, cancellation);
                    if (openMethod != null) await CompleteUnknownOperation(openMethod.Invoke(connection, null), 4000, cancellation);
                    TrackSession(entry.Key, connection);
                    connection = null;
                    return true;
                }
                finally
                {
                    if (connection != null)
                        try { connection.Dispose(); } catch (Exception) { }
                }
            }
            catch (Exception) { return false; }
        }

        private static bool TryAudioTopologyAction(DeviceEntry entry, bool reconnect)
        {
            object enumeratorObj = null;
            AudioDevices.DeviceCollection collection = null;
            bool succeeded = false;
            try
            {
                enumeratorObj = AudioDevices.Enumerator();
                var enumerator = (AudioDevices.DeviceEnumerator)enumeratorObj;
                // eAll (2), DEVICE_STATEMASK_ALL (0x0F) so unplugged or active Bluetooth audio endpoints are found.
                if (enumerator.EnumAudioEndpoints(2, 0x0F, out collection) < 0 || collection == null) return false;
                uint count;
                if (collection.GetCount(out count) < 0) return false;
                var pkeyName = new AudioDevices.PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
                var pkeyContainer = new AudioDevices.PropertyKey { Format = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), Id = 2 };

                for (uint i = 0; i < Math.Min(count, 128u); i++)
                {
                    AudioDevices.Device endpoint = null;
                    try
                    {
                        if (collection.Item(i, out endpoint) < 0 || endpoint == null) continue;
                        string friendlyName = "";
                        Guid container = Guid.Empty;
                        ReadEndpointMetadata(endpoint, pkeyName, pkeyContainer, out friendlyName, out container);

                        string connectedDeviceId = ReadConnectedTopologyDeviceId(endpoint);
                        bool isBluetoothPath = !string.IsNullOrEmpty(connectedDeviceId)
                            && (connectedDeviceId.IndexOf("bthenum", StringComparison.OrdinalIgnoreCase) >= 0
                                || connectedDeviceId.IndexOf("bthhfenum", StringComparison.OrdinalIgnoreCase) >= 0
                                || connectedDeviceId.IndexOf("btha2dp", StringComparison.OrdinalIgnoreCase) >= 0
                                || connectedDeviceId.IndexOf("intcbttopo", StringComparison.OrdinalIgnoreCase) >= 0);
                        if (!isBluetoothPath) continue;

                        bool matches = (container != Guid.Empty && entry.Containers.Contains(container))
                            || entry.Addresses.Any(addr => connectedDeviceId.IndexOf(addr, StringComparison.OrdinalIgnoreCase) >= 0)
                            || (!string.IsNullOrEmpty(friendlyName) && friendlyName.IndexOf(entry.Name, StringComparison.CurrentCultureIgnoreCase) >= 0);
                        if (!matches) continue;

                        if (SendBtAudioKsProperty(enumerator, connectedDeviceId, reconnect)) succeeded = true;
                    }
                    catch (COMException) { }
                    finally { AudioDevices.Release(endpoint); }
                }
            }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                AudioDevices.Release(collection);
                AudioDevices.Release(enumeratorObj);
            }
            return succeeded;
        }

        private static bool SendBtAudioKsProperty(AudioDevices.DeviceEnumerator enumerator, string deviceId, bool reconnect)
        {
            AudioDevices.Device target = null;
            object ksObj = null;
            try
            {
                if (enumerator.GetDevice(deviceId, out target) < 0 || target == null) return false;
                Guid iid = IidKsControl;
                if (target.Activate(ref iid, 23, IntPtr.Zero, out ksObj) < 0 || ksObj == null) return false;
                var ks = (IKsControl)ksObj;
                var property = new KsProperty
                {
                    Set = KsPropSetBtAudio,
                    Id = reconnect ? KsPropertyOneShotReconnect : KsPropertyOneShotDisconnect,
                    Flags = KsPropertyTypeGet
                };
                uint returned;
                return ks.KsProperty(ref property, (uint)Marshal.SizeOf(typeof(KsProperty)), IntPtr.Zero, 0, out returned) >= 0;
            }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
            finally
            {
                AudioDevices.Release(ksObj);
                AudioDevices.Release(target);
            }
        }

        private static string ReadConnectedTopologyDeviceId(AudioDevices.Device endpoint)
        {
            object topoObj = null;
            IConnector connector = null;
            try
            {
                Guid iid = IidDeviceTopology;
                if (endpoint.Activate(ref iid, 23, IntPtr.Zero, out topoObj) < 0 || topoObj == null) return null;
                var topo = (IDeviceTopology)topoObj;
                uint count;
                if (topo.GetConnectorCount(out count) < 0 || count == 0) return null;
                if (topo.GetConnector(0, out connector) < 0 || connector == null) return null;
                string deviceId;
                return connector.GetDeviceIdConnectedTo(out deviceId) >= 0 ? deviceId : null;
            }
            catch (COMException) { return null; }
            finally
            {
                AudioDevices.Release(connector);
                AudioDevices.Release(topoObj);
            }
        }

        private static void ReadEndpointMetadata(AudioDevices.Device endpoint, AudioDevices.PropertyKey nameKey,
            AudioDevices.PropertyKey containerKey, out string name, out Guid container)
        {
            name = "";
            container = Guid.Empty;
            AudioDevices.PropertyStore store = null;
            var value = new AudioDevices.Variant();
            try
            {
                if (endpoint.OpenPropertyStore(0, out store) < 0 || store == null) return;
                if (store.GetValue(ref nameKey, out value) >= 0 && value.Type == 31 && value.Pointer != IntPtr.Zero)
                    name = Marshal.PtrToStringUni(value.Pointer) ?? "";
                PropVariantClear(ref value);
                value = new AudioDevices.Variant();
                if (store.GetValue(ref containerKey, out value) >= 0 && value.Type == 72 && value.Pointer != IntPtr.Zero)
                    container = (Guid)Marshal.PtrToStructure(value.Pointer, typeof(Guid));
            }
            catch (COMException) { }
            finally
            {
                PropVariantClear(ref value);
                AudioDevices.Release(store);
            }
        }

        private static void TrackSession(string key, IDisposable session)
        {
            if (session == null) return;
            lock (SessionLock)
            {
                List<IDisposable> list;
                if (!ActiveSessions.TryGetValue(key, out list))
                {
                    list = new List<IDisposable>();
                    ActiveSessions[key] = list;
                }
                list.Add(session);
            }
        }

        private static void ReleaseSessions(string key)
        {
            List<IDisposable> list;
            lock (SessionLock)
            {
                if (!ActiveSessions.TryGetValue(key, out list)) return;
                ActiveSessions.Remove(key);
            }
            foreach (var session in list)
                try { session.Dispose(); } catch (Exception) { }
        }

        private static bool IsClassicEndpoint(DeviceInformation device)
        {
            return device != null && device.Id != null
                && device.Id.StartsWith("Bluetooth#", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsConnected(DeviceInformation device)
        {
            object state;
            return device != null && device.Properties.TryGetValue(IsDeviceConnected, out state) && state is bool && (bool)state;
        }

        private static Guid ReadContainer(DeviceInformation device)
        {
            object value;
            return device != null && device.Properties.TryGetValue(DeviceContainer, out value) && value is Guid
                ? (Guid)value : Guid.Empty;
        }

        private static string ReadAddress(DeviceInformation device)
        {
            object value;
            return device != null && device.Properties.TryGetValue(DeviceAddress, out value) && value is string
                ? (string)value : "";
        }

        private static string SanitizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Adsız cihaz";
            string safe = new string(name.Where(ch => !char.IsControl(ch)
                && char.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
            return safe.Length == 0 ? "Adsız cihaz" : safe;
        }

        private static async Task<T> Complete<T>(Windows.Foundation.IAsyncOperation<T> operation, int deadline, CancellationToken cancellation)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (value, state) =>
            {
                try { completion.TrySetResult(value.GetResults()); }
                catch (Exception error) { completion.TrySetException(error); }
            };
            using (cancellation.Register(() =>
            {
                completion.TrySetCanceled();
                try { operation.Cancel(); } catch (COMException) { }
            }))
                return await OperationDeadline.Run(completion.Task, operation.Cancel, deadline, "Bluetooth işlemi zaman aşımına uğradı.");
        }

        private static async Task CompleteAction(object asyncAction, int deadline, CancellationToken cancellation)
        {
            var action = asyncAction as Windows.Foundation.IAsyncAction;
            if (action == null) return;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            action.Completed = (value, state) =>
            {
                try { value.GetResults(); completion.TrySetResult(true); }
                catch (Exception error) { completion.TrySetException(error); }
            };
            using (cancellation.Register(() =>
            {
                completion.TrySetCanceled();
                try { action.Cancel(); } catch (COMException) { }
            }))
                await OperationDeadline.Run(completion.Task, action.Cancel, deadline, "Bluetooth ses bağlantısı zaman aşımına uğradı.");
        }

        private static async Task CompleteUnknownOperation(object operation, int deadline, CancellationToken cancellation)
        {
            var info = operation as Windows.Foundation.IAsyncInfo;
            if (info == null) return;
            int waited = 0;
            while (info.Status == Windows.Foundation.AsyncStatus.Started && waited < deadline)
            {
                cancellation.ThrowIfCancellationRequested();
                await Task.Delay(100, cancellation);
                waited += 100;
            }
            if (info.Status == Windows.Foundation.AsyncStatus.Started)
                try { info.Cancel(); } catch (COMException) { }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KsProperty
        {
            internal Guid Set;
            internal uint Id;
            internal uint Flags;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref AudioDevices.Variant value);

        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceTopology
        {
            [PreserveSig] int GetConnectorCount(out uint count);
            [PreserveSig] int GetConnector(uint index, out IConnector connector);
        }

        [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IConnector
        {
            [PreserveSig] int GetType(out int type);
            [PreserveSig] int GetDataFlow(out int flow);
            [PreserveSig] int ConnectTo(IConnector other);
            [PreserveSig] int Disconnect();
            [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
            [PreserveSig] int GetConnectedTo(out IConnector other);
            [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IKsControl
        {
            [PreserveSig] int KsProperty(ref KsProperty property, uint propertyLength, IntPtr propertyData, uint dataLength, out uint bytesReturned);
            [PreserveSig] int KsMethod(ref KsProperty method, uint methodLength, IntPtr methodData, uint dataLength, out uint bytesReturned);
            [PreserveSig] int KsEvent(IntPtr evt, uint eventLength, IntPtr eventData, uint dataLength, out uint bytesReturned);
        }
    }
}
