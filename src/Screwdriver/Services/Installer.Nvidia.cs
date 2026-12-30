using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed partial class Installer
    {
        /// <summary>İndirilen ve açılan paket, eski sürücünün yedeği (~3 GB) ve yeni sürücü için.</summary>
        private const long NvidiaSpace = 10L << 30;
        private const string NvidiaFolder = "Display.Driver";

        /// <summary>
        /// NVIDIA'nın paketini kendisi indirir, NVIDIA'nın imzasını doğrular, içinden yalnızca ekran sürücüsünü çıkarıp pnputil ile kurar.
        /// NVIDIA'nın kurulum programı çalıştırılmaz: "-s -n Display.Driver" ile bile HDMI/DisplayPort ses sürücüsünü kaldırıyor.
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

                Progress(id, 62, L.T("Ekran sürücüsü paketten çıkarılıyor…"), canCancel: true);
                await Tools.ExtractAsync(package, NvidiaFolder, work, ct).ConfigureAwait(false);
                File.Delete(package);
                var inf = FindInf(Path.Combine(work, NvidiaFolder), gpu) ?? throw new InvalidOperationException(L.T("Bu paket ekran kartınızı desteklemiyor."));

                if (createRestorePoint)
                {
                    Progress(id, 70, L.T("Geri yükleme noktası oluşturuluyor…"));
                    Warn(TryCreateRestorePoint());
                }

                Progress(id, 72, L.T("Eski sürücü yedekleniyor…"));
                Apply(id, null, before, d => d.InfName.Equals(gpu.InfName, StringComparison.OrdinalIgnoreCase), () =>
                {
                    Progress(id, 75, L.T("NVIDIA sürücüsü kuruluyor… Ekran birkaç kez kararabilir."));
                    return AddDriver($"\"{inf}\"");
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { Result(id, "cancelled", ""); }
            catch (Exception ex) { Result(id, "failed", ex.Message); }
            finally { Tools.TryDeleteFolder(work); }
        }

        public static void CheckSpace(long free)
        {
            if (free < NvidiaSpace) throw new InvalidOperationException(L.F($"Windows diskinde {NvidiaSpace >> 30} GB boş yer gerekiyor, {free >> 30} GB var."));
        }

        /// <summary>
        /// Pakette üreticilere özel onlarca .inf var. Kartı en özel kimliğiyle destekleyen seçilir; hepsi eklenseydi her biri
        /// sürücü deposunda gigabaytlarca yer kaplardı.
        /// </summary>
        public static string? FindInf(string folder, InstalledDevice gpu)
        {
            var files = Directory.GetFiles(folder, "*.inf").OrderBy(f => Path.GetFileName(f).Equals("nv_dispi.inf", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.OrdinalIgnoreCase).Select(f => (Path: f, Text: File.ReadAllText(f))).ToList();
            foreach (var id in gpu.RankedIds)
            {
                var pattern = new Regex(Regex.Escape(id) + @"(?![&\w])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                foreach (var file in files)
                    if (pattern.IsMatch(file.Text)) return file.Path;
            }
            return null;
        }
    }
}
