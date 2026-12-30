using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Güncelleme öncesinde alınan, geri dönüş için saklanan yedek.</summary>
    public sealed class RollbackBackup
    {
        /// <summary>Klasör adı.</summary>
        public string Name { get; set; } = "";
        public string DeviceName { get; set; } = "";
        public string Version { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public long SizeBytes { get; set; }
    }

    public static class RollbackBackups
    {
        public static IReadOnlyList<RollbackBackup> List() => List(History.BackupRoot, History.Load());

        public static IReadOnlyList<RollbackBackup> List(string root, IReadOnlyList<HistoryEntry> history)
        {
            if (!Directory.Exists(root)) return Array.Empty<RollbackBackup>();
            return new DirectoryInfo(root).GetDirectories().Select(d =>
            {
                var entry = history.FirstOrDefault(e => e.Backup.Equals(d.Name, StringComparison.OrdinalIgnoreCase));
                return new RollbackBackup { Name = d.Name, DeviceName = entry?.DeviceName ?? "", Version = entry?.OldVersion ?? "", CreatedAt = d.CreationTime, SizeBytes = Tools.FolderSize(d.FullName) };
            }).OrderByDescending(b => b.SizeBytes).ToList();
        }
    }
}
