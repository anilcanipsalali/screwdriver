using System;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class DetailsTests
    {
        [Theory]
        [InlineData("Intel(R) Ethernet Controller I225-V", "intel", true)]
        [InlineData("Intel(R) Ethernet Controller I225-V", "INTEL ethernet", true)]
        [InlineData("Intel(R) Ethernet Controller I225-V", "ıntel", true)]
        [InlineData("Giriş aygıtı", "giris AYGITI", true)]
        [InlineData("Realtek Audio", "intel", false)]
        [InlineData("Realtek Audio", "realtek usb", false)]
        [InlineData("Realtek Audio", "  ", true)]
        public void Search_ignores_case_and_turkish_letters(string text, string query, bool found) => Assert.Equal(found, SearchText.Matches(text, query));

        [Fact]
        public void Firmware_prefers_a_real_product_name_over_placeholders()
        {
            var desktop = FirmwareInfo.Create("ASUS", "System Product Name", "ASUSTeK COMPUTER INC.", "ROG STRIX B550-F GAMING", "2604", "02/25/2022");
            Assert.Equal(("ROG STRIX B550-F GAMING", "ASUSTeK COMPUTER INC.", new DateTime(2022, 2, 25)), (desktop.Model, desktop.Manufacturer, desktop.Date));
            Assert.EndsWith("searchKey=ROG%20STRIX%20B550-F%20GAMING", desktop.SupportUrl);
            var laptop = FirmwareInfo.Create("LENOVO", "20XW0026", "LENOVO", "ABC123", "N32ET", "");
            Assert.Equal(("20XW0026", (DateTime?)null, "https://support.lenovo.com"), (laptop.Model, laptop.Date, laptop.SupportUrl));
            Assert.Null(FirmwareInfo.Create("", "Default string", "Bilinmeyen A.Ş.", "X1", "1.0", "bozuk").SupportUrl);
        }

        private static InstalledDevice Device(string id, string name, string deviceClass = "Net") => new InstalledDevice
        {
            InstanceId = id, Name = name, DeviceClass = deviceClass, Provider = "Intel", InfName = "oem3.inf", DriverVersion = new Version(2, 1, 5, 15),
            HardwareIds = new[] { @"PCI\VEN_8086&DEV_15F3&SUBSYS_1&REV_03", @"PCI\VEN_8086&DEV_15F3&SUBSYS_1" },
        };

        [Fact]
        public void Report_leaves_out_personal_names_and_instance_ids()
        {
            var results = new[]
            {
                new DeviceResult { Device = Device(@"PCI\VEN_8086&DEV_15F3\SERI-NO-123", "Intel I225-V"), Status = DeviceStatus.UpToDate },
                new DeviceResult { Device = Device(@"USB\VID_04E8\R58N", "Ayşe'nin telefonu", "WPD"), Status = DeviceStatus.NotInCatalog },
                new DeviceResult { Device = Device(@"BTHENUM\DEV_1", "Ayşe'nin kulaklığı", "Bluetooth"), Status = DeviceStatus.Failed, Error = @"C:\Users\ayse\AppData\x bulunamadı" },
            };
            var report = ProblemReport.Create(results, FirmwareInfo.Create("", "", "ASUS", "B550", "1", ""), new Settings(), new[] { "12:00 deneme" });
            Assert.Contains("Intel I225-V", report);
            Assert.Contains("(WPD device)", report);
            Assert.Contains("12:00 deneme", report);
            foreach (var secret in new[] { "Ayşe", "SERI-NO", "R58N", @"\ayse" }) Assert.DoesNotContain(secret, report);
        }

        [Fact]
        public void User_and_computer_names_are_hidden_only_as_whole_words() => Assert.Equal(
            "<user folder>\\Desktop <user> <computer> malina \"<user folder>\"",
            ProblemReport.Anonymize("D:\\Profil\\Ali\\Desktop ALI pc-1 malina \"C:\\Users\\baska kisi\"", "ali", "PC-1", @"D:\Profil\Ali"));

        [Fact]
        public void Details_show_the_driver_its_signer_and_only_this_devices_history()
        {
            var history = new[] { new HistoryRow(new HistoryEntry { DeviceName = "Intel I225-V" }), new HistoryRow(new HistoryEntry { DeviceName = "Başka" }) };
            var details = new DeviceDetails(new DeviceResult { Device = Device(@"PCI\X\1", "Intel I225-V"), Status = DeviceStatus.UpToDate },
                new DriverPackage { OriginalName = "e2fn.inf", Signer = "Microsoft Windows Hardware Compatibility Publisher" }, history);
            Assert.Contains(details.Fields, f => f.Value.StartsWith("Microsoft Windows Hardware"));
            Assert.Contains(details.Fields, f => f.Value == "oem3.inf (e2fn.inf)");
            Assert.DoesNotContain(details.Fields, f => f.Value.Length == 0);
            Assert.Single(details.History);
            Assert.False(details.HasProblem);
            Assert.EndsWith("q=PCI%5CVEN_8086%26DEV_15F3%26SUBSYS_1", details.LinkUrl);
        }

        [Theory]
        [InlineData(@"C:\Users\x\AppData\Local\Microsoft\WinGet\Packages\a.b_Microsoft.Winget.Source_8\Screwdriver.exe", true)]
        [InlineData(@"C:\Users\x\AppData\Local\Microsoft\WinGet\Links\Screwdriver.exe", true)]
        [InlineData(@"D:\Uygulamalar\Screwdriver.exe", false)]
        public void Copy_installed_by_winget_is_recognized(string exe, bool managed) => Assert.Equal(managed, AppUpdater.IsManagedByWinget(exe));
    }
}
