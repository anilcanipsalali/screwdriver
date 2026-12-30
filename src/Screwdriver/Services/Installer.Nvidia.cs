using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed partial class Installer
    {
        /// <summary>İndirilen ve açılan paket, eski sürücünün yedeği (~3 GB) ve yeni sürücü için.</summary>
        private const long NvidiaSpace = 10L << 30;
        private bool _nvidiaStillRunning;
        private static readonly TimeSpan NvidiaTimeout = TimeSpan.FromMinutes(30);

        /// <summary>
        /// NVIDIA'nın paketini kendisi indirir, NVIDIA'nın imzasını doğrular ve yalnızca ekran sürücüsünü kurdurur.
        /// </summary>
        /// <param name="version">Kullanıcının onayladığı sürüm; NVIDIA bu arada başkasını yayımladıysa kurulmaz.</param>
        /// <param name="ct">Yalnızca kurulum başlayana kadar dikkate alınır.</param>
        public async Task InstallNvidiaAsync(string version, bool createRestorePoint, CancellationToken ct)
        {
            var id = NvidiaSource.KeyOf(version);
            var work = CreateWorkFolder();
            try
            {
                Progress(id, 0, L.T("Paket bilgisi alınıyor…"), canCancel: true);
                var before = Snapshot();
                var gpu = NvidiaSource.FindGpu(before.Values) ?? throw new InvalidOperationException(L.T("NVIDIA ekran kartı bulunamadı."));
                // Kullanıcının önbelleğini başka programlar değiştirebilir; yönetici süreci ona güvenmez.
                var release = await NvidiaSource.GetLatestAsync(gpu.Name, ct, useCache: false).ConfigureAwait(false);
                if (release == null || release.DownloadUrl.Length == 0) throw new InvalidOperationException(L.T("NVIDIA indirme adresini vermedi."));
                if (release.Version != version) throw new InvalidOperationException(L.F($"NVIDIA bu arada {release.Version} sürümünü yayımladı. Yeniden tarayıp tekrar deneyin."));
                CheckSpace(new DriveInfo(Path.GetPathRoot(work)!).AvailableFreeSpace);

                var package = Path.Combine(work, "nvidia.exe");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Screwdriver/1.0");
                    var last = -1;
                    await Downloader.DownloadAsync(http, new Uri(release.DownloadUrl), package, (done, total) =>
                    {
                        var percent = total > 0 ? (int)(100 * done / total) : 0;
                        if (percent == last) return;
                        last = percent;
                        Progress(id, percent * 6 / 10, L.F($"NVIDIA {version} indiriliyor… %{percent}"), canCancel: true);
                    }, ct).ConfigureAwait(false);
                }
                Progress(id, 60, L.T("NVIDIA'nın imzası doğrulanıyor…"), canCancel: true);
                if (!Signature.IsSignedBy(package, "NVIDIA Corporation")) throw new InvalidOperationException(L.T("İndirilen dosya NVIDIA tarafından imzalanmamış ya da bozuk; kurulmadı."));
                ct.ThrowIfCancellationRequested();

                if (createRestorePoint)
                {
                    Progress(id, 62, L.T("Geri yükleme noktası oluşturuluyor…"));
                    Warn(TryCreateRestorePoint());
                }

                Progress(id, 65, L.T("Eski sürücü yedekleniyor…"));
                Apply(id, null, before, d => d.InfName.Equals(gpu.InfName, StringComparison.OrdinalIgnoreCase), () =>
                {
                    Progress(id, 75, L.T("NVIDIA sürücüsü kuruluyor… Ekran birkaç kez kararabilir."));
                    return RunNvidia(package, work);
                }, L.T("NVIDIA kurulumu bitti ama ekran kartının sürücüsü değişmedi."));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { Result(id, "cancelled", ""); }
            catch (Exception ex) { Result(id, "failed", ex.Message); }
            finally { if (!_nvidiaStillRunning) Tools.TryDeleteFolder(work); }
        }

        public static void CheckSpace(long free)
        {
            if (free < NvidiaSpace) throw new InvalidOperationException(L.F($"Windows diskinde {NvidiaSpace >> 30} GB boş yer gerekiyor, {free >> 30} GB var."));
        }

        private Applied RunNvidia(string package, string work)
        {
            // Paket kendini TEMP'e açıyor; başka programların değiştirememesi için yalnızca yöneticilere açık klasöre yönlendirilir.
            var start = new ProcessStartInfo(package, "-s -n Display.Driver") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = work };
            start.EnvironmentVariables["TEMP"] = start.EnvironmentVariables["TMP"] = work;
            using var process = Process.Start(start)!;
            // Yarım kalmış kurulum daha kötü olduğu için süre dolsa da kapatılmaz.
            if (!process.WaitForExit((int)NvidiaTimeout.TotalMilliseconds))
            {
                _nvidiaStillRunning = true;
                return new Applied(false, false, null, L.T("NVIDIA kurulumu 30 dakikada bitmedi. Bilgisayarı yeniden başlatıp yeniden tarayın."));
            }
            return ReadNvidiaExit(process.ExitCode);
        }

        /// <summary>NVIDIA'nın belgesine göre 0 başarı, 1 yeniden başlatma gerekiyor; diğerleri hatadır.</summary>
        public static Applied ReadNvidiaExit(int code) =>
            new Applied(code == 1, code == 0, null, code is 0 or 1 ? null : L.F($"NVIDIA kurulumu tamamlanamadı (kod 0x{code:X})."));
    }
}
