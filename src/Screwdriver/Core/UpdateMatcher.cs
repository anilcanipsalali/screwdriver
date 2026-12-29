using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Screwdriver.Core
{
    /// <summary>
    /// Bir paketin aygıt için gerçekten güncelleme olup olmadığına karar verir. Kurallar Windows'un kendi
    /// sürücü sıralamasını izler; böylece Windows'un kurmayacağı bir paket önerilmez.
    /// </summary>
    public static class UpdateMatcher
    {
        private static readonly string[] VirtualBuses =
            { @"ROOT\", @"SWD\", @"HTREE\", @"MMDEVAPI\", @"STORAGE\", @"UMB\", @"SW\" };

        /// <summary>Windows'la gelen kutu içi Microsoft sürücüleri ve sanal aygıtlar aranmaz.</summary>
        public static bool IsCheckable(InstalledDevice d)
        {
            if (d.HardwareIds.Count == 0) return false;
            if (VirtualBuses.Any(p => d.InstanceId.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return false;
            if (!d.HasDriver) return d.IsMissingDriver;
            return d.InfName.StartsWith("oem", StringComparison.OrdinalIgnoreCase)
                || !d.Provider.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Katalogda aranacak kimlikler: kurulu sürücünün eşleştiğinden daha genel olanlar elenir. Katalogda arama
        /// sınırı olduğu için paketlerde neredeyse hiç geçmeyen SUBSYS+REV birleşimi de, kurulu sürücü onu kullanmıyorsa atlanır.
        /// </summary>
        public static IReadOnlyList<string> SearchIds(InstalledDevice d)
        {
            var limit = CurrentRank(d);
            return d.RankedIds
                .Where((id, i) => i <= limit && !IsGeneric(id) && (i == limit || !Regex.IsMatch(id, "&SUBSYS_.*&REV_", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4).ToList();
        }

        /// <summary>Ayrıntısına bakmaya değer satırlar, en iyiden başlayarak.</summary>
        public static IReadOnlyList<CatalogEntry> Shortlist(InstalledDevice d, IEnumerable<CatalogEntry> entries, int build) =>
            entries
                .Where(e => e.Classification.StartsWith("Drivers", StringComparison.OrdinalIgnoreCase))
                .Where(e => !Regex.IsMatch(e.Title, @"\bExtensions?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .Where(e => e.Version != null && (d.DriverVersion == null || e.Version > d.DriverVersion))
                .Select(e => (Entry: e, Target: WindowsRelease.BestTarget(e.Products, build)))
                .Where(x => x.Target != null)
                .GroupBy(x => x.Entry.UpdateId).Select(g => g.First())
                .OrderByDescending(x => x.Entry.Version).ThenByDescending(x => x.Target).ThenByDescending(x => x.Entry.Published)
                .Select(x => x.Entry).ToList();

        public static bool IsUpgrade(InstalledDevice d, CatalogDetails p, string architecture)
        {
            if (!SupportsDevice(d, p, architecture) || p.Version == null) return false;
            if (d.DriverVersion == null) return true;
            // Windows eşit uyumda önce tarihe bakar: sürümü büyük ama tarihi eski paket kurulmaz.
            return p.Version > d.DriverVersion
                && (p.VersionDate == null || d.DriverDate == null || p.VersionDate.Value.Date >= d.DriverDate.Value.Date);
        }

        /// <summary>Paket aygıtı, kurulu sürücü kadar veya daha özel bir kimlikle destekliyor mu?</summary>
        public static bool SupportsDevice(InstalledDevice d, CatalogDetails p, string architecture)
        {
            if (p.Architecture.IndexOf(architecture, StringComparison.OrdinalIgnoreCase) < 0) return false;
            var supported = new HashSet<string>(p.HardwareIds, StringComparer.OrdinalIgnoreCase);
            var rank = d.RankedIds.ToList().FindIndex(supported.Contains);
            return rank >= 0 && rank <= CurrentRank(d);
        }

        private static int CurrentRank(InstalledDevice d)
        {
            if (!d.HasDriver) return int.MaxValue;
            var i = d.RankedIds.ToList().FindIndex(id => id.Equals(d.MatchingId, StringComparison.OrdinalIgnoreCase));
            return i >= 0 ? i : int.MaxValue;
        }

        /// <summary>Yalnızca sınıf ya da üretici belirten kimlikler belirli bir donanımı göstermez.</summary>
        private static bool IsGeneric(string id) =>
            !id.Contains("\\")
            || Regex.IsMatch(id, @"&CC_|\\CC_|\\Class_|&Class_|\\GENERIC|\\COMPOSITE|^HID_DEVICE", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(id, @"^(PCI|HDAUDIO)\\(?!.*(?<!CTLR_)DEV_)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
