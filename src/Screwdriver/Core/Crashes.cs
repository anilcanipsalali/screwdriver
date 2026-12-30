using System;
using System.Collections.Generic;
using System.Linq;

namespace Screwdriver.Core
{
    /// <summary>PowerLoss: mavi ekran kaydı olmayan ani kapanma; elektrik kesintisi ya da güç düğmesi de olabilir, sürücüye bağlanmaz.</summary>
    public enum CrashKind { BlueScreen, Graphics, PowerLoss }

    /// <summary>Windows'un olay günlüğündeki çökme.</summary>
    public sealed class Crash
    {
        public DateTime At { get; set; }
        public CrashKind Kind { get; set; }
        /// <summary>Mavi ekranın hata kodu; diğerlerinde 0.</summary>
        public uint Code { get; set; }
        /// <summary>Aynı anda yazılmış kayıt sayısı.</summary>
        public int Records { get; set; } = 1;

        private static readonly Dictionary<uint, string> Names = new Dictionary<uint, string>
        {
            [0x0A] = "IRQL_NOT_LESS_OR_EQUAL", [0x1A] = "MEMORY_MANAGEMENT", [0x3B] = "SYSTEM_SERVICE_EXCEPTION", [0x50] = "PAGE_FAULT_IN_NONPAGED_AREA",
            [0x7E] = "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", [0x9F] = "DRIVER_POWER_STATE_FAILURE", [0xD1] = "DRIVER_IRQL_NOT_LESS_OR_EQUAL", [0xEA] = "THREAD_STUCK_IN_DEVICE_DRIVER",
            [0xEF] = "CRITICAL_PROCESS_DIED", [0x10E] = "VIDEO_MEMORY_MANAGEMENT_INTERNAL", [0x113] = "VIDEO_DXGKRNL_FATAL_ERROR", [0x116] = "VIDEO_TDR_FAILURE", [0x117] = "VIDEO_TDR_TIMEOUT_DETECTED",
            [0x119] = "VIDEO_SCHEDULER_INTERNAL_ERROR", [0x124] = "WHEA_UNCORRECTABLE_ERROR", [0x133] = "DPC_WATCHDOG_VIOLATION", [0x139] = "KERNEL_SECURITY_CHECK_FAILURE",
        };

        public string CodeText => Code == 0 ? "" : $"0x{Code:X}" + (Names.TryGetValue(Code, out var name) ? " " + name : "");

        /// <summary>Ekran kartı sürücüsüyle ilgili mi?</summary>
        public bool IsGraphics => Kind == CrashKind.Graphics || (Kind == CrashKind.BlueScreen && Code is 0xEA or 0x10E or 0x113 or 0x116 or 0x117 or 0x119);
    }

    /// <summary>Bir sürücü değişikliğinin öncesi ve sonrası.</summary>
    public sealed class CrashComparison
    {
        public int Before { get; set; }
        public int After { get; set; }
        public int DaysBefore { get; set; }
        public int DaysAfter { get; set; }
        /// <summary>Çökmeler değişiklikten sonra belirgin biçimde arttı. Neden olduğu anlamına gelmez.</summary>
        public bool IsWorse { get; set; }
    }

    public static class CrashRules
    {
        private static readonly TimeSpan SameIncident = TimeSpan.FromMinutes(10);
        private const int MinDaysBefore = 7;

        /// <summary>Tek bir çökme günlüğe birkaç kayıt yazar; on dakika içindekiler bir sayılır.</summary>
        public static IReadOnlyList<Crash> Merge(IEnumerable<Crash> records)
        {
            var merged = new List<Crash>();
            foreach (var r in records.OrderBy(r => r.At))
            {
                var last = merged.LastOrDefault();
                if (last == null || r.At - last.At > SameIncident)
                {
                    merged.Add(new Crash { At = r.At, Kind = r.Kind, Code = r.Code, Records = r.Records });
                    continue;
                }
                last.Records += r.Records;
                // En açıklayıcı kayıt kalır: mavi ekran, ekran kartı hatası, ani kapanma.
                if (r.Kind < last.Kind) (last.Kind, last.Code) = (r.Kind, r.Code);
                else if (last.Kind == CrashKind.BlueScreen && last.Code == 0) last.Code = r.Code;
            }
            return merged;
        }

        /// <param name="logStart">Günlüğün en eski kaydı; öncesinde çökme olup olmadığı bilinemez.</param>
        public static CrashComparison Compare(IEnumerable<Crash> crashes, DateTime since, DateTime now, DateTime logStart)
        {
            var list = crashes.Where(c => c.Kind != CrashKind.PowerLoss).ToList();
            var after = Math.Max(1, (now - since).TotalDays);
            // Öncesi için en az iki hafta, en çok sonrası kadar geriye bakılır.
            var from = since.AddDays(-Math.Max(14, after));
            if (from < logStart) from = logStart;
            var before = Math.Max(0, (since - from).TotalDays);
            var result = new CrashComparison
            {
                After = list.Count(c => c.At >= since && c.At <= now), Before = list.Count(c => c.At >= from && c.At < since), DaysAfter = (int)Math.Round(after), DaysBefore = (int)Math.Round(before),
            };
            result.IsWorse = result.After >= 2 && before >= MinDaysBefore && result.After / after > 2 * result.Before / before;
            return result;
        }
    }
}
