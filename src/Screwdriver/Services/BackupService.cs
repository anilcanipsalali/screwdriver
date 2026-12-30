using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Screwdriver.Core;
using Microsoft.Win32;

namespace Screwdriver.Services
{
    public sealed class BackupResult
    {
        public string Folder { get; set; } = "";
        /// <summary>Sıkıştırıldıktan sonra diskte kapladığı yer.</summary>
        public long DiskBytes { get; set; }
        public BackupManifest Manifest { get; set; } = new BackupManifest();
        public List<(DriverPackage Package, string Error)> Failures { get; } = new List<(DriverPackage, string)>();
    }

    /// <summary>Üretici sürücülerini kullanıcının seçtiği klasöre çıkarır. Yönetici izni gerekmez.</summary>
    public static class BackupService
    {
        // Oluşturulan dosyaların adı ve içeriği arayüz dilinden bağımsız, İngilizcedir.
        private const string ManifestName = "backup.json";
        /// <summary>1.3.1'den önceki yedeklerdeki adı; o yedekler de okunur.</summary>
        private const string OldManifestName = "yedek.json";
        private const int MaxPath = 259; // pnputil daha uzun yolları "veri geçersiz" diyerek reddeder.

        /// <summary>Yedeğe girecek paketler, boyutlarıyla.</summary>
        public static async Task<IReadOnlyList<DriverPackage>> GetPackagesAsync(CancellationToken ct) =>
            DriverPackage.ForBackup(await GetStoreAsync(ct).ConfigureAwait(false));

        /// <summary>Depodaki tüm üretici paketleri, boyutlarıyla.</summary>
        public static async Task<IReadOnlyList<DriverPackage>> GetStoreAsync(CancellationToken ct)
        {
            var file = Path.Combine(Path.GetTempPath(), "Screwdriver-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var (code, _) = await Tools.RunAsync("pnputil.exe", $"/enum-drivers /devices /format xml /output-file \"{file}\"", ct).ConfigureAwait(false);
                if (code != 0 || !File.Exists(file)) throw new InvalidOperationException(L.T("Windows'un bu sürümü sürücü listesini gereken biçimde vermiyor."));
                var packages = DriverPackage.Parse(XDocument.Load(file));
                foreach (var p in packages) ReadStore(p);
                return packages;
            }
            finally { File.Delete(file); }
        }

        public static async Task<BackupResult> CreateAsync(string parent, IProgress<(double Percent, string Text)> progress, CancellationToken ct, bool automatic = false)
        {
            var packages = await GetPackagesAsync(ct).ConfigureAwait(false);
            if (packages.Count == 0) throw new InvalidOperationException(L.T("Yedeklenecek üretici sürücüsü bulunamadı."));
            var total = Math.Max(1, packages.Sum(p => p.SizeBytes));
            CheckFreeSpace(parent, total);

            var now = DateTime.Now;
            var folder = Path.Combine(parent, $"DriverBackup_{now:yyyy-MM-dd_HHmmss}");
            var excess = packages.Max(p => folder.Length + p.FolderName.Length + p.LongestPath + 2) - MaxPath;
            if (excess > 0) throw new IOException(L.F($"Seçilen klasörün yolu çok uzun. En az {excess} karakter daha kısa bir yol seçin, örneğin doğrudan diskin kökünü."));

            var result = new BackupResult
            {
                Folder = folder,
                Manifest = { CreatedAt = now.ToString("s"), Computer = Environment.MachineName, Board = Board, Automatic = automatic },
            };
            Directory.CreateDirectory(folder);
            var completed = false;
            try
            {
                long done = 0;
                for (var i = 0; i < packages.Count; i++)
                {
                    var p = packages[i];
                    var text = L.F($"Yedekleniyor ({i + 1} / {packages.Count}): {DisplayName(p)}");
                    var target = Path.Combine(folder, p.FolderName);
                    var export = ExportAsync(p.InfName, target, ct);
                    do progress.Report((100.0 * Math.Min(total, done + Tools.FolderSize(target)) / total, text));
                    while (await Task.WhenAny(export, Task.Delay(400)).ConfigureAwait(false) != export);

                    var error = await export.ConfigureAwait(false);
                    if (error == null && !File.Exists(Path.Combine(target, p.OriginalName))) error = L.T("Dışa aktarılan pakette .inf dosyası yok.");
                    if (error != null)
                    {
                        Tools.TryDeleteFolder(target);
                        result.Failures.Add((p, error));
                    }
                    else
                    {
                        result.Manifest.SizeBytes += Tools.FolderSize(target);
                        result.Manifest.Packages.Add(new BackupItem
                        {
                            Folder = Path.GetFileName(target), Inf = p.OriginalName, Name = NeutralName(p),
                            DeviceClass = p.DeviceClass, Provider = p.Provider, Version = p.Version?.ToString() ?? "",
                            Files = BackupVerifier.Describe(target, ct),
                        });
                    }
                    done += p.SizeBytes;
                }
                if (result.Manifest.Packages.Count == 0) throw new IOException(L.T("Hiçbir sürücü yedeklenemedi: ") + result.Failures[0].Error);

                CopyApp(folder);
                Json.Write(Path.Combine(folder, ManifestName), result.Manifest);
                completed = true;
                progress.Report((100, L.T("Yedek sıkıştırılıyor…")));
                // Yedek bu noktada tamdır; sıkıştırma iptal edilirse yalnızca daha çok yer kaplar.
                try { await Tools.CompressAsync(folder, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                result.DiskBytes = Tools.DiskSize(folder);
                return result;
            }
            finally { if (!completed) Tools.TryDeleteFolder(folder); }
        }

        /// <returns>Klasörde bu uygulamanın tamamlanmış yedeği yoksa null.</returns>
        public static BackupManifest? Load(string folder)
        {
            var manifest = Json.Read<BackupManifest>(Path.Combine(folder, ManifestName)) ?? Json.Read<BackupManifest>(Path.Combine(folder, OldManifestName));
            return manifest?.Packages == null || manifest.Packages.Count == 0 ? null : manifest;
        }

        /// <summary>Yedekteki paketin .inf yolu; yedek kaydı klasörün dışını gösteremez.</summary>
        public static string InfPath(string folder, BackupItem item)
        {
            if (new[] { item.Folder, item.Inf }.Any(n => n.Trim('.', ' ').Length == 0 || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                || !item.Inf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(L.T("Yedek dosyası bozuk: ") + item.Folder);
            return Path.Combine(folder, item.Folder, item.Inf);
        }

        /// <returns>Hata varsa açıklaması, yoksa null.</returns>
        public static async Task<string?> ExportAsync(string infName, string target, CancellationToken ct)
        {
            Directory.CreateDirectory(target);
            var (code, _) = await Tools.RunAsync("pnputil.exe", $"/export-driver {infName} \"{target}\"", ct).ConfigureAwait(false);
            return code == 0 ? null : Tools.PnpError(code);
        }

        /// <summary>Anakart modeli; yedeğin bu bilgisayara ait olup olmadığını anlamak için.</summary>
        public static string Board { get; } =
            (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardProduct", "") as string ?? "").Trim();

        /// <summary>Yedek kaydına yazılan ad; yedek başka dildeki bir uygulamayla da açılabilir.</summary>
        public static string NeutralName(DriverPackage p) => p.Devices.Count > 1 ? $"{p.Devices[0]} (+{p.Devices.Count - 1})" : DisplayName(p);

        public static string DisplayName(DriverPackage p) => p.Devices.Count switch
        {
            0 => p.OriginalName,
            1 => p.Devices[0],
            _ => L.F($"{p.Devices[0]}  (+{p.Devices.Count - 1} aygıt)"),
        };

        /// <summary>Format sonrasında internet olmadan da geri yüklenebilsin.</summary>
        private static void CopyApp(string folder)
        {
            var exe = Assembly.GetExecutingAssembly().Location;
            foreach (var file in new[] { exe, exe + ".config" }.Where(File.Exists))
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        private static void CheckFreeSpace(string parent, long needed)
        {
            var root = Path.GetPathRoot(Path.GetFullPath(parent));
            if (root.StartsWith(@"\\", StringComparison.Ordinal)) return; // Ağ paylaşımının boş alanı önceden bilinmez.
            var free = new DriveInfo(root).AvailableFreeSpace;
            needed += needed / 20;
            if (free < needed) throw new IOException(L.F($"{root} sürücüsünde yeterli yer yok: yaklaşık {needed / 1e9:0.#} GB gerekiyor, {free / 1e9:0.#} GB boş."));
        }

        private static void ReadStore(DriverPackage p)
        {
            var inf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", p.InfName);
            var path = new StringBuilder(1024);
            if (!SetupGetInfDriverStoreLocationW(inf, IntPtr.Zero, null, path, (uint)path.Capacity, out _)) return;
            var folder = new DirectoryInfo(Path.GetDirectoryName(path.ToString())!);
            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                p.SizeBytes += file.Length;
                p.LongestPath = Math.Max(p.LongestPath, file.FullName.Length - folder.FullName.Length - 1);
            }
        }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupGetInfDriverStoreLocationW(string file, IntPtr platform, string? locale, StringBuilder path, uint size, out uint required);
    }
}
