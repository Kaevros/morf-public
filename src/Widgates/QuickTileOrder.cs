using System;
using System.Linq;

namespace Widgates
{
    internal static class QuickTileOrder
    {
        private static readonly string[] defaults =
        {
            "wifi", "bluetooth", "airplane", "energy", "night-light", "cast",
            "project", "hotspot", "nearby-sharing", "accessibility", "captions", "color-profile"
        };

        internal static string[] Read(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 256) return (string[])defaults.Clone();
            return value.Split(',').Where(id => defaults.Contains(id, StringComparer.Ordinal))
                .Concat(defaults).Distinct(StringComparer.Ordinal).ToArray();
        }

        internal static string Normalize(string value)
        {
            return string.IsNullOrEmpty(value) ? "" : string.Join(",", Read(value));
        }
    }
}
