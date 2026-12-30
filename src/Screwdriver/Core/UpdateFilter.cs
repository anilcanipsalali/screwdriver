using System;
using System.Collections.Generic;
using System.Linq;

namespace Screwdriver.Core
{
    /// <summary>Bulunan güncellemelerden kullanıcıya gösterilecek olanlar.</summary>
    public static class UpdateFilter
    {
        /// <summary>Aynı paketi kullanan aygıtlar bir arada gelir.</summary>
        /// <param name="ignored">Yoksayılan paketler.</param>
        /// <param name="pinned">Sabitlenen aygıt modelleri. Windows bir paketi desteklediği bütün aygıtlara kurduğu için, aygıtlardan biri bile sabitse paket gösterilmez.</param>
        public static IEnumerable<IGrouping<string, DeviceResult>> Visible(IEnumerable<DeviceResult> results, ICollection<string> ignored, ICollection<string> pinned) => results
            .Where(r => r.Status == DeviceStatus.UpdateAvailable && r.Update != null)
            .GroupBy(r => r.Update!.Details.UpdateId)
            .Where(g => !ignored.Contains(g.Key) && !g.Any(r => IsPinned(r.Device, pinned)));

        public static bool IsPinned(InstalledDevice device, ICollection<string> pinned) => pinned.Contains(device.ModelId, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Yeniden başlatma isteyen bir kurulumdan sonra bilgisayar gerçekten yeniden başladı mı? Hızlı Başlangıç açıkken kapatıp
    /// açmak yeniden başlatma sayılmaz; o zaman çalışma süresi de sıfırlanmaz.
    /// </summary>
    public static class RebootReminder
    {
        public static bool IsPending(string since, DateTime now, TimeSpan uptime) =>
            DateTime.TryParse(since, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) && at <= now && now - uptime < at;
    }

    public static class InfText
    {
        /// <summary>.inf dosyasının model satırlarındaki donanım kimlikleri: "%Ad% = Bölüm, KİMLİK, UYUMLU…".</summary>
        public static HashSet<string> Ids(string inf)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in inf.Split('\n'))
            {
                var line = raw.Split(';')[0];
                var equals = line.IndexOf('=');
                if (equals < 0 || line.IndexOf('\\', equals) < 0) continue;
                foreach (var part in line.Substring(equals + 1).Split(',').Skip(1)) ids.Add(part.Trim().Trim('"'));
            }
            return ids;
        }

        /// <summary>.inf dosyası bu donanım kimliğini destekliyor mu? Kimlik daha uzun bir kimliğin parçasıysa sayılmaz.</summary>
        public static bool Supports(string inf, string id)
        {
            for (var i = inf.IndexOf(id, StringComparison.OrdinalIgnoreCase); i >= 0; i = inf.IndexOf(id, i + 1, StringComparison.OrdinalIgnoreCase))
            {
                var next = i + id.Length < inf.Length ? inf[i + id.Length] : ' ';
                var previous = i > 0 ? inf[i - 1] : ' ';
                if (next != '&' && next != '_' && !char.IsLetterOrDigit(next) && previous != '\\' && previous != '&' && !char.IsLetterOrDigit(previous)) return true;
            }
            return false;
        }
    }
}
