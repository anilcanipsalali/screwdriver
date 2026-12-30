using System;
using System.Collections.Generic;
using System.Linq;

namespace Screwdriver.Core
{
    /// <summary>Bilgisayarda takılı bir aygıt ve şu an kullandığı sürücü.</summary>
    public sealed class InstalledDevice
    {
        public string InstanceId { get; set; } = "";
        public string Name { get; set; } = "";
        public string DeviceClass { get; set; } = "";
        public string Provider { get; set; } = "";
        public Version? DriverVersion { get; set; }
        public DateTime? DriverDate { get; set; }
        /// <summary>Sürücünün bu aygıta kurulduğu an (yerel saat).</summary>
        public DateTime? InstallDate { get; set; }
        public string InfName { get; set; } = "";
        public string MatchingId { get; set; } = "";
        public int ProblemCode { get; set; }
        public IReadOnlyList<string> HardwareIds { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> CompatibleIds { get; set; } = Array.Empty<string>();

        /// <summary>Windows'un uyum sırası: önce donanım, sonra uyumlu kimlikler; baştaki daha özeldir.</summary>
        public IEnumerable<string> RankedIds => HardwareIds.Concat(CompatibleIds);

        public bool HasDriver => DriverVersion != null;

        /// <summary>Aygıtın modeli; seri numarası içermez ve aygıt başka bir yuvaya takılınca değişmez.</summary>
        public string ModelId => HardwareIds.FirstOrDefault() ?? InstanceId;

        /// <summary>28: aygıt için hiç sürücü kurulmamış.</summary>
        public bool IsMissingDriver => !HasDriver && ProblemCode == 28;
    }

    /// <summary>Katalog arama sonucundaki tek satır.</summary>
    public sealed class CatalogEntry
    {
        public string UpdateId { get; set; } = "";
        public string Title { get; set; } = "";
        public string Products { get; set; } = "";
        public string Classification { get; set; } = "";
        public DateTime? Published { get; set; }
        public Version? Version { get; set; }
        public long SizeBytes { get; set; }
    }

    /// <summary>Katalogdaki bir sürücü paketinin ayrıntıları.</summary>
    public sealed class CatalogDetails
    {
        public string UpdateId { get; set; } = "";
        public string Title { get; set; } = "";
        public string Architecture { get; set; } = "";
        public string Provider { get; set; } = "";
        public string Company { get; set; } = "";
        public Version? Version { get; set; }
        public DateTime? VersionDate { get; set; }
        public IReadOnlyList<string> HardwareIds { get; set; } = Array.Empty<string>();
    }

    public sealed class CatalogFile
    {
        public string Url { get; set; } = "";
        public string FileName { get; set; } = "";
        public string Sha256 { get; set; } = "";
    }

    public sealed class DriverUpdate
    {
        public CatalogDetails Details { get; set; } = new CatalogDetails();
        public long SizeBytes { get; set; }

        /// <summary>Windows Update bu paketi özellikle bu bilgisayara sunuyor mu?</summary>
        public bool OfferedByWindowsUpdate { get; set; }
    }

    public enum DeviceStatus { NotChecked, UpToDate, UpdateAvailable, NotInCatalog, Failed, Pending }

    public sealed class DeviceResult
    {
        public InstalledDevice Device { get; set; } = new InstalledDevice();
        public DeviceStatus Status { get; set; }
        public DriverUpdate? Update { get; set; }
        public string? Error { get; set; }
        /// <summary>Bütün kimlikleri arandı mı? Değilse arka planda tamamlanır.</summary>
        public bool IsComplete { get; set; }

        /// <summary>Kurulum ya da geri alma sonrasında aygıtın yeni durumunu işler.</summary>
        public void Refresh(InstalledDevice now, string architecture)
        {
            var before = Device.DriverVersion;
            Device = now;
            if (Status == DeviceStatus.NotChecked || now.DriverVersion == before) return;
            if (Update != null) Status = UpdateMatcher.IsUpgrade(now, Update.Details, architecture) ? DeviceStatus.UpdateAvailable : DeviceStatus.UpToDate;
            else if (now.DriverVersion?.CompareTo(before) < 0) Status = DeviceStatus.UpdateAvailable; // Eski sürüme dönüldü.
        }
    }

    public static class Versions
    {
        /// <summary>Eksik parçaları sıfırlar; aksi halde .NET 5.1 sürümünü 5.1.0.0'dan küçük sayar.</summary>
        public static Version? Parse(string? text)
        {
            if (!Version.TryParse(text?.Trim(), out var v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        }
    }
}
