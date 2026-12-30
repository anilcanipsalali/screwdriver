using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Screwdriver.Core
{
    /// <summary>Windows'un sürücü deposundaki üretici paketi.</summary>
    public sealed class DriverPackage
    {
        /// <summary>Depodaki adı, ör. oem40.inf.</summary>
        public string InfName { get; set; } = "";
        /// <summary>Üreticinin verdiği ad, ör. e2fn.inf.</summary>
        public string OriginalName { get; set; } = "";
        public string Provider { get; set; } = "";
        public string DeviceClass { get; set; } = "";
        public string ExtensionId { get; set; } = "";
        /// <summary>Paketi imzalayan; Windows imzasız sürücüyü kurmaz.</summary>
        public string Signer { get; set; } = "";
        public Version? Version { get; set; }
        public DateTime? Date { get; set; }
        public IReadOnlyList<string> Devices { get; set; } = Array.Empty<string>();
        public long SizeBytes { get; set; }
        /// <summary>Paketteki en uzun göreli dosya yolunun karakter sayısı.</summary>
        public int LongestPath { get; set; }

        /// <summary>
        /// Yedekteki klasör adı, ör. Net_Intel_oem40. Her ortamda sorunsuz açılsın diye yalnızca İngilizce harf ve rakam içerir,
        /// yol sınırına takılmasın diye kısa tutulur; ayrıntılar backup.json'dadır.
        /// </summary>
        public string FolderName => string.Join("_", new[] { DeviceClass, Provider.Split(' ')[0], InfName.Split('.')[0] }
            .Select(part => string.Concat(part.Where(c => c < 128 && char.IsLetterOrDigit(c)).Take(20))).Where(part => part.Length > 0));

        /// <summary>"pnputil /enum-drivers /devices /format xml" çıktısını okur; bu çıktı Windows diline göre değişmez.</summary>
        public static IReadOnlyList<DriverPackage> Parse(XDocument xml) => xml.Root!.Elements("Driver").Select(d =>
        {
            string Text(string name) => ((string?)d.Element(name) ?? "").Trim();
            var version = Text("DriverVersion").Split(' '); // "07/22/2026 2.1.5.15"
            return new DriverPackage
            {
                InfName = (string?)d.Attribute("DriverName") ?? "",
                OriginalName = Text("OriginalName"),
                Provider = Text("ProviderName"),
                DeviceClass = Text("ClassName"),
                ExtensionId = Text("ExtensionId"),
                Signer = Text("SignerName"),
                Date = DateTime.TryParseExact(version[0], "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
                Version = Versions.Parse(version.Last()),
                Devices = (d.Element("Devices")?.Elements("Device") ?? Enumerable.Empty<XElement>())
                    .Select(e => ((string?)e.Element("DeviceDescription") ?? "").Trim()).Where(n => n.Length > 0).Distinct().ToList(),
            };
        }).ToList();

        /// <summary>
        /// Silinebilecek eski kopyalar: hiçbir aygıtın kullanmadığı ve aynı paketin daha yenisi depoda bulunanlar.
        /// Tek kopya olan paketler, takılı olmayan aygıtlar için gerekebileceğinden hiç listelenmez.
        /// </summary>
        /// <param name="needed">Geçmiş'ten geri dönmek için gereken .inf adları; bunlara dokunulmaz.</param>
        public static IReadOnlyList<(DriverPackage Old, DriverPackage Newer)> Superseded(IEnumerable<DriverPackage> packages, ICollection<string> needed) => packages
            .GroupBy(Family)
            .SelectMany(g =>
            {
                var used = g.Where(p => p.Devices.Count > 0).ToList();
                var newest = (used.Count > 0 ? used : g.ToList()).OrderByDescending(p => p.Date).ThenByDescending(p => p.Version).First();
                return g.Where(p => p.Devices.Count == 0 && !needed.Contains(p.InfName) && IsOlder(p, newest)).Select(p => (p, newest));
            })
            .OrderByDescending(p => p.Item1.SizeBytes).ToList();

        private static bool IsOlder(DriverPackage a, DriverPackage b) =>
            a.Date != null && b.Date != null && a.Version != null && b.Version != null && (a.Date < b.Date || (a.Date == b.Date && a.Version < b.Version));

        private static (string, string, string) Family(DriverPackage p) =>
            (p.OriginalName.ToLowerInvariant(), p.Provider.ToLowerInvariant(), p.ExtensionId.ToLowerInvariant());

        /// <summary>
        /// Yedeğe girecekler: kullanılan tüm paketler ve kullanılmayanların (ör. şu an takılı olmayan aygıtlar) en yenisi.
        /// Aynı paketin eski kopyaları ve Windows'la gelen, kullanılmayan Microsoft paketleri alınmaz.
        /// </summary>
        public static IReadOnlyList<DriverPackage> ForBackup(IEnumerable<DriverPackage> packages) => packages
            .GroupBy(Family)
            .SelectMany(g =>
            {
                var used = g.Where(p => p.Devices.Count > 0).ToList();
                if (used.Count > 0) return used;
                return g.Key.Item2.StartsWith("microsoft", StringComparison.Ordinal)
                    ? Enumerable.Empty<DriverPackage>()
                    : g.OrderByDescending(p => p.Date).ThenByDescending(p => p.Version).Take(1);
            })
            .OrderBy(p => p.Devices.Count > 0 ? 0 : 1).ThenBy(p => p.DeviceClass, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.OriginalName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public sealed class BackupFile
    {
        /// <summary>Paket klasörüne göre yol.</summary>
        public string Path { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
    }

    public sealed class BackupItem
    {
        /// <summary>Doğrulama için dosya özetleri; 1.3.0'dan önceki yedeklerde boştur.</summary>
        public List<BackupFile> Files { get; set; } = new List<BackupFile>();
        public string Folder { get; set; } = "";
        public string Inf { get; set; } = "";
        public string Name { get; set; } = "";
        public string DeviceClass { get; set; } = "";
        public string Provider { get; set; } = "";
        public string Version { get; set; } = "";
    }

    /// <summary>Yedek klasöründeki backup.json. En son yazılır; yoksa yedek yarım kalmış demektir.</summary>
    public sealed class BackupManifest
    {
        public string CreatedAt { get; set; } = "";
        public string Computer { get; set; } = "";
        public string Board { get; set; } = "";
        /// <summary>Aylık görev mi aldı? Yalnızca böyle yedekler kendiliğinden silinir.</summary>
        public bool Automatic { get; set; }
        public long SizeBytes { get; set; }
        public List<BackupItem> Packages { get; set; } = new List<BackupItem>();
    }
}
