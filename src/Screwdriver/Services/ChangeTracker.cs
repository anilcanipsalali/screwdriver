using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Screwdriver dışında değişen bir sürücü.</summary>
    public sealed class DriverChange
    {
        /// <summary>Windows'un bildirdiği kurulum zamanı; bilinmiyorsa fark edildiği an.</summary>
        public string At { get; set; } = "";
        public string DeviceName { get; set; } = "";
        public string OldVersion { get; set; } = "";
        public string NewVersion { get; set; } = "";
        /// <summary>Değişikliği yapan program; anlaşılamadıysa boş.</summary>
        public string Cause { get; set; } = "";
    }

    public sealed class DriverState
    {
        public string Version { get; set; } = "";
        public string Inf { get; set; } = "";
    }

    /// <summary>
    /// Sürücülerin son görülen hâlini saklar ve bir sonraki taramada farkları günlüğe yazar. Kayıtlar yalnızca bu bilgisayarda
    /// tutulur. Arka planda izleme yoktur; değişiklikler taramalarda ve haftalık denetimde fark edilir.
    /// </summary>
    public static class ChangeTracker
    {
        private const int MaxChanges = 200;

        private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Migration.NewName);
        private static string StatePath => Path.Combine(Folder, "drivers.json");
        private static string ChangesPath => Path.Combine(Folder, "changes.json");

        public static List<DriverChange> Load() => Json.Read<List<DriverChange>>(ChangesPath) ?? new List<DriverChange>();

        /// <returns>Yeni fark edilen değişiklik sayısı. İlk çalışmada yalnızca başlangıç hâli kaydedilir.</returns>
        public static int Update(IReadOnlyList<InstalledDevice> devices, IReadOnlyList<HistoryEntry> history)
        {
            try
            {
                var state = Json.Read<Dictionary<string, DriverState>>(StatePath);
                var changes = state == null ? new List<DriverChange>() : Diff(state, devices, history, DateTime.Now, SetupLog.FindCause);
                state ??= new Dictionary<string, DriverState>();
                // Takılı olmayan aygıtların kaydı kalır; yeniden takılınca karşılaştırılabilsin.
                foreach (var d in devices.Where(d => d.HasDriver)) state[d.InstanceId] = new DriverState { Version = d.DriverVersion!.ToString(), Inf = d.InfName };

                Directory.CreateDirectory(Folder);
                if (changes.Count > 0) Json.Write(ChangesPath, changes.Concat(Load()).Take(MaxChanges).ToList());
                Json.Write(StatePath, state);
                return changes.Count;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return 0; }
        }

        public static List<DriverChange> Diff(IReadOnlyDictionary<string, DriverState> before, IEnumerable<InstalledDevice> devices,
            IReadOnlyList<HistoryEntry> history, DateTime now, Func<DateTime, string> findCause)
        {
            var changes = new List<DriverChange>();
            foreach (var d in devices.Where(d => d.HasDriver))
            {
                var version = d.DriverVersion!.ToString();
                if (!before.TryGetValue(d.InstanceId, out var old) || old.Version == version) continue;
                // Windows'la gelen sürücülerin sürümü her Windows güncellemesinde topluca değişir; bunlar gürültüdür.
                if (!IsThirdParty(old.Inf) && !IsThirdParty(d.InfName)) continue;
                if (IsOurs(history, d.Name, old.Version, version)) continue;
                changes.Add(new DriverChange
                {
                    At = (d.InstallDate ?? now).ToString("s"), DeviceName = d.Name, OldVersion = old.Version, NewVersion = version,
                    Cause = d.InstallDate == null ? "" : findCause(d.InstallDate.Value),
                });
            }
            return changes.OrderByDescending(c => c.At, StringComparer.Ordinal).ToList();
        }

        /// <summary>Bu uygulamayla yapılan kurulum ve geri almalar zaten geçmiştedir.</summary>
        private static bool IsOurs(IEnumerable<HistoryEntry> history, string device, string oldVersion, string newVersion) => history.Any(h =>
            h.DeviceName == device && (h.RolledBack ? h.OldVersion == newVersion && h.NewVersion == oldVersion : h.NewVersion == newVersion));

        private static bool IsThirdParty(string inf) => inf.StartsWith("oem", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows'un sürücü kurulum günlüğünden, verilen anda kurulumu hangi programın yaptığını bulur.</summary>
    public static class SetupLog
    {
        private static readonly Regex Section = new Regex(
            @"^>>>  \[(?:Device|Driver) Install[^\n]*\n>>>  Section start (?<start>[\d/]+ [\d:.]+)[^\n]*\n(?<body>.*?)^<<<  Section end (?<end>[\d/]+ [\d:.]+)",
            RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        public static string FindCause(DateTime installed)
        {
            try
            {
                var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
                // Günlük büyüyünce adına tarih eklenip yenisi açılır; en yeni ikisine bakmak yeterli.
                foreach (var file in new DirectoryInfo(folder).GetFiles("setupapi.dev*.log").OrderByDescending(f => f.LastWriteTimeUtc).Take(2))
                {
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream, Encoding.Default);
                    var cause = FindCause(reader.ReadToEnd(), installed);
                    if (cause.Length > 0) return cause;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return "";
        }

        public static string FindCause(string log, DateTime installed)
        {
            foreach (Match m in Section.Matches(log.Replace("\r\n", "\n")))
            {
                if (!Time(m.Groups["start"].Value, out var start) || !Time(m.Groups["end"].Value, out var end)) continue;
                if (installed < start.AddSeconds(-2) || installed > end.AddSeconds(2)) continue;
                var command = Regex.Match(m.Groups["body"].Value, @"^\s*cmd: (.+)$", RegexOptions.Multiline | RegexOptions.CultureInvariant).Groups[1].Value.Trim();
                var program = Program(command);
                if (program.Length > 0) return program;
            }
            return "";
        }

        /// <summary>Komut satırından kullanıcının tanıyacağı adı çıkarır; Windows'un aracı süreçleri bir şey anlatmadığı için boş geçilir.</summary>
        public static string Program(string command)
        {
            bool Has(string text) => command.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has("wuaucltcore") || Has("wuauserv") || Has("TiWorker.exe")) return "Windows Update";
            if (Has(@"\NVIDIA")) return "NVIDIA";
            if (Has("Driver Booster")) return "Driver Booster";
            var name = Regex.Match(command, @"^""?(?:[^""]*?\\)?([^\\""]+?)\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Groups[1].Value;
            return new[] { "svchost", "drvinst", "rundll32", "pnputil", "mmc", "dllhost", "msiexec" }.Contains(name, StringComparer.OrdinalIgnoreCase) ? "" : name;
        }

        private static bool Time(string text, out DateTime time) =>
            DateTime.TryParseExact(text, "yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }
}
