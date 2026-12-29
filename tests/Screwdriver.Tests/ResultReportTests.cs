using System;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class ResultReportTests
    {
        private static ResultReport Install(bool reboot, params ResultKind[] kinds) =>
            ResultReport.ForInstall(kinds.Select((k, i) => new ResultItem("Aygıt " + i, "", k)).ToList(), Array.Empty<string>(), reboot);

        [Theory]
        [InlineData("Sürücü başarıyla kuruldu", "good", ResultKind.Installed)]
        [InlineData("2 sürücü başarıyla kuruldu", "good", ResultKind.Installed, ResultKind.PendingReboot)]
        [InlineData("Sürücü kurulamadı", "bad", ResultKind.Failed)]
        [InlineData("2 sürücü kurulamadı", "bad", ResultKind.Failed, ResultKind.Failed)]
        [InlineData("1 sürücü kuruldu, 1 sürücü kurulamadı", "warn", ResultKind.Installed, ResultKind.Failed)]
        [InlineData("1 sürücü kuruldu, 1 sürücü değişmedi", "good", ResultKind.Installed, ResultKind.Unchanged)]
        [InlineData("Sürücü kuruldu ama aygıt çalışmıyor", "bad", ResultKind.Problem)]
        [InlineData("1 sürücü kuruldu, 1 sürücü sorun çıkardı, 1 sürücü kurulamadı", "warn", ResultKind.Failed, ResultKind.Installed, ResultKind.Problem)]
        [InlineData("Sürücü değiştirilmedi", "muted", ResultKind.Unchanged)]
        public void Title_and_tone_tell_the_outcome(string title, string tone, params ResultKind[] kinds)
        {
            var report = Install(false, kinds);
            Assert.Equal(title, report.Title);
            Assert.Equal(tone, report.Tone);
        }

        [Fact]
        public void Failed_drivers_come_first() =>
            Assert.Equal(ResultKind.Failed, Install(false, ResultKind.Installed, ResultKind.Failed).Items[0].Kind);

        [Fact]
        public void Faulty_driver_comes_first_and_offers_rollback_only_when_recorded()
        {
            Assert.Equal(ResultKind.Problem, Install(false, ResultKind.Failed, ResultKind.Installed, ResultKind.Problem).Items[0].Kind);
            Assert.False(Install(false, ResultKind.Problem).OffersRollback);
            Assert.Contains("yeniden başlat", Install(false, ResultKind.Problem).Subtitle);
            var item = new ResultItem("Ağ", "", ResultKind.Problem) { Rollback = new HistoryRow(new Screwdriver.Services.HistoryEntry()) };
            var report = ResultReport.ForInstall(new[] { item }, Array.Empty<string>(), false);
            Assert.True(report.OffersRollback);
            Assert.Equal("Önceki sürücüye dönmeniz önerilir.", report.Subtitle);
        }

        [Fact]
        public void Does_not_say_nothing_left_to_do_when_reboot_is_needed()
        {
            Assert.Contains("başka bir şey yok", Install(false, ResultKind.Installed).Subtitle);
            Assert.Equal("", Install(true, ResultKind.Installed).Subtitle);
        }

        private static InstalledDevice Device(string version) => new InstalledDevice
        {
            DriverVersion = Version.Parse(version), DriverDate = new DateTime(2026, 1, 1), MatchingId = "PCI\\A", HardwareIds = new[] { "PCI\\A" },
        };

        private static DeviceResult Result(string installed, DeviceStatus status, bool withUpdate) => new DeviceResult
        {
            Device = Device(installed), Status = status,
            Update = !withUpdate ? null : new DriverUpdate
            {
                Details = new CatalogDetails { Architecture = "AMD64", Version = new Version(2, 0, 0, 0), VersionDate = new DateTime(2026, 2, 1), HardwareIds = new[] { "PCI\\A" } },
            },
        };

        [Theory]
        [InlineData("1.0.0.0", "2.0.0.0", DeviceStatus.UpdateAvailable, true, DeviceStatus.UpToDate)]        // kuruldu
        [InlineData("1.0.0.0", "1.0.0.0", DeviceStatus.UpdateAvailable, true, DeviceStatus.UpdateAvailable)] // kurulamadı
        [InlineData("2.0.0.0", "1.0.0.0", DeviceStatus.UpToDate, true, DeviceStatus.UpdateAvailable)]        // aynı oturumda geri alındı
        [InlineData("2.0.0.0", "1.0.0.0", DeviceStatus.UpToDate, false, DeviceStatus.UpdateAvailable)]       // sonraki oturumda geri alındı
        [InlineData("1.0.0.0", "2.0.0.0", DeviceStatus.NotChecked, false, DeviceStatus.NotChecked)]
        public void Device_status_follows_the_driver_in_use(string before, string now, DeviceStatus status, bool withUpdate, DeviceStatus expected)
        {
            var result = Result(before, status, withUpdate);
            result.Refresh(Device(now), "AMD64");
            Assert.Equal(expected, result.Status);
            Assert.Equal(Version.Parse(now), result.Device.DriverVersion);
        }
    }
}
