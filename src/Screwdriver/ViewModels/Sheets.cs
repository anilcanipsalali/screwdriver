using System;
using System.Collections.Generic;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;

namespace Screwdriver.ViewModels
{
    /// <summary>Pencerenin üstünde açılan bilgi sayfası.</summary>
    public abstract class Sheet : Observable
    {
        public abstract string Title { get; }
        public abstract string Subtitle { get; }
        public abstract string CopyLabel { get; }
        /// <summary>Kopyalanacak bir şey yoksa boş.</summary>
        public abstract string CopyText { get; }
        public abstract string LinkLabel { get; }
        /// <summary>Bağlantı yoksa boş.</summary>
        public abstract string LinkUrl { get; }
        public bool CanCopy => CopyText.Length > 0;
        public bool HasLink => LinkUrl.Length > 0;
        /// <summary>Sayfanın asıl düğmesi; yoksa boş.</summary>
        public virtual string PrimaryLabel => "";
        public bool HasPrimary => PrimaryLabel.Length > 0;
    }

    public sealed class DeviceDetails : Sheet
    {
        private readonly InstalledDevice _device;
        private readonly Action<bool>? _pin;
        private bool _isPinned;

        /// <param name="pin">Sabitleme değişince çağrılır; güncellemesi hiç aranmayan aygıtlarda null.</param>
        /// <param name="package">Aygıtın üretici paketi; Windows'la gelen sürücülerde ya da depo okunmadıysa null.</param>
        public DeviceDetails(DeviceResult result, DriverPackage? package, IEnumerable<HistoryRow> history, bool isPinned = false, Action<bool>? pin = null)
        {
            (_isPinned, _pin) = (isPinned, pin);
            var d = _device = result.Device;
            Icon = DeviceClasses.Icon(d.DeviceClass);
            HasProblem = d.ProblemCode != 0 && ProblemRow.Applies(d);
            Status = d.ProblemCode == 0 ? L.T("Windows bu aygıtta sorun bildirmiyor.")
                : HasProblem ? HealthCheck.Describe(d.ProblemCode) + " " + HealthCheck.Advise(d.ProblemCode)
                : L.F($"Aygıt şu an kullanılmıyor (kod {d.ProblemCode}).");
            var thirdParty = d.InfName.StartsWith("oem", StringComparison.OrdinalIgnoreCase);
            Fields = new[]
            {
                (L.T("Tür"), DeviceClasses.Label(d.DeviceClass)),
                (L.T("Sürücüyü yapan"), d.Provider),
                (L.T("Sürüm"), d.HasDriver ? d.DriverVersion!.ToString() : L.T("Sürücü yok")),
                (L.T("Sürücü tarihi"), $"{d.DriverDate:d MMMM yyyy}"),
                (L.T("Bu aygıta kuruldu"), $"{d.InstallDate:d MMMM yyyy HH:mm}"),
                (L.T("İmzalayan"), thirdParty ? package?.Signer ?? "" : d.HasDriver ? "Microsoft Windows" : ""),
                (L.T("Sürücü dosyası"), package == null ? d.InfName : $"{d.InfName} ({package.OriginalName})" + (package.SizeBytes > 0 ? " · " + UpdateRow.SizeText(package.SizeBytes) : "")),
                (L.T("Denetim"), DeviceRow.StatusText(result.Status)),
            }.Where(f => f.Item2.Trim().Length > 0).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)).ToList();
            History = history.Where(h => h.DeviceName == d.Name).ToList();
        }

        public string Icon { get; }
        public string Status { get; }
        public bool HasProblem { get; }
        public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }
        public IReadOnlyList<HistoryRow> History { get; }
        public bool HasHistory => History.Count > 0;
        public bool CanPin => _pin != null;
        public bool IsPinned { get => _isPinned; set { if (Set(ref _isPinned, value)) _pin?.Invoke(value); } }
        /// <summary>Model kimliği; seri numarası içermez.</summary>
        public string HardwareId => _device.HardwareIds.Count > 1 ? _device.HardwareIds[1] : _device.HardwareIds.FirstOrDefault() ?? "";

        public override string Title => _device.Name;
        public override string Subtitle => "";
        public override string CopyLabel => L.T("Donanım kimliğini kopyala");
        public override string CopyText => HardwareId;
        public override string LinkLabel => L.T("Katalogda ara");
        public override string LinkUrl => HardwareId.Length == 0 || !UpdateMatcher.IsCheckable(_device) ? "" : "https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(HardwareId);
    }

    public sealed class ReportSheet : Sheet
    {
        public ReportSheet(string text) => CopyText = text;
        public override string Title => L.T("Sorun raporu");
        public override string Subtitle => L.T("Kullanıcı ve bilgisayar adınız ile seri numaraları raporda yer almaz. Yine de paylaşmadan önce göz atın.");
        public override string CopyLabel => L.T("Raporu kopyala");
        public override string CopyText { get; }
        public override string LinkLabel => L.T("GitHub'da bildir");
        // Rapor adrese eklenmez; ne paylaşacağına kullanıcı yapıştırarak karar verir.
        public override string LinkUrl => AppUpdater.Repository + "/issues/new?template=bug_report.md";
    }

    /// <summary>Başlıklar altında maddeler.</summary>
    public abstract class NotesSheet : Sheet
    {
        public IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> Sections { get; protected set; } = Array.Empty<KeyValuePair<string, IReadOnlyList<string>>>();
        public override string CopyLabel => "";
        public override string CopyText => "";
    }

    /// <summary>NVIDIA sürücüsünün sürüm notları.</summary>
    public sealed class ReleaseNotesSheet : NotesSheet
    {
        private readonly NvidiaRelease _release;

        public ReleaseNotesSheet(NvidiaRelease release)
        {
            _release = release;
            var sections = new List<KeyValuePair<string, List<string>>>();
            foreach (var line in release.Notes)
            {
                if (line.StartsWith("# ", StringComparison.Ordinal)) sections.Add(new KeyValuePair<string, List<string>>(line.Substring(2), new List<string>()));
                else
                {
                    if (sections.Count == 0) sections.Add(new KeyValuePair<string, List<string>>("", new List<string>()));
                    sections[sections.Count - 1].Value.Add(line);
                }
            }
            Sections = sections.Where(x => x.Value.Count > 0).Select(x => new KeyValuePair<string, IReadOnlyList<string>>(x.Key, x.Value)).ToList();
        }

        public override string Title => $"NVIDIA {_release.Version}";
        public override string Subtitle => L.T("Notlar NVIDIA'dan geldiği gibi, İngilizce gösterilir.");
        public override string LinkLabel => _release.NotesUrl.Length > 0 ? L.T("Tüm notlar (PDF)") : L.T("NVIDIA sayfası");
        public override string LinkUrl => _release.NotesUrl.Length > 0 ? _release.NotesUrl : DeviceClasses.Localized(_release.Url);
    }

    /// <summary>Yeni sürümle gelenler.</summary>
    public sealed class WhatsNewSheet : NotesSheet
    {
        public WhatsNewSheet(IReadOnlyList<(Version Version, IReadOnlyList<string> Items)> versions, bool updated)
        {
            Sections = versions.Select(v => new KeyValuePair<string, IReadOnlyList<string>>("Screwdriver " + v.Version.ToString(v.Version.Build == 0 ? 2 : 3), v.Items)).ToList();
            Subtitle = updated ? L.F($"Screwdriver {AppUpdater.Current} sürümüne güncellendi.") : "";
        }

        public override string Title => L.T("Yenilikler");
        public override string Subtitle { get; }
        public override string LinkLabel => L.T("Tüm sürümler");
        public override string LinkUrl => AppUpdater.Repository + "/releases";
    }

    /// <summary>Geri yükleme listesindeki paket.</summary>
    public sealed class RestoreChoice : Observable
    {
        private bool _isSelected;
        private string _problem = "";
        private bool _isVerified;

        public RestoreChoice(BackupItem item, IEnumerable<DriverPackage> store)
        {
            Name = item.Name;
            Detail = string.Join(" · ", new[] { DeviceClasses.Label(item.DeviceClass), item.Provider, item.Version }.Where(t => t.Length > 0));
            var version = Versions.Parse(item.Version);
            var installed = store.Where(p => p.OriginalName.Equals(item.Inf, StringComparison.OrdinalIgnoreCase) && p.Provider.Equals(item.Provider, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Version).Where(v => v != null).OrderByDescending(v => v).ToList();
            var newest = installed.FirstOrDefault();
            State = newest == null ? L.T("Sizde yok") : installed.Contains(version) ? L.T("Zaten var") : newest > version ? L.F($"Sizdeki daha yeni: {newest}") : L.F($"Sizdeki daha eski: {newest}");
            // Windows daha yenisini eskisiyle değiştirmez; işe yaramayacak olanlar baştan seçilmez.
            _isSelected = newest == null || newest < version;
        }

        public string Name { get; }
        public string Detail { get; }
        public string State { get; }
        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
        /// <summary>Doğrulamada bulunan sorun; yoksa boş.</summary>
        public string Problem { get => _problem; private set => Set(ref _problem, value); }
        public bool IsVerified { get => _isVerified; private set => Set(ref _isVerified, value); }

        public void SetCheck(string? problem)
        {
            Problem = problem ?? "";
            IsVerified = problem == null;
            if (problem != null) IsSelected = false;
        }
    }

    /// <summary>Yedeğin içindekiler: seçme, doğrulama ve geri yükleme.</summary>
    public sealed class RestoreSheet : Sheet
    {
        private string _summary = "", _progressText = "";
        private double _progress;
        private bool _isChecking, _isHealthy;

        public RestoreSheet(string folder, BackupManifest manifest, IReadOnlyList<DriverPackage> store, string board)
        {
            Folder = folder;
            Manifest = manifest;
            var when = DateTime.TryParse(manifest.CreatedAt, out var d) ? d.ToString("d MMMM yyyy HH:mm") : L.T("bilinmeyen tarih");
            Subtitle = $"{when}  ·  {UpdateRow.SizeText(manifest.SizeBytes)}  ·  {folder}";
            Warning = manifest.Board == board ? "" : L.F($"Bu yedek farklı bir bilgisayarda alınmış ({manifest.Computer}, {manifest.Board}). Sürücülerin çoğu bu bilgisayara uymayabilir.");
            Choices = manifest.Packages.Select(p => new RestoreChoice(p, store)).ToList();
            foreach (var c in Choices) c.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RestoreChoice.IsSelected)) SelectionChanged(); };
        }

        public string Folder { get; }
        public BackupManifest Manifest { get; }
        /// <summary>backup.json sırasıyla; seçim bu sırayla kurucuya gider.</summary>
        public IReadOnlyList<RestoreChoice> Choices { get; }
        /// <summary>Ekrandaki sıra: sorunlu paketler önce.</summary>
        public IReadOnlyList<RestoreChoice> Listed => Choices.OrderBy(c => c.Problem.Length > 0 ? 0 : 1).ToList();
        public string Warning { get; }
        public IReadOnlyList<int> Selected => Choices.Select((c, i) => (c, i)).Where(x => x.c.IsSelected).Select(x => x.i).ToList();
        public string SelectAllText => Choices.Any(c => !c.IsSelected) ? L.T("Tümünü seç") : L.T("Seçimi kaldır");
        /// <summary>Doğrulamanın sonucu; yapılmadıysa boş.</summary>
        public string Summary { get => _summary; private set => Set(ref _summary, value); }
        public bool IsHealthy { get => _isHealthy; private set => Set(ref _isHealthy, value); }
        public bool IsChecking { get => _isChecking; set => Set(ref _isChecking, value); }
        public double Progress { get => _progress; set => Set(ref _progress, value); }
        public string ProgressText { get => _progressText; set => Set(ref _progressText, value); }

        public override string Title => L.T("Yedekten geri yükle");
        public override string Subtitle { get; }
        public override string CopyLabel => "";
        public override string CopyText => "";
        public override string LinkLabel => "";
        public override string LinkUrl => "";
        public override string PrimaryLabel => L.F($"Geri yükle ({Selected.Count})");

        public void ToggleAll()
        {
            var select = Choices.Any(c => !c.IsSelected);
            foreach (var c in Choices) c.IsSelected = select;
        }

        public void Show(BackupCheck check)
        {
            for (var i = 0; i < Choices.Count; i++) Choices[i].SetCheck(check.Problems[i]);
            Raise(nameof(Listed));
            IsHealthy = check.IsHealthy;
            var broken = check.Problems.Count(p => p != null);
            Summary = check.GeneralProblem
                ?? (broken > 0 ? L.F($"{broken} pakette sorun var; onların seçimi kaldırıldı. Yedeği yeniden almanız önerilir.")
                : check.IsComplete ? L.F($"Yedek sağlam: {Choices.Count} paketin bütün dosyaları ve imzaları geçerli.")
                : L.T("Dosyalar yerinde, boyutlar ve imzalar doğru. Bu yedek 1.3'ten önce alındığı için dosyaların içeriği tek tek karşılaştırılamadı; tam denetim için yeni bir yedek alın."));
        }

        public void Fail(string message)
        {
            IsHealthy = false;
            Summary = message;
        }

        private void SelectionChanged()
        {
            Raise(nameof(PrimaryLabel));
            Raise(nameof(SelectAllText));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
