using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
            Assert.False(new NvidiaRow(gpu, new NvidiaRelease { Version = "621.47" }, canExtract: true).CanInstall);
            var known = new NvidiaRelease { Version = "621.47", DownloadUrl = "https://us.download.nvidia.com/a.exe" };
            Assert.False(new NvidiaRow(gpu, known, canExtract: false).CanInstall);
            var row = new NvidiaRow(gpu, known, canExtract: true);
            Assert.Equal((true, "617.24", "nvidia-621.47"), (row.CanInstall, row.OldText, row.Key));
        }

        [Fact]
        public void Only_the_inf_for_this_card_is_chosen()
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                void Inf(string name, string id) => File.WriteAllText(Path.Combine(folder, name), $"[NVIDIA_Devices]\n%DEV% = Section001, {id}\n");
                string? Find(params string[] ids) => Path.GetFileName(Installer.FindInf(folder, new InstalledDevice { HardwareIds = ids }));
                Inf("nvaci.inf", @"PCI\VEN_10DE&DEV_2484&SUBSYS_11112222");
                Inf("nv_dispi.inf", @"PCI\VEN_10DE&DEV_2484");
                Inf("nvbli.inf", @"PCI\VEN_10DE&DEV_2484");
                Assert.Equal("nv_dispi.inf", Find(@"PCI\VEN_10DE&DEV_2484&SUBSYS_146B10DE", @"pci\ven_10de&dev_2484"));
                Assert.Equal("nvaci.inf", Find(@"PCI\VEN_10DE&DEV_2484&SUBSYS_11112222", @"PCI\VEN_10DE&DEV_2484"));
                Assert.Null(Find(@"PCI\VEN_10DE&DEV_248"));
                Assert.Null(Find(@"PCI\VEN_10DE&DEV_2484&SUBSYS_1111"));
            }
            finally { Directory.Delete(folder, recursive: true); }
        }

        [Fact]
        public async Task Only_the_driver_folder_is_extracted()
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var package = Path.Combine(folder, "paket.zip"); // tar biçimi içerikten tanır; .7z üretecek araç yok.
                using (var zip = new ZipArchive(File.Create(package), ZipArchiveMode.Create))
                    foreach (var name in new[] { "setup.exe", "NvApp/a.dll", "Display.Driver/nv_dispi.inf", "Display.Driver/alt/b.dll" }) zip.CreateEntry(name).Open().Dispose();
                await Tools.ExtractAsync(package, "Display.Driver", folder, CancellationToken.None);
                Assert.Equal(new[] { @"Display.Driver\alt\b.dll", @"Display.Driver\nv_dispi.inf" }, Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                    .Where(f => f != package).Select(f => f.Substring(folder.Length + 1)).OrderBy(f => f, StringComparer.Ordinal));
                await Assert.ThrowsAsync<InvalidOperationException>(() => Tools.ExtractAsync(package, "Yok", folder, CancellationToken.None));
            }
            finally { Directory.Delete(folder, recursive: true); }
        }

        [Theory]
        [InlineData("bsdtar 3.8.9 - libarchive 3.8.9 zlib/1.2.13.1-motley liblzma/5.8.3 bz2lib/1.0.8 libzstd/1.5.7", true)]
        [InlineData("bsdtar 3.3.2 - libarchive 3.3.2 zlib/1.2.5.f-ipp", false)]
        public void Old_tar_versions_cannot_open_the_package(string version, bool supported) => Assert.Equal(supported, Tools.SupportsLzma(version));

        [Fact]
        public void Problem_in_another_device_is_reported_with_its_name()
        {
            var gpu = new InstalledDevice { InstanceId = "GPU", Name = "RTX 3070" };
            var audio = new InstalledDevice { InstanceId = "SES", Name = "NVIDIA High Definition Audio" };
            Assert.Equal("Sorun.", Installer.FaultText(new[] { new DeviceFault(gpu, "Sorun.") }, new[] { gpu }));
            Assert.Equal("NVIDIA High Definition Audio: Sorun.", Installer.FaultText(new[] { new DeviceFault(audio, "Sorun.") }, new[] { gpu }));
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
