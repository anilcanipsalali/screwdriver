using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>
    /// Hata bildirirken paylaşılacak özet. Herkese açık bir yere yapıştırılacağı varsayılır: kullanıcı ve bilgisayar adı, aygıt
    /// örnek kimlikleri (seri numarası içerebilir) ve kullanıcının verdiği aygıt adları girmez. Her dilde İngilizcedir.
    /// </summary>
    public static class ProblemReport
    {
        // Bu yollardan gelen adları üretici verir; telefon, kulaklık ve yazıcı adlarını ise çoğu zaman kullanıcı.
        private static readonly string[] NamedByMaker = { "PCI", "USB", "HDAUDIO", "ACPI", "HID", "SCSI", "DISPLAY" };

        public static string Create(IReadOnlyList<DeviceResult> results, FirmwareInfo firmware, Settings settings, IEnumerable<string> messages, IEnumerable<Crash>? crashes = null)
        {
            var text = new StringBuilder();
            text.AppendLine($"Screwdriver {AppUpdater.Current} | {L.Language} | theme {settings.Theme} | weekly check log: {CheckLog.Load()?.At ?? "-"} {CheckLog.Load()?.Error}".TrimEnd());
            text.AppendLine($"Windows {Environment.OSVersion.Version} {ScanService.Architecture} | administrator: {(Installer.IsElevated ? "yes" : "no")}");
            text.AppendLine($"Board: {firmware.Manufacturer} {firmware.Model} | BIOS {firmware.Version} {firmware.Date:yyyy-MM-dd}");
            text.AppendLine(results.Count == 0 ? "Not scanned" : "Scan: " + string.Join(", ", results.GroupBy(r => r.Status).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));

            Section(text, "Devices with a problem", results.Where(r => r.Device.ProblemCode != 0).Select(r => $"{Name(r.Device)} | code {r.Device.ProblemCode} | {Describe(r.Device)}"));
            Section(text, "Third-party drivers", results.Where(r => r.Status != DeviceStatus.NotChecked).OrderBy(r => r.Status)
                .Select(r => $"{Name(r.Device)} | {Describe(r.Device)} | {r.Status}{(r.Update == null ? "" : " -> " + r.Update.Details.Version)}{(r.Error == null ? "" : " | " + r.Error)}"));
            Section(text, "Crashes recorded by Windows (90 days)", (crashes ?? Enumerable.Empty<Crash>()).Select(c => $"{c.At:yyyy-MM-dd HH:mm} | {c.Kind} {c.CodeText} | records {c.Records}"));
            Section(text, "Recent messages", messages);
            return Anonymize(text.ToString(), Environment.UserName, Environment.MachineName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }

        private static void Section(StringBuilder text, string title, IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0) return;
            text.AppendLine().AppendLine(title + ":");
            foreach (var line in list) text.AppendLine("- " + line.Replace("\r", "").Replace("\n", " "));
        }

        private static string Describe(InstalledDevice d) =>
            $"{d.Provider} {d.DriverVersion} {d.DriverDate:yyyy-MM-dd} {d.InfName} | {(d.HardwareIds.Count > 1 ? d.HardwareIds[1] : d.HardwareIds.FirstOrDefault())}";

        public static string Name(InstalledDevice d) =>
            NamedByMaker.Contains(d.InstanceId.Split('\\')[0], StringComparer.OrdinalIgnoreCase) && !d.DeviceClass.Equals("WPD", StringComparison.OrdinalIgnoreCase)
                ? d.Name : $"({d.DeviceClass} device)";

        /// <summary>Hata iletilerinin içinde geçebilecek klasör yolu, kullanıcı ve bilgisayar adını gizler.</summary>
        public static string Anonymize(string text, string user, string computer, string profile)
        {
            if (profile.Length > 3) text = Replace(text, Regex.Escape(profile), "<user folder>");
            text = Regex.Replace(text, @"[A-Za-z]:\\Users\\[^\\\r\n""|]+", "<user folder>", RegexOptions.CultureInvariant);
            // Kısa adlar sıradan sözcüklerin içinde geçebilir; yalnızca tek başına duruyorsa gizlenir.
            if (user.Length > 0) text = Replace(text, @"(?<!\w)" + Regex.Escape(user) + @"(?!\w)", "<user>");
            if (computer.Length > 0) text = Replace(text, @"(?<!\w)" + Regex.Escape(computer) + @"(?!\w)", "<computer>");
            return text;
        }

        private static string Replace(string text, string pattern, string value) =>
            Regex.Replace(text, pattern, value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
