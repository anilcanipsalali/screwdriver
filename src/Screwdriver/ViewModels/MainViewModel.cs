using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Screwdriver.Core;
using Screwdriver.Services;

namespace Screwdriver.ViewModels
{
    public sealed class MainViewModel : Observable
    {
        private readonly Settings _settings;
        private IReadOnlyList<DeviceResult> _results = Array.Empty<DeviceResult>();
        private CancellationTokenSource? _scan, _backup, _download;
        private bool _isScanning, _isInstalling, _isBackingUp, _isCheckingWindowsUpdate, _hasScanned, _hasInstalled;
        private string _status = L.T("Henüz tarama yapılmadı"), _progressText = "", _notice = "", _backupSummary = L.T("Sürücüler sayılıyor…");
        private double _progress;
        private ResultReport? _report;
        private NvidiaRelease? _nvidiaRelease;
        private NvidiaRow? _nvidia;
        private string _cleanupSummary = L.T("Eski sürücüler aranıyor…");
        private bool _isCleanupListOpen;
        private int _newChanges;
        private bool _isUpdatingApp, _mergeAfterInstall, _canCancelInstall;
        private double _appProgress;
        private AppRelease? _appRelease;
        private string _appCheckText = "", _query = "", _copyDone = "";
        private Sheet? _sheet;
        private IReadOnlyList<DriverPackage> _store = Array.Empty<DriverPackage>();
        private readonly Queue<string> _messages = new Queue<string>();

        public MainViewModel(Settings settings)
        {
            _settings = settings;
            Preferences = new SettingsViewModel(settings, text => Notice = text)
            {
                PickFolder = () => FolderPicker.Show(Application.Current.MainWindow, L.T("Aylık yedeklerin konacağı klasörü seçin"),
                    settings.AutoBackupFolder.Length > 0 ? settings.AutoBackupFolder : FolderPicker.StartFolder(settings.LastBackupFolder)),
            };
            ChangeAutoBackupFolderCommand = new Command(_ => Preferences.ChangeAutoBackupFolder());
            ScanCommand = new Command(_ => _ = ScanAsync(), () => !IsBusy);
            CancelCommand = new Command(_ => Cancel(), () => CanCancel);
            InstallCommand = new Command(_ => _ = InstallAsync(), () => !IsBusy && Updates.Any(u => u.IsSelected));
            SelectAllCommand = new Command(_ => ToggleAll(), () => !IsBusy);
            IgnoreCommand = new Command(row => Ignore((UpdateRow)row!), () => !IsBusy);
            ClearIgnoredCommand = new Command(_ => ClearIgnored(), () => !IsBusy);
            RollbackCommand = new Command(row => _ = RollbackAsync((HistoryRow)row!), () => !IsBusy);
            RollbackNowCommand = new Command(row => _ = RollbackNowAsync((HistoryRow)row!), () => !IsBusy);
            OpenUrlCommand = new Command(url => Process.Start(new ProcessStartInfo((string)url!) { UseShellExecute = true })?.Dispose());
            DismissCommand = new Command(_ => Notice = "");
            CloseReportCommand = new Command(_ => Report = null);
            BackupCommand = new Command(_ => _ = PickAndBackupAsync(), () => !IsBusy);
            RestoreCommand = new Command(_ => _ = PickAndRestoreAsync(), () => !IsBusy);
            InstallNvidiaCommand = new Command(_ => _ = ConfirmAndInstallNvidiaAsync(Nvidia!), () => !IsBusy && Nvidia is { CanInstall: true });
            ShowReleaseNotesCommand = new Command(_ => Sheet = new ReleaseNotesSheet(Nvidia!.Release));
            IgnoreCrashesCommand = new Command(_ => { AddIgnored(CrashWarning!.Key); ShowCrashWarning(); }, () => !IsBusy);
            CompressBackupCommand = new Command(_ => _ = CompressLastBackupAsync(), () => !IsBusy);
            IgnoreNvidiaCommand = new Command(_ => { AddIgnored(Nvidia!.Key); ShowNvidia(); }, () => !IsBusy);
            UpdateComponentsCommand = new Command(_ => _ = ConfirmAndUpdateComponentsAsync(), () => !IsBusy && HasComponentUpdates);
            RepairCommand = new Command(repair => _ = RepairAsync((Repair)repair!), () => !IsBusy);
            IgnoreGenericCommand = new Command(row => { AddIgnored(((GenericRow)row!).Key); ShowDevices(); }, () => !IsBusy);
            DeleteBackupsCommand = new Command(_ => _ = ConfirmAndDeleteBackupsAsync(), () => !IsBusy && RollbackBackupRows.Any(b => b.IsSelected));
            CleanupCommand = new Command(_ => _ = ConfirmAndCleanAsync(), () => !IsBusy && CleanupRows.Any(c => c.IsSelected));
            ToggleCleanupListCommand = new Command(_ => { _isCleanupListOpen = !_isCleanupListOpen; Raise(nameof(IsCleanupListOpen)); Raise(nameof(CleanupListText)); });
            OpenDeviceManagerCommand = new Command(_ => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "devmgmt.msc")) { UseShellExecute = true })?.Dispose());
            UpdateAppCommand = new Command(_ => _ = UpdateAppAsync(), () => CanUpdateApp);
            CheckAppCommand = new Command(_ => _ = CheckAppAsync(manual: true), () => !IsBusy);
            SkipAppCommand = new Command(_ => { AddIgnored(AppKey(_appRelease!)); ShowApp(null); }, () => !IsUpdatingApp);
            ShowDetailsCommand = new Command(row => ShowDetails(((DeviceRow)row!).Result));
            ShowProblemReportCommand = new Command(_ => Sheet = new ReportSheet(ProblemReport.Create(_results, Firmware, _settings, _messages.ToList(), _crashes)));
            CloseSheetCommand = new Command(_ => { if (Sheet is RestoreSheet { IsChecking: true }) _backup?.Cancel(); Sheet = null; });
            RunSheetCommand = new Command(_ => _ = RestoreSelectedAsync((RestoreSheet)Sheet!), () => !IsBusy && Sheet is RestoreSheet { Selected: { Count: > 0 } });
            VerifyBackupCommand = new Command(_ => _ = VerifyAsync((RestoreSheet)Sheet!), () => !IsBusy);
            SelectAllPackagesCommand = new Command(_ => ((RestoreSheet)Sheet!).ToggleAll(), () => !IsBusy);
            ShowWhatsNewCommand = new Command(_ => Sheet = new WhatsNewSheet(WhatsNew.All, updated: false));
            CopySheetCommand = new Command(_ => CopySheet());
            ClearSearchCommand = new Command(_ => SearchQuery = "");
            RestartWindowsCommand = new Command(_ => RestartWindows(), () => !IsBusy);
            OpenFolderCommand = new Command(path => OpenFolder((string)path!));
            LoadHistory();
        }

        public ObservableCollection<UpdateRow> Updates { get; } = new ObservableCollection<UpdateRow>();
        public ObservableCollection<DeviceRow> Devices { get; } = new ObservableCollection<DeviceRow>();
        public ObservableCollection<ProblemRow> Problems { get; } = new ObservableCollection<ProblemRow>();
        public ObservableCollection<CleanupRow> CleanupRows { get; } = new ObservableCollection<CleanupRow>();
        public ObservableCollection<HistoryRow> HistoryRows { get; } = new ObservableCollection<HistoryRow>();

        public SettingsViewModel Preferences { get; }

        public Command ScanCommand { get; }
        public Command CancelCommand { get; }
        public Command InstallCommand { get; }
        public Command SelectAllCommand { get; }
        public Command IgnoreCommand { get; }
        public Command ClearIgnoredCommand { get; }
        public Command RollbackCommand { get; }
        public Command RollbackNowCommand { get; }
        public Command OpenUrlCommand { get; }
        public Command DismissCommand { get; }
        public Command CloseReportCommand { get; }
        public Command BackupCommand { get; }
        public Command RestoreCommand { get; }
        public Command OpenFolderCommand { get; }
        public Command UpdateAppCommand { get; }
        public Command CheckAppCommand { get; }
        public Command SkipAppCommand { get; }
        public Command RestartWindowsCommand { get; }
        public Command ShowDetailsCommand { get; }
        public Command ShowProblemReportCommand { get; }
        public Command CloseSheetCommand { get; }
        public Command RunSheetCommand { get; }
        public Command VerifyBackupCommand { get; }
        public Command SelectAllPackagesCommand { get; }
        public Command ShowWhatsNewCommand { get; }
        public Command CopySheetCommand { get; }
        public Command ClearSearchCommand { get; }
        public Command InstallNvidiaCommand { get; }
        public Command ShowReleaseNotesCommand { get; }
        public Command IgnoreCrashesCommand { get; }
        public Command CompressBackupCommand { get; }
        public Command IgnoreNvidiaCommand { get; }
        public Command UpdateComponentsCommand { get; }
        public Command RepairCommand { get; }
        public Command IgnoreGenericCommand { get; }
        public Command ChangeAutoBackupFolderCommand { get; }
        public Command DeleteBackupsCommand { get; }
        public Command CleanupCommand { get; }
        public Command ToggleCleanupListCommand { get; }
        public Command OpenDeviceManagerCommand { get; }

        public string Status { get => _status; private set => Set(ref _status, value); }
        public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
        public double Progress { get => _progress; private set => Set(ref _progress, value); }
        public string Notice
        {
            get => _notice;
            private set
            {
                if (!Set(ref _notice, value) || value.Length == 0) return;
                _messages.Enqueue($"{DateTime.Now:HH:mm:ss} {value}"); // Sorun raporu için; diske yazılmaz.
                if (_messages.Count > 20) _messages.Dequeue();
            }
        }
        /// <summary>Açık sonuç ekranı; yoksa null.</summary>
        public ResultReport? Report
        {
            get => _report;
            private set
            {
                if (value?.RebootRequired == true)
                {
                    _settings.RebootSince = DateTime.Now.ToString("s");
                    _settings.Save();
                    Raise(nameof(IsRebootPending));
                }
                if (Set(ref _report, value)) Raise(nameof(IsOverlayOpen));
            }
        }

        /// <summary>Son kurulumlardan biri yeniden başlatma istedi ve bilgisayar o zamandan beri yeniden başlamadı.</summary>
        public bool IsRebootPending => RebootReminder.IsPending(_settings.RebootSince, DateTime.Now, TimeSpan.FromMilliseconds(GetTickCount64()));

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();
        /// <summary>Açık bilgi sayfası; yoksa null.</summary>
        public Sheet? Sheet { get => _sheet; private set { CopyDone = ""; if (Set(ref _sheet, value)) Raise(nameof(IsOverlayOpen)); } }
        public bool IsOverlayOpen => _report != null || _sheet != null;
        public string CopyDone { get => _copyDone; private set => Set(ref _copyDone, value); }

        public FirmwareInfo Firmware { get; } = FirmwareInfo.Read();
        public string FirmwareText => $"BIOS {Firmware.Version}" + (Firmware.Date == null ? "" : $"  ·  {Firmware.Date:d MMMM yyyy}");
        public bool HasFirmware => Firmware.Version.Length > 0 && !IsSearching;

        /// <summary>Arama yapılırken Windows'la gelen sürücüler de listelenir.</summary>
        public string SearchQuery
        {
            get => _query;
            set { if (Set(ref _query, value)) { Raise(nameof(IsSearching)); Raise(nameof(ShowGenerics)); Raise(nameof(HasFirmware)); ShowDevices(); } }
        }
        public bool IsSearching => _query.Trim().Length > 0;
        public bool HasNoMatches => IsSearching && Devices.Count == 0;
        public bool IsScanning { get => _isScanning; private set { if (Set(ref _isScanning, value)) BusyChanged(); } }
        public bool IsInstalling { get => _isInstalling; private set { if (Set(ref _isInstalling, value)) BusyChanged(); } }
        public bool IsBackingUp { get => _isBackingUp; private set { if (Set(ref _isBackingUp, value)) BusyChanged(); } }
        /// <summary>Uygulamanın yeni sürümü iniyor; bitince uygulama yeniden açılacağı için yeni bir iş başlatılmaz.</summary>
        public bool IsUpdatingApp { get => _isUpdatingApp; private set { if (Set(ref _isUpdatingApp, value)) { BusyChanged(); Raise(nameof(AppUpdateText)); } } }
        public bool IsBusy => IsScanning || IsInstalling || IsBackingUp || IsUpdatingApp;
        /// <summary>Üstteki ilerleme çubuğu; uygulama güncellemesi kendi kutusunda gösterilir.</summary>
        public bool ShowProgress => IsScanning || IsInstalling || IsBackingUp;
        /// <summary>Yarıda kesilmesi zararlı olabilecek işler sürerken uygulama yeniden açılmaz.</summary>
        public bool CanUpdateApp => !IsInstalling && !IsBackingUp && !IsUpdatingApp;
        public double AppProgress { get => _appProgress; private set { if (Set(ref _appProgress, value)) Raise(nameof(AppUpdateText)); } }
        public bool CanCancel => IsScanning || IsBackingUp || CanCancelInstall;
        /// <summary>Kurulumun yalnızca indirme aşaması iptal edilebilir.</summary>
        private bool CanCancelInstall { get => _canCancelInstall; set { if (Set(ref _canCancelInstall, value)) BusyChanged(); } }
        public bool IsCheckingWindowsUpdate { get => _isCheckingWindowsUpdate; private set { if (Set(ref _isCheckingWindowsUpdate, value)) Raise(nameof(BackgroundText)); } }

        /// <summary>NVIDIA'nın sitesindeki yeni sürüm; yoksa null.</summary>
        public NvidiaRow? Nvidia { get => _nvidia; private set { if (Set(ref _nvidia, value)) UpdatesChanged(); } }
        public string CleanupSummary { get => _cleanupSummary; private set => Set(ref _cleanupSummary, value); }
        public bool HasCleanup => CleanupRows.Count > 0;
        public bool IsCleanupListOpen => _isCleanupListOpen;
        public string CleanupListText => _isCleanupListOpen ? L.T("Listeyi gizle") : L.T("Listeyi göster");
        public bool ShowProblems => Problems.Count > 0 && !IsSearching;
        public string DevicesTab => Problems.Count > 0 ? L.F($"Tüm aygıtlar ({Problems.Count} sorun)") : L.T("Tüm aygıtlar");

        /// <summary>Yedeğe girecek paketlerin sayısı ve boyutu.</summary>
        public string BackupSummary { get => _backupSummary; private set => Set(ref _backupSummary, value); }
        public string LastBackupFolder => _settings.LastBackupFolder;
        public bool HasLastBackup => _settings.LastBackupFolder.Length > 0 && Directory.Exists(_settings.LastBackupFolder);

        public string UpdatesTab => Updates.Count + (Nvidia == null ? 0 : 1) is > 0 and var count ? L.F($"Güncellemeler ({count})") : L.T("Güncellemeler");
        public bool HasUpdates => Updates.Count > 0;
        public bool HasHistory => HistoryRows.Count > 0;
        /// <summary>Son bakıştan beri başka programların değiştirdiği sürücüler sekmede sayıyla belli olur.</summary>
        public string HistoryTab => _newChanges > 0 ? L.F($"Geçmiş ({_newChanges} yeni)") : L.T("Geçmiş");
        public bool HasScanned => _hasScanned;
        public bool HasAppUpdate => _appRelease != null;
        private static readonly bool ManagedByWinget = AppUpdater.IsManagedByWinget(System.Reflection.Assembly.GetExecutingAssembly().Location);
        public bool CanInstallApp => _appRelease?.Url.Length > 0 && !ManagedByWinget;
        public string AppUpdateText => _appRelease == null ? "" : IsUpdatingApp ? L.F($"Screwdriver {_appRelease.Version} indiriliyor… %{AppProgress:0}") : L.F($"Screwdriver {_appRelease.Version} yayımlandı.") + (ManagedByWinget ? " winget upgrade Screwdriver" : "");
        public string AppPage => _appRelease?.Page ?? AppUpdater.Repository;
        public string AppCheckText { get => _appCheckText; private set => Set(ref _appCheckText, value); }
        public bool HasIgnored => _settings.IgnoredUpdateIds.Count > 0;
        public string IgnoredText => L.F($"Yoksayılanları geri getir ({_settings.IgnoredUpdateIds.Count})");
        public string SelectAllText => Updates.Any(u => !u.IsSelected && !u.IsFinished) ? L.T("Tümünü seç") : L.T("Seçimi kaldır");
        public string EmptyTitle => IsScanning ? L.T("Aygıtlar denetleniyor…")
            : !_hasScanned ? L.T("Taramaya hazır")
            : _results.Any(r => r.Status == DeviceStatus.Failed) ? L.T("Bazı aygıtlar denetlenemedi")
            : HasHiddenUpdates || HasPinnedUpdates ? L.T("Gösterilecek güncelleme yok")
            : _hasInstalled ? L.T("Kurulacak güncelleme kalmadı") : Nvidia != null ? L.T("Başka yeni sürücü yok") : L.T("Yeni sürücü bulunmadı");
        public string EmptyText => IsScanning ? L.T("Sonuçlar tarama bitince burada görünecek.")
            : !_hasScanned ? L.T("Takılı aygıtları Microsoft Update Catalog ile karşılaştırmak için Tara'ya basın.")
            : _results.Any(r => r.Status == DeviceStatus.Failed) ? L.T("İnternet bağlantınızı kontrol edip yeniden tarayın. Ayrıntılar Tüm aygıtlar sekmesinde.")
            : Pending > 0 ? L.T("Şimdilik yeni sürücü yok. Kalan aygıtlar arka planda denetleniyor; bulunan olursa burada görünür.")
            : HasPinnedUpdates ? L.T("Bulunan güncellemeler sabitlediğiniz aygıtlar için. Sabitlemeyi Tüm aygıtlar sekmesinde aygıta tıklayıp kaldırabilirsiniz.")
            : HasHiddenUpdates ? L.T("Bulunan paketleri yoksaymıştınız. Aşağıdan geri getirebilirsiniz.")
            : _hasInstalled ? L.T("Kurduğunuz sürücüleri Geçmiş sekmesinde görebilirsiniz.")
            : L.T("Denetlenen aygıtlar için katalogda daha yeni ve uyumlu bir paket yok.");
        private bool HasPinnedUpdates => _results.Any(r => r.Status == DeviceStatus.UpdateAvailable && UpdateFilter.IsPinned(r.Device, _settings.PinnedDevices));
        private bool HasHiddenUpdates => _results.Any(r => r.Status == DeviceStatus.UpdateAvailable && r.Update != null && _settings.IgnoredUpdateIds.Contains(r.Update.Details.UpdateId));
        public string SelectionText
        {
            get
            {
                var selected = Updates.Where(u => u.IsSelected).ToList();
                if (selected.Count == 0) return L.T("Kurmak istediklerinizi seçin");
                var size = UpdateRow.SizeText(selected.Sum(u => u.Update.SizeBytes));
                return L.F($"{selected.Count} sürücü seçildi") + (size.Length > 0 ? " · " + size : "");
            }
        }

        public async Task ScanAsync()
        {
            if (IsBusy) return;
            _scan?.Cancel(); // Önceki taramadan kalan Windows Update denetimi varsa sonucu yok sayılır.
            var scan = _scan = new CancellationTokenSource();
            Notice = "";
            _hasInstalled = false;
            Updates.Clear();
            UpdatesChanged();
            IsScanning = true;
            Progress = 0;
            ProgressText = L.T("Aygıtlar okunuyor…");

            using var service = new ScanService();
            try
            {
                var progress = new Progress<(int Done, int Total, string Name)>(p =>
                {
                    if (!IsScanning || scan != _scan) return;
                    Progress = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
                    ProgressText = L.F($"{p.Done} / {p.Total} aygıt denetlendi");
                });
                _results = await service.ScanAsync(progress, scan.Token);
                _hasScanned = true;
                ShowResults();
                await TrackChangesAsync();
                LoadHistory();
                WarnAboutHistory();
                _ = CheckNvidiaAsync();
                _ = LoadComponentsAsync();
                _ = FindRepairsAsync();
                _ = LoadCrashesAsync();
            }
            catch (OperationCanceledException) { Status = L.T("Tarama iptal edildi"); return; }
            catch (Exception ex) { Status = L.T("Tarama tamamlanamadı"); Notice = ex.Message; return; }
            finally { IsScanning = false; ProgressText = ""; UpdatesChanged(); }

            await Task.WhenAll(CheckWindowsUpdateAsync(service, scan), CompleteScanAsync(service, scan));
        }

        /// <summary>Kalan aramalar arka planda sürer; bulunanlar listeye eklenir, kullanıcının seçimine ve kurulumuna dokunulmaz.</summary>
        private async Task CompleteScanAsync(ScanService service, CancellationTokenSource scan)
        {
            var results = _results;
            try
            {
                await Task.Run(() => service.CompleteAsync(results, () => Application.Current?.Dispatcher.InvokeAsync(() => { if (scan == _scan) MergeResults(); }), scan.Token));
            }
            catch (OperationCanceledException) { }
        }

        private IEnumerable<IGrouping<string, DeviceResult>> VisibleUpdates => UpdateFilter.Visible(_results, _settings.IgnoredUpdateIds, _settings.PinnedDevices);

        private void MergeResults()
        {
            // Kurulum sürerken satırlar yerinden oynatılmaz; bitince eklenir.
            if (IsInstalling) { _mergeAfterInstall = true; return; }
            _mergeAfterInstall = false;
            var groups = VisibleUpdates.ToDictionary(g => g.Key, g => g.ToList());
            foreach (var row in Updates.Where(u => u.State.Length == 0 && !groups.ContainsKey(u.Update.Details.UpdateId)).ToList()) Updates.Remove(row);
            foreach (var group in groups.Where(g => Updates.All(u => u.Update.Details.UpdateId != g.Key))) AddUpdate(group.Value, isSelected: false);
            ShowDevices();
            ShowStatus();
            UpdatesChanged();
        }

        private void AddUpdate(IReadOnlyList<DeviceResult> group, bool isSelected)
        {
            var row = new UpdateRow(group);
            row.IsSelected = row.IsOffered || isSelected;
            row.PropertyChanged += OnRowChanged;
            Updates.Add(row);
        }

        private void ShowStatus()
        {
            var listed = _results.Where(r => r.Status != DeviceStatus.NotChecked).ToList();
            var failed = listed.Count(r => r.Status == DeviceStatus.Failed);
            Status = L.F($"{listed.Count - Pending} aygıt denetlendi") + (failed > 0 ? L.F($", {failed} tanesine ulaşılamadı") : "") + $" · {DateTime.Now:HH:mm}";
            Raise(nameof(BackgroundText));
        }

        private int Pending => _results.Count(r => r.Status == DeviceStatus.Pending);

        /// <summary>Başlığın yanında, kullanıcıyı durdurmadan süren iş.</summary>
        public string BackgroundText => IsScanning ? "" : Pending > 0 ? L.F($"  ·  {Pending} aygıt daha arka planda denetleniyor…")
            : IsCheckingWindowsUpdate ? L.T("  ·  Windows Update de soruluyor, liste güncellenebilir…") : "";

        private async Task CheckWindowsUpdateAsync(ScanService service, CancellationTokenSource scan)
        {
            IsCheckingWindowsUpdate = true;
            var results = _results;
            try
            {
                await service.ApplyWindowsUpdateAsync(results, scan.Token);
                // Kurulum başladıysa satırlar yerinden oynatılmaz.
                if (scan == _scan && !IsInstalling && results.Any(r => r.Update?.OfferedByWindowsUpdate == true)) ShowResults();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (scan == _scan) Notice = L.T("Windows Update denetlenemedi; liste yalnızca katalog sonuçlarını gösteriyor. ") + ex.Message; }
            finally { if (scan == _scan) IsCheckingWindowsUpdate = false; }
        }

        private void ShowResults()
        {
            var selected = new HashSet<string>(Updates.Where(u => u.IsSelected).Select(u => u.Update.Details.UpdateId));
            Updates.Clear();
            foreach (var group in VisibleUpdates
                .OrderByDescending(g => g.First().Update!.OfferedByWindowsUpdate).ThenBy(g => g.First().Device.Name))
                AddUpdate(group.ToList(), selected.Contains(group.Key));

            ShowDevices();
            ShowStatus();
            UpdatesChanged();
        }

        private void ShowDevices()
        {
            Problems.Clear();
            foreach (var r in _results.Where(r => ProblemRow.Applies(r.Device)).OrderBy(r => r.Device.Name)) Problems.Add(new ProblemRow(r, _repairs.TryGetValue(r.Device.InstanceId, out var repair) ? repair : null));
            Generics.Clear();
            foreach (var d in _results.Select(r => r.Device).Where(d => RepairFinder.IsGeneric(d) && _repairs.ContainsKey(d.InstanceId) && !_settings.IgnoredUpdateIds.Contains(GenericRow.KeyOf(d))))
                Generics.Add(new GenericRow(d, _repairs[d.InstanceId]));
            Raise(nameof(ShowGenerics));
            Raise(nameof(ShowProblems));
            Raise(nameof(DevicesTab));

            Devices.Clear();
            foreach (var r in _results.Where(r => IsSearching ? DeviceRow.Matches(r, _query) : r.Status != DeviceStatus.NotChecked)
                .OrderBy(r => r.Status switch { DeviceStatus.UpdateAvailable => 0, DeviceStatus.Failed => 1, DeviceStatus.NotChecked => 3, _ => 2 }).ThenBy(r => r.Device.Name))
                Devices.Add(new DeviceRow(r, UpdateFilter.IsPinned(r.Device, _settings.PinnedDevices)));
            Raise(nameof(HasNoMatches));
        }

        public ObservableCollection<ComponentRow> Components { get; } = new ObservableCollection<ComponentRow>();
        private int ComponentUpdates => Components.Count(c => c.CanUpdate);
        public bool HasComponents => Components.Count > 0;
        public bool HasComponentUpdates => ComponentUpdates > 0;
        public string ComponentsTab => HasComponentUpdates ? L.F($"Bileşenler ({ComponentUpdates})") : L.T("Bileşenler");
        public string UpdateComponentsText => L.F($"{ComponentUpdates} bileşeni güncelle");

        /// <summary>Kurulu sürümler hemen gösterilir, son sürümler gelince satırlar tamamlanır.</summary>
        private async Task LoadComponentsAsync()
        {
            var results = _results;
            var isChecked = _settings.CheckComponents;
            var installed = await Task.Run(ComponentSource.Detect);
            ComponentVersions? latest = null;
            try { if (isChecked) latest = await Task.Run(() => ComponentSource.GetLatestAsync(CancellationToken.None)); }
            catch (Exception) { /* Satırlarda "Denetlenemedi" yazar; sürücü taramasını etkilemez. */ }
            ComponentRules.Apply(installed, latest, DateTime.Today);
            if (results == _results) ShowComponents(installed, isChecked);
        }

        private void ShowComponents(IReadOnlyList<InstalledComponent> installed, bool isChecked)
        {
            Components.Clear();
            // Önce yapılacak bir şey olanlar, en sonda desteği bitenler.
            foreach (var c in installed.OrderBy(c => c.State switch { ComponentState.UpdateAvailable => 0, ComponentState.Unsupported => 2, _ => 1 })) Components.Add(new ComponentRow(c, isChecked));
            foreach (var name in new[] { nameof(HasComponents), nameof(HasComponentUpdates), nameof(ComponentsTab), nameof(UpdateComponentsText) }) Raise(name);
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private async Task ConfirmAndUpdateComponentsAsync()
        {
            var rows = Components.Where(c => c.CanUpdate).ToList();
            var list = string.Join("\n", rows.Select(r => $"• {r.Name}   {r.Component.Version}  →  {r.Component.Latest}"));
            var answer = MessageBox.Show(Application.Current.MainWindow,
                L.F($"Şu bileşenler Microsoft'tan indirilip güncellenecek:\n\n{list}\n\nÖnce açık oyunları ve programları kapatmanız iyi olur. Eski sürüme uygulamadan geri dönülemez. Kurarak Microsoft'un lisans koşullarını kabul etmiş olursunuz.\n\nDevam edilsin mi?"),
                L.T("Bileşenleri güncelle"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes)
                await UpdateComponentsAsync(rows, onMessage => ElevatedWorker.UpdateComponentsAsync(rows.Select(r => r.Component.Id), _settings.CreateRestorePoint, onMessage));
        }

        private async Task UpdateComponentsAsync(IReadOnlyList<ComponentRow> rows, Func<Action<WorkerMessage>, Task<bool>> worker)
        {
            var results = new Dictionary<string, WorkerMessage>();
            var (accepted, notes) = await RunWorkerAsync(worker, m => { if (m.Kind == "result" && m.UpdateId.Length > 0) results[m.UpdateId] = m; });
            if (!accepted) return;
            var items = rows.Select(r => !results.TryGetValue(r.Component.Id, out var m) ? new ResultItem(r.Name, L.T("İşlem tamamlanmadan durdu."), ResultKind.Failed) : m.Outcome switch
            {
                "installed" => new ResultItem(r.Name, $"{r.Component.Version}  →  {m.Version}", m.RebootRequired ? ResultKind.PendingReboot : ResultKind.Installed),
                "unchanged" => new ResultItem(r.Name, m.Text, ResultKind.Unchanged),
                _ => new ResultItem(r.Name, m.Text, ResultKind.Failed),
            }).ToList();
            Report = ResultReport.ForComponents(items, notes, results.Values.Any(m => m.RebootRequired));
            Status = Report.Title;
            await LoadComponentsAsync();
        }

        private async Task CheckNvidiaAsync()
        {
            var results = _results;
            _nvidiaRelease = null;
            if (_settings.CheckNvidia && WeeklyCheck.FindNvidia(results) is { } gpu)
            {
                // Servis belgelenmemiş; ulaşılamaması hata olarak gösterilmez, Tüm aygıtlar'daki NVIDIA bağlantısı durur.
                try { _nvidiaRelease = await NvidiaSource.GetLatestAsync(gpu.Name, CancellationToken.None); }
                catch (Exception) { }
            }
            if (results == _results) ShowNvidia();
        }

        private void ShowNvidia()
        {
            var gpu = WeeklyCheck.FindNvidia(_results);
            Nvidia = gpu != null && !UpdateFilter.IsPinned(gpu, _settings.PinnedDevices) && _nvidiaRelease != null && NvidiaSource.IsNewer(_nvidiaRelease, gpu.DriverVersion)
                && !_settings.IgnoredUpdateIds.Contains(NvidiaSource.KeyOf(_nvidiaRelease.Version)) ? new NvidiaRow(gpu, _nvidiaRelease, Tools.CanExtractLzma) : null;
        }

        /// <summary>Aygıtların şu anki sürücülerini okur; ağ kullanmaz.</summary>
        private async Task RefreshDevicesAsync()
        {
            var results = _results;
            var now = (await Task.Run(DeviceScanner.GetDevices)).ToDictionary(d => d.InstanceId, StringComparer.OrdinalIgnoreCase);
            if (results != _results) return; // Bu sırada yeni tarama bitti.
            foreach (var r in results)
                if (now.TryGetValue(r.Device.InstanceId, out var device)) r.Refresh(device, ScanService.Architecture);
            ShowDevices();
            await TrackChangesAsync();
            LoadHistory();
            UpdatesChanged();
            ShowNvidia();
            if (_mergeAfterInstall) MergeResults();
            _ = FindRepairsAsync();
            await LoadBackupSummaryAsync(); // Depodaki paketler de değişti.
        }

        private Task InstallAsync()
        {
            var rows = Updates.Where(u => u.IsSelected).ToList();
            var ids = rows.Select(r => r.Update.Details.UpdateId).ToList();
            return rows.Count == 0 ? Task.CompletedTask
                : InstallAsync(rows, onMessage => ElevatedWorker.InstallAsync(ids, _settings.CreateRestorePoint, onMessage));
        }

        private async Task InstallAsync(IReadOnlyList<UpdateRow> rows, Func<Action<WorkerMessage>, Task<bool>> worker)
        {
            var byId = rows.ToDictionary(r => r.Update.Details.UpdateId);
            var items = new Dictionary<UpdateRow, ResultItem>();
            var infs = new Dictionary<UpdateRow, string>();
            var reboot = false;
            foreach (var r in rows) { r.State = L.T("Sırada"); r.Outcome = ""; }

            var (accepted, notes) = await RunWorkerAsync(worker, m =>
            {
                reboot |= m.RebootRequired;
                if (!byId.TryGetValue(m.UpdateId, out var row)) return;
                row.State = m.Text;
                if (m.Kind != "result") return;
                row.Outcome = m.Outcome;
                row.IsFinished = m.Outcome != "failed";
                infs[row] = m.Inf;
                items[row] = m.Outcome switch
                {
                    "installed" => new ResultItem(row.Name, $"{row.OldVersion}  →  {m.Version}", ResultKind.Installed),
                    "problem" => new ResultItem(row.Name, $"{m.Text}\n{row.OldVersion}  →  {m.Version}", ResultKind.Problem),
                    "unchanged" => new ResultItem(row.Name, m.Text, m.RebootRequired ? ResultKind.PendingReboot : ResultKind.Unchanged),
                    _ => new ResultItem(row.Name, m.Text, ResultKind.Failed),
                };
            });
            if (!accepted)
            {
                foreach (var r in rows) r.State = "";
                return;
            }

            foreach (var r in rows.Where(r => !items.ContainsKey(r)))
            {
                r.State = L.T("Tamamlanmadı");
                items[r] = new ResultItem(r.Name, L.T("Kurulum tamamlanmadan durdu. Son durumu görmek için yeniden tarayın."), ResultKind.Failed);
            }
            // Yeniden başlatma sorunu kendiliğinden çözebilir; o zaman geri dönme düğmesi öne sürülmez.
            foreach (var r in rows.Where(r => !reboot && items[r].Kind == ResultKind.Problem)) items[r].Rollback = FindInHistory(infs[r]);
            var report = ResultReport.ForInstall(rows.Select(r => items[r]).ToList(), notes, reboot);
            Report = report;
            Status = report.Title;
            _hasInstalled |= report.Items.Any(i => i.Succeeded || i.Kind == ResultKind.Problem);

            // Biten satırlar listeden çıkar; başarısız olanlar ve yeniden başlatma bekleyenler kalır.
            foreach (var r in rows)
            {
                if (items[r].Kind == ResultKind.Unchanged) AddIgnored(r.Update.Details.UpdateId); // Her taramada yeniden önerilmesin.
                if (items[r].Kind == ResultKind.Unchanged || items[r].Kind == ResultKind.Installed || items[r].Kind == ResultKind.Problem) Updates.Remove(r);
            }
            UpdatesChanged();
            await RefreshDevicesAsync();
        }

        private void Cancel()
        {
            if (IsInstalling)
            {
                CanCancelInstall = false; // Karşı taraf durana kadar ikinci kez basılmasın.
                ProgressText = L.T("İptal ediliyor…");
                _download?.Cancel();
            }
            else (IsBackingUp ? _backup : _scan)?.Cancel();
        }

        private async Task ConfirmAndInstallNvidiaAsync(NvidiaRow row)
        {
            var answer = MessageBox.Show(Application.Current.MainWindow,
                L.F($"{row.Name}\n\nNVIDIA {row.Version} indirilip kurulacak ({row.Size}). İndirme bitene kadar iptal edebilirsiniz.\n\n• Kurulurken ekran birkaç kez kararabilir; oyunları ve videoları kapatın.\n• Önceki sürücü yedeklenir, Geçmiş sekmesinden geri dönebilirsiniz.\n• Windows diskinde 10 GB boş yer gerekir. Yeni sürücü ve öncekinin yedeği bunun yaklaşık 6 GB'ını kullanmaya devam eder.\n• Kurarak NVIDIA'nın sürücü lisansını kabul etmiş olursunuz.\n\nDevam edilsin mi?"),
                L.T("NVIDIA sürücüsünü kur"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            using var download = _download = new CancellationTokenSource();
            try { await InstallNvidiaAsync(row, onMessage => ElevatedWorker.InstallNvidiaAsync(row.Version, _settings.CreateRestorePoint, download.Token, onMessage)); }
            finally { _download = null; }
        }

        private async Task InstallNvidiaAsync(NvidiaRow row, Func<Action<WorkerMessage>, Task<bool>> worker)
        {
            WorkerMessage? result = null;
            var (accepted, notes) = await RunWorkerAsync(worker, m => { if (m.Kind == "result") result = m; });
            if (!accepted) return;
            if (result?.Outcome == "cancelled")
            {
                Notice = L.T("İndirme iptal edildi; hiçbir değişiklik yapılmadı.");
                return;
            }

            var change = $"{row.OldText}  →  {NvidiaSource.DriverNumber(Versions.Parse(result?.Version)) ?? row.Version}";
            var item = result?.Outcome switch
            {
                "installed" => new ResultItem(row.Name, change, ResultKind.Installed),
                "problem" => new ResultItem(row.Name, $"{result.Text}\n{change}", ResultKind.Problem),
                "unchanged" => new ResultItem(row.Name, result.Text, result.RebootRequired ? ResultKind.PendingReboot : ResultKind.Unchanged),
                "failed" => new ResultItem(row.Name, result.Text, ResultKind.Failed),
                _ => new ResultItem(row.Name, L.T("Kurulum tamamlanmadan durdu. Son durumu görmek için yeniden tarayın."), ResultKind.Failed),
            };
            var reboot = result?.RebootRequired == true;
            if (!reboot && item.Kind == ResultKind.Problem) item.Rollback = FindInHistory(result!.Inf);
            if (item.Kind == ResultKind.Unchanged) AddIgnored(row.Key); // Her taramada yeniden önerilmesin.
            Report = ResultReport.ForInstall(new[] { item }, notes, reboot);
            Status = Report.Title;
            _hasInstalled |= item.Succeeded || item.Kind == ResultKind.Problem;
            await RefreshDevicesAsync();
        }

        private async Task RollbackAsync(HistoryRow row)
        {
            var e = row.Entry;
            var answer = MessageBox.Show(Application.Current.MainWindow,
                L.F($"{e.DeviceName}\n\n{e.NewVersion} sürümü kaldırılacak ve Windows önceki sürücüye dönecek. Devam edilsin mi?"),
                L.T("Önceki sürücüye dön"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) await RollbackAsync(row, Array.Empty<string>());
        }

        /// <summary>Sonuç ekranındaki düğme; ne yapacağı orada yazdığı için ayrıca onay sorulmaz.</summary>
        private async Task RollbackNowAsync(HistoryRow row)
        {
            var others = Report?.Items.Where(i => i.Rollback != null && i.Rollback != row).Select(i => i.Name).ToList() ?? new List<string>();
            Report = null;
            await RollbackAsync(row, others.Select(name => L.F($"{name} da sorun bildiriyordu. Onu Geçmiş sekmesinden geri alabilirsiniz.")).ToList());
        }

        private Task RollbackAsync(HistoryRow row, IReadOnlyList<string> reminders) =>
            RollbackAsync(row, reminders, onMessage => ElevatedWorker.RollbackAsync(row.Entry.NewInf, onMessage));

        private async Task RollbackAsync(HistoryRow row, IReadOnlyList<string> reminders, Func<Action<WorkerMessage>, Task<bool>> worker)
        {
            var e = row.Entry;
            var reboot = false;
            WorkerMessage? result = null;
            var (accepted, notes) = await RunWorkerAsync(worker, m =>
            {
                if (m.Kind != "result") return;
                reboot |= m.RebootRequired;
                result = m;
            });
            if (!accepted) return;

            var succeeded = result != null && result.Outcome != "failed";
            var change = $"{e.NewVersion}  →  {(result?.Version is { Length: > 0 } now ? now : e.OldVersion.Length > 0 ? e.OldVersion : L.T("Sürücü yok"))}";
            var item = !succeeded ? new ResultItem(e.DeviceName, string.Join("\n", notes), ResultKind.Failed)
                : result!.Outcome == "problem" ? new ResultItem(e.DeviceName, $"{result.Text}\n{change}", ResultKind.Problem)
                : new ResultItem(e.DeviceName, change, ResultKind.RolledBack);
            var report = ResultReport.ForRollback(item, (succeeded ? notes : Array.Empty<string>()).Concat(reminders).ToList(), reboot);
            Report = report;
            Status = report.Title;
            if (succeeded && e.UpdateId.Length > 0) AddIgnored(e.UpdateId);
            await RefreshDevicesAsync();
        }

        public async Task LoadBackupSummaryAsync()
        {
            try
            {
                var store = await Task.Run(() => BackupService.GetStoreAsync(CancellationToken.None));
                _store = store;
                var packages = DriverPackage.ForBackup(store);
                BackupSummary = L.F($"{packages.Count} sürücü paketi · yaklaşık {UpdateRow.SizeText(packages.Sum(p => p.SizeBytes))}");
                ShowCleanup(store);
                await LoadRollbackBackupsAsync();
                await CheckLastBackupAsync();
            }
            catch (Exception ex) { BackupSummary = CleanupSummary = ex.Message; }
        }

        public ObservableCollection<RollbackBackupRow> RollbackBackupRows { get; } = new ObservableCollection<RollbackBackupRow>();
        public bool HasRollbackBackups => RollbackBackupRows.Count > 0;
        public string RollbackBackupsText => HasRollbackBackups
            ? L.F($"{RollbackBackupRows.Count} yedek · {UpdateRow.SizeText(RollbackBackupRows.Sum(b => b.Backup.SizeBytes))}") : L.T("Şu an saklanan yedek yok.");

        private async Task LoadRollbackBackupsAsync()
        {
            var backups = await Task.Run(() => RollbackBackups.List());
            RollbackBackupRows.Clear();
            foreach (var b in backups)
            {
                var row = new RollbackBackupRow(b);
                row.PropertyChanged += (_, _) => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
                RollbackBackupRows.Add(row);
            }
            Raise(nameof(HasRollbackBackups));
            Raise(nameof(RollbackBackupsText));
        }

        private async Task ConfirmAndDeleteBackupsAsync()
        {
            var rows = RollbackBackupRows.Where(b => b.IsSelected).ToList();
            var answer = MessageBox.Show(Application.Current.MainWindow,
                L.F($"{rows.Count} geri dönüş yedeği kalıcı olarak silinecek ({UpdateRow.SizeText(rows.Sum(b => b.Backup.SizeBytes))}). Şu an kullandığınız sürücülere dokunulmaz.\n\nBundan sonra Geçmiş sekmesinden bu sürümlere ancak Windows eski sürücüyü hâlâ saklıyorsa dönebilirsiniz.\n\nDevam edilsin mi?"),
                L.T("Geri dönüş yedeklerini sil"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) await DeleteBackupsAsync(rows, onMessage => ElevatedWorker.DeleteBackupsAsync(rows.Select(b => b.Backup.Name), onMessage));
        }

        private async Task DeleteBackupsAsync(IReadOnlyList<RollbackBackupRow> rows, Func<Action<WorkerMessage>, Task<bool>> worker)
        {
            var results = new Dictionary<string, WorkerMessage>(StringComparer.OrdinalIgnoreCase);
            var (accepted, notes) = await RunWorkerAsync(worker, m => { if (m.Kind == "result" && m.UpdateId.Length > 0) results[m.UpdateId] = m; });
            if (!accepted) return;
            bool Removed(RollbackBackupRow r) => results.TryGetValue(r.Backup.Name, out var m) && m.Outcome == "removed";
            var items = rows.Select(r => Removed(r) ? new ResultItem(r.Name, r.Detail, ResultKind.Removed)
                : new ResultItem(r.Name, results.TryGetValue(r.Backup.Name, out var m) ? m.Text : L.T("İşlem tamamlanmadan durdu."), ResultKind.Failed)).ToList();
            Report = ResultReport.ForDeletedBackups(items, UpdateRow.SizeText(rows.Where(Removed).Sum(r => r.Backup.SizeBytes)), notes);
            Status = Report.Title;
            await LoadBackupSummaryAsync(); // Yedeği silinen kaydın eski sürücüsü artık temizlikte önerilmez.
        }

        private IReadOnlyDictionary<string, Repair> _repairs = new Dictionary<string, Repair>();

        public ObservableCollection<GenericRow> Generics { get; } = new ObservableCollection<GenericRow>();
        public bool ShowGenerics => Generics.Count > 0 && !IsSearching;

        /// <summary>Üreticisinin sürücüsünü kaybetmiş aygıtların sürücüsünü yedeklerde arar.</summary>
        private async Task FindRepairsAsync()
        {
            var results = _results;
            var devices = results.Select(r => r.Device).ToList();
            var known = new[] { _settings.LastBackupFolder, AutoBackupLog.Load()?.Folder ?? "" }.Where(f => f.Length > 0 && !IsNetworkPath(f)).ToList();
            IReadOnlyDictionary<string, Repair> found = new Dictionary<string, Repair>();
            try
            {
                found = await Task.Run(async () =>
                {
                    var backups = RepairFinder.Backups(known);
                    if (backups.Count == 0) return found;
                    var installed = (await BackupService.GetStoreAsync(CancellationToken.None)).Select(p => p.OriginalName).ToList();
                    return RepairFinder.Find(backups, devices, installed);
                });
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException) { /* Yalnızca öneri; taramayı etkilemez. */ }
            if (results != _results || (found.Count == 0 && _repairs.Count == 0)) return;
            _repairs = found;
            ShowDevices();
        }

        private Task RepairAsync(Repair repair) => RestoreAsync(onMessage =>
            ElevatedWorker.RestoreAsync(repair.Folder, new[] { repair.Index }, _settings.CreateRestorePoint, onMessage));

        private void ShowCleanup(IReadOnlyList<DriverPackage> store)
        {
            CleanupRows.Clear();
            foreach (var (old, newer) in DriverPackage.Superseded(store, History.NeededInfs(History.Load())))
            {
                var row = new CleanupRow(old, newer);
                row.PropertyChanged += (_, _) => CleanupChanged();
                CleanupRows.Add(row);
            }
            CleanupChanged();
        }

        private void CleanupChanged()
        {
            var selected = CleanupRows.Where(c => c.IsSelected).ToList();
            CleanupSummary = CleanupRows.Count == 0 ? L.T("Silinecek eski sürücü yok.")
                : selected.Count == 0 ? L.F($"{CleanupRows.Count} eski paket var, hiçbiri seçili değil")
                : L.F($"{selected.Count} eski paket · yaklaşık {UpdateRow.SizeText(selected.Sum(c => c.Package.SizeBytes))}");
            Raise(nameof(HasCleanup));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private async Task ConfirmAndCleanAsync()
        {
            var rows = CleanupRows.Where(c => c.IsSelected).ToList();
            var answer = MessageBox.Show(Application.Current.MainWindow,
                L.F($"{rows.Count} eski sürücü paketi kalıcı olarak silinecek. Kullanılan sürücülere dokunulmaz, ama silinen sürümlere Aygıt Yöneticisi'nden geri dönülemez.\n\nDevam edilsin mi?"),
                L.T("Eski sürücüleri temizle"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) await CleanAsync(rows, onMessage => ElevatedWorker.CleanAsync(rows.Select(c => c.Package.InfName), onMessage));
        }

        private async Task CleanAsync(IReadOnlyList<CleanupRow> rows, Func<Action<WorkerMessage>, Task<bool>> worker)
        {
            var byInf = rows.ToDictionary(c => c.Package.InfName, StringComparer.OrdinalIgnoreCase);
            var items = new List<ResultItem>();
            long freed = 0;
            var (accepted, notes) = await RunWorkerAsync(worker, m =>
            {
                if (m.Kind != "result" || !byInf.TryGetValue(m.UpdateId, out var row)) return;
                var removed = m.Outcome == "removed";
                if (removed) freed += row.Package.SizeBytes;
                items.Add(new ResultItem(row.Name, removed ? row.Detail : m.Text, removed ? ResultKind.Removed : ResultKind.Failed));
                byInf.Remove(m.UpdateId);
            });
            if (!accepted) return;
            items.AddRange(byInf.Values.Select(c => new ResultItem(c.Name, L.T("İşlem tamamlanmadan durdu."), ResultKind.Failed)));
            var report = ResultReport.ForCleanup(items, UpdateRow.SizeText(freed), notes);
            Report = report;
            Status = report.Title;
            await LoadBackupSummaryAsync();
        }

        private Task PickAndBackupAsync()
        {
            var parent = FolderPicker.Show(Application.Current.MainWindow, L.T("Yedeğin konacağı klasörü seçin"), FolderPicker.StartFolder(_settings.LastBackupFolder));
            return parent == null ? Task.CompletedTask : BackupAsync(parent);
        }

        private async Task BackupAsync(string parent)
        {
            Notice = "";
            Progress = 0;
            ProgressText = L.T("Sürücüler listeleniyor…");
            IsBackingUp = true;
            using var cancel = _backup = new CancellationTokenSource();
            try
            {
                var progress = new Progress<(double Percent, string Text)>(p =>
                {
                    if (IsBackingUp) { Progress = p.Percent; ProgressText = p.Text; }
                });
                var result = await Task.Run(() => BackupService.CreateAsync(parent, progress, cancel.Token));
                _settings.LastBackupFolder = result.Folder;
                _settings.Save();
                Raise(nameof(LastBackupFolder));
                Raise(nameof(HasLastBackup));
                CanCompressBackup = false;

                var items = result.Failures.Select(f => new ResultItem(BackupService.DisplayName(f.Package), f.Error, ResultKind.Failed))
                    .Concat(result.Manifest.Packages.Select(p => new ResultItem(p.Name, $"{DeviceClasses.Label(p.DeviceClass)} · {p.Provider} · {p.Version}", ResultKind.BackedUp)));
                var notes = new List<string>();
                if (Tools.IsOnWindowsDrive(result.Folder)) notes.Add(L.T("Bu yedek Windows'un kurulu olduğu diskte. Format atacaksanız önce USB belleğe ya da başka bir diske kopyalayın."));
                notes.Add(L.T("Format sonrasında yedek klasöründeki Screwdriver.exe dosyasını açıp Yedek ve temizlik sekmesinden geri yükleyebilirsiniz; internet gerekmez."));
                var report = ResultReport.ForBackup(items.ToList(), result.Folder, UpdateRow.SizeText(result.Manifest.SizeBytes) + (result.DiskBytes > 0 && result.DiskBytes < result.Manifest.SizeBytes * 9 / 10 ? L.F($" (diskte {UpdateRow.SizeText(result.DiskBytes)})") : ""), notes);
                Report = report;
                Status = report.Title;
            }
            catch (OperationCanceledException) { Status = L.T("Yedekleme iptal edildi"); }
            catch (Exception ex) { Status = L.T("Yedek alınamadı"); Notice = L.T("Yedek alınamadı. ") + ex.Message; }
            finally { _backup = null; IsBackingUp = false; ProgressText = ""; }
        }

        private bool _canCompressBackup;
        /// <summary>Son yedek 1.9'dan önce alınmış ve sıkıştırılmamış.</summary>
        public bool CanCompressBackup { get => _canCompressBackup; private set => Set(ref _canCompressBackup, value); }

        private async Task CheckLastBackupAsync()
        {
            var folder = _settings.LastBackupFolder;
            CanCompressBackup = HasLastBackup && await Task.Run(() => Tools.CanCompress(folder) && BackupService.Load(folder) is { SizeBytes: > 100 << 20 } backup && Tools.DiskSize(folder) >= backup.SizeBytes * 9 / 10);
        }

        private async Task CompressLastBackupAsync()
        {
            var folder = _settings.LastBackupFolder;
            Notice = "";
            Progress = 0;
            ProgressText = L.T("Yedek sıkıştırılıyor…");
            IsBackingUp = true;
            using var cancel = _backup = new CancellationTokenSource();
            try
            {
                var before = await Task.Run(() => Tools.DiskSize(folder));
                await Task.Run(() => Tools.CompressAsync(folder, cancel.Token));
                var after = await Task.Run(() => Tools.DiskSize(folder));
                Status = L.F($"Yedek sıkıştırıldı: {UpdateRow.SizeText(before)}  →  {UpdateRow.SizeText(after)}");
            }
            catch (OperationCanceledException) { Status = L.T("Sıkıştırma iptal edildi; yedek kullanılabilir durumda."); }
            finally { _backup = null; IsBackingUp = false; ProgressText = ""; }
            await CheckLastBackupAsync();
        }

        private async Task PickAndRestoreAsync()
        {
            var owner = Application.Current.MainWindow;
            var folder = FolderPicker.Show(owner, L.T("Yedek klasörünü seçin (DriverBackup_…)"), FolderPicker.StartFolder(_settings.LastBackupFolder));
            if (folder == null) return;
            Notice = "";
            var manifest = BackupService.Load(folder);
            if (manifest == null)
            {
                Notice = L.T("Seçilen klasörde tamamlanmış bir yedek yok. Adı \"DriverBackup\" ile başlayan klasörün kendisini seçin.");
                return;
            }
            if (IsNetworkPath(folder))
            {
                Notice = L.T("Yönetici olarak çalışan kurulum ağ sürücülerini göremez. Yedeği önce bu bilgisayara ya da USB belleğe kopyalayın.");
                return;
            }

            if (_store.Count == 0) await LoadBackupSummaryAsync(); // Yedektekiler kurulu olanlarla karşılaştırılacak.
            Sheet = new RestoreSheet(folder, manifest, _store, BackupService.Board);
        }

        private async Task VerifyAsync(RestoreSheet sheet)
        {
            sheet.Progress = 0;
            sheet.ProgressText = L.T("Denetleniyor…");
            sheet.IsChecking = true;
            IsBackingUp = true;
            using var cancel = _backup = new CancellationTokenSource();
            try
            {
                var progress = new Progress<(double Percent, string Text)>(p => { sheet.Progress = p.Percent; sheet.ProgressText = p.Text; });
                sheet.Show(await Task.Run(() => BackupVerifier.Check(sheet.Folder, sheet.Manifest, progress, cancel.Token)));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { sheet.Fail(L.T("Denetlenemedi: ") + ex.Message); }
            finally { _backup = null; IsBackingUp = false; sheet.IsChecking = false; }
        }

        private async Task RestoreSelectedAsync(RestoreSheet sheet)
        {
            var selected = sheet.Selected;
            Sheet = null;
            await RestoreAsync(onMessage => ElevatedWorker.RestoreAsync(sheet.Folder, selected, _settings.CreateRestorePoint, onMessage));
        }

        private async Task RestoreAsync(Func<Action<WorkerMessage>, Task<bool>> worker)
        {
            var items = new List<(ResultItem Item, string Inf)>();
            var reboot = false;
            var completed = true;
            var (accepted, notes) = await RunWorkerAsync(async onMessage =>
            {
                try { return await worker(onMessage); }
                catch { completed = false; throw; }
            }, m =>
            {
                reboot |= m.RebootRequired;
                if (m.Kind != "result") return;
                if (m.UpdateId.Length == 0) completed = false; // İşin tümünü durduran hata; açıklaması notlarda.
                else items.Add((new ResultItem(m.Name, m.Text, m.Outcome switch { "installed" => ResultKind.Installed, "problem" => ResultKind.Problem, _ => ResultKind.Failed }), m.Inf));
            });
            if (!accepted) return;

            foreach (var (item, inf) in items.Where(i => !reboot && i.Item.Kind == ResultKind.Problem)) item.Rollback = FindInHistory(inf);
            var report = ResultReport.ForRestore(items.Select(i => i.Item).ToList(), notes, reboot, completed);
            Report = report;
            Status = report.Title;
            await RefreshDevicesAsync();
        }

        private void OpenFolder(string path)
        {
            if (Directory.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            else Notice = L.T("Klasör artık yok: ") + path;
        }

        private static bool IsNetworkPath(string path)
        {
            var root = Tools.Root(path);
            return root.Length == 0 || root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType == DriveType.Network;
        }

        /// <returns>Yönetici izni verildi mi ve kullanıcıya iletilecek notlar.</returns>
        private async Task<(bool Accepted, IReadOnlyList<string> Notes)> RunWorkerAsync(Func<Action<WorkerMessage>, Task<bool>> run, Action<WorkerMessage> onMessage)
        {
            var notes = new List<string>();
            Notice = "";
            IsInstalling = true;
            Progress = 0;
            ProgressText = L.T("Yönetici izni bekleniyor…");
            try
            {
                var accepted = await run(m =>
                {
                    if (m.Kind == "progress") { Progress = m.Percent; ProgressText = m.Text; CanCancelInstall = m.CanCancel && _download?.IsCancellationRequested == false; }
                    else if (m.Kind == "warning" || (m.Kind == "result" && m.UpdateId.Length == 0 && m.Outcome == "failed")) notes.Add(m.Text);
                    onMessage(m);
                });
                if (!accepted) Notice = L.T("Yönetici izni verilmedi; hiçbir değişiklik yapılmadı.");
                return (accepted, notes);
            }
            catch (Exception ex) { notes.Add(ex.Message); return (true, notes); }
            finally { CanCancelInstall = false; IsInstalling = false; ProgressText = ""; LoadHistory(); UpdatesChanged(); }
        }

        private void ToggleAll()
        {
            var select = Updates.Any(u => !u.IsSelected && !u.IsFinished);
            foreach (var u in Updates) u.IsSelected = select;
        }

        private void Ignore(UpdateRow row)
        {
            AddIgnored(row.Update.Details.UpdateId);
            Updates.Remove(row);
            UpdatesChanged();
        }

        private void AddIgnored(string updateId)
        {
            if (!_settings.IgnoredUpdateIds.Contains(updateId)) _settings.IgnoredUpdateIds.Add(updateId);
            _settings.Save();
            UpdatesChanged();
        }

        private void ClearIgnored()
        {
            _settings.IgnoredUpdateIds.Clear();
            _settings.Save();
            if (_hasScanned) { ShowResults(); ShowNvidia(); } else UpdatesChanged();
            if (_settings.CheckApp) _ = CheckAppAsync(manual: false);
        }

        private void LoadHistory()
        {
            HistoryRows.Clear();
            var ours = History.Load().Select(e => new HistoryRow(e, _results.Select(r => r.Device).FirstOrDefault(d => d.Name == e.DeviceName && d.InfName.Equals(e.NewInf, StringComparison.OrdinalIgnoreCase))));
            foreach (var row in ours.Concat(ChangeTracker.Load().Select(c => new HistoryRow(c))).Concat(_crashes.Select(c => new HistoryRow(c))).OrderByDescending(h => h.At)) HistoryRows.Add(row);
            Raise(nameof(HasHistory));
            ShowCrashWarning();
        }

        private IReadOnlyList<Crash> _crashes = Array.Empty<Crash>();
        private DateTime _crashLogStart = DateTime.MaxValue;
        private CrashWarning? _crashWarning;
        /// <summary>Çökmeler son sürücü değişikliğinden sonra arttıysa; yoksa null.</summary>
        public CrashWarning? CrashWarning { get => _crashWarning; private set => Set(ref _crashWarning, value); }

        private async Task LoadCrashesAsync()
        {
            (_crashes, _crashLogStart) = await Task.Run(CrashLog.Read);
            LoadHistory();
            if (CrashWarning == null || _settings.CrashNoticed == CrashWarning.Key) return;
            // Uyarı Geçmiş'te kalır; üstteki bildirim her sürüm için bir kez gösterilir.
            _settings.CrashNoticed = CrashWarning.Key;
            _settings.Save();
            if (Notice.Length == 0) Notice = CrashWarning.Title + L.T(". Ayrıntılar Geçmiş sekmesinde.");
        }

        private void ShowCrashWarning()
        {
            CrashWarning = null;
            if (_crashes.Count == 0) return;
            var changes = HistoryRows.Where(h => !h.IsCrash && h.NewVersion.Length > 0 && h.At > DateTime.MinValue).ToList(); // Yeniden eskiye
            var gpu = _results.Select(r => r.Device).Where(d => d.HasDriver && d.DeviceClass.Equals("Display", StringComparison.OrdinalIgnoreCase)).OrderByDescending(d => d.InstallDate).FirstOrDefault();
            if (gpu != null)
            {
                var row = changes.FirstOrDefault(h => h.DeviceName == gpu.Name && h.NewVersion == gpu.DriverVersion!.ToString());
                if (Warn(gpu.Name, gpu.DriverVersion!.ToString(), row?.At ?? gpu.InstallDate, _crashes.Where(c => c.IsGraphics), row)) return;
            }
            // Diğer mavi ekranlar hangi sürücüden geldiğini söylemez; en son değişen sürücüyle karşılaştırılır.
            if (changes.FirstOrDefault() is { } last) Warn(last.DeviceName, last.NewVersion, last.At, _crashes.Where(c => !c.IsGraphics), last);
        }

        private bool Warn(string device, string version, DateTime? since, IEnumerable<Crash> crashes, HistoryRow? change)
        {
            if (since == null) return false;
            var comparison = CrashRules.Compare(crashes, since.Value, DateTime.Now, _crashLogStart);
            if (!comparison.IsWorse) return false;
            if (_results.FirstOrDefault(r => r.Device.Name == device)?.Device is { } d && NvidiaSource.FindGpu(new[] { d }) != null) version = NvidiaSource.DriverNumber(Versions.Parse(version)) ?? version;
            var warning = new CrashWarning(device, version, since.Value, comparison, change is { CanRollback: true } ? change : null);
            if (_settings.IgnoredUpdateIds.Contains(warning.Key)) return false;
            CrashWarning = warning;
            return true;
        }

        /// <summary>Son taramadan beri başka programların değiştirdiği sürücüleri günlüğe ekler.</summary>
        private async Task TrackChangesAsync()
        {
            var devices = _results.Select(r => r.Device).ToList();
            _newChanges += await Task.Run(() => ChangeTracker.Update(devices, History.Load()));
            Raise(nameof(HistoryTab));
        }

        public void MarkHistorySeen()
        {
            _newChanges = 0;
            Raise(nameof(HistoryTab));
        }

        private void ShowDetails(DeviceResult result) =>
            Sheet = new DeviceDetails(result, _store.FirstOrDefault(p => p.InfName.Equals(result.Device.InfName, StringComparison.OrdinalIgnoreCase)), HistoryRows,
                UpdateFilter.IsPinned(result.Device, _settings.PinnedDevices), result.Status == DeviceStatus.NotChecked ? null : isPinned => Pin(result.Device, isPinned));

        private void Pin(InstalledDevice device, bool isPinned)
        {
            _settings.PinnedDevices.RemoveAll(id => id.Equals(device.ModelId, StringComparison.OrdinalIgnoreCase));
            if (isPinned) _settings.PinnedDevices.Add(device.ModelId);
            _settings.Save();
            MergeResults();
            ShowNvidia();
        }

        private void CopySheet()
        {
            try { Clipboard.SetText(Sheet!.CopyText); CopyDone = L.T("Kopyalandı"); }
            // Pano o an başka bir programın elinde olabilir.
            catch (System.Runtime.InteropServices.ExternalException) { CopyDone = L.T("Kopyalanamadı, yeniden deneyin"); }
        }

        /// <summary>Pencere kapanırken süren taramayı bırakır.</summary>
        public void Stop() => _scan?.Cancel();

        public async Task AfterStartAsync(bool updated)
        {
            ShowWhatsNew(updated);
            if (_settings.CheckApp) await CheckAppAsync(manual: false);
            await Task.Delay(3000); // Güncellemeden önceki süreç kapansın.
            AppUpdater.DeleteOld(System.Reflection.Assembly.GetExecutingAssembly().Location);
        }

        /// <summary>Yenilikler her sürümde bir kez gösterilir; uygulamayı ilk kez açana gösterilmez.</summary>
        private void ShowWhatsNew(bool updated)
        {
            var current = AppUpdater.Current.ToString();
            if (_settings.LastVersion == current) return;
            var versions = WhatsNew.Since(Version.TryParse(_settings.LastVersion, out var last) ? last : null);
            if (!_settings.IsFirstRun && versions.Count > 0) Sheet = new WhatsNewSheet(versions, updated);
            _settings.LastVersion = current;
            _settings.Save();
        }

        private async Task CheckAppAsync(bool manual)
        {
            if (manual) AppCheckText = L.T("Denetleniyor…");
            try
            {
                var release = await new AppUpdater().GetLatestAsync(CancellationToken.None);
                var isNew = release != null && release.Version > AppUpdater.Current;
                if (manual) AppCheckText = release == null ? L.T("Yayımlanmış sürüm bulunamadı.") : isNew ? L.F($"Yeni sürüm: {release.Version}") : L.T("En yeni sürümü kullanıyorsunuz.");
                ShowApp(isNew && (manual || !_settings.IgnoredUpdateIds.Contains(AppKey(release!))) ? release : null);
            }
            catch (Exception ex) { if (manual) AppCheckText = L.T("Denetlenemedi: ") + ex.Message; } // Açılıştaki denetim sessizdir.
        }

        private static string AppKey(AppRelease release) => "app-" + release.Version;

        private void ShowApp(AppRelease? release)
        {
            _appRelease = release;
            foreach (var name in new[] { nameof(HasAppUpdate), nameof(CanInstallApp), nameof(AppUpdateText), nameof(AppPage) }) Raise(name);
        }

        /// <summary>
        /// Yeni sürümü indirip uygulamayı yeniden açar. Tarama hiçbir şeyi değiştirmediği için beklenmez: indirme onunla birlikte
        /// yürür, başarısız olursa tarama etkilenmez.
        /// </summary>
        private async Task UpdateAppAsync()
        {
            var release = _appRelease!;
            Notice = "";
            AppProgress = 0;
            IsUpdatingApp = true;
            try
            {
                var progress = new Progress<double>(p => AppProgress = p);
                await Task.Run(() => new AppUpdater().InstallAsync(release, progress, CancellationToken.None));
            }
            catch (Exception ex)
            {
                IsUpdatingApp = false;
                Notice = ex is UnauthorizedAccessException ? L.T("Uygulamanın klasörüne yazılamıyor. Yeni sürümü sayfasından indirin.")
                    : L.T("Güncellenemedi; mevcut sürüm yerinde. ") + ex.Message;
                return;
            }
            // Yarım kalan tarama yeni sürümde baştan yapılır.
            var arguments = AppUpdater.UpdatedVerb + (IsScanning ? " " + App.ScanVerb : "");
            Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, arguments) { UseShellExecute = false })?.Dispose();
            Application.Current.Shutdown();
        }

        private void RestartWindows()
        {
            var answer = MessageBox.Show(Application.Current.MainWindow, L.T("Bilgisayar şimdi yeniden başlatılacak. Açık dosyalarınızı kaydettiniz mi?"),
                L.T("Yeniden başlat"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            // Zorla kapatma istenmez: kaydedilmemiş dosyası olan program Windows'u durdurup sorabilir.
            if (answer == MessageBoxResult.Yes) Tools.Run("shutdown.exe", "/r /t 0", out _);
        }

        private HistoryRow? FindInHistory(string inf) =>
            inf.Length == 0 ? null : HistoryRows.FirstOrDefault(h => h.CanRollback && h.Entry.NewInf.Equals(inf, StringComparison.OrdinalIgnoreCase));

        /// <summary>Sorun yeniden başlatmadan sonra ya da günler sonra da çıkabilir; her taramada geçmişteki sürücülere bakılır.</summary>
        private void WarnAboutHistory()
        {
            var names = HistoryRows.Where(h => h.Problem.Length > 0).Select(h => h.DeviceName).Distinct().ToList();
            if (names.Count > 0) Notice = L.F($"{string.Join(", ", names)}: son güncellemeden sonra sorun bildiriyor. Geçmiş sekmesinden önceki sürücüye dönebilirsiniz.");
        }

        private void OnRowChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(UpdateRow.IsSelected)) return;
            Raise(nameof(SelectionText));
            Raise(nameof(SelectAllText));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        private void BusyChanged() { Raise(nameof(IsBusy)); Raise(nameof(BackgroundText)); Raise(nameof(ShowProgress)); Raise(nameof(CanCancel)); UpdatesChanged(); }

        private void UpdatesChanged()
        {
            foreach (var name in new[] { nameof(UpdatesTab), nameof(HasUpdates), nameof(HasIgnored), nameof(IgnoredText),
                nameof(SelectAllText), nameof(SelectionText), nameof(EmptyTitle), nameof(EmptyText) }) Raise(name);
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}
