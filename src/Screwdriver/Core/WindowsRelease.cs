using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Screwdriver.Core
{
    /// <summary>Katalogdaki "Windows 11 Client, version 24H2 and later" gibi metinleri yapı numarasına çevirir.</summary>
    public static class WindowsRelease
    {
        private static readonly Dictionary<string, int> Builds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["1507"] = 10240, ["1511"] = 10586, ["1607"] = 14393, ["1703"] = 15063, ["1709"] = 16299,
            ["1803"] = 17134, ["1809"] = 17763, ["1903"] = 18362, ["1909"] = 18363, ["Vibranium"] = 19041,
            ["2004"] = 19041, ["20H2"] = 19042, ["21H1"] = 19043, ["21H2"] = 22000, ["22H2"] = 22621,
            ["23H2"] = 22631, ["24H2"] = 26100, ["25H2"] = 26200, ["26H1"] = 28000,
        };

        /// <summary>
        /// Paketin hedeflediği, <paramref name="build"/> değerini aşmayan en yeni Windows sürümü.
        /// Hiçbir hedef uymuyorsa null.
        /// </summary>
        public static int? BestTarget(string products, int build)
        {
            int? best = null;
            foreach (Match m in Regex.Matches(products, @"Windows(?:(?!Windows).)*?and later", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (m.Value.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var name = Regex.Match(m.Value, @"(\w+)\s+and later$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Groups[1].Value;

                int target;
                if (Builds.TryGetValue(name, out var known)) target = known;
                else if (name == "10") target = 10240;
                else if (name == "11") target = 22000;
                else continue; // Tanımadığımız sürüm: uyumlu varsaymıyoruz.

                if (target <= build && (best == null || target > best)) best = target;
            }
            return best;
        }
    }
}
