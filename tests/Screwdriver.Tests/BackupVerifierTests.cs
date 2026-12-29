using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class BackupVerifierTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"));
        private readonly BackupManifest _manifest = new BackupManifest();

        public BackupVerifierTests()
        {
            // İmzası geçerli gerçek bir katalog; her Windows'ta bulunur.
            var catalog = new DirectoryInfo(Path.Combine(Environment.SystemDirectory, @"CatRoot\{F750E6C3-38EE-11D1-85E5-00C04FC295EE}")).EnumerateFiles("*.cat").First(f => f.Length < 200_000);
            foreach (var name in new[] { "Net_Intel_oem1", "MEDIA_Realtek_oem2" })
            {
                var package = Path.Combine(_folder, name);
                Directory.CreateDirectory(Path.Combine(package, "alt"));
                File.WriteAllText(Path.Combine(package, "a.inf"), "inf " + name);
                File.WriteAllBytes(Path.Combine(package, @"alt\a.sys"), Enumerable.Repeat((byte)7, 5000).ToArray());
                File.WriteAllBytes(Path.Combine(package, "a.cat"), File.ReadAllBytes(catalog.FullName));
                _manifest.Packages.Add(new BackupItem { Folder = name, Inf = "a.inf", Name = name, Files = BackupVerifier.Describe(package, CancellationToken.None) });
            }
            _manifest.SizeBytes = _manifest.Packages.Sum(p => p.Files.Sum(f => f.Size));
        }

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        private string FileOf(string name) => Path.Combine(_folder, "Net_Intel_oem1", name);
        private BackupCheck Check() => BackupVerifier.Check(_folder, _manifest, new Progress<(double, string)>(), CancellationToken.None);

        [Fact]
        public void Intact_backup_is_healthy()
        {
            Assert.Equal(3, _manifest.Packages[0].Files.Count);
            var check = Check();
            Assert.True(check.IsHealthy && check.IsComplete, string.Join("; ", check.Problems));
        }

        [Fact]
        public void Record_survives_being_saved()
        {
            var copy = Json.Deserialize<BackupManifest>(Json.Serialize(_manifest));
            Assert.Equal(_manifest.Packages[0].Files.Select(f => (f.Path, f.Size, f.Sha256)), copy.Packages[0].Files.Select(f => (f.Path, f.Size, f.Sha256)));
        }

        [Theory]
        [InlineData("backup.json")]
        [InlineData("yedek.json")] // 1.3.1'den önce alınan yedekler
        public void Backups_with_the_old_and_new_record_name_are_opened(string name)
        {
            Json.Write(Path.Combine(_folder, name), _manifest);
            Assert.Equal(2, BackupService.Load(_folder)!.Packages.Count);
        }

        [Fact]
        public void Names_written_to_files_do_not_depend_on_the_language() =>
            Assert.Equal("Ses kartı (+2)", BackupService.NeutralName(new DriverPackage { Devices = new[] { "Ses kartı", "b", "c" } }));

        [Fact]
        public void One_changed_byte_is_found_and_other_packages_are_not_blamed()
        {
            var bytes = File.ReadAllBytes(FileOf(@"alt\a.sys"));
            bytes[2500] ^= 1;
            File.WriteAllBytes(FileOf(@"alt\a.sys"), bytes);
            var check = Check();
            Assert.Equal(new[] { @"Bozuk dosya: alt\a.sys", null }, check.Problems);
            Assert.False(check.IsHealthy);
        }

        [Fact]
        public void Missing_file_is_found()
        {
            File.Delete(FileOf(@"alt\a.sys"));
            Assert.Equal(@"Eksik dosya: alt\a.sys", Check().Problems[0]);
            File.Delete(FileOf("a.inf"));
            Assert.Equal("Eksik dosya: a.inf", Check().Problems[0]);
        }

        [Fact]
        public void Broken_or_missing_signature_is_found()
        {
            foreach (var p in _manifest.Packages) p.Files.Clear();
            var bytes = File.ReadAllBytes(FileOf("a.cat"));
            bytes[bytes.Length / 2] ^= 0xFF;
            File.WriteAllBytes(FileOf("a.cat"), bytes);
            Assert.Equal("İmza geçersiz: a.cat", Check().Problems[0]);
            File.Delete(FileOf("a.cat"));
            Assert.Contains("İmza dosyası", Check().Problems[0]);
        }

        [Fact]
        public void Old_backup_is_checked_by_size_and_says_so()
        {
            foreach (var p in _manifest.Packages) p.Files.Clear();
            Assert.True(Check().IsHealthy);
            Assert.False(Check().IsComplete);
            File.WriteAllText(FileOf(@"alt\a.sys"), "yarım");
            Assert.False(Check().IsHealthy);
            Assert.Contains("toplam boyutu tutmuyor", Check().GeneralProblem);
        }

        [Theory]
        [InlineData(@"..\MEDIA_Realtek_oem2\a.inf")]
        [InlineData(@"C:\Windows\win.ini")]
        public void Record_cannot_point_outside_the_package(string path)
        {
            _manifest.Packages[0].Files[0].Path = path;
            Assert.Equal("Yedek kaydı bozuk.", Check().Problems[0]);
        }

        [Fact]
        public void Checking_can_be_canceled() => Assert.ThrowsAny<OperationCanceledException>(() => BackupVerifier.Check(_folder, _manifest, new Progress<(double, string)>(), new CancellationToken(true)));

        private static RestoreSheet Sheet(string board, params string[] versions) => new RestoreSheet(@"D:\y", new BackupManifest
        {
            Board = "B550", Computer = "PC", CreatedAt = "2026-12-29T20:08:02",
            Packages = versions.Select(v => new BackupItem { Folder = v, Inf = "e2fn.inf", Provider = "Intel", Name = "Ağ " + v, Version = v }).ToList(),
        }, new[] { new DriverPackage { OriginalName = "E2FN.inf", Provider = "Intel", Version = new Version(2, 0, 0, 0) }, new DriverPackage { OriginalName = "e2fn.inf", Provider = "Başka", Version = new Version(9, 0, 0, 0) } }, board);

        [Fact]
        public void Only_packages_that_would_help_are_selected_at_first()
        {
            var sheet = Sheet("B550", "1.0.0.0", "2.0.0.0", "3.0.0.0");
            Assert.Equal(new[] { "Sizdeki daha yeni: 2.0.0.0", "Zaten var", "Sizdeki daha eski: 2.0.0.0" }, sheet.Choices.Select(c => c.State));
            Assert.Equal(new[] { 2 }, sheet.Selected);
            Assert.Equal("Geri yükle (1)", sheet.PrimaryLabel);
            sheet.ToggleAll();
            Assert.Equal(new[] { 0, 1, 2 }, sheet.Selected);
            sheet.ToggleAll();
            Assert.Empty(sheet.Selected);
            Assert.Equal("", sheet.Warning);
            Assert.Contains("farklı bir bilgisayarda", Sheet("X570", "1.0.0.0").Warning);
        }

        [Fact]
        public void Broken_packages_are_deselected_after_the_check()
        {
            var sheet = Sheet("B550", "3.0.0.0", "4.0.0.0");
            sheet.Show(new BackupCheck { Problems = new[] { null, "Bozuk dosya: a.sys" }, IsComplete = true });
            Assert.Equal(new[] { 0 }, sheet.Selected);
            Assert.Equal(new[] { 1, 0 }, sheet.Listed.Select(c => sheet.Choices.ToList().IndexOf(c)));
            Assert.False(sheet.IsHealthy);
            Assert.Contains("1 pakette sorun var", sheet.Summary);
            sheet.Show(new BackupCheck { Problems = new string?[] { null, null }, IsComplete = true });
            Assert.True(sheet.IsHealthy);
            Assert.StartsWith("Yedek sağlam", sheet.Summary);
        }

        [Fact]
        public void Every_release_has_its_news_and_changelog()
        {
            Assert.Equal(AppUpdater.Current, WhatsNew.All[0].Version);
            var changelog = File.ReadAllText(Path.Combine(Here(), "..", "..", "CHANGELOG.md"));
            foreach (var version in WhatsNew.All.Select(v => v.Version)) Assert.Matches($@"(?m)^## {Regex.Escape(version.ToString())}\r?$", changelog);
        }

        private static string Here([CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;

        [Fact]
        public void News_cover_everything_since_the_last_seen_version()
        {
            Assert.Equal(new[] { new Version(1, 3, 0), new Version(1, 2, 0) }, WhatsNew.Since(new Version(1, 1, 0)).Where(v => v.Version <= new Version(1, 3, 0)).Select(v => v.Version));
            Assert.DoesNotContain(WhatsNew.Since(new Version(1, 3, 0)), v => v.Version <= new Version(1, 3, 0));
            Assert.Single(WhatsNew.Since(null));
            Assert.Empty(WhatsNew.Since(WhatsNew.All[0].Version));
            Assert.DoesNotContain("IsFirstRun", Json.Serialize(new Settings()));
        }
    }
}
