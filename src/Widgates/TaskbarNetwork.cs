using System;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Networking.Connectivity;

namespace Widgates
{
    internal struct TaskbarNetwork
    {
        internal bool Wifi, Ethernet, Online;
        internal int? Bars;
        internal string Name;

        internal static TaskbarNetwork Read()
        {
            try
            {
                var preferred = NetworkInformation.GetInternetConnectionProfile();
                var connection = IsPhysicalNetwork(preferred) ? preferred : NetworkInformation.GetConnectionProfiles()
                    .Where(profile => IsPhysicalNetwork(profile) && profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                    .OrderByDescending(profile => profile.GetNetworkConnectivityLevel()).FirstOrDefault();
                if (connection == null) return new TaskbarNetwork
                    { Online = preferred != null && preferred.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess };

                bool wifi = connection.IsWlanConnectionProfile;
                string ssid = null;
                if (wifi)
                {
                    try
                    {
                        var details = connection.WlanConnectionProfileDetails;
                        if (details != null) ssid = details.GetConnectedSsid();
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (COMException) { }
                }
                if (string.IsNullOrWhiteSpace(ssid)) ssid = connection.ProfileName;
                var name = new string((ssid ?? "").Where(character => !char.IsControl(character)
                    && char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
                int? bars = null;
                try { if (wifi) bars = BarsForGlyph(connection.GetSignalBars()); }
                catch (UnauthorizedAccessException) { }
                catch (COMException) { }
                return new TaskbarNetwork { Wifi = wifi, Ethernet = !wifi,
                    Online = connection.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess, Name = name, Bars = bars };
            }
            catch (UnauthorizedAccessException) { return new TaskbarNetwork(); }
            catch (COMException) { return new TaskbarNetwork(); }
        }

        private static bool IsPhysicalNetwork(ConnectionProfile profile)
        {
            return profile != null && (profile.IsWlanConnectionProfile
                || (profile.NetworkAdapter != null && profile.NetworkAdapter.IanaInterfaceType == 6));
        }

        internal static int? BarsForGlyph(byte? windowsBars)
        {
            return windowsBars.HasValue ? (int?)((Math.Min(5, (int)windowsBars.Value) * 4 + 4) / 5) : null;
        }

        internal string Hint
        {
            get
            {
                if (!Wifi && !Ethernet) return Online ? "İnternet bağlantısı var" : "İnternet bağlantısı yok";
                string label = Wifi ? "Wi-Fi" : "Ethernet";
                if (!string.IsNullOrEmpty(Name)) label += "\n" + Name;
                return Online ? label : label + "\nİnternet bağlantısı yok";
            }
        }
    }
}
