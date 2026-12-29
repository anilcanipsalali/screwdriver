using System;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Xunit;

namespace Screwdriver.Tests
{
    public class UpdateMatcherTests
    {
        private const int Build = 26300;

        private static InstalledDevice Nic(string matchingId = @"PCI\VEN_8086&DEV_15F3&REV_03") => new InstalledDevice
        {
            InstanceId = @"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043&REV_03\6&1&0&1",
            Provider = "Intel",
            InfName = "oem73.inf",
            DriverVersion = new Version(2, 1, 5, 12),
            DriverDate = new DateTime(2026, 3, 24),
            MatchingId = matchingId,
            HardwareIds = new[] { @"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043&REV_03", @"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043", @"PCI\VEN_8086&DEV_15F3&CC_020000" },
            CompatibleIds = new[] { @"PCI\VEN_8086&DEV_15F3&REV_03", @"PCI\VEN_8086&DEV_15F3", @"PCI\VEN_8086&CC_0200" },
        };

        private static CatalogDetails Package(string version = "2.1.5.15", string date = "2026-07-22",
            string id = @"pci\ven_8086&dev_15f3&rev_03", string arch = "AMD64") => new CatalogDetails
        {
            Architecture = arch, Version = Version.Parse(version), VersionDate = DateTime.Parse(date), HardwareIds = new[] { id },
        };

        private static CatalogEntry Entry(string version, string products = "Windows 11 Client, version 24H2 and later, Servicing Drivers",
            string title = "Intel Net Driver Update", string classification = "Drivers (Networking)") => new CatalogEntry
        {
            UpdateId = Guid.NewGuid().ToString(), Title = title, Products = products, Classification = classification, Version = Version.Parse(version),
        };

        [Fact]
        public void Newer_package_for_same_id_is_an_upgrade() => Assert.True(UpdateMatcher.IsUpgrade(Nic(), Package(), "AMD64"));

        [Theory]
        [InlineData("2.1.5.12", "2026-07-22")] // aynı sürüm
        [InlineData("2.1.4.0", "2026-07-22")]  // eski sürüm
        [InlineData("9.0.0.0", "2025-01-01")]  // sürümü büyük, tarihi eski: Windows kurmaz
        public void Not_newer_is_not_an_upgrade(string version, string date) =>
            Assert.False(UpdateMatcher.IsUpgrade(Nic(), Package(version, date), "AMD64"));

        [Fact]
        public void Wrong_architecture_is_rejected() => Assert.False(UpdateMatcher.IsUpgrade(Nic(), Package(arch: "ARM64"), "AMD64"));

        [Fact]
        public void Package_for_other_hardware_is_rejected() =>
            Assert.False(UpdateMatcher.IsUpgrade(Nic(), Package(id: @"pci\ven_8086&dev_15f2"), "AMD64"));

        [Fact]
        public void Less_specific_match_than_current_driver_is_rejected() =>
            Assert.False(UpdateMatcher.IsUpgrade(Nic(@"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043"), Package(), "AMD64"));

        [Fact]
        public void Device_without_driver_accepts_any_supported_package()
        {
            var d = Nic(); d.DriverVersion = null; d.DriverDate = null; d.MatchingId = ""; d.ProblemCode = 28;
            Assert.True(UpdateMatcher.IsCheckable(d));
            Assert.True(UpdateMatcher.IsUpgrade(d, Package("1.0.0.0", "2015-01-01", @"PCI\VEN_8086&DEV_15F3"), "AMD64"));
        }

        [Fact]
        public void Search_ids_skip_class_ids_and_ids_below_current_match() =>
            Assert.Equal(new[] { @"PCI\VEN_8086&DEV_15F3&REV_03", @"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043" }, UpdateMatcher.SearchIds(Nic()));

        [Fact]
        public void Search_ids_keep_the_exact_id_the_current_driver_uses() =>
            Assert.Equal(new[] { @"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043&REV_03" },
                UpdateMatcher.SearchIds(Nic(@"PCI\VEN_8086&DEV_15F3&SUBSYS_87D21043&REV_03")));

        [Fact]
        public void Id_the_current_driver_uses_is_searched_first_even_after_many_specific_ids()
        {
            var d = Nic(@"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E");
            d.HardwareIds = new[] { @"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E&A_1", @"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E&A_2", @"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E&A_3", @"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E&A_4", d.MatchingId };
            Assert.Equal(d.MatchingId, UpdateMatcher.SearchIds(d)[0]);
            Assert.Equal(4, UpdateMatcher.SearchIds(d).Count);
        }

        [Fact]
        public void Search_ids_skip_vendor_only_ids()
        {
            var d = Nic(); d.DriverVersion = null; d.CompatibleIds = Array.Empty<string>();
            d.HardwareIds = new[] { @"PCI\VEN_10DE", @"HDAUDIO\FUNC_01&CTLR_VEN_10DE&CTLR_DEV_228B&VEN_10DE", @"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E", @"ACPI\AMDI0010" };
            Assert.Equal(new[] { @"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E", @"ACPI\AMDI0010" }, UpdateMatcher.SearchIds(d));
        }

        [Fact]
        public void Shortlist_orders_by_version_then_closest_windows()
        {
            var older = Entry("2.1.5.13");
            var oldTarget = Entry("2.1.5.15", "Windows 10, Vibranium and later, Servicing Drivers");
            var newTarget = Entry("2.1.5.15", "Windows 11 Client, version 25H2 and later, Servicing Drivers");
            Assert.Equal(new[] { newTarget, oldTarget, older }, UpdateMatcher.Shortlist(Nic(), new[] { older, oldTarget, newTarget }, Build));
        }

        [Fact]
        public void Shortlist_drops_unsuitable_rows() => Assert.Empty(UpdateMatcher.Shortlist(Nic(), new[]
        {
            Entry("2.1.5.12"),
            Entry("3.0.0.0", "Windows 11 Client, version 26H1 and later, Servicing Drivers"),
            Entry("3.0.0.0", "Windows Server 2025 and later, Servicing Drivers"),
            Entry("3.0.0.0", title: "Intel - Extension - 3.0.0.0"),
            Entry("3.0.0.0", classification: "Security Updates"),
        }, Build));

        [Theory]
        [InlineData(@"ROOT\MEDIA\0000", "FxSound", "oem1.inf", false)]
        [InlineData(@"PCI\VEN_1022&DEV_1480\1", "Microsoft", "machine.inf", false)]
        [InlineData(@"PCI\VEN_1022&DEV_790B\1", "Advanced Micro Devices, Inc", "oem5.inf", true)]
        [InlineData(@"SWC\VEN_MSFT&AUDIO\1", "Microsoft Corporation", "oem9.inf", true)]
        public void Only_real_hardware_with_vendor_drivers_is_checked(string instance, string provider, string inf, bool expected)
        {
            var d = Nic(); d.InstanceId = instance; d.Provider = provider; d.InfName = inf;
            Assert.Equal(expected, UpdateMatcher.IsCheckable(d));
        }

        [Theory]
        [InlineData("Windows 10, Vibranium and later, Servicing Drivers", 19041)]
        [InlineData("Windows - Client, version 21H2 and later, Servicing Drivers", 22000)]
        [InlineData("Windows 10 version 1803 and Later Servicing Drivers", 17134)]
        [InlineData("Windows 10, version 1809 and later, Servicing Drivers, Windows 11 Client, version 24H2 and later, Servicing Drivers", 26100)]
        [InlineData("Windows 10 and later drivers", 10240)]
        [InlineData("Windows 11 Client, version 26H1 and later, Servicing Drivers", null)]
        [InlineData("Windows 7", null)]
        public void Windows_target_is_understood(string products, int? expected) =>
            Assert.Equal(expected, WindowsRelease.BestTarget(products, Build));

        [Fact]
        public void Short_versions_equal_their_padded_form() => Assert.Equal(new Version(5, 1, 0, 0), Versions.Parse("5.1"));
    }

    public class DownloadUrlTests
    {
        [Fact]
        public void Http_is_upgraded_to_https() => Assert.Equal("https://download.windowsupdate.com/d/a.cab",
            Installer.SafeDownloadUrl("http://download.windowsupdate.com/d/a.cab").AbsoluteUri);

        [Theory]
        [InlineData("https://example.com/a.cab")]
        [InlineData("https://evilwindowsupdate.com/a.cab")]
        [InlineData("https://windowsupdate.com.example.org/a.cab")]
        public void Foreign_hosts_are_refused(string url) => Assert.Throws<InvalidOperationException>(() => Installer.SafeDownloadUrl(url));
    }

    public class DeviceScannerTests
    {
        [Fact]
        public void Reads_this_computers_devices()
        {
            var devices = DeviceScanner.GetDevices();
            Assert.Contains(devices, d => d.HasDriver && d.InfName.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) && d.HardwareIds.Count > 0);
            Assert.Equal(devices.Count, devices.Select(d => d.InstanceId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }
}
