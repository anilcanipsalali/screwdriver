using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed class Settings
    {
        public bool CreateRestorePoint { get; set; } = true;
        public List<string> IgnoredUpdateIds { get; set; } = new List<string>();
        public string LastBackupFolder { get; set; } = "";
        public string Theme { get; set; } = ThemeManager.System;
        public string Accent { get; set; } = "Green";
        public bool ScanOnStart { get; set; } = true;
        /// <summary>Haftalık denetimin günü (0 pazar, 1 pazartesi…) ve saati.</summary>
        public int CheckDay { get; set; } = 1;
        public int CheckHour { get; set; } = 12;
        public bool CheckNvidia { get; set; } = true;
        public bool CheckComponents { get; set; } = true;
        /// <summary>Kullanıcının güncellenmesini istemediği aygıt modelleri (<see cref="InstalledDevice.ModelId"/>).</summary>
        public List<string> PinnedDevices { get; set; } = new List<string>();
        /// <summary>Aylık yedeklerin konacağı klasör.</summary>
        public string AutoBackupFolder { get; set; } = "";
        /// <summary>Yeniden başlatma isteyen son kurulumun zamanı.</summary>
        public string RebootSince { get; set; } = "";
        /// <summary>Üstte bildirilmiş son çökme uyarısı.</summary>
        public string CrashNoticed { get; set; } = "";
        /// <summary>System, tr veya en.</summary>
        public string Language { get; set; } = L.System;
        /// <summary>Uygulamanın kendi yeni sürümlerine bakılsın mı?</summary>
        public bool CheckApp { get; set; } = true;

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Screwdriver", "settings.json");

        /// <summary>Yeniliklerin en son gösterildiği sürüm.</summary>
        public string LastVersion { get; set; } = "";
        /// <summary>Ayar dosyası henüz yoktu; uygulama ilk kez açılıyor.</summary>
        [ScriptIgnore]
        public bool IsFirstRun { get; private set; }

        public static Settings Load() => Json.Read<Settings>(FilePath) ?? new Settings { IsFirstRun = true };
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            Json.Write(FilePath, this);
        }
    }

    public sealed class HistoryEntry
    {
        public string InstalledAt { get; set; } = "";
        public string UpdateId { get; set; } = "";
        public string DeviceName { get; set; } = "";
        public string OldVersion { get; set; } = "";
        public string OldInf { get; set; } = "";
        public string NewVersion { get; set; } = "";
        public string NewInf { get; set; } = "";
        /// <summary>Eski sürücünün <see cref="History.BackupRoot"/> altındaki klasör adı; yedek yoksa boş.</summary>
        public string Backup { get; set; } = "";
        public bool RolledBack { get; set; }
        /// <summary>Güncellemeden önce aygıtta zaten bulunan sorun kodu; sürücüye bağlanmasın diye saklanır.</summary>
        public int OldProblem { get; set; }
    }

    /// <summary>Kurulum geçmişi. Herkes okur; yalnızca yükseltilmiş süreç yazar.</summary>
    public static class History
    {
        private static string Folder => Migration.SharedFolder;
        private static string FilePath => Path.Combine(Folder, "history.json");

        /// <summary>Güncelleme öncesinde alınan otomatik yedekler. Klasörün izinleri nedeniyle yalnızca yöneticiler değiştirebilir.</summary>
        public static string BackupRoot => Path.Combine(Folder, "backups");

        /// <summary>Aygıt başına en yeni yedekleri tutar, eskilerini kayıttan çıkarır.</summary>
        /// <returns>Artık hiçbir kaydın kullanmadığı yedek adları.</returns>
        public static IReadOnlyList<string> TrimBackups(IReadOnlyList<HistoryEntry> entries, int keepPerDevice)
        {
            var before = entries.Select(e => e.Backup).Where(b => b.Length > 0).Distinct().ToList();
            foreach (var device in entries.Where(e => e.Backup.Length > 0).GroupBy(e => e.DeviceName))
            {
                var keep = device.Select(e => e.Backup).Distinct().Take(keepPerDevice).ToList(); // Kayıtlar yeniden eskiye sıralıdır.
                foreach (var e in device.Where(e => !keep.Contains(e.Backup))) e.Backup = "";
            }
            return before.Where(b => entries.All(e => e.Backup != b)).ToList();
        }

        /// <summary>Otomatik yedeği olmayan kayıtların eski sürücüleri; geri dönüş için depoda kalmaları gerekir.</summary>
        public static ICollection<string> NeededInfs(IEnumerable<HistoryEntry> entries) => new HashSet<string>(
            entries.Where(e => !e.RolledBack && e.Backup.Length == 0 && e.OldInf.Length > 0).Select(e => e.OldInf), StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Bu paketle geri alınabilecek kayıtlar. Windows, silinen paketlerin oemN.inf adını başka sürücülere verdiği için
        /// ada güvenilmez; paketin sürümü ve onu kullanan aygıt da kayıtla uyuşmalıdır.
        /// </summary>
        /// <param name="users">Paketi şu an kullanan aygıtların adları; aygıt kaybolduysa boş.</param>
        public static List<HistoryEntry> FindRollback(IEnumerable<HistoryEntry> entries, DriverPackage package, ICollection<string> users) => entries
            .Where(e => !e.RolledBack && e.NewInf.Equals(package.InfName, StringComparison.OrdinalIgnoreCase)
                && IsVersion(package, e.NewVersion) && (users.Count == 0 || users.Contains(e.DeviceName)))
            .ToList();

        public static bool IsVersion(DriverPackage? package, string version) => package?.Version != null && package.Version == Versions.Parse(version);

        public static List<HistoryEntry> Load() => Json.Read<List<HistoryEntry>>(FilePath) ?? new List<HistoryEntry>();

        public static void Save(List<HistoryEntry> entries)
        {
            SecureFolder();
            Json.Write(FilePath, entries);
        }

        /// <summary>Klasörü oluşturur; herkese okuma, yalnızca yöneticilere yazma izni verir.</summary>
        public static void SecureFolder()
        {
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var acl = new DirectorySecurity();
            acl.SetOwner(admins);
            acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            Allow(acl, admins, FileSystemRights.FullControl);
            Allow(acl, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
            Allow(acl, new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute);
            Directory.CreateDirectory(Folder);
            new DirectoryInfo(Folder).SetAccessControl(acl);
        }

        private static void Allow(DirectorySecurity acl, IdentityReference who, FileSystemRights rights) =>
            acl.AddAccessRule(new FileSystemAccessRule(who, rights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    }

    public static class Json
    {
        public static string Serialize(object value) => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(value);
        public static T Deserialize<T>(string json) => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<T>(json);

        public static T? Read<T>(string path) where T : class
        {
            try { return File.Exists(path) ? Deserialize<T>(File.ReadAllText(path)) : null; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                || ex is ArgumentException || ex is InvalidOperationException) { return null; }
        }

        /// <summary>Yarım kalan yazım mevcut dosyayı bozmasın diye önce geçici dosyaya yazar.</summary>
        public static void Write(string path, object value)
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, Serialize(value), Encoding.UTF8);
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }
    }
}
