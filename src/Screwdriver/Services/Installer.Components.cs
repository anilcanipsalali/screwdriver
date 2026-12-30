using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed partial class Installer
    {
        private static readonly TimeSpan ComponentTimeout = TimeSpan.FromMinutes(20);

        /// <summary>
        /// Kurulu .NET ve Visual C++ bileşenlerini Microsoft'un kendi kurulum dosyalarıyla günceller. Arayüzden yalnızca kimlik
        /// alınır; neyin kurulacağı burada yeniden belirlenir ve kurulu olmayan hiçbir şey eklenmez.
        /// </summary>
        public async Task InstallComponentsAsync(IReadOnlyList<string> ids, bool createRestorePoint)
        {
            var work = CreateWorkFolder();
            var keepFolder = false;
            try
            {
                Progress("", 0, L.T("Son sürümler Microsoft'a soruluyor…"));
                var installed = ComponentSource.Detect();
                ComponentRules.Apply(installed, await ComponentSource.GetLatestAsync(CancellationToken.None, useCache: false).ConfigureAwait(false), DateTime.Today);

                var ready = new List<(InstalledComponent Component, List<string> Files)>();
                using (var http = ComponentSource.Client())
                    for (var i = 0; i < ids.Count; i++)
                    {
                        var component = installed.FirstOrDefault(c => c.Id == ids[i]);
                        if (component?.State != ComponentState.UpdateAvailable) { Result(ids[i], "unchanged", L.T("Zaten güncel.")); continue; }
                        try { ready.Add((component, await DownloadComponentAsync(http, component, work, i, ids.Count).ConfigureAwait(false))); }
                        catch (Exception ex) { Result(ids[i], "failed", L.T("İndirilemedi: ") + ex.Message); }
                    }
                if (ready.Count == 0) return;

                if (createRestorePoint)
                {
                    Progress("", 55, L.T("Geri yükleme noktası oluşturuluyor…"));
                    Warn(TryCreateRestorePoint(L.T(" Kuruluma devam edildi.")));
                }

                for (var i = 0; i < ready.Count; i++)
                {
                    var (component, files) = ready[i];
                    Progress(component.Id, 60 + 40 * i / ready.Count, L.F($"Kuruluyor: {component.Name} {component.Latest} ({component.Architecture})"));
                    var reboot = false;
                    string? error = null;
                    foreach (var file in files)
                    {
                        if (RunSetup(file, work) is { } code) (reboot, error) = (reboot || NeedsReboot(code), SetupError(code));
                        else (keepFolder, error) = (true, L.T("Kurulum 20 dakikada bitmedi. Bilgisayarı yeniden başlatıp yeniden tarayın."));
                        if (error != null) break;
                    }
                    // Çıkış koduna değil, kurulu sürüme bakılır.
                    var now = ComponentSource.Detect().FirstOrDefault(c => c.Id == component.Id);
                    var updated = now != null && now.Version >= component.Latest;
                    _send(new WorkerMessage
                    {
                        Kind = "result", UpdateId = component.Id, RebootRequired = reboot, Version = now?.Version.ToString() ?? "",
                        Outcome = updated ? "installed" : "failed", Text = updated ? "" : error ?? L.T("Kurulum bitti ama sürüm değişmedi."),
                    });
                    if (keepFolder) break; // Süren bir kurulumun üstüne yenisi başlatılmaz.
                }
            }
            finally { if (!keepFolder) Tools.TryDeleteFolder(work); }
        }

        private async Task<List<string>> DownloadComponentAsync(System.Net.Http.HttpClient http, InstalledComponent component, string work, int index, int total)
        {
            var files = new List<string>();
            foreach (var package in await ComponentSource.GetPackagesAsync(http, component).ConfigureAwait(false))
            {
                var file = Path.Combine(work, $"{index}-{files.Count}.exe");
                var last = -1;
                await Downloader.DownloadAsync(http, new Uri(package.Url), file, (done, length) =>
                {
                    var percent = length > 0 ? (int)(100 * done / length) : 0;
                    if (percent == last) return;
                    last = percent;
                    Progress(component.Id, (50 * index + percent / 2) / total, L.F($"İndiriliyor: {component.Name} {component.Latest} (%{percent})"));
                }, CancellationToken.None).ConfigureAwait(false);
                if (package.Sha512.Length > 0 && Sha512(file) != package.Sha512) throw new InvalidDataException(L.T("İndirilen dosyanın özeti Microsoft'un verdiğiyle eşleşmiyor."));
                if (!Signature.IsSignedBy(file, "Microsoft Corporation")) throw new InvalidDataException(L.T("İndirilen dosya Microsoft tarafından imzalanmamış ya da bozuk; kurulmadı."));
                files.Add(file);
            }
            return files;
        }

        private static string Sha512(string file)
        {
            using var sha = SHA512.Create();
            using var stream = File.OpenRead(file);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        /// <returns>Çıkış kodu; süre dolduysa null. Yarım kalmış kurulum daha kötü olduğu için süreç kapatılmaz.</returns>
        private static int? RunSetup(string file, string work)
        {
            var start = new ProcessStartInfo(file, "/install /quiet /norestart") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = work };
            // Kurulum kendini TEMP'e açar; başka programların değiştirememesi için yalnızca yöneticilere açık klasöre yönlendirilir.
            start.EnvironmentVariables["TEMP"] = start.EnvironmentVariables["TMP"] = work;
            using var process = Process.Start(start)!;
            return process.WaitForExit((int)ComponentTimeout.TotalMilliseconds) ? process.ExitCode : null;
        }

        public static bool NeedsReboot(int code) => code is 3010 or 1641;

        /// <summary>Windows Installer çıkış kodlarını okur; başarılıysa null. 1638: aynısı ya da daha yenisi zaten kurulu.</summary>
        public static string? SetupError(int code) => code == 0 || NeedsReboot(code) ? null
            : code == 1618 ? L.T("Windows'ta başka bir kurulum sürüyor. O bitince yeniden deneyin.")
            : L.F($"{new Win32Exception(code).Message} (kurulum hatası {code})");
    }
}
