using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed class ScanService : IDisposable
    {
        private const int MaxDetailsPerDevice = 6;

        private readonly ICatalog _catalog;
        private readonly int _build = Environment.OSVersion.Version.Build;

        public ScanService() : this(new CatalogClient()) { }
        public ScanService(ICatalog catalog) => _catalog = catalog;

        public static string Architecture { get; } =
            (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "AMD64").ToUpperInvariant();

        /// <summary>
        /// Tüm aygıtları katalogla karşılaştırır. Aygıt başına yalnızca en verimli arama yapılır ve hiç beklenmez; eksik kalanları
        /// <see cref="CompleteAsync"/> tamamlar.
        /// </summary>
        public async Task<IReadOnlyList<DeviceResult>> ScanAsync(IProgress<(int Done, int Total, string Name)>? progress, CancellationToken ct)
        {
            var devices = await Task.Run(DeviceScanner.GetDevices, ct).ConfigureAwait(false);
            var checkable = devices.Where(UpdateMatcher.IsCheckable).ToList();
            var done = 0;
            progress?.Report((0, checkable.Count, ""));

            var results = await Task.WhenAll(checkable.Select(async d =>
            {
                var result = await CheckAsync(d, ct).ConfigureAwait(false);
                progress?.Report((Interlocked.Increment(ref done), checkable.Count, d.Name));
                return result;
            })).ConfigureAwait(false);

            var skipped = devices.Where(d => !UpdateMatcher.IsCheckable(d))
                .Select(d => new DeviceResult { Device = d, Status = DeviceStatus.NotChecked });
            return results.Concat(skipped).ToList();
        }

        /// <summary>
        /// Windows Update'in sunduklarını sonuçlara işler. Microsoft'un bu bilgisayara özel seçimi
        /// katalogdan bulunandan önceliklidir. Yavaş olduğu için taramadan ayrı çalışır.
        /// </summary>
        public async Task ApplyWindowsUpdateAsync(IReadOnlyList<DeviceResult> results, CancellationToken ct)
        {
            foreach (var offer in await WindowsUpdateSource.GetOffersAsync().ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var targets = results.Where(r => r.Device.RankedIds.Contains(offer.HardwareId, StringComparer.OrdinalIgnoreCase)).ToList();
                if (targets.Count == 0) continue;

                CatalogDetails details;
                try { details = await _catalog.GetDetailsAsync(offer.UpdateId, ct).ConfigureAwait(false); }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { continue; } // Katalogda yayımlanmamış teklif.

                // Denetim sürerken kurulmuş paket yeniden önerilmesin.
                foreach (var r in targets.Where(r => r.Device.DriverVersion != details.Version && UpdateMatcher.SupportsDevice(r.Device, details, Architecture)))
                {
                    lock (r) // Arka plandaki katalog araması aynı aygıtı işliyor olabilir.
                    {
                        var size = r.Update?.Details.UpdateId == offer.UpdateId ? r.Update.SizeBytes : 0;
                        r.Update = new DriverUpdate { Details = details, OfferedByWindowsUpdate = true, SizeBytes = size };
                        r.Status = DeviceStatus.UpdateAvailable;
                    }
                }
            }
        }

        /// <summary>İlk bakış: saklanan sonuçlar ve tek bir arama.</summary>
        public async Task<DeviceResult> CheckAsync(InstalledDevice device, CancellationToken ct)
        {
            var result = new DeviceResult { Device = device };
            try
            {
                var ids = UpdateMatcher.SearchIds(device);
                var found = ids.Skip(1).Select(id => _catalog.Cached(id, allowOld: false)).ToList();
                result.IsComplete = found.All(f => f != null);
                if (ids.Count > 0)
                {
                    try { found.Add(await _catalog.SearchAsync(ids[0], patient: false, ct).ConfigureAwait(false)); }
                    catch (CatalogThrottledException)
                    {
                        // Önceki sonuç hiç sonuç olmamasından iyidir; yenisi arka planda alınır.
                        result.IsComplete = false;
                        if (_catalog.Cached(ids[0], allowOld: true) is not { } old) { result.Status = DeviceStatus.Pending; return result; }
                        found.Add(old);
                    }
                }
                await EvaluateAsync(result, found.Where(f => f != null).SelectMany(f => f!).ToList(), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { Fail(result, ex); }
            return result;
        }

        /// <summary>
        /// Kalan aramaları yapar; katalog sınır koyarsa bekler. Kullanıcıyı bekletmemek için arka planda çalıştırılmalıdır.
        /// </summary>
        /// <param name="changed">Bir aygıtın sonucu değiştiğinde çağrılır.</param>
        public async Task CompleteAsync(IReadOnlyList<DeviceResult> results, Action changed, CancellationToken ct)
        {
            foreach (var r in results.Where(r => r.Status != DeviceStatus.NotChecked && r.Status != DeviceStatus.Failed && !r.IsComplete)
                .OrderBy(r => r.Status == DeviceStatus.Pending ? 0 : 1).ToList())
            {
                var (status, update) = (r.Status, r.Update);
                try
                {
                    var entries = new List<CatalogEntry>();
                    foreach (var id in UpdateMatcher.SearchIds(r.Device)) entries.AddRange(await _catalog.SearchAsync(id, patient: true, ct).ConfigureAwait(false));
                    // Windows Update'in bu bilgisayara özel seçimi katalogdan önceliklidir.
                    if (r.Update?.OfferedByWindowsUpdate != true) await EvaluateAsync(r, entries, ct).ConfigureAwait(false);
                    r.IsComplete = true;
                }
                // Daha önce bir sonucu olan aygıt, ek aramalar yapılamadı diye hatalı sayılmaz.
                catch (Exception ex) when (!ct.IsCancellationRequested) { if (r.Status == DeviceStatus.Pending) Fail(r, ex); }
                ct.ThrowIfCancellationRequested();
                if (r.Status != status || r.Update?.Details.UpdateId != update?.Details.UpdateId) changed();
            }
        }

        private async Task EvaluateAsync(DeviceResult result, IReadOnlyList<CatalogEntry> entries, CancellationToken ct)
        {
            DriverUpdate? update = null;
            foreach (var entry in UpdateMatcher.Shortlist(result.Device, entries, _build).Take(MaxDetailsPerDevice))
            {
                var details = await _catalog.GetDetailsAsync(entry.UpdateId, ct).ConfigureAwait(false);
                details.Version ??= entry.Version;
                if (!UpdateMatcher.IsUpgrade(result.Device, details, Architecture)) continue;
                update = new DriverUpdate { Details = details, SizeBytes = entry.SizeBytes };
                break;
            }
            lock (result)
            {
                // Beklerken Windows Update öneri getirmiş ya da kullanıcı sürücüyü kurmuş olabilir.
                if (result.Update?.OfferedByWindowsUpdate == true) return;
                if (update != null && !UpdateMatcher.IsUpgrade(result.Device, update.Details, Architecture)) update = null;
                result.Update = update;
                result.Status = update != null ? DeviceStatus.UpdateAvailable : entries.Count == 0 ? DeviceStatus.NotInCatalog : DeviceStatus.UpToDate;
            }
        }

        private static void Fail(DeviceResult result, Exception ex)
        {
            result.Status = DeviceStatus.Failed;
            result.Error = ex is TaskCanceledException ? L.T("Katalog zamanında yanıt vermedi.") : ex.Message;
        }

        public void Dispose() => _catalog.Dispose();
    }
}
