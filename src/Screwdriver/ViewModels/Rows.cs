using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;

namespace Screwdriver.ViewModels
{
    /// <summary>Aynı paketi kullanan aygıtlar tek satırda toplanır.</summary>
    public sealed class UpdateRow : Observable
    {
        private bool _isSelected, _isFinished;
        private string _state = "", _outcome = "";

        public UpdateRow(IReadOnlyList<DeviceResult> group)
        {
            var first = group[0];
            Update = first.Update!;
            var others = group.Count - 1;
            Name = first.Device.Name + (others > 0 ? L.F($"  (+{others} aygıt)") : "");
            Icon = DeviceClasses.Icon(first.Device.DeviceClass);
            OldVersion = first.Device.DriverVersion?.ToString() ?? L.T("Sürücü yok");
            OldText = first.Device.HasDriver ? Format(first.Device.DriverVersion, first.Device.DriverDate) : L.T("Sürücü yok");
            NewText = Format(Update.Details.Version, Update.Details.VersionDate);
            Source = string.Join(" · ", new[] { DeviceClasses.Label(first.Device.DeviceClass), Update.Details.Provider, SizeText(Update.SizeBytes) }
                .Where(s => s.Length > 0));
        }

        public DriverUpdate Update { get; }
        public string Name { get; }
        public string Icon { get; }
        public string OldVersion { get; }
        public string OldText { get; }
        public string NewText { get; }
        public string Source { get; }
        public bool IsOffered => Update.OfferedByWindowsUpdate;
        public string DetailsUrl => "https://www.catalog.update.microsoft.com/ScopedViewInline.aspx?updateid=" + Update.Details.UpdateId;

        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value && !IsFinished); }
        public bool IsFinished { get => _isFinished; set { if (Set(ref _isFinished, value) && value) IsSelected = false; } }
        public string State { get => _state; set => Set(ref _state, value); }
        public string Outcome { get => _outcome; set => Set(ref _outcome, value); }

        private static string Format(Version? v, DateTime? date) =>
            v + (date == null ? "" : "  ·  " + date.Value.ToString("d MMM yyyy", CultureInfo.CurrentUICulture));

        public static string SizeText(long bytes) =>
            bytes <= 0 ? "" : bytes < 1 << 20 ? $"{Math.Max(1, bytes >> 10)} KB"
            : bytes >= 1 << 30 ? $"{bytes / 1073741824.0:0.0} GB" : $"{bytes / 1048576.0:0.#} MB";
    }

    public sealed class DeviceRow
    {
        public DeviceRow(DeviceResult r, bool isPinned)
        {
            Result = r;
            Name = r.Device.Name;
            Icon = DeviceClasses.Icon(r.Device.DeviceClass);
            Source = string.Join(" · ", new[] { DeviceClasses.Label(r.Device.DeviceClass), r.Device.Provider }.Where(s => s.Length > 0));
            Version = r.Device.HasDriver ? $"{r.Device.DriverVersion}  ·  {r.Device.DriverDate:dd.MM.yyyy}" : L.T("Sürücü yok");
            Tone = r.Status == DeviceStatus.UpdateAvailable ? "accent" : r.Status == DeviceStatus.Failed ? "bad" : "muted";
            Status = isPinned ? L.T("Sabitlendi, güncellenmez") : StatusText(r.Status);
            if (isPinned) Tone = "muted";
            Tip = r.Error;
            (VendorName, VendorUrl) = DeviceClasses.VendorPage(r.Device);
        }

        public static string StatusText(DeviceStatus status) => status switch
        {
            DeviceStatus.UpdateAvailable => L.T("Güncelleme var"),
            DeviceStatus.UpToDate => L.T("Katalogda daha yenisi yok"),
            DeviceStatus.NotInCatalog => L.T("Katalogda bulunmuyor"),
            DeviceStatus.NotChecked => L.T("Windows güncel tutar"),
            DeviceStatus.Pending => L.T("Arka planda denetleniyor…"),
            _ => L.T("Denetlenemedi"),
        };

        /// <summary>Arama kutusunun baktığı metin.</summary>
        public static bool Matches(DeviceResult r, string query) =>
            SearchText.Matches($"{r.Device.Name} {r.Device.Provider} {DeviceClasses.Label(r.Device.DeviceClass)} {r.Device.InfName}", query);

        public DeviceResult Result { get; }
        public string Name { get; }
        public string Icon { get; }
        public string Source { get; }
        public string Version { get; }
        public string Status { get; }
        public string Tone { get; }
        public string? Tip { get; }
        public string? VendorName { get; }
        public string? VendorUrl { get; }
    }

    /// <summary>Windows'un sorun bildirdiği aygıt.</summary>
    public sealed class ProblemRow
    {
        /// <param name="repair">Yedekte bu aygıtın sürücüsü varsa.</param>
        public ProblemRow(DeviceResult r, Repair? repair = null)
        {
            var d = r.Device;
            Repair = repair;
            var inBackup = repair == null ? "" : L.F($"{repair.BackedUpAt:d MMMM yyyy} tarihli yedeğinizde bu aygıtın sürücüsü var ({repair.Version}).");
            Name = d.Name;
            Icon = DeviceClasses.Icon(d.DeviceClass);
            Text = HealthCheck.Describe(d.ProblemCode);
            Advice = repair != null ? inBackup : r.Status == DeviceStatus.UpdateAvailable && r.Update != null
                ? L.T("Bu aygıt için Güncellemeler sekmesinde bir sürücü var.") : HealthCheck.Advise(d.ProblemCode);
            // Adı bilinmeyen aygıtı üreticinin sitesinde bulmanın tek yolu model kimliğidir.
            Source = d.HasDriver || d.HardwareIds.Count == 0 ? DeviceClasses.Label(d.DeviceClass) : $"{DeviceClasses.Label(d.DeviceClass)} · {d.HardwareIds[d.HardwareIds.Count > 1 ? 1 : 0]}";
        }

        public string Name { get; }
        public string Icon { get; }
        public string Source { get; }
        public string Text { get; }
        public string Advice { get; }
        public Repair? Repair { get; }
        public bool CanRepair => Repair != null;

        public static bool Applies(InstalledDevice d) => HealthCheck.IsFault(d.ProblemCode) || HealthCheck.NeedsReboot(d.ProblemCode);
    }

    /// <summary>Üreticinin sürücüsü gitmiş, Windows'un genel sürücüsüyle çalışan aygıt.</summary>
    public sealed class GenericRow
    {
        public GenericRow(InstalledDevice device, Repair repair)
        {
            Repair = repair;
            Key = KeyOf(device);
            Name = repair.Name;
            Icon = DeviceClasses.Icon(device.DeviceClass);
            Text = L.T("Üreticinin sürücüsü kaldırılmış; aygıt Windows'un genel sürücüsüyle çalışıyor.");
            Advice = L.F($"{repair.BackedUpAt:d MMMM yyyy} tarihli yedeğinizde üreticinin sürücüsü var ({repair.Version}).");
        }

        public Repair Repair { get; }
        public string Name { get; }
        public string Icon { get; }
        public string Text { get; }
        public string Advice { get; }
        /// <summary>Yoksayılanlar listesindeki kimliği.</summary>
        public string Key { get; }
        public static string KeyOf(InstalledDevice device) => "generic-" + device.ModelId;
    }

    /// <summary>NVIDIA'nın sitesinde yayımlanmış yeni ekran kartı sürücüsü.</summary>
    public sealed class NvidiaRow
    {
        /// <param name="canExtract">Bu Windows, NVIDIA'nın paketini açabiliyor mu?</param>
        public NvidiaRow(InstalledDevice gpu, NvidiaRelease release, bool canExtract)
        {
            Name = gpu.Name;
            Url = DeviceClasses.Localized(release.Url);
            Release = release;
            Key = NvidiaSource.KeyOf(release.Version);
            Version = release.Version;
            Size = release.Size;
            CanInstall = canExtract && release.DownloadUrl.Length > 0;
            Hint = CanInstall ? L.T("Yalnızca ekran sürücüsü kurulur") : L.T("NVIDIA'nın sitesinden kurulur");
            NewText = release.Version + (DateTime.TryParse(release.Released, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? $"  ·  {d:d MMM yyyy}" : "");
            OldText = NvidiaSource.DriverNumber(gpu.DriverVersion) ?? "";
            Source = L.T("Ekran kartı · NVIDIA") + (release.Size.Length > 0 ? " · " + release.Size : "");
        }

        public string Name { get; }
        public string Source { get; }
        public string NewText { get; }
        public string OldText { get; }
        public string Url { get; }
        /// <summary>Yoksayılanlar listesindeki kimliği.</summary>
        public string Key { get; }
        public string Version { get; }
        public string Size { get; }
        /// <summary>İndirme adresi bilinmiyorsa ya da paket açılamıyorsa yalnızca sayfaya bağlantı gösterilir.</summary>
        public bool CanInstall { get; }
        public string Hint { get; }
        public string LicenseUrl => NvidiaSource.LicensePage;
        public NvidiaRelease Release { get; }
        public bool HasNotes => Release.Notes.Count > 0;
        public bool HasNoNotes => !HasNotes;
    }

    /// <summary>Kurulu .NET, Visual C++ ya da Java.</summary>
    public sealed class ComponentRow
    {
        public ComponentRow(InstalledComponent component, bool isChecked)
        {
            Component = component;
            Name = $"{component.Name} ({component.Architecture})";
            Source = component.Kind switch
            {
                ComponentKind.VisualCpp => L.T("Microsoft · oyunlar ve programlar kullanır"),
                ComponentKind.DotNet => L.T("Microsoft · .NET programları kullanır"),
                _ => L.T("Java programları kullanır"),
            };
            Version = component.Kind == ComponentKind.Java ? "" : component.Version.ToString();
            Status = component.State switch
            {
                ComponentState.UpToDate => L.T("Güncel"),
                ComponentState.UpdateAvailable => L.F($"Yeni sürüm: {component.Latest}"),
                ComponentState.Unsupported => L.F($"Desteği bitti · {component.EndOfSupport:MMM yyyy}"),
                ComponentState.SelfManaged => L.T("Kendi sayfasından güncellenir"),
                _ => isChecked ? L.T("Denetlenemedi") : L.T("Denetlenmedi"),
            };
            Tone = component.State == ComponentState.UpdateAvailable ? "accent" : "muted";
            Url = component.State is ComponentState.Unsupported or ComponentState.SelfManaged && component.Url.Length > 0 ? component.Url : null;
        }

        public InstalledComponent Component { get; }
        public string Name { get; }
        public string Source { get; }
        public string Version { get; }
        public string Status { get; }
        public string Tone { get; }
        public string? Url { get; }
        public bool CanUpdate => Component.State == ComponentState.UpdateAvailable;
    }

    /// <summary>Yerini yenisi almış, silinebilecek paket.</summary>
    public sealed class CleanupRow : Observable
    {
        private bool _isSelected = true;

        public CleanupRow(DriverPackage old, DriverPackage newer)
        {
            Package = old;
            Name = BackupService.DisplayName(newer);
            Detail = L.F($"{old.OriginalName} · {old.Version}  (yenisi {newer.Version})");
            Size = UpdateRow.SizeText(old.SizeBytes);
        }

        public DriverPackage Package { get; }
        public string Name { get; }
        public string Detail { get; }
        public string Size { get; }
        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    }

    /// <summary>Güncelleme öncesi alınmış, silinebilecek yedek.</summary>
    public sealed class RollbackBackupRow : Observable
    {
        private bool _isSelected;

        public RollbackBackupRow(RollbackBackup backup)
        {
            Backup = backup;
            Name = backup.DeviceName.Length > 0 ? backup.DeviceName : backup.Name;
            Detail = string.Join(" · ", new[] { backup.Version, $"{backup.CreatedAt:d MMM yyyy}" }.Where(t => t.Length > 0));
            Size = UpdateRow.SizeText(backup.SizeBytes);
        }

        public RollbackBackup Backup { get; }
        public string Name { get; }
        public string Detail { get; }
        public string Size { get; }
        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    }

    /// <summary>Geçmiş'teki satır: bu uygulamayla yapılan bir kurulum ya da başka bir programın yaptığı değişiklik.</summary>
    public sealed class HistoryRow
    {
        /// <param name="device">Bu sürücüyü şu an kullanan aygıt; taranmadıysa null.</param>
        public HistoryRow(HistoryEntry e, InstalledDevice? device = null) : this(e.InstalledAt, e.DeviceName, e.OldVersion, e.NewVersion, "")
        {
            Entry = e;
            RightText = L.T("Geri alındı");
            if (device != null && !e.RolledBack && HealthCheck.IsFault(device.ProblemCode) && device.ProblemCode != e.OldProblem) Problem = HealthCheck.Describe(device.ProblemCode);
        }

        public HistoryRow(DriverChange c) : this(c.At, c.DeviceName, c.OldVersion, c.NewVersion, c.Cause) => RightText = L.T("Screwdriver dışında değişti");

        public HistoryRow(Crash c) : this(c.At.ToString("s"), c.Kind switch
        {
            CrashKind.BlueScreen => L.T("Mavi ekran"),
            CrashKind.Graphics => L.T("Ekran kartı sürücüsü hata verdi"),
            _ => L.T("Beklenmedik kapanma"),
        }, "", "", "")
        {
            IsCrash = c.Kind != CrashKind.PowerLoss;
            Change = c.Kind == CrashKind.PowerLoss ? L.T("Elektrik kesintisi ya da güç düğmesi de olabilir") : c.CodeText.Length > 0 ? c.CodeText : c.Records > 1 ? L.F($"Art arda {c.Records} kayıt") : L.T("Windows kaydetti");
            RightText = L.T("Windows'un kaydı");
        }

        private HistoryRow(string at, string device, string oldVersion, string newVersion, string cause)
        {
            DeviceName = device;
            NewVersion = newVersion;
            Change = $"{(oldVersion.Length > 0 ? oldVersion : L.T("Sürücü yok"))}  →  {newVersion}";
            At = DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
            When = (At > DateTime.MinValue ? At.ToString("d MMM yyyy HH:mm") : "") + (cause.Length > 0 ? "  ·  " + cause : "");
        }

        /// <summary>Başka programların yaptığı değişikliklerde boş kayıttır.</summary>
        public HistoryEntry Entry { get; } = new HistoryEntry { RolledBack = true };
        public string DeviceName { get; }
        public string Change { get; }
        public DateTime At { get; }
        public bool IsCrash { get; }
        public string NewVersion { get; }
        public string When { get; }
        public string RightText { get; } = "";
        /// <summary>Güncellemeden sonra ortaya çıkan sorun; yoksa boş.</summary>
        public string Problem { get; } = "";
        public bool CanRollback => !Entry.RolledBack;
    }

    /// <summary>Son sürücü değişikliğinden sonra çökmelerin arttığı uyarısı.</summary>
    public sealed class CrashWarning
    {
        public CrashWarning(string device, string version, DateTime since, CrashComparison c, HistoryRow? rollback)
        {
            Key = $"crash-{device}-{version}";
            Rollback = rollback;
            Title = L.F($"{device}: son sürücüsünden sonra çökmeler arttı");
            Text = L.F($"{version} sürümü kurulduğundan beri ({since:d MMMM}, {c.DaysAfter} gün) {c.After} çökme oldu. Önceki {c.DaysBefore} günde {c.Before} çökme vardı.")
                + " " + (rollback != null ? L.T("Neden kesin olarak bu sürücü olmayabilir, ama önceki sürüme dönüp denemek iyi bir ilk adımdır.") : L.T("Neden kesin olarak bu sürücü olmayabilir. Daha yeni ya da daha eski bir sürümünü deneyebilirsiniz."));
        }

        /// <summary>Yoksayılanlar listesindeki kimliği.</summary>
        public string Key { get; }
        public string Title { get; }
        public string Text { get; }
        public HistoryRow? Rollback { get; }
        public bool CanRollback => Rollback != null;
    }

    internal static class DeviceClasses
    {
        // Segoe Fluent Icons / Segoe MDL2 Assets ortak simgeleri.
        public static string Icon(string deviceClass) => deviceClass.ToUpperInvariant() switch
        {
            "DISPLAY" or "MONITOR" => "\uE7F4",
            "NET" => "\uE839",
            "MEDIA" or "AUDIOENDPOINT" or "AUDIOPROCESSINGOBJECT" => "\uE767",
            "BLUETOOTH" => "\uE702",
            "USB" => "\uE88E",
            "HIDCLASS" or "MOUSE" => "\uE962",
            "KEYBOARD" => "\uE92E",
            "PRINTER" or "PRINTQUEUE" => "\uE749",
            "CAMERA" or "IMAGE" => "\uE722",
            "SCSIADAPTER" or "HDC" or "DISKDRIVE" => "\uEDA2",
            "SECURITYDEVICES" => "\uE72E",
            _ => "\uE950",
        };

        public static string Label(string deviceClass) => deviceClass.ToUpperInvariant() switch
        {
            "" => L.T("Diğer aygıt"),
            "DISPLAY" => L.T("Ekran kartı"),
            "MONITOR" => L.T("Monitör"),
            "NET" => L.T("Ağ"),
            "MEDIA" => L.T("Ses"),
            "AUDIOPROCESSINGOBJECT" => L.T("Ses işleme"),
            "BLUETOOTH" => "Bluetooth",
            "USB" => "USB",
            "HIDCLASS" => L.T("Giriş aygıtı"),
            "MOUSE" => L.T("Fare"),
            "KEYBOARD" => L.T("Klavye"),
            "SCSIADAPTER" or "HDC" => L.T("Depolama"),
            "SECURITYDEVICES" => L.T("Güvenlik"),
            "SYSTEM" => L.T("Yonga seti"),
            "EXTENSION" => L.T("Ek ayar paketi"),
            "WPD" => L.T("Taşınabilir aygıt"),
            "SOFTWARECOMPONENT" => L.T("Yazılım bileşeni"),
            _ => deviceClass,
        };

        /// <summary>NVIDIA'nın sayfaları iki dilde de vardır.</summary>
        public static string Localized(string nvidiaPage) => L.Language == L.Turkish ? nvidiaPage.Replace("/en-us/", "/tr-tr/") : nvidiaPage;

        /// <summary>Ekran kartı üreticileri yeni sürümleri kataloğa geç verir; kendi sayfalarına bağlantı gösterilir.</summary>
        public static (string?, string?) VendorPage(InstalledDevice d)
        {
            if (!d.DeviceClass.Equals("Display", StringComparison.OrdinalIgnoreCase)) return (null, null);
            var id = d.InstanceId.ToUpperInvariant();
            return id.Contains("VEN_10DE") ? (L.T("NVIDIA sayfası"), DeviceClasses.Localized("https://www.nvidia.com/en-us/drivers/"))
                : id.Contains("VEN_1002") ? (L.T("AMD sayfası"), "https://www.amd.com/en/support/download/drivers.html")
                : id.Contains("VEN_8086") ? (L.T("Intel sayfası"), "https://www.intel.com/content/www/us/en/download-center/home.html")
                : ((string?)null, (string?)null);
        }
    }
}
