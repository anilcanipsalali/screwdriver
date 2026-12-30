using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>
    /// Yönetici olarak çalışan kısım. Arayüzden yalnızca paket kimliği alır; paketi kendisi indirir,
    /// özetini doğrular ve pnputil ile kurar. İmza denetimini Windows yapar, bu denetim hiç kapatılmaz.
    /// </summary>
    public sealed partial class Installer
    {
        private const int BackupsPerDevice = 2;
        private readonly Action<WorkerMessage> _send;
        private int _percent;

        public Installer(Action<WorkerMessage> send) => _send = send;

        public static bool IsElevated
        {
            get
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        public async Task InstallAsync(IReadOnlyList<string> updateIds, bool createRestorePoint)
        {
            var work = CreateWorkFolder();
            try
            {
                using var catalog = new CatalogClient();
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };

                // Ağ sürücüsü de güncellenebileceği için kuruluma geçmeden her şey indirilir.
                var ready = new List<(CatalogDetails Details, string Folder)>();
                for (var i = 0; i < updateIds.Count; i++)
                {
                    try { ready.Add(await PrepareAsync(catalog, http, updateIds[i], work, i, updateIds.Count).ConfigureAwait(false)); }
                    catch (Exception ex) { Result(updateIds[i], "failed", L.T("İndirilemedi: ") + ex.Message); }
                }
                if (ready.Count == 0) return;

                if (createRestorePoint)
                {
                    Progress("", 50, L.T("Geri yükleme noktası oluşturuluyor…"));
                    Warn(TryCreateRestorePoint());
                }

                for (var i = 0; i < ready.Count; i++)
                {
                    var (details, folder) = ready[i];
                    Progress(details.UpdateId, 55 + 45 * i / ready.Count, L.F($"Kuruluyor: {details.Title}"));
                    try { Install(details, folder); }
                    catch (Exception ex) { Result(details.UpdateId, "failed", ex.Message); }
                }
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* Geçici klasör; zararsız. */ }
            }
        }

        /// <summary>Yeni paketi kaldırır; Windows depodaki önceki sürücüye döner.</summary>
        public void Rollback(string infName)
        {
            Progress("", 10, L.T("Önceki sürücü hazırlanıyor…"));
            var store = BackupService.GetStoreAsync(CancellationToken.None).GetAwaiter().GetResult().ToDictionary(p => p.InfName, StringComparer.OrdinalIgnoreCase);
            var before = Snapshot();
            var users = before.Values.Where(d => d.InfName.Equals(infName, StringComparison.OrdinalIgnoreCase)).ToList();
            var history = History.Load();
            var entries = IsThirdParty(infName) && store.TryGetValue(infName, out var package)
                ? History.FindRollback(history, package, users.Select(d => d.Name).ToList()) : new List<HistoryEntry>();
            if (entries.Count == 0)
                throw new InvalidOperationException(L.T("Bu sürücü artık kullanılmıyor; yerine başka bir sürüm kurulmuş olabilir. Hiçbir şey değiştirilmedi."));

            var backups = entries.Select(e => e.Backup).Where(b => b.Length > 0).Distinct().ToList();
            foreach (var e in entries)
            {
                // Eski sürücü önce depoya geri konur; olmazsa yeni sürücüye hiç dokunulmaz.
                if (e.Backup.Length > 0 && Tools.Run("pnputil.exe", $"/add-driver \"{BackupPath(e.Backup)}\\*.inf\"", out _) is 0 or 259) continue;
                var available = IsThirdParty(e.OldInf)
                    ? store.TryGetValue(e.OldInf, out var old) && History.IsVersion(old, e.OldVersion)
                    : e.OldInf.Length == 0 || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", e.OldInf));
                if (!available)
                    throw new InvalidOperationException(L.F($"Önceki sürücü ({e.OldInf}) artık Windows'ta yok; geri alınamıyor."));
            }

            Progress("", 30, L.T("Önceki sürücüye dönülüyor…"));
            var targets = users.Select(d => d.InstanceId).ToList();
            var code = Tools.Run("pnputil.exe", $"/delete-driver {infName} /uninstall", out _);
            if (code != 0 && code != 3010) throw new InvalidOperationException(Tools.PnpError(code));
            Tools.Run("pnputil.exe", "/scan-devices", out _);

            foreach (var e in entries) { e.RolledBack = true; e.Backup = ""; }
            History.Save(history);
            // Eski sürücü artık yeniden kullanımda; yedeği başka kayıt kullanmıyorsa silinir.
            foreach (var name in backups.Where(b => history.All(e => e.Backup != b))) Tools.TryDeleteFolder(BackupPath(name));

            Progress("", 70, L.T("Aygıt denetleniyor…"));
            var (now, faults) = HealthCheck.Settle(before, targets, onlyNew: false, Snapshot, Wait);
            var restored = targets.Where(now.ContainsKey).Select(id => now[id]).ToList();
            _send(new WorkerMessage
            {
                Kind = "result", Outcome = faults.Count > 0 ? "problem" : "installed", Text = FaultText(faults),
                Version = restored.FirstOrDefault(d => d.HasDriver)?.DriverVersion!.ToString() ?? "",
                RebootRequired = code == 3010 || restored.Any(d => HealthCheck.NeedsReboot(d.ProblemCode)),
            });
        }

        private async Task<(CatalogDetails, string)> PrepareAsync(CatalogClient catalog, HttpClient http, string id, string work, int index, int total)
        {
            Progress(id, 50 * index / total, L.T("Paket bilgisi alınıyor…"));
            var details = await catalog.GetDetailsAsync(id, CancellationToken.None).ConfigureAwait(false);
            var file = (await catalog.GetFilesAsync(id, CancellationToken.None).ConfigureAwait(false))
                .FirstOrDefault(f => f.Url.EndsWith(".cab", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(L.T("Katalog bu paket için dosya vermedi."));
            var url = SafeDownloadUrl(file.Url);
            if (file.Sha256.Length == 0) throw new InvalidOperationException(L.T("Katalog dosya özetini vermedi; doğrulanamayan paket kurulmaz."));

            var cab = Path.Combine(work, index + ".cab");
            var lastPercent = -1;
            await Downloader.DownloadAsync(http, url, cab, (done, length) =>
            {
                var percent = length > 0 ? (int)(100 * done / length) : 0;
                if (percent == lastPercent) return;
                lastPercent = percent;
                Progress(id, (50 * index + percent / 2) / total, L.F($"İndiriliyor: {details.Title} (%{percent})"));
            }, CancellationToken.None).ConfigureAwait(false);

            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(cab))
            {
                if (Convert.ToBase64String(sha.ComputeHash(stream)) != file.Sha256)
                    throw new InvalidOperationException(L.T("İndirilen dosyanın özeti Microsoft'un verdiğiyle eşleşmiyor."));
            }

            var folder = Path.Combine(work, index.ToString());
            Directory.CreateDirectory(folder);
            if (Tools.Run("expand.exe", $"-F:* \"{cab}\" \"{folder}\"", out var output) != 0)
                throw new InvalidOperationException(L.T("Paket açılamadı: ") + Tools.LastLine(output));
            if (!Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Any())
                throw new InvalidOperationException(L.T("Pakette sürücü (.inf) bulunamadı."));
            return (details, folder);
        }

        private void Install(CatalogDetails details, string folder) =>
            Apply(details.UpdateId, details.Version, Snapshot(), d => UpdateMatcher.SupportsDevice(d, details, ScanService.Architecture), () =>
            {
                Progress(details.UpdateId, 0, L.F($"Kuruluyor: {details.Title}"), keepPercent: true);
                return AddDriver($"\"{folder}\\*.inf\" /subdirs");
            });

        /// <summary>Eski sürücüleri yedekler, kurar, aygıtların çalıştığını denetler, geçmişe yazar ve sonucu bildirir.</summary>
        private void Apply(string id, Version? expected, IReadOnlyDictionary<string, InstalledDevice> before, Func<InstalledDevice, bool> supports, Func<(bool Reboot, bool Applied, string? Inf)> install)
        {
            var supported = before.Values.Where(supports).ToList();
            var backups = BackupOldDrivers(supported);
            var used = new HashSet<string>();
            try
            {
                var added = install();
                Progress(id, 0, L.T("Aygıtın çalıştığı denetleniyor…"), keepPercent: true);
                var targets = added.Applied ? supported.Select(d => d.InstanceId).ToList() : new List<string>();
                var (now, faults) = HealthCheck.Settle(before, targets, onlyNew: true, Snapshot, Wait);

                // Sonuçta asıl aygıt gösterilsin diye onlar başa alınır.
                var changed = Changed(before, now, includeNew: false).OrderByDescending(d => supported.Any(s => s.InstanceId == d.InstanceId)).ToList();
                var reboot = added.Reboot || changed.Any(d => HealthCheck.NeedsReboot(d.ProblemCode));
                changed.AddRange(Vanished(faults, now, added.Inf, expected));
                if (changed.Count == 0 && faults.Count == 0)
                {
                    Result(id, "unchanged", reboot
                        ? L.T("Kuruldu, yeniden başlatınca etkinleşecek.")
                        : L.T("Windows mevcut sürücüyü daha uygun buldu; değişiklik yapılmadı."), reboot);
                    return;
                }

                if (changed.Count > 0) used.UnionWith(Record(id, changed, before, backups));
                var version = (changed.FirstOrDefault()?.DriverVersion ?? expected)?.ToString() ?? "";
                _send(new WorkerMessage
                {
                    Kind = "result", UpdateId = id, Outcome = faults.Count > 0 ? "problem" : "installed", RebootRequired = reboot,
                    Version = version, Inf = changed.FirstOrDefault()?.InfName ?? "",
                    Text = faults.Count > 0 ? FaultText(faults, supported) : L.F($"{version} sürümü kuruldu."),
                });
            }
            finally
            {
                foreach (var name in backups.Values.Where(n => !used.Contains(n))) Tools.TryDeleteFolder(BackupPath(name));
                foreach (var name in backups.Values.Where(used.Contains)) Tools.CompressAsync(BackupPath(name), CancellationToken.None).GetAwaiter().GetResult();
            }
        }

        /// <summary>Yedek klasöründeki paketleri kurar. Windows, aygıtta daha yenisi varsa onu değiştirmez.</summary>
        /// <param name="selected">Kurulacak paketlerin backup.json'daki sıraları.</param>
        public void Restore(string folder, IReadOnlyList<int> selected, bool createRestorePoint)
        {
            var manifest = BackupService.Load(folder) ?? throw new InvalidOperationException(L.T("Yedek klasörü okunamadı: ") + folder);
            // Uzantı paketleri, asıl sürücüler yerleştikten sonra eklenir.
            var packages = selected.Distinct().Select(i => manifest.Packages[i]).OrderBy(p => p.DeviceClass.Equals("Extension", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .Select(p => (Item: p, Inf: BackupService.InfPath(folder, p))).ToList();

            if (createRestorePoint)
            {
                Progress("", 0, L.T("Geri yükleme noktası oluşturuluyor…"));
                Warn(TryCreateRestorePoint());
            }

            var before = Snapshot();
            var reboot = false;
            for (var i = 0; i < packages.Count; i++)
            {
                var (item, inf) = packages[i];
                Progress("", 5 + 90 * i / packages.Count, L.F($"Geri yükleniyor ({i + 1} / {packages.Count}): {item.Name}"));
                try { reboot |= AddDriver($"\"{inf}\"").Reboot; }
                catch (Exception ex) { _send(new WorkerMessage { Kind = "result", UpdateId = item.Folder, Name = item.Name, Outcome = "failed", Text = ex.Message }); }
            }

            Progress("", 95, L.T("Aygıtların çalıştığı denetleniyor…"));
            var (now, faults) = HealthCheck.Settle(before, Array.Empty<string>(), onlyNew: true, Snapshot, Wait);
            var changed = Changed(before, now, includeNew: true);
            reboot |= changed.Any(d => HealthCheck.NeedsReboot(d.ProblemCode));
            if (changed.Count > 0) Record("", changed, before, new Dictionary<string, string>());
            foreach (var d in changed)
            {
                var fault = faults.FirstOrDefault(f => f.Device.InstanceId == d.InstanceId);
                _send(new WorkerMessage
                {
                    Kind = "result", UpdateId = d.InstanceId, Name = d.Name, Outcome = fault == null ? "installed" : "problem", Inf = d.InfName,
                    Text = (fault == null ? "" : fault.Text + "\n") + ( before.TryGetValue(d.InstanceId, out var old) && old.HasDriver ? $"{old.DriverVersion}  →  {d.DriverVersion}" : L.F($"Sürücü yok  →  {d.DriverVersion}")),
                });
            }
            if (reboot) _send(new WorkerMessage { Kind = "progress", Percent = 100, RebootRequired = true });
        }

        /// <summary>Eski sürücü paketlerini siler. Arayüzün listesine güvenilmez; silinebilecekler burada yeniden belirlenir.</summary>
        public void Clean(IReadOnlyList<string> infNames)
        {
            Progress("", 0, L.T("Sürücü deposu okunuyor…"));
            var store = BackupService.GetStoreAsync(CancellationToken.None).GetAwaiter().GetResult();
            var removable = DriverPackage.Superseded(store, History.NeededInfs(History.Load())).ToDictionary(p => p.Old.InfName, p => p.Old, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < infNames.Count; i++)
            {
                var message = new WorkerMessage { Kind = "result", UpdateId = infNames[i], Name = infNames[i], Outcome = "failed" };
                if (!IsThirdParty(infNames[i]) || !removable.TryGetValue(infNames[i], out var package)) message.Text = L.T("Bu paket silinebilecekler arasında değil; dokunulmadı.");
                else
                {
                    Progress("", 100 * i / infNames.Count, L.F($"Siliniyor ({i + 1} / {infNames.Count}): {package.OriginalName} {package.Version}"));
                    // /force verilmez: Windows, takılı olmayan bir aygıtın bile kullandığı paketi silmeyi reddeder.
                    var code = Tools.Run("pnputil.exe", $"/delete-driver {package.InfName}", out _);
                    if (code == 0) message.Outcome = "removed"; else message.Text = L.T("Silinmedi: ") + Tools.PnpError(code);
                }
                _send(message);
            }
        }

        /// <summary>Güncelleme öncesi yedekleri siler. Kayıtlar kalır; eski sürücü hâlâ depodaysa yine geri dönülebilir.</summary>
        public void DeleteBackups(IReadOnlyList<string> names)
        {
            var existing = RollbackBackups.List().Select(b => b.Name).ToList();
            var history = History.Load();
            foreach (var name in names)
            {
                var message = new WorkerMessage { Kind = "result", UpdateId = name, Name = name, Outcome = "failed" };
                if (!existing.Contains(name, StringComparer.OrdinalIgnoreCase)) message.Text = L.T("Yedek bulunamadı.");
                else if (!Tools.TryDeleteFolder(BackupPath(name))) message.Text = L.T("Silinemedi; dosyalar kullanımda olabilir.");
                else
                {
                    message.Outcome = "removed";
                    foreach (var e in history.Where(e => e.Backup.Equals(name, StringComparison.OrdinalIgnoreCase))) e.Backup = "";
                    History.Save(history);
                }
                _send(message);
            }
        }

        private static IReadOnlyDictionary<string, InstalledDevice> Snapshot() =>
            DeviceScanner.GetDevices().ToDictionary(d => d.InstanceId, StringComparer.OrdinalIgnoreCase);

        private static void Wait() => Thread.Sleep(2500);

        /// <summary>Çıkış koduna değil, aygıtların gerçekten kullandığı sürücüye bakılır.</summary>
        private static List<InstalledDevice> Changed(IReadOnlyDictionary<string, InstalledDevice> before, IReadOnlyDictionary<string, InstalledDevice> now, bool includeNew) => now.Values
            .Where(d => d.HasDriver && (before.TryGetValue(d.InstanceId, out var old) ? HealthCheck.DriverChanged(old, d) : includeNew && IsThirdParty(d.InfName)))
            .ToList();

        /// <summary>Kurulumdan sonra kaybolan aygıtlar. Yeni sürücüyü kullanıyor sayılır ki Geçmiş'ten geri alınabilsinler.</summary>
        private static IEnumerable<InstalledDevice> Vanished(IEnumerable<DeviceFault> faults, IReadOnlyDictionary<string, InstalledDevice> now, string? inf, Version? version) =>
            inf == null || version == null ? Enumerable.Empty<InstalledDevice>() : faults
                .Where(f => !now.ContainsKey(f.Device.InstanceId) && !f.Device.InfName.Equals(inf, StringComparison.OrdinalIgnoreCase))
                .Select(f => new InstalledDevice { InstanceId = f.Device.InstanceId, Name = f.Device.Name, DriverVersion = version, InfName = inf });

        /// <param name="expected">Kurulan sürücünün aygıtları; sorun başka bir aygıttaysa adı da yazılır.</param>
        public static string FaultText(IReadOnlyList<DeviceFault> faults, IReadOnlyList<InstalledDevice>? expected = null) =>
            string.Join("\n", faults.Select(f => faults.Count > 1 || expected?.All(d => d.InstanceId != f.Device.InstanceId) == true ? $"{f.Device.Name}: {f.Text}" : f.Text).Distinct());

        private static bool IsThirdParty(string infName) => Regex.IsMatch(infName, @"^oem\d+\.inf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <returns>Yeniden başlatma gerekiyor mu, bir aygıta uygulandı mı ve paketin depodaki adı (tek paketse).</returns>
        private static (bool Reboot, bool Applied, string? Inf) AddDriver(string arguments)
        {
            var code = Tools.Run("pnputil.exe", $"/add-driver {arguments} /install", out var output);
            // 259: paket eklendi ama Windows hiçbir aygıt için daha uygun bulmadı. 3010/1641: yeniden başlatma gerekli.
            if (code != 0 && code != 259 && code != 3010 && code != 1641)
                throw new InvalidOperationException(Tools.PnpError(code));
            return (code == 3010 || code == 1641, code != 259, PublishedName(output));
        }

        /// <summary>pnputil metni Windows diline göre değişir; oemN.inf adı değişmez.</summary>
        public static string? PublishedName(string output)
        {
            var names = Regex.Matches(output, @"\boem\d+\.inf\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();
            return names.Count == 1 ? names[0] : null;
        }

        /// <summary>Değişecek sürücüleri, Windows ileride depodan silse bile dönülebilsin diye yedekler.</summary>
        /// <returns>Eski .inf adı → yedek klasörünün adı.</returns>
        private Dictionary<string, string> BackupOldDrivers(IEnumerable<InstalledDevice> devices)
        {
            var backups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var inf in devices.Select(d => d.InfName).Where(IsThirdParty).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Progress("", 0, L.T("Eski sürücü yedekleniyor…"), keepPercent: true);
                var name = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Path.GetFileNameWithoutExtension(inf)}";
                string? error;
                try
                {
                    History.SecureFolder();
                    error = BackupService.ExportAsync(inf, BackupPath(name), CancellationToken.None).GetAwaiter().GetResult();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { error = ex.Message; }

                if (error == null) backups[inf] = name;
                else
                {
                    Tools.TryDeleteFolder(BackupPath(name));
                    Warn(L.F($"Eski sürücü ({inf}) yedeklenemedi, kuruluma devam edildi: {error}"));
                }
            }
            return backups;
        }

        private static string BackupPath(string name) => Path.Combine(History.BackupRoot, Path.GetFileName(name));

        /// <returns>Geçmişte kullanılan yedek adları.</returns>
        private static IEnumerable<string> Record(string updateId, List<InstalledDevice> changed,
            IReadOnlyDictionary<string, InstalledDevice> before, Dictionary<string, string> backups)
        {
            var history = History.Load();
            history.InsertRange(0, changed.Select(d =>
            {
                before.TryGetValue(d.InstanceId, out var old);
                return new HistoryEntry
                {
                    InstalledAt = DateTime.Now.ToString("s"),
                    UpdateId = updateId,
                    DeviceName = d.Name,
                    OldVersion = old?.DriverVersion?.ToString() ?? "",
                    OldInf = old?.InfName ?? "",
                    NewVersion = d.DriverVersion!.ToString(),
                    NewInf = d.InfName,
                    OldProblem = old?.ProblemCode ?? 0,
                    Backup = old != null && backups.TryGetValue(old.InfName, out var name) ? name : "",
                };
            }));
            var unused = History.TrimBackups(history, BackupsPerDevice);
            History.Save(history);
            foreach (var name in unused) Tools.TryDeleteFolder(BackupPath(name));
            return history.Select(e => e.Backup).Where(b => b.Length > 0).ToList();
        }

        public static Uri SafeDownloadUrl(string url)
        {
            var uri = new UriBuilder(url) { Scheme = Uri.UriSchemeHttps, Port = 443 }.Uri;
            var trusted = new[] { ".windowsupdate.com", ".microsoft.com" };
            if (!trusted.Any(t => uri.Host.EndsWith(t, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException(L.T("İndirme adresi Microsoft'a ait değil: ") + uri.Host);
            return uri;
        }

        /// <summary>Başka programların dosya değiştirememesi için yalnızca yöneticilere açık geçici klasör.</summary>
        private static string CreateWorkFolder()
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "Screwdriver-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path, acl);
            return path;
        }

        /// <returns>Sorun varsa kullanıcıya gösterilecek açıklama, yoksa null.</returns>
        private static string? TryCreateRestorePoint(string? advice = null)
        {
            advice ??= L.T(" Kuruluma devam edildi; eski sürücüye Geçmiş sekmesinden dönebilirsiniz.");
            try
            {
                var before = LastRestorePoint();
                using var restore = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
                using var args = restore.GetMethodParameters("CreateRestorePoint");
                args["Description"] = "Screwdriver";
                args["RestorePointType"] = 10; // DEVICE_DRIVER_INSTALL
                args["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                using var result = restore.InvokeMethod("CreateRestorePoint", args, null);
                var code = Convert.ToInt32(result["ReturnValue"]);
                if (code != 0) return L.F($"Geri yükleme noktası oluşturulamadı (hata {code}; Sistem Koruması kapalı olabilir).") + advice;
                return LastRestorePoint() > before ? null
                    : L.T("Windows yeni geri yükleme noktası oluşturmadı; son 24 saatte bir tane varsa yenisini atlar.") + advice;
            }
            catch (Exception ex) { return L.T("Geri yükleme noktası oluşturulamadı: ") + ex.Message + advice; }
        }

        private static long LastRestorePoint()
        {
            using var search = new ManagementObjectSearcher(@"\\.\root\default", "SELECT SequenceNumber FROM SystemRestore");
            using var points = search.Get();
            return points.Cast<ManagementObject>().Select(p => Convert.ToInt64(p["SequenceNumber"])).DefaultIfEmpty(0).Max();
        }

        private void Progress(string id, int percent, string text, bool keepPercent = false, bool canCancel = false) =>
            _send(new WorkerMessage { Kind = "progress", UpdateId = id, Percent = _percent = keepPercent ? _percent : percent, Text = text, CanCancel = canCancel });

        private void Warn(string? text)
        {
            if (text != null) _send(new WorkerMessage { Kind = "warning", Text = text });
        }

        private void Result(string id, string outcome, string text, bool reboot = false) =>
            _send(new WorkerMessage { Kind = "result", UpdateId = id, Outcome = outcome, Text = text, RebootRequired = reboot });
    }
}
