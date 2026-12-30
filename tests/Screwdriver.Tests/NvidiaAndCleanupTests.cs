using System;
using System.Collections.Generic;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class NvidiaAndCleanupTests
    {
        private const string Series = "<?xml version=\"1.0\"?><LookupValueSearch><LookupValues>" +
            "<LookupValue ParentID=\"120\"><Name>GeForce RTX 3070 Ti</Name><Value>965</Value></LookupValue>" +
            "<LookupValue ParentID=\"120\"><Name>GeForce RTX 3070</Name><Value>933</Value></LookupValue>" +
            "<LookupValue ParentID=\"123\"><Name>GeForce RTX 3070 Laptop GPU</Name><Value>939</Value></LookupValue></LookupValues></LookupValueSearch>";

        [Theory]
        [InlineData("NVIDIA GeForce RTX 3070", 120, 933)]
        [InlineData("NVIDIA GeForce RTX 3070 Laptop GPU", 123, 939)]
        public void Exact_card_model_is_found(string gpu, int series, int id) => Assert.Equal((series, id), NvidiaSource.FindProduct(Series, gpu));

        [Fact]
        public void Unknown_card_is_not_guessed() => Assert.Null(NvidiaSource.FindProduct(Series, "NVIDIA GeForce RTX 30"));

        private static string Reply(string version, string url) => "{\"Success\":\"1\",\"IDS\":[{\"downloadInfo\":{\"Version\":\"" + version +
            "\",\"ReleaseDateTime\":\"Tue Dec 01, 2026\",\"DownloadURLFileSize\":\"1.04 GB\",\"DetailsURL\":\"" + url + "\"}}]}";

        [Fact]
        public void Release_is_read()
        {
            var r = NvidiaSource.ParseRelease(Reply("621.47", "https://www.nvidia.com/en-us/drivers/details/288950/"))!;
            Assert.Equal(("621.47", "2026-12-01", "1.04 GB", "https://www.nvidia.com/en-us/drivers/details/288950/"), (r.Version, r.Released, r.Size, r.Url));
        }

        [Theory]
        [InlineData("https://nvidia.com.kotu.example/x")]
        [InlineData("http://www.nvidia.com/x")]
        [InlineData("file:///C:/Windows/System32/calc.exe")]
        public void Only_nvidia_pages_are_opened(string url) => Assert.StartsWith("https://www.nvidia.com/", NvidiaSource.ParseRelease(Reply("1.0", url))!.Url);

        private static string Download(string url) => NvidiaSource.ParseRelease(Reply("621.47", "").Replace("\"DetailsURL\"", "\"DownloadURL\":\"" + url + "\",\"DetailsURL\""))!.DownloadUrl;

        [Fact]
        public void Download_address_is_read()
        {
            const string url = "https://us.download.nvidia.com/Windows/621.47/621.47-desktop-win10-win11-64bit-international-dch-whql.exe";
            Assert.Equal(url, Download(url));
            Assert.Equal(url, Download(Uri.EscapeDataString(url)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("http://us.download.nvidia.com/a.exe")]
        [InlineData("https://us.download.nvidia.com:8443/a.exe")]
        [InlineData("https://us.download.nvidia.com/a.msi")]
        [InlineData("https://download.nvidia.com.kotu.example/a.exe")]
        [InlineData("https://kotudownload.nvidia.com/a.exe")]
        [InlineData("https://us.download.nvidia.com@kotu.example/a.exe")]
        public void Only_nvidias_download_server_is_accepted(string url) => Assert.Equal("", Download(url));

        [Fact]
        public void Install_is_offered_only_when_the_address_is_known()
        {
            var gpu = new InstalledDevice { Name = "NVIDIA GeForce RTX 3070", DriverVersion = new Version(32, 0, 16, 1724) };
            Assert.False(new NvidiaRow(gpu, new NvidiaRelease { Version = "621.47" }).CanInstall);
            var row = new NvidiaRow(gpu, new NvidiaRelease { Version = "621.47", DownloadUrl = "https://us.download.nvidia.com/a.exe" });
            Assert.Equal((true, "617.24", "nvidia-621.47"), (row.CanInstall, row.OldText, row.Key));
        }

        [Theory]
        [InlineData(0, false, true, false)]
        [InlineData(1, true, false, false)]
        [InlineData(2, false, false, true)]
        [InlineData(-522190823, false, false, true)]
        public void Nvidias_exit_code_is_understood(int code, bool reboot, bool applied, bool failed)
        {
            var result = Installer.ReadNvidiaExit(code);
            Assert.Equal((reboot, applied, failed), (result.Reboot, result.IsApplied, result.Error != null));
        }

        [Fact]
        public void Install_does_not_start_without_enough_space()
        {
            Installer.CheckSpace(10L << 30);
            Assert.Contains("9 GB", Assert.Throws<InvalidOperationException>(() => Installer.CheckSpace((10L << 30) - 1)).Message);
        }

        [Theory]
        [InlineData("{\"Success\":\"0\"}")]
        [InlineData("{\"IDS\":[]}")]
        [InlineData("{\"IDS\":[{\"downloadInfo\":{\"Version\":\"yok\"}}]}")]
        public void Unexpected_reply_gives_no_release(string json) => Assert.Null(NvidiaSource.ParseRelease(json));

        [Theory]
        [InlineData("32.0.16.2147", "621.47")]
        [InlineData("32.0.15.6094", "560.94")]
        [InlineData("31.0.15.0012", "500.12")]
        public void Windows_version_maps_to_nvidia_number(string windows, string number) => Assert.Equal(number, NvidiaSource.DriverNumber(Version.Parse(windows)));

        [Theory]
        [InlineData("621.47", false)]
        [InlineData("620.99", false)]
        [InlineData("621.48", true)]
        [InlineData("622.02", true)]
        public void Only_newer_releases_are_announced(string latest, bool newer) =>
            Assert.Equal(newer, NvidiaSource.IsNewer(new NvidiaRelease { Version = latest }, new Version(32, 0, 16, 2147)));

        private static DriverPackage Package(string inf, string version, string date, bool used = false, string original = "a.inf") => new DriverPackage
        {
            InfName = inf, OriginalName = original, Provider = "Intel", Version = Version.Parse(version), Date = DateTime.Parse(date), Devices = used ? new[] { "Kart" } : Array.Empty<string>(),
        };

        private static string[] Old(ICollection<string> needed, params DriverPackage[] packages) => DriverPackage.Superseded(packages, needed).Select(p => p.Old.InfName).OrderBy(n => n).ToArray();

        [Fact]
        public void Only_older_unused_copies_are_removable() => Assert.Equal(new[] { "oem1.inf", "oem2.inf" }, Old(Array.Empty<string>(),
            Package("oem1.inf", "1.0", "2024-01-01"), Package("oem2.inf", "2.0", "2025-01-01"), Package("oem3.inf", "3.0", "2026-01-01", used: true),
            Package("oem4.inf", "4.0", "2026-06-01"), Package("oem5.inf", "1.0", "2020-01-01", original: "tek.inf")));

        [Fact]
        public void Old_copy_still_used_by_a_device_is_kept() => Assert.Empty(Old(Array.Empty<string>(),
            Package("oem1.inf", "1.0", "2024-01-01", used: true), Package("oem2.inf", "2.0", "2025-01-01", used: true)));

        [Fact]
        public void Newest_copy_stays_when_no_device_is_plugged_in() => Assert.Equal(new[] { "oem1.inf" }, Old(Array.Empty<string>(),
            Package("oem1.inf", "1.0", "2024-01-01"), Package("oem2.inf", "2.0", "2025-01-01")));

        [Fact]
        public void Drivers_needed_for_rollback_are_kept()
        {
            var needed = History.NeededInfs(new[]
            {
                new HistoryEntry { OldInf = "OEM1.inf" }, new HistoryEntry { OldInf = "oem2.inf", Backup = "yedek" }, new HistoryEntry { OldInf = "oem3.inf", RolledBack = true },
            });
            Assert.Equal(new[] { "oem2.inf", "oem3.inf" }, Old(needed, Package("oem1.inf", "1.0", "2024-01-01"), Package("oem2.inf", "1.1", "2024-02-01"),
                Package("oem3.inf", "1.2", "2024-03-01"), Package("oem4.inf", "3.0", "2026-01-01", used: true)));
        }

        [Fact]
        public void Rollback_is_refused_when_windows_reused_the_package_name()
        {
            var entries = new[] { new HistoryEntry { DeviceName = "Ağ", NewInf = "oem3.inf", NewVersion = "2.1.5.15" }, new HistoryEntry { DeviceName = "Ağ", NewInf = "oem3.inf", NewVersion = "2.1.5.15", RolledBack = true } };
            var ours = new DriverPackage { InfName = "OEM3.inf", Version = new Version(2, 1, 5, 15) };
            Assert.Same(entries[0], Assert.Single(History.FindRollback(entries, ours, new[] { "Ağ" })));
            Assert.Single(History.FindRollback(entries, ours, Array.Empty<string>())); // aygıt kaybolmuş
            Assert.Empty(History.FindRollback(entries, ours, new[] { "Klavye" }));
            Assert.Empty(History.FindRollback(entries, new DriverPackage { InfName = "oem3.inf", Version = new Version(1, 1, 57, 4385) }, new[] { "Ağ" }));
            Assert.Empty(History.FindRollback(entries, new DriverPackage { InfName = "oem4.inf", Version = new Version(2, 1, 5, 15) }, new[] { "Ağ" }));
        }

        [Fact]
        public void Problem_row_explains_and_advises()
        {
            ProblemRow Row(int code, DeviceStatus status = DeviceStatus.NotChecked) => new ProblemRow(new DeviceResult
            {
                Status = status, Update = status == DeviceStatus.UpdateAvailable ? new DriverUpdate() : null,
                Device = new InstalledDevice { Name = "Bilinmeyen aygıt", ProblemCode = code, HardwareIds = new[] { @"PCI\VEN_1&DEV_2&SUBSYS_3&REV_4", @"PCI\VEN_1&DEV_2&SUBSYS_3" } },
            });
            Assert.Contains("kod 28", Row(28).Text);
            Assert.EndsWith(@"PCI\VEN_1&DEV_2&SUBSYS_3", Row(28).Source);
            Assert.Contains("üreticinin sitesinden", Row(28).Advice);
            Assert.Contains("Güncellemeler sekmesinde bir sürücü var", Row(28, DeviceStatus.UpdateAvailable).Advice);
            Assert.True(ProblemRow.Applies(new InstalledDevice { ProblemCode = 14 }));
            Assert.False(ProblemRow.Applies(new InstalledDevice { ProblemCode = 22 }));
        }
    }
}
