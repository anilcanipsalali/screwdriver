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

        private readonly CatalogClient _catalog = new CatalogClient();
        private readonly int _build = Environment.OSVersion.Version.Build;

        public event Action<TimeSpan>? Throttled
        {
            add => _catalog.Throttled += value;
            remove => _catalog.Throttled -= value;
        }

        public static string Architecture { get; } =
            (Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "AMD64").ToUpperInvariant();

        /// <summary>Tüm aygıtları katalogla karşılaştırır.</summary>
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
                    var size = r.Update?.Details.UpdateId == offer.UpdateId ? r.Update.SizeBytes : 0;
                    r.Update = new DriverUpdate { Details = details, OfferedByWindowsUpdate = true, SizeBytes = size };
                    r.Status = DeviceStatus.UpdateAvailable;
                }
            }
        }

        private async Task<DeviceResult> CheckAsync(InstalledDevice device, CancellationToken ct)
        {
            var result = new DeviceResult { Device = device };
            try
            {
                var searches = await Task.WhenAll(UpdateMatcher.SearchIds(device).Select(id => _catalog.SearchAsync(id, ct))).ConfigureAwait(false);
                var entries = searches.SelectMany(e => e).ToList();

                foreach (var entry in UpdateMatcher.Shortlist(device, entries, _build).Take(MaxDetailsPerDevice))
                {
                    var details = await _catalog.GetDetailsAsync(entry.UpdateId, ct).ConfigureAwait(false);
                    details.Version ??= entry.Version;
                    if (!UpdateMatcher.IsUpgrade(device, details, Architecture)) continue;
                    result.Update = new DriverUpdate { Details = details, SizeBytes = entry.SizeBytes };
                    result.Status = DeviceStatus.UpdateAvailable;
                    return result;
                }
                result.Status = entries.Count == 0 ? DeviceStatus.NotInCatalog : DeviceStatus.UpToDate;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                result.Status = DeviceStatus.Failed;
                result.Error = ex is TaskCanceledException ? L.T("Katalog zamanında yanıt vermedi.") : ex.Message;
            }
            return result;
        }

        public void Dispose() => _catalog.Dispose();
    }
}
