using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Son otomatik yedeklemenin sonucu; arayüzde gösterilir.</summary>
    public sealed class AutoBackupLog
    {
        public string At { get; set; } = "";
        /// <summary>created, unchanged veya failed.</summary>
        public string Outcome { get; set; } = "";
        /// <summary>En yeni yedeğin klasörü.</summary>
        public string Folder { get; set; } = "";
        public string Error { get; set; } = "";

        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Screwdriver", "auto-backup.json");

        public static AutoBackupLog? Load() => Json.Read<AutoBackupLog>(FilePath);
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            Json.Write(FilePath, this);
        }
    }

    /// <summary>
    /// İsteğe bağlı aylık yedek. Ekran kartı sürücüsü yüzünden bir yedek gigabaytlarca yer kapladığı için sürücüler değişmediyse
    /// yenisi alınmaz ve yalnızca bu görevin aldığı son iki yedek tutulur; elle alınanlara dokunulmaz.
    /// </summary>
    public static class AutoBackup
    {
        public const string Verb = "--backup";
        public const string TaskName = "ScrewdriverAutoBackup";
        private const int Keep = 2;

        /// <summary>Ayar dosyası silinmişse görev kurulu kalır ama nereye yedekleneceği bilinmez.</summary>
        public static bool HasFolder(Settings settings) => Tools.Root(settings.AutoBackupFolder).Length > 0;

        public static void Enable() => ScheduledTask.Register(TaskName, (exe, sid) => TaskXml(exe, sid, DateTime.Now));

        public static void Disable()
        {
            ScheduledTask.Delete(TaskName);
            if (!WeeklyCheck.IsEnabled) Notifier.Unregister();
        }

        /// <summary>Uygulama başka klasöre taşındıysa görevi yeni yerine yönlendirir.</summary>
        public static void FollowApp()
        {
            if (ScheduledTask.IsOrphaned(TaskName)) Enable();
        }

        /// <summary>Her ayın ilk günü öğlen.</summary>
        public static XElement TaskXml(string exe, string sid, DateTime now)
        {
            var first = new DateTime(now.Year, now.Month, 1, 12, 0, 0).AddMonths(1);
            var months = Enumerable.Range(1, 12).Select(m => ScheduledTask.E(CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)));
            return ScheduledTask.Xml(exe, sid, L.T("Ayda bir sürücüleri yedekler. Screwdriver uygulamasından kapatılabilir."), first,
                ScheduledTask.E("ScheduleByMonth", ScheduledTask.E("DaysOfMonth", ScheduledTask.E("Day", 1)), ScheduledTask.E("Months", months)), Verb, needsNetwork: false, "PT2H");
        }

        /// <summary>Görev Zamanlayıcı'nın çalıştırdığı kısım. Yalnızca yedek alınamazsa bildirim gösterir.</summary>
        public static async Task<int> RunAsync()
        {
            var parent = Settings.Load().AutoBackupFolder;
            if (parent.Length == 0) return 0;
            var log = await RunAsync(parent, AutoBackupLog.Load()?.Folder ?? "").ConfigureAwait(false);
            log.Save();
            if (log.Outcome != "failed") return 0;
            try { Notifier.Show(L.T("Otomatik yedek alınamadı"), log.Error); }
            catch (Exception) { /* Sonuç uygulamada da görünür. */ }
            return 1;
        }

        public static async Task<AutoBackupLog> RunAsync(string parent, string lastFolder)
        {
            var log = new AutoBackupLog { At = DateTime.Now.ToString("s"), Folder = lastFolder };
            try
            {
                if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(L.F($"Yedek klasörüne ulaşılamıyor: {parent}. Disk takılı değilse takın."));
                var packages = await BackupService.GetPackagesAsync(CancellationToken.None).ConfigureAwait(false);
                if (Newest(parent) is { } newest && IsSame(newest.Folder, newest.Manifest, packages))
                {
                    (log.Outcome, log.Folder) = ("unchanged", newest.Folder);
                    return log;
                }
                var result = await BackupService.CreateAsync(parent, new Progress<(double, string)>(), CancellationToken.None, automatic: true).ConfigureAwait(false);
                (log.Outcome, log.Folder) = ("created", result.Folder);
                Prune(parent);
            }
            catch (Exception ex) { (log.Outcome, log.Error) = ("failed", ex.Message); }
            return log;
        }

        /// <summary>Klasördeki, bu bilgisayara ait tamamlanmış yedekler; yeniden eskiye.</summary>
        public static IReadOnlyList<(string Folder, BackupManifest Manifest)> Find(string parent)
        {
            try
            {
                return Directory.GetDirectories(parent, "DriverBackup_*").Select(f => (Folder: f, Manifest: BackupService.Load(f)))
                    .Where(b => b.Manifest != null && b.Manifest.Board == BackupService.Board).Select(b => (b.Folder, b.Manifest!))
                    .OrderByDescending(b => b.Item2.CreatedAt, StringComparer.Ordinal).ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { return Array.Empty<(string, BackupManifest)>(); }
        }

        private static (string Folder, BackupManifest Manifest)? Newest(string parent) => Find(parent) is { Count: > 0 } found ? found[0] : null;

        /// <summary>Yedekte bugünkü paketlerin aynısı var mı ve dosyaları yerinde mi?</summary>
        public static bool IsSame(string folder, BackupManifest manifest, IReadOnlyList<DriverPackage> packages)
        {
            var saved = new HashSet<string>(manifest.Packages.Select(p => $"{p.Inf} {p.Version}"), StringComparer.OrdinalIgnoreCase);
            return saved.SetEquals(packages.Select(p => $"{p.OriginalName} {p.Version}")) && manifest.Packages.All(p => File.Exists(BackupService.InfPath(folder, p)));
        }

        /// <summary>Bu görevin aldığı eski yedekleri siler. İçine başka bir dosya konmuş klasöre dokunulmaz.</summary>
        public static void Prune(string parent)
        {
            foreach (var (folder, manifest) in Find(parent).Where(b => b.Manifest.Automatic).Skip(Keep))
                if (HasOnlyBackup(folder, manifest)) Tools.TryDeleteFolder(folder);
        }

        private static bool HasOnlyBackup(string folder, BackupManifest manifest)
        {
            var exe = Path.GetFileName(Assembly.GetExecutingAssembly().Location);
            var known = new HashSet<string>(manifest.Packages.Select(p => p.Folder).Concat(new[] { "backup.json", exe, exe + ".config", "Screwdriver.exe", "Screwdriver.exe.config" }), StringComparer.OrdinalIgnoreCase);
            return Directory.EnumerateFileSystemEntries(folder).All(e => known.Contains(Path.GetFileName(e)));
        }
    }
}
