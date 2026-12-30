using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Üreticisinin sürücüsünü kaybetmiş bir aygıt için yedekte bulunan paket.</summary>
    public sealed class Repair
    {
        public string Folder { get; set; } = "";
        /// <summary>Paketin yedek kaydındaki sırası.</summary>
        public int Index { get; set; }
        /// <summary>Yedek alınırken paketi kullanan aygıtın adı.</summary>
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public DateTime BackedUpAt { get; set; }
    }

    public static class RepairFinder
    {
        /// <summary>Hiç sürücüsü olmayan aygıtlar. Sürücüsü olup da çalışmayanlarda Geçmiş'teki geri dönüş kullanılır; Windows eski sürümü yenisinin yerine kurmaz.</summary>
        public static bool IsMissing(InstalledDevice d) => !d.HasDriver && d.HardwareIds.Count > 0 && d.ProblemCode is 1 or 18 or 28;

        /// <summary>Windows'la gelen genel sürücüyü kullananlar. Üreticinin sürücüsü kaldırılınca Windows çoğu zaman bunu koyar ve sorun bildirmez.</summary>
        public static bool IsGeneric(InstalledDevice d) => d.HasDriver && d.HardwareIds.Count > 0 && d.Provider.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
            && !d.InfName.StartsWith("oem", StringComparison.OrdinalIgnoreCase) && !d.InstanceId.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) && !d.InstanceId.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase);

        /// <summary>Bilinen yedekler ve yanlarındakiler; yeniden eskiye.</summary>
        /// <param name="known">Son elle ve otomatik alınan yedeklerin klasörleri.</param>
        public static IReadOnlyList<(string Folder, BackupManifest Manifest)> Backups(IEnumerable<string> known) => known
            .Select(f => Tools.Root(f).Length == 0 ? null : Path.GetDirectoryName(f)).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(p => AutoBackup.Find(p!)).OrderByDescending(b => b.Manifest.CreatedAt, StringComparer.Ordinal).ToList();

        /// <param name="installed">Windows'ta kayıtlı üretici paketlerinin özgün .inf adları. Paket hâlâ oradaysa genel sürücüyü Windows ya da kullanıcı seçmiştir; değiştirilmesi önerilmez.</param>
        /// <returns>Aygıt kimliği → en yeni yedekteki, aygıta en uygun paket.</returns>
        public static IReadOnlyDictionary<string, Repair> Find(IReadOnlyList<(string Folder, BackupManifest Manifest)> backups, IEnumerable<InstalledDevice> devices, ICollection<string> installed)
        {
            var found = new Dictionary<string, Repair>();
            var waiting = devices.Where(d => IsMissing(d) || IsGeneric(d)).ToList();
            foreach (var (folder, manifest) in backups)
            {
                if (waiting.Count == 0) break;
                // Uzantı paketleri asıl sürücünün yerini tutmaz.
                var packages = manifest.Packages.Select((p, i) => (Item: p, Index: i)).Where(p => !p.Item.DeviceClass.Equals("Extension", StringComparison.OrdinalIgnoreCase))
                    .Select(p => (p.Item, p.Index, Ids: InfText.Ids(Read(folder, p.Item)))).OrderByDescending(p => Versions.Parse(p.Item.Version)).ToList();
                foreach (var device in waiting.ToList())
                {
                    var isMissing = IsMissing(device);
                    var candidates = isMissing ? packages : packages.Where(p => WasInUse(p.Item) && p.Item.DeviceClass.Equals(device.DeviceClass, StringComparison.OrdinalIgnoreCase)
                        && !installed.Contains(p.Item.Inf, StringComparer.OrdinalIgnoreCase)).ToList();
                    var match = (isMissing ? device.RankedIds : MoreSpecificIds(device)).SelectMany(id => candidates.Where(p => p.Ids.Contains(id)).Take(1)).FirstOrDefault();
                    if (match.Item == null) continue;
                    found[device.InstanceId] = new Repair
                    {
                        Folder = folder, Index = match.Index, Name = match.Item.Name, Version = match.Item.Version,
                        BackedUpAt = DateTime.TryParse(manifest.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : DateTime.MinValue,
                    };
                    waiting.Remove(device);
                }
            }
            return found;
        }

        /// <summary>
        /// Genel sürücünün eşleştiğinden daha özel kimlikler. Windows üreticinin paketini ancak bunlardan biriyle eşleşirse kesin
        /// olarak yeğler. Bazı aygıtlarda (ör. HDMI sesi) modelin kimliği uyumlu kimlikler arasındadır.
        /// </summary>
        private static IEnumerable<string> MoreSpecificIds(InstalledDevice d) =>
            d.RankedIds.Contains(d.MatchingId, StringComparer.OrdinalIgnoreCase) ? d.RankedIds.TakeWhile(id => !id.Equals(d.MatchingId, StringComparison.OrdinalIgnoreCase)) : d.HardwareIds;

        /// <summary>Kullanılmayan paketler yedeğe aygıt adıyla değil, dosya adıyla yazılır.</summary>
        private static bool WasInUse(BackupItem item) => item.Name.Length > 0 && !item.Name.Equals(item.Inf, StringComparison.OrdinalIgnoreCase);

        private static string Read(string folder, BackupItem item)
        {
            try { return File.ReadAllText(BackupService.InfPath(folder, item)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { return ""; }
        }
    }
}
