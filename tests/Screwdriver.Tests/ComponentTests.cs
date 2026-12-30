using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class ComponentTests
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 30);
        private static readonly string Hash = new string('A', 128);
        private const string Index = "{\"releases-index\":[{\"channel-version\":\"10.0\",\"latest-runtime\":\"10.0.16\",\"eol-date\":\"2028-11-14\"},{\"channel-version\":\"8.0\",\"latest-runtime\":\"8.0.34\",\"eol-date\":\"2026-11-10\"}," +
            "{\"channel-version\":\"12.0\",\"latest-runtime\":\"12.0.0-preview.1\",\"eol-date\":null}]}";
        private static ComponentVersions Latest => new ComponentVersions { DotNet = ComponentSource.ParseIndex(Index), VisualCpp = { ["x64"] = "14.52.37025" } };

        private static InstalledComponent Vc(string version, string arch = "x64") => new InstalledComponent { Kind = ComponentKind.VisualCpp, Name = "Visual C++ 2015+", Architecture = arch, Version = Version.Parse(version) };
        private static InstalledComponent Net(string channel, string version) => new InstalledComponent { Kind = ComponentKind.DotNet, Name = ".NET " + channel, Channel = channel, Architecture = "x64", Version = Version.Parse(version) };
        private static ComponentState State(InstalledComponent c, ComponentVersions? latest) { ComponentRules.Apply(new[] { c }, latest, Today); return c.State; }

        [Fact]
        public void Update_is_offered_only_within_the_installed_major_version()
        {
            Assert.Equal(ComponentState.UpdateAvailable, State(Net("10.0", "10.0.3"), Latest));
            Assert.Equal(ComponentState.UpToDate, State(Net("10.0", "10.0.16"), Latest));
            Assert.Equal(ComponentState.UpToDate, State(Net("10.0", "10.0.17"), Latest));
            Assert.Equal(ComponentState.UpdateAvailable, State(Vc("14.50.35719"), Latest));
            Assert.Equal(ComponentState.UpToDate, State(Vc("14.52.37025"), Latest));
        }

        [Fact]
        public void Unsupported_version_is_marked_but_not_updated()
        {
            var old = Net("8.0", "8.0.1");
            Assert.Equal((ComponentState.Unsupported, new DateTime(2026, 11, 10)), (State(old, Latest), old.EndOfSupport));
            ComponentRules.Apply(new[] { old }, Latest, new DateTime(2026, 11, 10)); // Son gününde hâlâ destekleniyor.
            Assert.Equal(ComponentState.UpdateAvailable, old.State);
        }

        [Fact]
        public void Nothing_is_offered_when_the_latest_version_is_not_known()
        {
            Assert.Equal(ComponentState.Unknown, State(Net("10.0", "10.0.3"), null));
            Assert.Equal(ComponentState.Unknown, State(Net("7.7", "7.7.1"), Latest));
            Assert.Equal(ComponentState.Unknown, State(Net("12.0", "12.0.0"), Latest));
            Assert.Equal(ComponentState.Unknown, State(Vc("14.50.35719", "x86"), Latest));
        }

        [Theory]
        [InlineData(8, null)]
        [InlineData(17, null)]
        [InlineData(21, null)]
        [InlineData(25, null)]
        [InlineData(18, "2022-09-01")]
        [InlineData(19, "2023-03-01")]
        [InlineData(26, "2026-09-01")]
        [InlineData(27, "2027-03-01")]
        public void Java_support_follows_the_release_calendar(int major, string? end) =>
            Assert.Equal(end == null ? null : DateTime.Parse(end), ComponentRules.JavaEndOfSupport(major));

        [Theory]
        [InlineData("1.8.0_513", "Java 8 Update 513", 8)]
        [InlineData("18.0.1.1", "Java 18", 18)]
        [InlineData("21.0.5+11", "Java 21", 21)]
        [InlineData("25", "Java 25", 25)]
        public void Java_name_is_readable(string text, string name, int major)
        {
            var java = ComponentSource.ParseJava(text)!.Value;
            Assert.Equal((name, major), (java.Name, java.Version.Major));
        }

        [Fact]
        public void Installed_dotnet_parts_are_grouped_and_previews_are_skipped()
        {
            var folder = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var path in new[] { @"Microsoft.NETCore.App\6.0.5", @"Microsoft.NETCore.App\6.0.36", @"Microsoft.NETCore.App\10.0.16", @"Microsoft.NETCore.App\11.0.0-preview.2", @"Microsoft.WindowsDesktop.App\10.0.4" })
                    Directory.CreateDirectory(Path.Combine(folder, path));
                var found = ComponentSource.DetectDotNet(folder, "x64").OrderBy(c => c.Version).ToList();
                Assert.Equal(new[] { "dotnet-6.0-x64 6.0.36", "dotnet-10.0-x64 10.0.4" }, found.Select(c => $"{c.Id} {c.Version}"));
                Assert.Empty(ComponentSource.DetectDotNet(Path.Combine(folder, "yok"), "x64"));
            }
            finally { Directory.Delete(folder, recursive: true); }
        }

        private static string Releases(string url, string hash)
        {
            string Section(string part) => $"\"{part}\":{{\"version\":\"10.0.16\",\"files\":[{{\"name\":\"{part}.zip\",\"rid\":\"win-x64\",\"url\":\"{url}/{part}.zip\",\"hash\":\"{hash}\"}}," +
                $"{{\"name\":\"{part}.exe\",\"rid\":\"win-x86\",\"url\":\"{url}/{part}-x86.exe\",\"hash\":\"{hash}\"}},{{\"name\":\"{part}.exe\",\"rid\":\"win-x64\",\"url\":\"{url}/{part}-x64.exe\",\"hash\":\"{hash}\"}}]}}";
            return $"{{\"releases\":[{{\"runtime\":null}},{{{Section("runtime")},{Section("aspnetcore-runtime")},{Section("windowsdesktop")}}}]}}";
        }

        private static InstalledComponent Outdated(params string[] parts) => new InstalledComponent
        {
            Kind = ComponentKind.DotNet, Channel = "10.0", Architecture = "x64", Latest = new Version(10, 0, 16),
            Parts = new[] { "runtime", "aspnetcore-runtime", "windowsdesktop" }.ToDictionary(p => p, p => new Version(10, 0, parts.Contains(p) ? 3 : 16)),
        };

        [Theory]
        [InlineData("runtime", "runtime")]
        [InlineData("runtime,windowsdesktop", "windowsdesktop")]
        [InlineData("aspnetcore-runtime", "aspnetcore-runtime")]
        [InlineData("runtime,aspnetcore-runtime,windowsdesktop", "aspnetcore-runtime,windowsdesktop")]
        public void Only_outdated_parts_are_downloaded(string outdated, string expected)
        {
            var packages = ComponentSource.ParsePackages(Releases("https://builds.dotnet.microsoft.com", Hash), Outdated(outdated.Split(',')));
            Assert.Equal(expected.Split(',').Select(p => $"https://builds.dotnet.microsoft.com/{p}-x64.exe"), packages.Select(p => p.Url));
            Assert.All(packages, p => Assert.Equal(Hash.ToLowerInvariant(), p.Sha512));
        }

        [Fact]
        public void Files_from_elsewhere_or_without_a_hash_are_refused()
        {
            Assert.Throws<InvalidOperationException>(() => ComponentSource.ParsePackages(Releases("https://microsoft.com.kotu.example", Hash), Outdated("runtime")));
            Assert.Throws<InvalidOperationException>(() => ComponentSource.ParsePackages(Releases("https://builds.dotnet.microsoft.com", ""), Outdated("runtime")));
            var other = Outdated("runtime");
            other.Latest = new Version(10, 0, 17);
            Assert.Throws<InvalidOperationException>(() => ComponentSource.ParsePackages(Releases("https://builds.dotnet.microsoft.com", Hash), other));
        }

        [Fact]
        public void File_version_is_read_from_the_start_of_a_setup_file()
        {
            var data = new byte[256];
            new byte[] { 0xBD, 0x04, 0xEF, 0xFE, 0, 0, 1, 0, 52, 0, 14, 0, 0, 0, 0xA1, 0x90 }.CopyTo(data, 64);
            Assert.Equal(new Version(14, 52, 0x90A1), ComponentSource.FileVersion(data, data.Length));
            Assert.Null(ComponentSource.FileVersion(data, 70)); // Yarım inmiş
            Assert.Null(ComponentSource.FileVersion(new byte[256], 256));
        }

        [Theory]
        [InlineData(0, false, true)]
        [InlineData(3010, true, true)]
        [InlineData(1641, true, true)]
        [InlineData(1603, false, false)]
        [InlineData(1618, false, false)]
        public void Setup_exit_codes_are_understood(int code, bool reboot, bool ok) => Assert.Equal((reboot, ok), (Installer.NeedsReboot(code), Installer.SetupError(code) == null));

        [Fact]
        public void Row_says_what_can_be_done()
        {
            ComponentRow Row(InstalledComponent c, ComponentVersions? latest, bool isChecked = true) { ComponentRules.Apply(new[] { c }, latest, Today); return new ComponentRow(c, isChecked); }
            var update = Row(Vc("14.50.35719"), Latest);
            Assert.Equal(("Visual C++ 2015+ (x64)", "Yeni sürüm: 14.52.37025", true, "accent"), (update.Name, update.Status, update.CanUpdate, update.Tone));
            Assert.Equal("Desteği bitti · Kas 2026", Row(Net("8.0", "8.0.34"), Latest).Status);
            Assert.Equal(("Denetlenemedi", "Denetlenmedi"), (Row(Vc("14.50.1"), null).Status, Row(Vc("14.50.1"), null, isChecked: false).Status));
        }

        [Fact]
        public void Result_never_calls_a_component_a_driver()
        {
            ResultItem Item(ResultKind kind) => new ResultItem("Visual C++", "", kind);
            Assert.Equal(("2 bileşen güncellendi", "good"), Read(Item(ResultKind.Installed), Item(ResultKind.PendingReboot)));
            Assert.Equal(("1 bileşen güncellendi, 1 tanesi güncellenemedi", "warn"), Read(Item(ResultKind.Installed), Item(ResultKind.Failed)));
            Assert.Equal(("Bileşenler güncellenemedi", "bad"), Read(Item(ResultKind.Failed)));
            Assert.Equal(("Bileşenler zaten güncel", "good"), Read(Item(ResultKind.Unchanged)));
            static (string, string) Read(params ResultItem[] items) { var r = ResultReport.ForComponents(items, Array.Empty<string>(), false); return (r.Title, r.Tone); }
        }
    }
}
