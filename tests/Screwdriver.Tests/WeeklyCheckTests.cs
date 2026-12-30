using System;
using System.Linq;
using System.Xml.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Xunit;

namespace Screwdriver.Tests
{
    public class WeeklyCheckTests
    {
        private static string Value(XElement task, string name) => task.Descendants().Single(e => e.Name.LocalName == name).Value;

        [Theory]
        [InlineData("2026-12-29T20:00:00", "2027-01-04T12:00:00")] // salı
        [InlineData("2027-01-04T11:59:00", "2027-01-04T12:00:00")] // pazartesi, saatinden önce
        [InlineData("2027-01-04T12:00:00", "2027-01-11T12:00:00")] // pazartesi, saatinde
        [InlineData("2027-01-03T23:00:00", "2027-01-04T12:00:00")] // pazar
        public void First_run_is_the_next_monday_noon(string now, string expected) =>
            Assert.Equal(expected, Value(WeeklyCheck.TaskXml("x.exe", "S-1", DateTime.Parse(now), DayOfWeek.Monday, 12), "StartBoundary"));

        [Fact]
        public void Task_runs_without_admin_rights_and_quotes_the_path()
        {
            var task = WeeklyCheck.TaskXml(@"D:\Araçlar & Dosyalar\Screwdriver.exe", "S-1", DateTime.Now, DayOfWeek.Friday, 21);
            Assert.Equal("LeastPrivilege", Value(task, "RunLevel"));
            Assert.Equal("\"D:\\Araçlar & Dosyalar\\Screwdriver.exe\"", Value(XElement.Parse(task.ToString()), "Command"));
            Assert.Equal("--check", Value(task, "Arguments"));
            Assert.Equal("Friday", task.Descendants().Single(e => e.Name.LocalName == "DaysOfWeek").Elements().Single().Name.LocalName);
            Assert.EndsWith("T21:00:00", Value(task, "StartBoundary"));
        }

        private static DeviceResult Result(string name, string id, DeviceStatus status = DeviceStatus.UpdateAvailable) => new DeviceResult
        {
            Device = new InstalledDevice { Name = name }, Status = status,
            Update = new DriverUpdate { Details = new CatalogDetails { UpdateId = id } },
        };

        [Fact]
        public void Ignored_installed_and_repeated_packages_are_not_announced() => Assert.Equal(new[] { "Ağ" }, WeeklyCheck.Pending(
            new[] { Result("Ağ", "1"), Result("Ağ 2", "1"), Result("Ses", "2"), Result("USB", "3", DeviceStatus.UpToDate) }, new[] { "2" }, Array.Empty<string>()));

        [Fact]
        public void Notification_names_the_devices()
        {
            Assert.Equal("Yeni bir güncelleme var", WeeklyCheck.Title(new[] { "Ağ" }));
            Assert.Equal("Ağ. Görmek için tıklayın.", WeeklyCheck.Body(new[] { "Ağ" }));
            Assert.Equal("5 yeni güncelleme var", WeeklyCheck.Title(new[] { "a", "b", "c", "d", "e" }));
            Assert.Equal("a, b, c ve 2 tane daha. Görmek için tıklayın.", WeeklyCheck.Body(new[] { "a", "b", "c", "d", "e" }));
        }
    }
}
