using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Widgates
{
    internal static class TaskbarWifi
    {
        private const uint Acm = 8;
        private const uint ScanComplete = 7, ScanFailed = 8, ConnectionComplete = 10, ConnectionFailed = 11;
        private const uint Disconnected = 21;
        private const uint Connected = 1, HasProfile = 2;
        private const uint RsnPersonal = 7, Wpa3Sae = 9, Aes = 4;
        private const uint CurrentUserProfile = 2;
        private static readonly SemaphoreSlim scanGate = new SemaphoreSlim(1);

        internal enum ConnectResult { Failed, Connected, ConnectedProfileNotSaved }

        internal sealed class Network
        {
            internal Guid Adapter;
            internal AvailableNetwork Data;
            internal string Name { get { return Encoding.UTF8.GetString(Data.Ssid.Bytes, 0, (int)Data.Ssid.Length); } }
            internal string Identity { get { return Adapter.ToString("N") + ":" + SsidKey(Data.Ssid) + ":" + Data.Secure + ":" + Data.Auth + ":" + Data.Cipher; } }
            internal bool IsConnected { get { return (Data.Flags & Connected) != 0; } }
            internal bool Saved { get { return (Data.Flags & HasProfile) != 0; } }
            internal bool NeedsPassword { get { return !Saved && Data.Secure; } }
            internal bool CanConnect { get { return Data.Connectable && (!NeedsPassword ||
                ((Data.Auth == RsnPersonal || Data.Auth == Wpa3Sae) && Data.Cipher == Aes)); } }
        }

        internal static async Task<List<Network>> ReadAsync(bool scan, CancellationToken cancellation = default(CancellationToken))
        {
            cancellation.ThrowIfCancellationRequested();
            bool ownsScan = scan && await scanGate.WaitAsync(0, cancellation).ConfigureAwait(false);
            try
            {
                using (var session = new Session())
                {
                    var interfaces = session.Adapters();
                    if (ownsScan) await session.ScanAsync(interfaces).ConfigureAwait(false);
                    cancellation.ThrowIfCancellationRequested();
                    var results = new List<Network>();
                    foreach (Guid adapter in interfaces) session.ReadNetworks(adapter, results);
                    return Deduplicate(results);
                }
            }
            finally { if (ownsScan) scanGate.Release(); }
        }

        internal static List<Network> Deduplicate(IEnumerable<Network> networks)
        {
            var bestByKey = new Dictionary<string, Network>(StringComparer.Ordinal);
            foreach (var network in networks)
            {
                if (network == null) continue;
                string name = network.Name;
                if (string.IsNullOrWhiteSpace(name)) continue;
                string key = network.Identity;
                Network existing;
                if (!bestByKey.TryGetValue(key, out existing) || IsBetter(network, existing))
                    bestByKey[key] = network;
            }
            var deduped = new List<Network>(bestByKey.Values);
            deduped.Sort((left, right) =>
            {
                int connection = right.IsConnected.CompareTo(left.IsConnected);
                if (connection != 0) return connection;
                int saved = right.Saved.CompareTo(left.Saved);
                if (saved != 0) return saved;
                int signal = right.Data.Signal.CompareTo(left.Data.Signal);
                if (signal != 0) return signal;
                return string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return deduped;
        }

        private static string SsidKey(Ssid ssid)
        {
            return BitConverter.ToString(ssid.Bytes, 0, (int)ssid.Length).Replace("-", "");
        }

        private static bool SameSsid(Ssid left, Ssid right)
        {
            if (left.Length != right.Length) return false;
            for (int index = 0; index < left.Length; index++)
                if (left.Bytes[index] != right.Bytes[index]) return false;
            return true;
        }

        private static bool IsBetter(Network candidate, Network current)
        {
            if (candidate.IsConnected != current.IsConnected) return candidate.IsConnected;
            if (candidate.Saved != current.Saved) return candidate.Saved;
            return candidate.Data.Signal > current.Data.Signal;
        }

        internal static async Task<ConnectResult> ConnectAsync(Network network, string password, bool save, bool autoConnect)
        {
            if (!network.CanConnect || (network.NeedsPassword && (password == null || password.Length < 8 || password.Length > 63)))
                return ConnectResult.Failed;
            using (var session = new Session())
            {
                Guid adapter = network.Adapter;
                IntPtr ssid = IntPtr.Zero;
                var parameters = new ConnectionParameters { Mode = 0, Profile = network.Data.Profile, BssType = network.Data.BssType };
                try
                {
                    if (!network.Saved)
                    {
                        if (network.NeedsPassword)
                        {
                            parameters.Mode = 1; // wlan_connection_mode_temporary_profile
                            parameters.Profile = ProtectedNetworkProfile(network, password, false);
                        }
                        else
                        {
                            parameters.Mode = 3; // wlan_connection_mode_discovery_unsecure
                            parameters.Profile = null;
                            ssid = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Ssid)));
                            Marshal.StructureToPtr(network.Data.Ssid, ssid, false);
                            parameters.Ssid = ssid;
                        }
                    }
                    if (!await session.ConnectAsync(adapter, parameters, network.Data.Ssid).ConfigureAwait(false))
                        return ConnectResult.Failed;
                    if (save && network.NeedsPassword)
                    {
                        uint reason;
                        uint error = WlanSetProfile(session.Handle, ref adapter, CurrentUserProfile,
                            ProtectedNetworkProfile(network, password, autoConnect), null, false, IntPtr.Zero, out reason);
                        if (error != 0) return ConnectResult.ConnectedProfileNotSaved;
                    }
                    return ConnectResult.Connected;
                }
                finally { if (ssid != IntPtr.Zero) Marshal.FreeHGlobal(ssid); }
            }
        }

        internal static async Task<bool> DisconnectAsync(Network network)
        {
            using (var session = new Session())
            {
                var current = new List<Network>();
                session.ReadNetworks(network.Adapter, current);
                if (!current.Exists(item => item.IsConnected && SameSsid(item.Data.Ssid, network.Data.Ssid)
                    && item.Data.Auth == network.Data.Auth && item.Data.Cipher == network.Data.Cipher))
                    return false;
                return await session.DisconnectAsync(network.Adapter, network.Data.Ssid).ConfigureAwait(false);
            }
        }

        internal static string ProtectedNetworkProfile(Network network, string password, bool autoConnect)
        {
            string hex = SsidKey(network.Data.Ssid);
            return "<WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\"><name>Morf-" + network.Data.Auth + "-" + hex +
                "</name><SSIDConfig><SSID><hex>" + hex + "</hex></SSID></SSIDConfig><connectionType>ESS</connectionType>" +
                "<connectionMode>" + (autoConnect ? "auto" : "manual") + "</connectionMode><MSM><security><authEncryption><authentication>" +
                (network.Data.Auth == Wpa3Sae ? "WPA3SAE" : "WPA2PSK") +
                "</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>" +
                "<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>" +
                SecurityElement.Escape(password) + "</keyMaterial></sharedKey></security></MSM></WLANProfile>";
        }

        private static void Check(uint error)
        {
            if (error != 0) throw new Win32Exception((int)error);
        }

        private sealed class Session : IDisposable
        {
            private readonly NotificationCallback callback;
            private readonly Dictionary<Guid, TaskCompletionSource<bool>> scans = new Dictionary<Guid, TaskCompletionSource<bool>>();
            private TaskCompletionSource<bool> connection;
            private Guid connectingAdapter;
            private Ssid connectingSsid;
            private string connectingProfile;
            private bool disconnecting;
            internal readonly IntPtr Handle;

            internal Session()
            {
                uint version;
                Check(WlanOpenHandle(2, IntPtr.Zero, out version, out Handle));
                callback = OnNotification;
            }

            internal List<Guid> Adapters()
            {
                IntPtr list;
                Check(WlanEnumInterfaces(Handle, IntPtr.Zero, out list));
                try
                {
                    var adapters = new List<Guid>();
                    int count = Marshal.ReadInt32(list);
                    int size = Marshal.SizeOf(typeof(InterfaceInfo));
                    for (int index = 0; index < count; index++)
                    {
                        var info = (InterfaceInfo)Marshal.PtrToStructure(IntPtr.Add(list, 8 + index * size), typeof(InterfaceInfo));
                        adapters.Add(info.Id);
                    }
                    return adapters;
                }
                finally { WlanFreeMemory(list); }
            }

            internal void ReadNetworks(Guid adapter, List<Network> results)
            {
                IntPtr list;
                uint error = WlanGetAvailableNetworkList(Handle, ref adapter, 0, IntPtr.Zero, out list);
                if (error == 5023) return; // The adapter is off.
                Check(error);
                try
                {
                    int count = Marshal.ReadInt32(list);
                    int size = Marshal.SizeOf(typeof(AvailableNetwork));
                    for (int index = 0; index < count; index++)
                    {
                        var data = (AvailableNetwork)Marshal.PtrToStructure(IntPtr.Add(list, 8 + index * size), typeof(AvailableNetwork));
                        if (data.Ssid.Length > 0 && data.Ssid.Length <= 32 && data.BssType == 1)
                            results.Add(new Network { Adapter = adapter, Data = data });
                    }
                }
                finally { WlanFreeMemory(list); }
            }

            internal async Task ScanAsync(List<Guid> adapters)
            {
                foreach (Guid adapter in adapters)
                    scans.Add(adapter, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
                if (scans.Count == 0) return;
                uint previous;
                Check(WlanRegisterNotification(Handle, Acm, false, callback, IntPtr.Zero, IntPtr.Zero, out previous));
                var pending = new List<Task>();
                foreach (Guid id in adapters)
                {
                    Guid adapter = id;
                    uint result = WlanScan(Handle, ref adapter, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (result == 0) pending.Add(scans[id].Task);
                    else if (result != 5023) Check(result);
                }
                await Task.WhenAny(Task.WhenAll(pending), Task.Delay(4500));
            }

            internal async Task<bool> ConnectAsync(Guid adapter, ConnectionParameters parameters, Ssid ssid)
            {
                connectingProfile = parameters.Mode == 0 ? parameters.Profile : null;
                RegisterConnection(adapter, ssid);
                Check(WlanConnect(Handle, ref adapter, ref parameters, IntPtr.Zero));
                return await WaitForConnectionAsync().ConfigureAwait(false);
            }

            internal async Task<bool> DisconnectAsync(Guid adapter, Ssid ssid)
            {
                disconnecting = true;
                RegisterConnection(adapter, ssid);
                Check(WlanDisconnect(Handle, ref adapter, IntPtr.Zero));
                return await WaitForConnectionAsync().ConfigureAwait(false);
            }

            private void RegisterConnection(Guid adapter, Ssid ssid)
            {
                connection = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                connectingAdapter = adapter;
                connectingSsid = ssid;
                uint previous;
                Check(WlanRegisterNotification(Handle, Acm, false, callback, IntPtr.Zero, IntPtr.Zero, out previous));
            }

            private async Task<bool> WaitForConnectionAsync()
            {
                return await OperationDeadline.Run(connection.Task, () => { }, 12000, "Wi-Fi sonucu zamanında bildirilmedi.");
            }

            private void OnNotification(ref Notification value, IntPtr context)
            {
                if (value.Source != Acm) return;
                if (value.Code == ScanComplete || value.Code == ScanFailed)
                {
                    TaskCompletionSource<bool> pending;
                    lock (scans) scans.TryGetValue(value.Adapter, out pending);
                    if (pending != null) pending.TrySetResult(value.Code == ScanComplete);
                }
                bool expected = disconnecting ? value.Code == Disconnected : value.Code == ConnectionComplete || value.Code == ConnectionFailed;
                if (!expected || connection == null
                    || value.Adapter != connectingAdapter || value.Data == IntPtr.Zero || value.Size < Marshal.SizeOf(typeof(ConnectionNotification))) return;
                var data = (ConnectionNotification)Marshal.PtrToStructure(value.Data, typeof(ConnectionNotification));
                if (!SameSsid(data.Ssid, connectingSsid) || connectingProfile != null
                    && !string.Equals(data.Profile, connectingProfile, StringComparison.Ordinal)) return;
                connection.TrySetResult(disconnecting || (value.Code == ConnectionComplete && data.Reason == 0));
            }

            public void Dispose()
            {
                WlanCloseHandle(Handle, IntPtr.Zero);
                GC.KeepAlive(callback);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Ssid
        {
            internal uint Length;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] internal byte[] Bytes;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InterfaceInfo
        {
            internal Guid Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Description;
            internal uint State;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct AvailableNetwork
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Profile;
            internal Ssid Ssid;
            internal uint BssType, BssidCount;
            [MarshalAs(UnmanagedType.Bool)] internal bool Connectable;
            internal uint Reason, PhyCount;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] internal uint[] PhyTypes;
            [MarshalAs(UnmanagedType.Bool)] internal bool MorePhyTypes;
            internal uint Signal;
            [MarshalAs(UnmanagedType.Bool)] internal bool Secure;
            internal uint Auth, Cipher, Flags, Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ConnectionParameters
        {
            internal uint Mode;
            [MarshalAs(UnmanagedType.LPWStr)] internal string Profile;
            internal IntPtr Ssid, BssidList;
            internal uint BssType, Flags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ConnectionNotification
        {
            internal uint Mode;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Profile;
            internal Ssid Ssid;
            internal uint BssType, SecurityEnabled, Reason, Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Notification
        {
            internal uint Source, Code;
            internal Guid Adapter;
            internal uint Size;
            internal IntPtr Data;
        }

        private delegate void NotificationCallback(ref Notification notification, IntPtr context);

        [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] private static extern uint WlanGetAvailableNetworkList(IntPtr handle, ref Guid adapter, uint flags, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] private static extern uint WlanScan(IntPtr handle, ref Guid adapter, IntPtr ssid, IntPtr ieData, IntPtr reserved);
        [DllImport("wlanapi.dll")] private static extern uint WlanConnect(IntPtr handle, ref Guid adapter, ref ConnectionParameters parameters, IntPtr reserved);
        [DllImport("wlanapi.dll")] private static extern uint WlanDisconnect(IntPtr handle, ref Guid adapter, IntPtr reserved);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] private static extern uint WlanSetProfile(IntPtr handle, ref Guid adapter,
            uint flags, string profile, string security, [MarshalAs(UnmanagedType.Bool)] bool overwrite, IntPtr reserved, out uint reason);
        [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
        [DllImport("wlanapi.dll")] private static extern uint WlanRegisterNotification(IntPtr handle, uint source,
            [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicate, NotificationCallback callback, IntPtr context, IntPtr reserved, out uint previous);
    }
}
