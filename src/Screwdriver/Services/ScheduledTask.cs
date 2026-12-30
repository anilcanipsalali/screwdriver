using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Xml.Linq;

namespace Screwdriver.Services
{
    /// <summary>Uygulamayı belirli zamanlarda penceresiz açan Görev Zamanlayıcı kayıtları. Yönetici yetkisi kullanmaz.</summary>
    public static class ScheduledTask
    {
        private const int CreateOrUpdate = 6, InteractiveToken = 3;
        public static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        /// <returns>Sonraki çalışma zamanı; görev yoksa ya da kapalıysa null.</returns>
        public static DateTime? NextRun(string name) => Find(name) is { } task && (bool)task.Enabled ? (DateTime)task.NextRunTime : null;

        /// <param name="xml">Uygulamanın yoluna ve kullanıcının kimliğine göre görev tanımı.</param>
        public static void Register(string name, Func<string, string, XElement> xml)
        {
            var sid = WindowsIdentity.GetCurrent().User!.Value;
            // Uygulama yönetici olarak açılmışken kurulsa bile kullanıcı görevi sonradan izinsiz kapatabilsin.
            var access = $"D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FA;;;{sid})";
            Folder().RegisterTask(name, xml(Assembly.GetExecutingAssembly().Location, sid).ToString(), CreateOrUpdate, null, null, InteractiveToken, access);
        }

        public static void Delete(string name)
        {
            if (Find(name) != null) Folder().DeleteTask(name, 0);
        }

        public static bool Exists(string name) => Find(name) != null;

        public static bool IsEnabled(string name) => Find(name) is { } task && (bool)task.Enabled;

        /// <summary>Görev var ama gösterdiği uygulama artık orada değil.</summary>
        public static bool IsOrphaned(string name)
        {
            if (Find(name) is not { } task) return false;
            var command = XDocument.Parse((string)task.Xml).Descendants(Ns + "Command").FirstOrDefault()?.Value ?? "";
            return !File.Exists(command.Trim('"'));
        }

        public static XElement E(string name, params object[] content) => new XElement(Ns + name, content);

        /// <summary>Bilgisayar o sırada kapalıysa açıldıktan sonra çalışır.</summary>
        /// <param name="schedule">Takvim tetikleyicisinin haftalık ya da aylık bölümü.</param>
        public static XElement Xml(string exe, string sid, string description, DateTime first, XElement schedule, string verb, bool needsNetwork, string timeLimit) =>
            E("Task", new XAttribute("version", "1.2"),
                E("RegistrationInfo", E("Description", description)),
                E("Triggers", E("CalendarTrigger", E("StartBoundary", first.ToString("s")), E("Enabled", true), schedule)),
                E("Principals", E("Principal", new XAttribute("id", "Author"), E("UserId", sid), E("LogonType", "InteractiveToken"), E("RunLevel", "LeastPrivilege"))),
                E("Settings", E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", false), E("StopIfGoingOnBatteries", false),
                    E("StartWhenAvailable", true), E("RunOnlyIfNetworkAvailable", needsNetwork), E("ExecutionTimeLimit", timeLimit)),
                E("Actions", new XAttribute("Context", "Author"), E("Exec", E("Command", $"\"{exe}\""), E("Arguments", verb))));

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
