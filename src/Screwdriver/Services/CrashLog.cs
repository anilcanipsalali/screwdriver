using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Windows'un Sistem günlüğünden çökmeleri okur. Yönetici izni gerekmez, hiçbir şey değiştirilmez ve gönderilmez.</summary>
    public static class CrashLog
    {
        private const int Days = 90;

        // 1001: mavi ekran raporu, 41: düzgün kapanmadan yeniden açılış, 4101: ekran kartı sürücüsü yanıt vermedi, nvlddmkm: NVIDIA sürücüsünün kendi hataları.
        private static readonly string Query = "*[System[((Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) or (Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41)" +
            " or (Provider[@Name='Display'] and EventID=4101) or (Provider[@Name='nvlddmkm'] and (EventID=13 or EventID=14 or EventID=153) and Level=2))" +
            $" and TimeCreated[timediff(@SystemTime) <= {Days * 86400000L}]]]";

        /// <returns>Birleştirilmiş çökmeler, eskiden yeniye, ve günlüğün ne kadar geriye gittiği.</returns>
        public static (IReadOnlyList<Crash> Crashes, DateTime Start) Read()
        {
            try
            {
                var records = new List<Crash>();
                foreach (var e in Events(Query))
                    using (e)
                        if (e.TimeCreated is { } at) records.Add(Parse(e.ProviderName, at, e.Properties.Select(p => p.Value).ToList()));
                return (CrashRules.Merge(records), Start());
            }
            catch (Exception ex) when (ex is EventLogException || ex is UnauthorizedAccessException) { return (Array.Empty<Crash>(), DateTime.Now); }
        }

        public static Crash Parse(string provider, DateTime at, IReadOnlyList<object> values)
        {
            if (provider == "Display" || provider == "nvlddmkm") return new Crash { At = at, Kind = CrashKind.Graphics };
            // Rapor kodu "0x00000116 (0xffff…)" metni olarak, açılış kaydı ise sayı olarak yazar.
            var text = values.Count > 0 ? Convert.ToString(values[0], CultureInfo.InvariantCulture)!.Split(' ')[0] : "";
            var code = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? (uint.TryParse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : 0)
                : uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
            return new Crash { At = at, Code = code, Kind = code == 0 && provider == "Microsoft-Windows-Kernel-Power" ? CrashKind.PowerLoss : CrashKind.BlueScreen };
        }

        private static DateTime Start()
        {
            var limit = DateTime.Now.AddDays(-Days);
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName));
            using var first = reader.ReadEvent();
            return first?.TimeCreated is { } at && at > limit ? at : limit;
        }

        private static IEnumerable<EventRecord> Events(string query)
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query));
            while (reader.ReadEvent() is { } e) yield return e;
        }
    }
}
