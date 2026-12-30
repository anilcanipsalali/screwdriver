using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class CrashAndNotesTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 30, 12, 0, 0);
        private static readonly DateTime LogStart = Now.AddDays(-90);

        private static Crash At(double daysAgo, CrashKind kind = CrashKind.Graphics, uint code = 0) => new Crash { At = Now.AddDays(-daysAgo), Kind = kind, Code = code };

        // ---- Kayıtları okuma ve birleştirme

        [Fact]
        public void Events_are_understood_whatever_the_windows_language()
        {
            Crash Parse(string provider, params object[] values) => CrashLog.Parse(provider, Now, values);
            Assert.Equal((CrashKind.BlueScreen, 0x116u), Read(Parse("Microsoft-Windows-WER-SystemErrorReporting", "0x00000116 (0xffffb30b, 0xfffff807)", "C:\\x.dmp")));
            Assert.Equal((CrashKind.BlueScreen, 0x9Fu), Read(Parse("Microsoft-Windows-Kernel-Power", 159u, 0ul)));
            Assert.Equal((CrashKind.PowerLoss, 0u), Read(Parse("Microsoft-Windows-Kernel-Power", 0u, 0ul)));
            Assert.Equal((CrashKind.Graphics, 0u), Read(Parse("nvlddmkm", "\\Device\\000000ae")));
            Assert.Equal((CrashKind.Graphics, 0u), Read(Parse("Display", "nvlddmkm")));
            Assert.Equal((CrashKind.BlueScreen, 0u), Read(Parse("Microsoft-Windows-WER-SystemErrorReporting")));
            static (CrashKind, uint) Read(Crash c) => (c.Kind, c.Code);
        }

        [Fact]
        public void Records_of_one_incident_count_once()
        {
            var start = Now.AddDays(-19);
            var merged = CrashRules.Merge(new[] { 6, 0, 3 }.Select(s => new Crash { At = start.AddSeconds(s), Kind = CrashKind.Graphics }).Concat(new[] { At(5) }));
            Assert.Equal(new[] { (start, 3), (Now.AddDays(-5), 1) }, merged.Select(c => (c.At, c.Records)));
        }

        [Fact]
        public void Most_telling_record_describes_the_incident()
        {
            var records = new[] { new Crash { At = Now, Kind = CrashKind.Graphics }, new Crash { At = Now.AddMinutes(1), Kind = CrashKind.PowerLoss }, new Crash { At = Now.AddMinutes(2), Kind = CrashKind.BlueScreen, Code = 0x116 } };
            var crash = Assert.Single(CrashRules.Merge(records));
            Assert.Equal((CrashKind.BlueScreen, "0x116 VIDEO_TDR_FAILURE", true), (crash.Kind, crash.CodeText, crash.IsGraphics));
            Assert.False(At(1, CrashKind.BlueScreen, 0x1A).IsGraphics);
            Assert.Equal("0x1234", At(1, CrashKind.BlueScreen, 0x1234).CodeText);
        }

        // ---- Uyarı

        private static CrashComparison Compare(double changedDaysAgo, DateTime logStart, params Crash[] crashes) => CrashRules.Compare(crashes, Now.AddDays(-changedDaysAgo), Now, logStart);

        [Fact]
        public void Increase_after_a_change_is_noticed()
        {
            var c = Compare(10, LogStart, At(1), At(3), At(6), At(12));
            Assert.Equal((3, 1, 10, 14, true), (c.After, c.Before, c.DaysAfter, c.DaysBefore, c.IsWorse));
        }

        [Fact]
        public void No_warning_without_good_reason()
        {
            Assert.False(Compare(10, LogStart, At(1)).IsWorse);                                         // Tek çökme
            Assert.False(Compare(10, LogStart, At(1), At(3), At(11), At(12), At(13)).IsWorse);          // Önceden de oluyordu
            Assert.False(Compare(10, Now.AddDays(-12), At(1), At(3)).IsWorse);                          // Öncesi bilinmiyor
            Assert.False(Compare(10, LogStart, At(1, CrashKind.PowerLoss), At(3, CrashKind.PowerLoss)).IsWorse); // Elektrik kesintisi
            Assert.False(Compare(0.1, LogStart).IsWorse);
        }

        [Fact]
        public void Warning_does_not_claim_the_driver_is_the_cause()
        {
            var warning = new CrashWarning("RTX 3070", "32.0.16.2147", new DateTime(2026, 12, 20), Compare(10, LogStart, At(1), At(3)), null);
            Assert.Contains("20 Aralık, 10 gün) 2 çökme oldu. Önceki 14 günde 0 çökme vardı.", warning.Text);
            Assert.Contains("kesin olarak bu sürücü olmayabilir", warning.Text);
            Assert.False(warning.CanRollback);
        }

        [Fact]
        public void Crashes_are_listed_in_history_without_a_rollback_button()
        {
            var graphics = new HistoryRow(new Crash { At = Now, Kind = CrashKind.Graphics, Records = 3 });
            Assert.Equal(("Ekran kartı sürücüsü hata verdi", "Art arda 3 kayıt", true, false), (graphics.DeviceName, graphics.Change, graphics.IsCrash, graphics.CanRollback));
            var power = new HistoryRow(At(1, CrashKind.PowerLoss));
            Assert.Equal(("Beklenmedik kapanma", false), (power.DeviceName, power.IsCrash));
        }

        // ---- Sürüm notları

        private const string Html = "<b>Game Ready for Path of Exile 2</b><br />This new Game Ready Driver provides the best experience &amp; more.<br /> <br /> <b>Fixed Gaming Bugs</b><br /> <ul><li>Nioh 3: Colors may appear incorrect [7100570]</li>" +
            "<li>Second  bug</li></ul><br /><b></b><script>alert(1)</script><a href=\"https://x\">Learn more in our article</a>.";

        [Fact]
        public void Notes_become_headings_and_plain_lines() => Assert.Equal(new[]
            { "# Game Ready for Path of Exile 2", "This new Game Ready Driver provides the best experience & more.", "# Fixed Gaming Bugs", "Nioh 3: Colors may appear incorrect", "Second bug" }, NvidiaSource.ParseNotes(Html));

        [Fact]
        public void Notes_open_in_the_app_and_link_to_nvidia_only()
        {
            NvidiaRelease Release(string pdf) => NvidiaSource.ParseRelease("{\"IDS\":[{\"downloadInfo\":{\"Version\":\"621.47\",\"DetailsURL\":\"https://www.nvidia.com/en-us/drivers/details/1/\",\"ReleaseNotes\":\"" + Uri.EscapeDataString(Html)
                + "\",\"OtherNotes\":\"" + Uri.EscapeDataString($"<a href=\"https://www.nvidia.com/x\">a</a> <a href=\"{pdf}\">Release Notes</a>") + "\"}}]}")!;
            var sheet = new ReleaseNotesSheet(Release("https://us.download.nvidia.com/Windows/621.47/notes.pdf"));
            Assert.Equal(("NVIDIA 621.47", "https://us.download.nvidia.com/Windows/621.47/notes.pdf"), (sheet.Title, sheet.LinkUrl));
            Assert.Equal(new[] { ("Game Ready for Path of Exile 2", 1), ("Fixed Gaming Bugs", 2) }, sheet.Sections.Select(s => (s.Key, s.Value.Count)));
            Assert.Equal("", Release("https://nvidia.com.kotu.example/notes.pdf").NotesUrl);
            Assert.StartsWith("https://www.nvidia.com/", new ReleaseNotesSheet(Release("http://us.download.nvidia.com/notes.pdf")).LinkUrl);
        }

        [Fact]
        public void Notes_button_replaces_the_page_link_only_when_there_are_notes()
        {
            var gpu = new InstalledDevice { Name = "RTX 3070", DriverVersion = new Version(32, 0, 16, 1724) };
            var without = new NvidiaRow(gpu, new NvidiaRelease { Version = "621.47" }, true);
            var with = new NvidiaRow(gpu, new NvidiaRelease { Version = "621.47", Notes = { "# A", "b" } }, true);
            Assert.Equal((false, true, true, false), (without.HasNotes, without.HasNoNotes, with.HasNotes, with.HasNoNotes));
        }

        // ---- Sıkıştırma

        [Fact]
        public async Task Compressed_files_are_smaller_and_unchanged()
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"), "ad ı boşluk")).FullName;
            try
            {
                if (!Tools.CanCompress(folder)) return; // Geçici klasör NTFS değil
                var file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "alt")).FullName, "a.sys");
                var data = Enumerable.Range(0, 1 << 20).Select(i => (byte)(i / 512)).ToArray();
                File.WriteAllBytes(file, data);
                var before = Tools.DiskSize(folder);
                await Tools.CompressAsync(folder, CancellationToken.None);
                Assert.True(before >= data.Length && Tools.DiskSize(folder) < before / 2, $"{before} -> {Tools.DiskSize(folder)}");
                Assert.Equal(data.Length, Tools.FolderSize(folder));
                Assert.Equal(data, File.ReadAllBytes(file));
            }
            finally { Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true); }
        }

        [Theory]
        [InlineData("", "")]
        [InlineData("C:\\a|b", "")]
        [InlineData(@"D:\Yedek", @"D:\")]
        public void Damaged_settings_do_not_stop_the_app(string folder, string root)
        {
            Assert.Equal(root, Tools.Root(folder));
            Assert.Empty(RepairFinder.Backups(new[] { folder, "" }));
            Assert.False(Tools.IsOnWindowsDrive(folder));
            Assert.Equal(root.Length > 0, AutoBackup.HasFolder(new Settings { AutoBackupFolder = folder }));
        }

        [Theory]
        [InlineData(@"\\sunucu\paylasim\yedek")]
        [InlineData(@"C:\a|b")]
        public void Network_and_invalid_paths_are_not_compressed(string path) => Assert.False(Tools.CanCompress(path));
    }
}
