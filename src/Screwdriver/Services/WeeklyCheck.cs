using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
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
        private const int CreateOrUpdate = 6, InteractiveToken = 3;
        private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        /// <returns>Sonraki denetim zamanı; denetim kapalıysa null.</returns>
        public static DateTime? NextRun() => Find(TaskName) is { } task && (bool)task.Enabled ? (DateTime)task.NextRunTime : null;

        public static void Enable(Settings settings)
        {
            var sid = WindowsIdentity.GetCurrent().User!.Value;
            // Uygulama yönetici olarak açılmışken kurulsa bile kullanıcı görevi sonradan izinsiz kapatabilsin.
            var access = $"D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FA;;;{sid})";
            Folder().RegisterTask(TaskName, TaskXml(Assembly.GetExecutingAssembly().Location, sid, DateTime.Now, (DayOfWeek)settings.CheckDay, settings.CheckHour).ToString(),
                CreateOrUpdate, null, null, InteractiveToken, access);
        }

        public static void Disable()
        {
            if (Find(TaskName) != null) Folder().DeleteTask(TaskName, 0);
            Notifier.Unregister();
        }

        /// <summary>Önceki adla kurulmuş görevi devralır; uygulama başka klasöre taşındıysa görevi yeni yerine yönlendirir.</summary>
        public static void FollowApp(Settings settings)
        {
            if (Find(OldTaskName) is { } old)
            {
                if ((bool)old.Enabled) Enable(settings);
                Folder().DeleteTask(OldTaskName, 0);
                Notifier.UnregisterOldName();
            }
            if (Find(TaskName) is not { } task) return;
            var command = XDocument.Parse((string)task.Xml).Descendants(Ns + "Command").FirstOrDefault()?.Value ?? "";
            if (!File.Exists(command.Trim('"'))) Enable(settings);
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
                var names = Pending(results, settings.IgnoredUpdateIds).ToList();
                if (settings.CheckNvidia && FindNvidia(results) is { } gpu)
                {
                    try
                    {
                        var release = await NvidiaSource.GetLatestAsync(gpu.Name, CancellationToken.None);
                        if (release != null && NvidiaSource.IsNewer(release, gpu.DriverVersion) && !settings.IgnoredUpdateIds.Contains("nvidia-" + release.Version))
                            names.Add($"{gpu.Name} {release.Version}");
                    }
                    catch (Exception) { /* NVIDIA'ya ulaşılamaması diğer sonuçları etkilemez. */ }
                }
                log.Updates = names.Count;
                var failed = results.Count(r => r.Status == DeviceStatus.Failed);
                if (failed > 0) log.Error = $"{failed} devices could not be reached";
                if (names.Count > 0) Notifier.Show(Title(names), Body(names));
            }
            catch (Exception ex) { log.Error = ex.Message; }
            log.Save();
            return log.Error.Length == 0 ? 0 : 1;
        }

        public static InstalledDevice? FindNvidia(IEnumerable<DeviceResult> results) => results.Select(r => r.Device)
            .FirstOrDefault(d => d.HasDriver && d.DeviceClass.Equals("Display", StringComparison.OrdinalIgnoreCase) && d.InstanceId.IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>Yoksayılmamış güncellemelerin aygıt adları; aynı paketi kullanan aygıtlar bir kez sayılır.</summary>
        public static IReadOnlyList<string> Pending(IEnumerable<DeviceResult> results, ICollection<string> ignored) => results
            .Where(r => r.Status == DeviceStatus.UpdateAvailable && r.Update != null && !ignored.Contains(r.Update.Details.UpdateId))
            .GroupBy(r => r.Update!.Details.UpdateId).Select(g => g.First().Device.Name).OrderBy(n => n).ToList();

        public static string Title(IReadOnlyList<string> names) => names.Count == 1 ? L.T("Yeni bir sürücü var") : L.F($"{names.Count} yeni sürücü var");

        public static string Body(IReadOnlyList<string> names) =>
            string.Join(", ", names.Take(3)) + (names.Count > 3 ? L.F($" ve {names.Count - 3} aygıt daha") : "") + L.T(". Görmek için tıklayın.");

        /// <summary>Seçilen gün ve saatte; bilgisayar o sırada kapalıysa açıldıktan sonra. Yönetici yetkisi kullanmaz.</summary>
        public static XElement TaskXml(string exe, string sid, DateTime now, DayOfWeek day, int hour)
        {
            var first = now.Date.AddDays(((int)day - (int)now.DayOfWeek + 7) % 7).AddHours(hour);
            if (first <= now) first = first.AddDays(7);
            XElement E(string name, params object[] content) => new XElement(Ns + name, content);
            return E("Task", new XAttribute("version", "1.2"),
                E("RegistrationInfo", E("Description", L.T("Haftada bir yeni sürücü olup olmadığına bakar. Screwdriver uygulamasından kapatılabilir."))),
                E("Triggers", E("CalendarTrigger", E("StartBoundary", first.ToString("s")), E("Enabled", true),
                    E("ScheduleByWeek", E("DaysOfWeek", E(day.ToString())), E("WeeksInterval", 1)))),
                E("Principals", E("Principal", new XAttribute("id", "Author"), E("UserId", sid), E("LogonType", "InteractiveToken"), E("RunLevel", "LeastPrivilege"))),
                E("Settings", E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", false), E("StopIfGoingOnBatteries", false),
                    E("StartWhenAvailable", true), E("RunOnlyIfNetworkAvailable", true), E("ExecutionTimeLimit", "PT30M")),
                E("Actions", new XAttribute("Context", "Author"), E("Exec", E("Command", $"\"{exe}\""), E("Arguments", Verb))));
        }

        private static dynamic Folder()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
            service.Connect();
            return service.GetFolder("\\");
        }

        private static dynamic? Find(string name)
        {
            try { return Folder().GetTask(name); }
            catch (FileNotFoundException) { return null; }
        }
    }
}
