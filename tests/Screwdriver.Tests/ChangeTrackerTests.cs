using System;
using System.Collections.Generic;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class ChangeTrackerTests
    {
        private static readonly DateTime Installed = new DateTime(2026, 12, 29, 14, 6, 52);

        private static List<DriverChange> Diff(string oldVersion, string oldInf, string newVersion, string newInf, params HistoryEntry[] history) => ChangeTracker.Diff(
            new Dictionary<string, DriverState> { ["ağ"] = new DriverState { Version = oldVersion, Inf = oldInf } },
            new[] { new InstalledDevice { InstanceId = "ağ", Name = "Ağ kartı", DriverVersion = Version.Parse(newVersion), InfName = newInf, InstallDate = Installed } },
            history, DateTime.Now, _ => "Windows Update");

        [Fact]
        public void Change_made_by_another_program_is_logged()
        {
            var change = Assert.Single(Diff("1.0.0.0", "oem1.inf", "2.0.0.0", "oem2.inf"));
            Assert.Equal(("Ağ kartı", "1.0.0.0", "2.0.0.0", "Windows Update", "2026-12-29T14:06:52"), (change.DeviceName, change.OldVersion, change.NewVersion, change.Cause, change.At));
        }

        [Fact]
        public void Unchanged_and_inbox_drivers_are_not_logged()
        {
            Assert.Empty(Diff("1.0.0.0", "oem1.inf", "1.0.0.0", "oem9.inf"));
            Assert.Empty(Diff("10.0.1.0", "usb.inf", "10.0.2.0", "usb.inf"));
            Assert.Single(Diff("10.0.1.0", "usb.inf", "3.0.0.0", "oem1.inf"));
        }

        [Fact]
        public void Our_own_installs_and_rollbacks_are_not_logged_twice()
        {
            HistoryEntry Entry(bool rolledBack) => new HistoryEntry { DeviceName = "Ağ kartı", OldVersion = "1.0.0.0", NewVersion = "2.0.0.0", RolledBack = rolledBack };
            Assert.Empty(Diff("1.0.0.0", "oem1.inf", "2.0.0.0", "oem2.inf", Entry(false)));
            Assert.Empty(Diff("2.0.0.0", "oem2.inf", "1.0.0.0", "oem1.inf", Entry(true)));
            Assert.Single(Diff("1.0.0.0", "oem1.inf", "2.0.0.0", "oem2.inf", Entry(true))); // geri aldıktan sonra Windows Update yeniden kurmuş
        }

        [Fact]
        public void New_devices_are_only_remembered() => Assert.Empty(ChangeTracker.Diff(new Dictionary<string, DriverState>(),
            new[] { new InstalledDevice { InstanceId = "x", DriverVersion = new Version(1, 0), InfName = "oem1.inf" } }, Array.Empty<HistoryEntry>(), DateTime.Now, _ => ""));

        private const string Log = ">>>  [Driver Uninstall (DrvSetupUninstallDriver) - oem3.inf]\r\n>>>  Section start 2026/12/29 14:06:50.000\r\n      cmd: \"C:\\x\\baska.exe\"\r\n<<<  Section end 2026/12/29 14:06:55.000\r\n<<<  [Exit status: SUCCESS]\r\n\r\n" +
            ">>>  [Device Install (DiInstallDriver) - C:\\a\\b.inf]\r\n>>>  Section start 2026/12/29 14:06:51.100\r\n      cmd: \"C:\\WINDOWS\\uus\\AMD64\\wuaucltcore.exe\" /RunHandlerComServer\r\n     dvi: satır\r\n<<<  Section end 2026/12/29 14:06:53.000\r\n<<<  [Exit status: SUCCESS]\r\n";

        [Fact]
        public void Program_is_found_by_the_time_of_the_install()
        {
            Assert.Equal("Windows Update", SetupLog.FindCause(Log, Installed));
            Assert.Equal("", SetupLog.FindCause(Log, Installed.AddMinutes(5)));
        }

        [Theory]
        [InlineData("\"C:\\Program Files\\WindowsApps\\Microsoft.GamingServices_39.1_x64\\GamingServices.exe\"", "GamingServices")]
        [InlineData("\"D:\\Program Files\\IObit Driver Booster\\13.3.0\\DrvInstall\\DpInstX64.exe\" \"/i\"", "Driver Booster")]
        [InlineData("C:\\WINDOWS\\system32\\RunDll32.EXE \"C:\\Program Files\\NVIDIA Corporation\\Installer2\\x.dll\"", "NVIDIA")]
        [InlineData("lghub_software_manager.exe  --update_temp", "lghub_software_manager")]
        [InlineData("C:\\WINDOWS\\System32\\svchost.exe -k LocalSystem", "")]
        [InlineData("", "")]
        public void Program_name_is_recognizable(string command, string expected) => Assert.Equal(expected, SetupLog.Program(command));

        [Fact]
        public void History_row_shows_the_program_and_offers_no_rollback()
        {
            var row = new HistoryRow(new DriverChange { At = "2026-12-29T14:06:52", DeviceName = "Ağ", OldVersion = "1.0", NewVersion = "2.0", Cause = "Windows Update" });
            Assert.Equal("29 Ara 2026 14:06  ·  Windows Update", row.When);
            Assert.False(row.CanRollback);
        }
    }
}
