using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Sürücüsüz kalmış bir aygıt için yedekte bulunan paket.</summary>
    public sealed class Repair
    {
        public string Folder { get; set; } = "";
        /// <summary>Paketin yedek kaydındaki sırası.</summary>
        public int Index { get; set; }
        public string Version { get; set; } = "";
        public DateTime BackedUpAt { get; set; }
    }

    public static class RepairFinder
    {
        /// <summary>Sürücüsü olmayan aygıtlar. Sürücüsü olup da çalışmayanlarda Geçmiş'teki geri dönüş kullanılır; Windows eski sürümü yenisinin yerine kurmaz.</summary>
        public static bool Applies(InstalledDevice d) => !d.HasDriver && d.HardwareIds.Count > 0 && d.ProblemCode is 1 or 18 or 28;

        /// <summary>Bilinen yedekler ve yanlarındakiler; yeniden eskiye.</summary>
        /// <param name="known">Son elle ve otomatik alınan yedeklerin klasörleri.</param>
        public static IReadOnlyList<(string Folder, BackupManifest Manifest)> Backups(IEnumerable<string> known) => known
            .Select(f => f.Length == 0 ? null : Path.GetDirectoryName(f)).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(p => AutoBackup.Find(p!)).OrderByDescending(b => b.Manifest.CreatedAt, StringComparer.Ordinal).ToList();

        /// <returns>Aygıt kimliği → en yeni yedekteki, aygıta en uygun paket.</returns>
        public static IReadOnlyDictionary<string, Repair> Find(IReadOnlyList<(string Folder, BackupManifest Manifest)> backups, IEnumerable<InstalledDevice> devices)
        {
            var found = new Dictionary<string, Repair>();
            var waiting = devices.Where(Applies).ToList();
            foreach (var (folder, manifest) in backups)
            {
                if (waiting.Count == 0) break;
                var packages = manifest.Packages.Select((p, i) => (Item: p, Index: i, Text: Read(folder, p))).Where(p => p.Text.Length > 0)
                    .OrderByDescending(p => Versions.Parse(p.Item.Version)).ToList();
                foreach (var device in waiting.ToList())
                {
                    var match = device.RankedIds.SelectMany(id => packages.Where(p => InfText.Supports(p.Text, id)).Take(1)).FirstOrDefault();
                    if (match.Item == null) continue;
                    found[device.InstanceId] = new Repair
                    {
                        Folder = folder, Index = match.Index, Version = match.Item.Version,
                        BackedUpAt = DateTime.TryParse(manifest.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : DateTime.MinValue,
                    };
                    waiting.Remove(device);
                }
            }
            return found;
        }

        private static string Read(string folder, BackupItem item)
        {
            try { return File.ReadAllText(BackupService.InfPath(folder, item)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { return ""; }
        }
    }
}
