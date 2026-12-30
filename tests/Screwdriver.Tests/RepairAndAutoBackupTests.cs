using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Screwdriver.Core;
using Screwdriver.Services;
using Screwdriver.ViewModels;
using Xunit;

namespace Screwdriver.Tests
{
    public class RepairAndAutoBackupTests : IDisposable
    {
        private const string Audio = @"HDAUDIO\FUNC_01&VEN_10DE&DEV_009E";
        private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"))).FullName;

        public void Dispose() => Directory.Delete(_root, recursive: true);

        private string Backup(string date, bool automatic = true, string board = "", params (string Folder, string Id, string Version)[] packages)
        {
            var folder = Directory.CreateDirectory(Path.Combine(_root, "DriverBackup_" + date)).FullName;
            if (packages.Length == 0) packages = new[] { ("Ses", Audio, "1.4.6.6") };
            foreach (var p in packages) File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, p.Folder)).FullName, "a.inf"), $"[X]\n%D% = Install, {p.Id}\n");
            Json.Write(Path.Combine(folder, "backup.json"), new BackupManifest
            {
                CreatedAt = date + "T10:00:00", Board = board.Length > 0 ? board : BackupService.Board, Automatic = automatic,
                Packages = packages.Select(p => new BackupItem { Folder = p.Folder, Inf = "a.inf", Version = p.Version, Name = p.Folder == "Kullanilmayan" ? "a.inf" : p.Folder, DeviceClass = p.Folder == "Uzanti" ? "Extension" : "MEDIA" }).ToList(),
            });
            return folder;
        }

        private string[] Left => Directory.GetDirectories(_root).Select(d => Path.GetFileName(d).Substring(13)).OrderBy(d => d).ToArray();

        // ---- Otomatik yedek

        [Fact]
        public void Only_old_automatic_backups_are_deleted()
        {
            Backup("2026-01-01", automatic: false);
            foreach (var month in new[] { "02", "03", "04", "05" }) Backup($"2026-{month}-01");
            AutoBackup.Prune(_root);
            Assert.Equal(new[] { "2026-01-01", "2026-04-01", "2026-05-01" }, Left);
        }

        [Fact]
        public void Backups_of_another_computer_and_folders_with_extra_files_are_kept()
        {
            Backup("2026-01-01", board: "BAŞKA ANAKART");
            File.WriteAllText(Path.Combine(Backup("2026-02-01"), "notlarım.txt"), "");
            foreach (var month in new[] { "03", "04", "05" }) Backup($"2026-{month}-01");
            Directory.CreateDirectory(Path.Combine(_root, "DriverBackup_yarım"));
            AutoBackup.Prune(_root);
            Assert.Equal(new[] { "2026-01-01", "2026-02-01", "2026-04-01", "2026-05-01", "yarım" }, Left);
        }

        [Fact]
        public void New_backup_is_needed_only_when_a_driver_changed()
        {
            var folder = Backup("2026-01-01", packages: new[] { ("Ses", Audio, "1.4.6.6"), ("Ag", "PCI\\X", "2.0.0.0") });
            var manifest = BackupService.Load(folder)!;
            DriverPackage Package(string version) => new DriverPackage { OriginalName = "a.inf", Version = Version.Parse(version) };
            Assert.True(AutoBackup.IsSame(folder, manifest, new[] { Package("2.0.0.0"), Package("1.4.6.6") }));
            Assert.False(AutoBackup.IsSame(folder, manifest, new[] { Package("2.0.0.0"), Package("1.4.6.7") }));
            Assert.False(AutoBackup.IsSame(folder, manifest, new[] { Package("2.0.0.0") }));
            File.Delete(Path.Combine(folder, "Ses", "a.inf")); // Yedek bozulmuşsa yenisi alınır.
            Assert.False(AutoBackup.IsSame(folder, manifest, new[] { Package("2.0.0.0"), Package("1.4.6.6") }));
        }

        [Fact]
        public async Task Missing_folder_is_reported_and_the_last_backup_is_remembered()
        {
            var log = await AutoBackup.RunAsync(Path.Combine(_root, "takılı değil"), @"D:\Eski\DriverBackup_1");
            Assert.Equal(("failed", @"D:\Eski\DriverBackup_1"), (log.Outcome, log.Folder));
            Assert.Contains("Disk takılı değilse takın", log.Error);
        }

        [Theory]
        [InlineData("2026-12-30T15:00:00", "2027-01-01T12:00:00")]
        [InlineData("2026-03-01T09:00:00", "2026-04-01T12:00:00")]
        public void Task_runs_on_the_first_day_of_every_month_without_admin_rights(string now, string first)
        {
            var task = AutoBackup.TaskXml(@"C:\Uygulama\Screwdriver.exe", "S-1-5-21-1", DateTime.Parse(now));
            string Value(string name) => task.Descendants().Single(e => e.Name.LocalName == name).Value;
            Assert.Equal((first, "--backup", "LeastPrivilege", "1"), (Value("StartBoundary"), Value("Arguments"), Value("RunLevel"), Value("Day")));
            Assert.Equal(new[] { "January", "December" }, new[] { 0, 11 }.Select(i => task.Descendants().Single(e => e.Name.LocalName == "Months").Elements().ElementAt(i).Name.LocalName));
        }

        // ---- Yedekten onar

        private static InstalledDevice Broken(int problem = 28, params string[] ids) => new InstalledDevice
        {
            InstanceId = "SES", Name = "MEDIA", ProblemCode = problem, HardwareIds = ids.Length > 0 ? ids : new[] { Audio + "&SUBSYS_10DE146B&REV_1001", Audio + "&SUBSYS_10DE146B", Audio },
        };

        private Repair? Find(InstalledDevice d, params string[] installed) => RepairFinder.Find(RepairFinder.Backups(new[] { Path.Combine(_root, "DriverBackup_x") }), new[] { d }, installed).Values.SingleOrDefault();

        [Fact]
        public void Newest_backup_with_the_driver_is_used()
        {
            Backup("2026-01-01", packages: new[] { ("Ag", "PCI\\X", "2.0.0.0"), ("Ses", Audio, "1.4.0.0") });
            var older = Backup("2026-02-01", automatic: false, packages: new[] { ("Ag", "PCI\\X", "2.0.0.0"), ("Ses", Audio, "1.4.6.6") });
            Backup("2026-03-01", packages: ("Ag", "PCI\\X", "2.0.0.0")); // Ses sürücüsü bu yedekten önce kaybolmuş.
            var repair = Find(Broken())!;
            Assert.Equal((older, 1, "1.4.6.6", new DateTime(2026, 2, 1, 10, 0, 0)), (repair.Folder, repair.Index, repair.Version, repair.BackedUpAt));
        }

        [Fact]
        public void Most_specific_driver_wins_and_similar_ids_do_not_match()
        {
            Backup("2026-01-01", packages: new[] { ("Genel", Audio, "9.0.0.0"), ("Ozel", Audio + "&SUBSYS_10DE146B", "1.0.0.0") });
            Assert.Equal("1.0.0.0", Find(Broken())!.Version);
            Assert.Null(Find(Broken(28, Audio.Substring(0, Audio.Length - 1))));
            Assert.Null(Find(Broken(28, @"PCI\VEN_1&DEV_2")));
        }

        [Fact]
        public void Repair_is_offered_only_for_devices_without_a_driver()
        {
            Backup("2026-01-01");
            var working = Broken(43);
            working.DriverVersion = new Version(1, 0);
            Assert.Null(Find(working));
            Assert.Null(Find(Broken(45))); // Takılı değil
            var row = new ProblemRow(new DeviceResult { Device = Broken() }, Find(Broken()));
            Assert.Equal((true, "1 Ocak 2026 tarihli yedeğinizde bu aygıtın sürücüsü var (1.4.6.6)."), (row.CanRepair, row.Advice));
            Assert.False(new ProblemRow(new DeviceResult { Device = Broken() }).CanRepair);
        }

        private static InstalledDevice Generic(string provider = "Microsoft", string inf = "hdaudio.inf", string deviceClass = "MEDIA") => new InstalledDevice
        {
            InstanceId = "SES", Name = "High Definition Audio Device", DeviceClass = deviceClass, Provider = provider, InfName = inf, DriverVersion = new Version(10, 0),
            HardwareIds = new[] { Audio + "&SUBSYS_10DE146B" }, CompatibleIds = new[] { Audio, @"HDAUDIO\FUNC_01" }, MatchingId = @"HDAUDIO\FUNC_01",
        };

        [Fact]
        public void Device_on_the_generic_driver_is_offered_the_makers_driver()
        {
            Backup("2026-01-01");
            var repair = Find(Generic())!;
            var row = new GenericRow(Generic(), repair);
            Assert.Equal(("Ses", "1 Ocak 2026 tarihli yedeğinizde üreticinin sürücüsü var (1.4.6.6).", "generic-" + Audio + "&SUBSYS_10DE146B"), (row.Name, row.Advice, row.Key));
        }

        [Fact]
        public void Generic_driver_is_left_alone_when_it_may_be_a_choice()
        {
            Backup("2026-01-01");
            Assert.Null(Find(Generic(), "A.INF"));                     // Üreticinin paketi hâlâ Windows'ta
            Assert.Null(Find(Generic(deviceClass: "HIDClass")));       // Başka türden paket
            var exact = Generic();
            exact.MatchingId = Audio;
            Assert.Null(Find(exact));                                  // Windows'un sürücüsü de aynı ölçüde özel
            Assert.Null(Find(Generic("NVIDIA", "oem5.inf")));          // Zaten üreticinin sürücüsü
        }

        [Fact]
        public void Extension_unused_and_only_loosely_matching_packages_are_not_offered()
        {
            Backup("2026-01-01", packages: new[] { ("Uzanti", Audio, "1.0.0.0"), ("Kullanilmayan", Audio, "1.0.0.0"), ("Genel", @"HDAUDIO\FUNC_01", "1.0.0.0") });
            Assert.Null(Find(Generic()));
            Assert.Equal(1, Find(Broken())!.Index); // Hiç sürücü yoksa kullanılmayan paket de iş görür, uzantı görmez.
        }

        [Fact]
        public void Ids_are_read_from_the_model_lines_only()
        {
            var ids = InfText.Ids("[Models]\r\n%A% = Inst, PCI\\VEN_1&DEV_2, \"PCI\\VEN_1\" ; PCI\\VEN_9\r\n; %B% = Inst, PCI\\VEN_8\r\nCopyFiles = C:\\x\r\n");
            Assert.Equal(new[] { "PCI\\VEN_1", "PCI\\VEN_1&DEV_2" }, ids.OrderBy(i => i, StringComparer.Ordinal));
        }

        [Theory]
        [InlineData("%D% = I, PCI\\VEN_1&DEV_2", true)]
        [InlineData("%D%=I,pci\\ven_1&dev_2\r\n", true)]
        [InlineData("%D% = I, PCI\\VEN_1&DEV_2&SUBSYS_3 ; PCI\\VEN_1&DEV_2", true)]
        [InlineData("%D% = I, PCI\\VEN_1&DEV_2&SUBSYS_3", false)]
        [InlineData("%D% = I, PCI\\VEN_1&DEV_2A", false)]
        public void Hardware_id_must_match_exactly(string inf, bool supported) => Assert.Equal(supported, InfText.Supports(inf, @"PCI\VEN_1&DEV_2"));

        // ---- Sabitleme

        private static DeviceResult Update(string model, string update) => new DeviceResult
        {
            Device = new InstalledDevice { InstanceId = model + @"\1", Name = model, HardwareIds = new[] { model } }, Status = DeviceStatus.UpdateAvailable,
            Update = new DriverUpdate { Details = new CatalogDetails { UpdateId = update } },
        };

        [Fact]
        public void Update_is_hidden_when_any_device_it_would_change_is_pinned()
        {
            var results = new[] { Update("A", "1"), Update("B", "1"), Update("C", "2"), Update("D", "3") };
            string[] Visible(string[] ignored, params string[] pinned) => UpdateFilter.Visible(results, ignored, pinned).Select(g => g.Key).ToArray();
            Assert.Equal(new[] { "1", "2", "3" }, Visible(new string[0]));
            Assert.Equal(new[] { "2", "3" }, Visible(new string[0], "b"));
            Assert.Equal(new[] { "3" }, Visible(new[] { "2" }, "A"));
        }

        [Fact]
        public void Pin_switch_is_shown_only_when_it_can_have_an_effect()
        {
            var changes = new List<bool>();
            var details = new DeviceDetails(Update("A", "1"), null, new HistoryRow[0], isPinned: false, changes.Add);
            details.IsPinned = true;
            details.IsPinned = true;
            details.IsPinned = false;
            Assert.Equal(new[] { true, false }, changes);
            Assert.False(new DeviceDetails(Update("A", "1"), null, new HistoryRow[0]).CanPin);
            Assert.Equal(("Sabitlendi, güncellenmez", "muted"), (new DeviceRow(Update("A", "1"), isPinned: true).Status, new DeviceRow(Update("A", "1"), isPinned: true).Tone));
        }

        // ---- Yeniden başlatma, geri dönüş yedekleri, haftalık denetim

        [Theory]
        [InlineData("2026-12-30T13:00:00", 5, true)]   // Kurulumdan beri açık
        [InlineData("2026-12-30T13:00:00", 1, false)]  // Sonradan yeniden başlatılmış
        [InlineData("2026-12-31T13:00:00", 5, false)]  // Saat geri alınmış
        [InlineData("", 5, false)]
        public void Restart_is_awaited_until_windows_really_restarts(string since, int hoursUp, bool pending) =>
            Assert.Equal(pending, RebootReminder.IsPending(since, new DateTime(2026, 12, 30, 15, 0, 0), TimeSpan.FromHours(hoursUp)));

        [Fact]
        public void Rollback_backups_show_their_device_and_size()
        {
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "yedek1")).FullName, "a"), new byte[2 << 20]);
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "yedek2")).FullName, "a"), new byte[5 << 20]);
            var rows = RollbackBackups.List(_root, new[] { new HistoryEntry { DeviceName = "Ekran kartı", OldVersion = "1.2", Backup = "yedek1" } }).Select(b => new RollbackBackupRow(b)).ToList();
            Assert.Equal(new[] { ("yedek2", "5 MB", false), ("Ekran kartı", "2 MB", false) }, rows.Select(r => (r.Name, r.Size, r.IsSelected)));
            Assert.StartsWith("1.2 · ", rows[1].Detail);
            Assert.Empty(RollbackBackups.List(Path.Combine(_root, "yok"), new HistoryEntry[0]));
        }

        [Fact]
        public void Weekly_check_counts_a_component_once()
        {
            InstalledComponent C(string arch, ComponentState state, string name = "Visual C++ 2015+") => new InstalledComponent { Name = name, Architecture = arch, State = state, Latest = new Version(14, 52, 1) };
            Assert.Equal(new[] { "Visual C++ 2015+ 14.52.1" }, WeeklyCheck.ComponentNames(new[]
                { C("x64", ComponentState.UpdateAvailable), C("x86", ComponentState.UpdateAvailable), C("x64", ComponentState.Unsupported, ".NET 8.0"), C("x64", ComponentState.UpToDate, ".NET 10.0") }));
        }
    }
}
