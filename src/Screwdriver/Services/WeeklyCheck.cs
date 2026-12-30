using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Son haftalık denetimin sonucu; arayüzde gösterilir.</summary>
    public sealed class CheckLog
    {
        public string At { get; set; } = "";
        public int Updates { get; set; }
        public string Error { get; set; } = "";
        /// <summary>Bildirilmiş bileşen güncellemeleri; aynısı her hafta yeniden bildirilmez.</summary>
        public List<string> Components { get; set; } = new List<string>();

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Screwdriver", "last-check.json");

        public static CheckLog? Load() => Json.Read<CheckLog>(FilePath);
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            Json.Write(FilePath, this);
        }
    }

    /// <summary>
    /// İsteğe bağlı haftalık denetim. Arka planda bekleyen bir şey yoktur: Görev Zamanlayıcı uygulamayı
    /// haftada bir penceresiz açar, uygulama tarar, gerekirse bildirim gösterir ve kapanır.
    /// </summary>
    public static class WeeklyCheck
    {
        public const string Verb = "--check";
        private const string TaskName = "ScrewdriverWeeklyCheck", OldTaskName = Migration.OldName + "WeeklyCheck";

        /// <returns>Sonraki denetim zamanı; denetim kapalıysa null.</returns>
        public static DateTime? NextRun() => ScheduledTask.NextRun(TaskName);
        public static bool IsEnabled => ScheduledTask.IsEnabled(TaskName);

        public static void Enable(Settings settings) =>
            ScheduledTask.Register(TaskName, (exe, sid) => TaskXml(exe, sid, DateTime.Now, (DayOfWeek)settings.CheckDay, settings.CheckHour));

        public static void Disable()
        {
            ScheduledTask.Delete(TaskName);
            if (!ScheduledTask.IsEnabled(AutoBackup.TaskName)) Notifier.Unregister();
        }

        /// <summary>Önceki adla kurulmuş görevi devralır; uygulama başka klasöre taşındıysa görevi yeni yerine yönlendirir.</summary>
        public static void FollowApp(Settings settings)
        {
            if (ScheduledTask.IsEnabled(OldTaskName)) Enable(settings);
            if (ScheduledTask.Exists(OldTaskName))
            {
                ScheduledTask.Delete(OldTaskName);
                Notifier.UnregisterOldName();
            }
            if (ScheduledTask.IsOrphaned(TaskName)) Enable(settings);
        }

        /// <summary>Görev Zamanlayıcı'nın çalıştırdığı kısım. Yeni sürücü yoksa sessizce biter.</summary>
        public static async Task<int> RunAsync()
        {
            var log = new CheckLog { At = DateTime.Now.ToString("s") };
            try
            {
                using var service = new ScanService();
                var results = await service.ScanAsync(null, CancellationToken.None);
                await service.CompleteAsync(results, () => { }, CancellationToken.None); // Bekleyen kimse yok; sınırda sabırla beklenir.
                try { await service.ApplyWindowsUpdateAsync(results, CancellationToken.None); }
                catch (Exception) { /* Katalog sonuçları tek başına da yeterli. */ }

                ChangeTracker.Update(results.Select(r => r.Device).ToList(), History.Load());

                var settings = Settings.Load();
                var names = Pending(results, settings.IgnoredUpdateIds, settings.PinnedDevices).ToList();
                if (settings.CheckNvidia && FindNvidia(results) is { } gpu && !UpdateFilter.IsPinned(gpu, settings.PinnedDevices))
                {
                    try
                    {
                        var release = await NvidiaSource.GetLatestAsync(gpu.Name, CancellationToken.None);
                        if (release != null && NvidiaSource.IsNewer(release, gpu.DriverVersion) && !settings.IgnoredUpdateIds.Contains(NvidiaSource.KeyOf(release.Version)))
                            names.Add($"{gpu.Name} {release.Version}");
                    }
                    catch (Exception) { /* NVIDIA'ya ulaşılamaması diğer sonuçları etkilemez. */ }
                }
                var announced = CheckLog.Load()?.Components ?? new List<string>();
                var components = settings.CheckComponents ? await FindComponentsAsync() : new List<string>();
                log.Components = components ?? announced; // Denetlenemediyse bildirilmiş olanlar unutulmaz.
                log.Updates = names.Count + log.Components.Count;
                names.AddRange(log.Components.Except(announced));
                var failed = results.Count(r => r.Status == DeviceStatus.Failed);
                if (failed > 0) log.Error = $"{failed} devices could not be reached";
                if (names.Count > 0) Notifier.Show(Title(names), Body(names));
            }
            catch (Exception ex) { log.Error = ex.Message; }
            log.Save();
            return log.Error.Length == 0 ? 0 : 1;
        }

        /// <returns>Güncellenebilecek .NET ve Visual C++ sürümleri; sorulamadıysa null.</returns>
        private static async Task<List<string>?> FindComponentsAsync()
        {
            try
            {
                var installed = ComponentSource.Detect();
                ComponentRules.Apply(installed, await ComponentSource.GetLatestAsync(CancellationToken.None), DateTime.Today);
                return ComponentNames(installed);
            }
            catch (Exception) { return null; }
        }

        /// <summary>Aynı bileşenin x64 ve x86'sı bir kez sayılır.</summary>
        public static List<string> ComponentNames(IEnumerable<InstalledComponent> components) =>
            components.Where(c => c.State == ComponentState.UpdateAvailable).Select(c => $"{c.Name} {c.Latest}").Distinct().ToList();

        public static InstalledDevice? FindNvidia(IEnumerable<DeviceResult> results) => NvidiaSource.FindGpu(results.Select(r => r.Device));

        /// <summary>Gösterilecek güncellemelerin aygıt adları; aynı paketi kullanan aygıtlar bir kez sayılır.</summary>
        public static IReadOnlyList<string> Pending(IEnumerable<DeviceResult> results, ICollection<string> ignored, ICollection<string> pinned) =>
            UpdateFilter.Visible(results, ignored, pinned).Select(g => g.First().Device.Name).OrderBy(n => n).ToList();

        public static string Title(IReadOnlyList<string> names) => names.Count == 1 ? L.T("Yeni bir güncelleme var") : L.F($"{names.Count} yeni güncelleme var");

        public static string Body(IReadOnlyList<string> names) =>
            string.Join(", ", names.Take(3)) + (names.Count > 3 ? L.F($" ve {names.Count - 3} tane daha") : "") + L.T(". Görmek için tıklayın.");

        /// <summary>Seçilen gün ve saatte; bilgisayar o sırada kapalıysa açıldıktan sonra. Yönetici yetkisi kullanmaz.</summary>
        public static XElement TaskXml(string exe, string sid, DateTime now, DayOfWeek day, int hour)
        {
            var first = now.Date.AddDays(((int)day - (int)now.DayOfWeek + 7) % 7).AddHours(hour);
            if (first <= now) first = first.AddDays(7);
            return ScheduledTask.Xml(exe, sid, L.T("Haftada bir yeni sürücü olup olmadığına bakar. Screwdriver uygulamasından kapatılabilir."), first,
                ScheduledTask.E("ScheduleByWeek", ScheduledTask.E("DaysOfWeek", ScheduledTask.E(day.ToString())), ScheduledTask.E("WeeksInterval", 1)), Verb, needsNetwork: true, "PT30M");
        }
    }
}
