using System;
using System.Collections.Generic;
using System.Linq;

namespace Screwdriver.Core
{
    /// <summary>Sürücüsü değiştikten sonra Windows'un sorun bildirdiği aygıt.</summary>
    public sealed class DeviceFault
    {
        public DeviceFault(InstalledDevice device, string text) { Device = device; Text = text; }
        public InstalledDevice Device { get; }
        public string Text { get; }
    }

    /// <summary>
    /// Sürücü değişiminden sonra aygıtın çalışıp çalışmadığına Windows'un bildirdiği sorun kodundan bakar.
    /// Windows'un fark etmediği sorunları (ör. ses gelmemesi) göremez.
    /// </summary>
    public static class HealthCheck
    {
        private const int HealthyReads = 3, MaxReads = 12;

        // 14: yeniden başlatma gerekiyor, 38: eski sürücü hâlâ bellekte.
        public static bool NeedsReboot(int code) => code == 14 || code == 38;

        // 22: kullanıcı devre dışı bırakmış, 24/45: takılı değil, 29: BIOS'ta kapalı, 47: güvenle kaldırılmış.
        public static bool IsFault(int code) => code != 0 && !NeedsReboot(code) && !(code is 22 or 24 or 29 or 45 or 47);

        public static string Describe(int code) => code switch
        {
            1 or 18 or 28 => L.T("Windows bu aygıt için çalışan bir sürücü bulamıyor"),
            10 or 37 => L.T("Aygıt başlatılamıyor"),
            12 => L.T("Aygıt gereken sistem kaynaklarını alamıyor"),
            3 or 19 or 39 or 41 => L.T("Windows sürücüyü yükleyemiyor"),
            31 or 32 => L.T("Aygıt düzgün çalışmıyor"),
            43 => L.T("Aygıt sorun bildirdiği için Windows onu durdurdu"),
            14 or 38 => L.T("Değişikliğin tamamlanması için yeniden başlatma bekleniyor"),
            48 => L.T("Windows bu sürücüyü sorunlu olduğu bilindiği için engelledi"),
            52 => L.T("Windows sürücünün imzasını doğrulayamıyor"),
            _ => L.T("Windows bu aygıtta sorun bildiriyor"),
        } + L.F($" (kod {code}).");

        /// <summary>Kullanıcının deneyebileceği ilk adım.</summary>
        public static string Advise(int code) => code switch
        {
            14 or 38 => L.T("Bilgisayarı yeniden başlatın."),
            1 or 18 or 28 => L.T("Güncellemeler sekmesinde bu aygıt için sürücü yoksa üreticinin sitesinden kurun."),
            43 => L.T("Aygıtı çıkarıp takın ya da bilgisayarı kapatıp açın. Sürerse sürücü ya da donanım arızalı olabilir."),
            48 => L.T("Üreticinin daha yeni bir sürücüsünü kurun."),
            52 => L.T("Üreticinin imzalı sürücüsünü kurun; Windows'un imza denetimini kapatmayın."),
            3 or 10 or 12 or 19 or 31 or 32 or 37 or 39 or 41 => L.T("Bilgisayarı yeniden başlatın. Sürerse sürücüyü güncelleyin ya da önceki sürüme dönün."),
            _ => L.T("Ayrıntılar için Aygıt Yöneticisi'ne bakın."),
        };

        public static bool DriverChanged(InstalledDevice old, InstalledDevice now) =>
            old.DriverVersion != now.DriverVersion || !old.InfName.Equals(now.InfName, StringComparison.OrdinalIgnoreCase);

        /// <param name="targets">Sürücüsü değişmesi beklenen aygıtlar; kaybolurlarsa bu da sorundur.</param>
        /// <param name="onlyNew">Aygıtta önceden de bulunan sorunu sayma.</param>
        public static IReadOnlyList<DeviceFault> Faults(IReadOnlyDictionary<string, InstalledDevice> before,
            IReadOnlyDictionary<string, InstalledDevice> now, ICollection<string> targets, bool onlyNew)
        {
            var faults = new List<DeviceFault>();
            foreach (var old in before.Values)
            {
                var expected = targets.Contains(old.InstanceId);
                if (!now.TryGetValue(old.InstanceId, out var device))
                {
                    if (expected) faults.Add(new DeviceFault(old, L.T("Aygıt artık görünmüyor.")));
                }
                else if ((expected || DriverChanged(old, device)) && IsFault(device.ProblemCode) && !(onlyNew && device.ProblemCode == old.ProblemCode))
                    faults.Add(new DeviceFault(device, Describe(device.ProblemCode)));
            }
            return faults;
        }

        /// <summary>
        /// Aygıt sürücü değişince kısa süre kaybolabilir, sorun da birkaç saniye sonra çıkabilir. Bu yüzden art arda birkaç
        /// sağlam okuma beklenir; sorun varsa aygıta toparlanması için süre tanınır.
        /// </summary>
        public static (IReadOnlyDictionary<string, InstalledDevice> Now, IReadOnlyList<DeviceFault> Faults) Settle(
            IReadOnlyDictionary<string, InstalledDevice> before, ICollection<string> targets, bool onlyNew,
            Func<IReadOnlyDictionary<string, InstalledDevice>> read, Action wait)
        {
            var healthy = 0;
            for (var i = 1; ; i++)
            {
                var now = read();
                var faults = Faults(before, now, targets, onlyNew);
                healthy = faults.Count == 0 ? healthy + 1 : 0;
                if (healthy == HealthyReads || i == MaxReads) return (now, faults);
                wait();
            }
        }
    }
}
