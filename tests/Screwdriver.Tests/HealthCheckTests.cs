using System;
using System.Collections.Generic;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class HealthCheckTests
    {
        private static IReadOnlyDictionary<string, InstalledDevice> State(params (string Id, string Version, int Problem)[] devices) => devices.ToDictionary(d => d.Id, d =>
            new InstalledDevice { InstanceId = d.Id, Name = d.Id, DriverVersion = Version.Parse(d.Version), InfName = "oem" + d.Version[0] + ".inf", ProblemCode = d.Problem });

        private static readonly IReadOnlyDictionary<string, InstalledDevice> Before = State(("ağ", "1.0", 0), ("ses", "1.0", 0));

        /// <summary>Verilen durumları sırayla okutur; sonuncusu yinelenir.</summary>
        private static (IReadOnlyList<DeviceFault> Faults, int Reads) Settle(params IReadOnlyDictionary<string, InstalledDevice>[] states)
        {
            var reads = 0;
            var result = HealthCheck.Settle(Before, new[] { "ağ" }, true, () => states[Math.Min(reads++, states.Length - 1)], () => { });
            return (result.Faults, reads);
        }

        private static readonly IReadOnlyDictionary<string, InstalledDevice>
            Working = State(("ağ", "2.0", 0), ("ses", "1.0", 0)), Broken = State(("ağ", "2.0", 43), ("ses", "1.0", 0)), Gone = State(("ses", "1.0", 0));

        [Fact]
        public void Working_device_needs_several_good_reads() => Assert.Equal((0, 3), (Settle(Working).Faults.Count, Settle(Working).Reads));

        [Fact]
        public void Fault_that_appears_late_is_caught() => Assert.Contains("kod 43", Assert.Single(Settle(Working, Working, Broken).Faults).Text);

        [Fact]
        public void Device_that_restarts_and_recovers_is_not_a_fault() => Assert.Equal((0, 6), (Settle(Gone, Broken, Gone, Working).Faults.Count, Settle(Gone, Broken, Gone, Working).Reads));

        [Fact]
        public void Device_that_never_returns_is_reported() => Assert.Equal("Aygıt artık görünmüyor.", Assert.Single(Settle(Gone).Faults).Text);

        [Fact]
        public void Checking_gives_up_after_a_while() => Assert.Equal(12, Settle(Broken).Reads);

        [Fact]
        public void Unrelated_devices_and_old_faults_are_not_blamed_on_the_driver()
        {
            var before = State(("ağ", "1.0", 10), ("ses", "1.0", 0));
            var now = State(("ağ", "2.0", 10), ("ses", "1.0", 43));
            Assert.Empty(HealthCheck.Faults(before, now, new[] { "ağ" }, onlyNew: true));
            Assert.Equal("ağ", Assert.Single(HealthCheck.Faults(before, now, new[] { "ağ" }, onlyNew: false)).Device.Name);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(14, false)] // yeniden başlatma bekliyor
        [InlineData(22, false)] // kullanıcı kapatmış
        [InlineData(45, false)] // takılı değil
        [InlineData(10, true)]
        [InlineData(43, true)]
        [InlineData(999, true)]
        public void Only_real_faults_count(int code, bool fault) => Assert.Equal(fault, HealthCheck.IsFault(code));

        [Theory]
        [InlineData("Driver package added successfully.\nPublished Name:         oem40.inf\n", "oem40.inf")]
        [InlineData("Yayımlanan Ad: OEM7.INF (e2fn.inf)", "oem7.inf")]
        [InlineData("oem1.inf\noem2.inf", null)]
        [InlineData("hata", null)]
        public void Published_name_is_read_in_any_language(string output, string? expected) => Assert.Equal(expected, Installer.PublishedName(output));

        [Fact]
        public void History_shows_only_faults_that_came_after_the_update()
        {
            string Problem(int now, int old, bool rolledBack = false) =>
                new HistoryRow(new HistoryEntry { OldProblem = old, RolledBack = rolledBack }, new InstalledDevice { ProblemCode = now }).Problem;
            Assert.Contains("kod 43", Problem(43, 0));
            Assert.Equal("", Problem(43, 43));
            Assert.Equal("", Problem(43, 0, rolledBack: true));
            Assert.Equal("", Problem(0, 0));
        }
    }
}
