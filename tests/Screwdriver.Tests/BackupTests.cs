using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class BackupTests
    {
        private static string Driver(string inf, string original, string provider, string version, string device = "", string extension = "") =>
            $"<Driver DriverName=\"{inf}\"><OriginalName>{original}</OriginalName><ProviderName>{provider}</ProviderName><ClassName>Net</ClassName>"
            + (extension.Length > 0 ? $"<ExtensionId>{extension}</ExtensionId>" : "") + $"<DriverVersion>{version}</DriverVersion>"
            + (device.Length > 0 ? $"<Devices><Device InstanceId=\"X\"><DeviceDescription>{device}</DeviceDescription></Device></Devices>" : "") + "</Driver>";

        private static IReadOnlyList<DriverPackage> Parse(params string[] drivers) =>
            DriverPackage.Parse(XDocument.Parse("<PnpUtil>" + string.Concat(drivers) + "</PnpUtil>"));

        private static string[] Chosen(params string[] drivers) => DriverPackage.ForBackup(Parse(drivers)).Select(p => p.InfName).ToArray();

        [Fact]
        public void Reads_pnputil_listing()
        {
            var p = Parse(Driver("oem40.inf", "e2fn.inf", "Intel", "07/22/2026 2.1.5.15", "Intel I225-V")).Single();
            Assert.Equal("oem40.inf", p.InfName);
            Assert.Equal("e2fn.inf", p.OriginalName);
            Assert.Equal(new Version(2, 1, 5, 15), p.Version);
            Assert.Equal(new DateTime(2026, 7, 22), p.Date);
            Assert.Equal(new[] { "Intel I225-V" }, p.Devices);
        }

        [Fact]
        public void Used_package_wins_over_newer_unused_copy() => Assert.Equal(new[] { "oem1.inf" }, Chosen(
            Driver("oem1.inf", "a.inf", "Intel", "01/01/2025 1.0.0.0", "Kart"), Driver("oem2.inf", "a.inf", "Intel", "01/01/2026 2.0.0.0")));

        [Fact]
        public void Newest_copy_is_kept_for_devices_not_plugged_in() => Assert.Equal(new[] { "oem2.inf" }, Chosen(
            Driver("oem1.inf", "usb.inf", "Samsung", "01/01/2025 1.0.0.0"), Driver("oem2.inf", "usb.inf", "Samsung", "01/01/2026 2.0.0.0")));

        [Fact]
        public void Unused_microsoft_packages_are_left_out() => Assert.Equal(new[] { "oem2.inf" }, Chosen(
            Driver("oem1.inf", "ntprint.inf", "Microsoft", "06/21/2006 10.0.0.0"), Driver("oem2.inf", "voice.inf", "Microsoft Corporation", "01/01/2026 1.0.0.0", "Ses")));

        [Fact]
        public void Different_extensions_with_same_file_name_are_both_kept() => Assert.Equal(2, Chosen(
            Driver("oem1.inf", "ext.inf", "LG", "01/01/2026 1.0.0.0", extension: "{A}"), Driver("oem2.inf", "ext.inf", "LG", "01/01/2026 1.0.0.0", extension: "{B}")).Length);

        [Fact]
        public void Folder_names_are_short_and_valid()
        {
            var p = new DriverPackage { DeviceClass = "SoftwareComponent", Provider = "Çok/Uzun:Üretici Adı", InfName = "oem60.inf" };
            Assert.Equal("SoftwareComponent_okUzunretici_oem60", p.FolderName);
            Assert.Equal("Net_Intel_oem40", new DriverPackage { DeviceClass = "Net", Provider = "Intel, Inc.", InfName = "oem40.inf" }.FolderName);
        }

        [Theory]
        [InlineData("..", "a.inf")]
        [InlineData(@"..\..\Windows", "a.inf")]
        [InlineData(@"C:\x", "a.inf")]
        [InlineData("ok", @"..\a.inf")]
        [InlineData("ok", "a.exe")]
        public void Manifest_cannot_point_outside_the_backup(string folder, string inf) =>
            Assert.Throws<InvalidOperationException>(() => BackupService.InfPath(@"D:\yedek", new BackupItem { Folder = folder, Inf = inf }));

        [Fact]
        public void Manifest_path_is_inside_the_backup() =>
            Assert.Equal(@"D:\yedek\Net - Intel, Inc.\a.inf", BackupService.InfPath(@"D:\yedek", new BackupItem { Folder = "Net - Intel, Inc.", Inf = "a.inf" }));

        [Fact]
        public void Folder_without_manifest_is_not_a_backup() => Assert.Null(BackupService.Load(Path.GetTempPath()));

        [Fact]
        public void Only_the_newest_backups_of_a_device_are_kept()
        {
            HistoryEntry Entry(string device, string backup) => new HistoryEntry { DeviceName = device, Backup = backup };
            var entries = new List<HistoryEntry> { Entry("Ağ", "c"), Entry("Ağ", ""), Entry("Ağ", "b"), Entry("Ses", "b"), Entry("Ağ", "a"), Entry("Ses", "a2") };
            Assert.Equal(new[] { "a" }, History.TrimBackups(entries, 2));
            Assert.Equal(new[] { "c", "", "b", "b", "", "a2" }, entries.Select(e => e.Backup));
        }

        [Fact]
        public void Backup_still_used_by_another_device_is_not_reported_as_unused()
        {
            var entries = new[] { ("Ağ", "c"), ("Ağ", "b"), ("Ağ", "a"), ("Ses", "a") }.Select(e => new HistoryEntry { DeviceName = e.Item1, Backup = e.Item2 }).ToList();
            Assert.Empty(History.TrimBackups(entries, 2));
        }

        [Fact]
        public void Restore_report_tells_the_outcome()
        {
            var ok = new ResultItem("Ağ", "", ResultKind.Installed);
            var bad = new ResultItem("Ses", "", ResultKind.Failed);
            ResultReport Report(bool completed, params ResultItem[] items) => ResultReport.ForRestore(items, Array.Empty<string>(), false, completed);
            Assert.Equal("Sürücüler zaten yerinde", Report(true).Title);
            Assert.Equal("1 aygıtın sürücüsü geri yüklendi", Report(true, ok).Title);
            Assert.Equal("1 aygıtın sürücüsü geri yüklendi, 1 paket eklenemedi", Report(true, ok, bad).Title);
            Assert.Equal("bad", Report(false).Tone);
        }
    }
}
