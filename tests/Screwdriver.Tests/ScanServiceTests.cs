using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;
using Screwdriver.Services;
using Xunit;

namespace Screwdriver.Tests
{
    public class ScanServiceTests
    {
        /// <summary>Belirli sayıda aramadan sonra sınır koyan sahte katalog.</summary>
        private sealed class FakeCatalog : ICatalog
        {
            public int Limit = int.MaxValue;
            public bool PatientSucceeds = true;
            public Action? WhileReadingDetails;
            public readonly List<string> Asked = new List<string>();
            public readonly Dictionary<string, CatalogEntry[]> Entries = new Dictionary<string, CatalogEntry[]>(), Old = new Dictionary<string, CatalogEntry[]>();

            public Task<IReadOnlyList<CatalogEntry>> SearchAsync(string id, bool patient, CancellationToken ct)
            {
                Asked.Add(id);
                if (patient ? !PatientSucceeds : Asked.Count > Limit) throw new CatalogThrottledException();
                return Task.FromResult<IReadOnlyList<CatalogEntry>>(Entries.TryGetValue(id, out var e) ? e : Array.Empty<CatalogEntry>());
            }

            public IReadOnlyList<CatalogEntry>? Cached(string id, bool allowOld) => allowOld && Old.TryGetValue(id, out var e) ? e : null;

            public Task<CatalogDetails> GetDetailsAsync(string id, CancellationToken ct)
            {
                WhileReadingDetails?.Invoke();
                return Task.FromResult(Details(id));
            }

            private static CatalogDetails Details(string id) => new CatalogDetails
            {
                UpdateId = id, Architecture = ScanService.Architecture, Version = new Version(9, 0, 0, 0), VersionDate = new DateTime(2027, 1, 1), HardwareIds = new[] { General, Specific },
            };

            public void Dispose() { }
        }

        private const string General = @"PCI\VEN_1&DEV_2", Specific = @"PCI\VEN_1&DEV_2&SUBSYS_3";
        private static InstalledDevice Device() => new InstalledDevice
        {
            InstanceId = @"PCI\X\1", Name = "Kart", Provider = "Üretici", InfName = "oem1.inf", DriverVersion = new Version(1, 0, 0, 0), DriverDate = new DateTime(2026, 1, 1),
            MatchingId = General, HardwareIds = new[] { Specific, General },
        };
        private static CatalogEntry[] Newer() => new[] { new CatalogEntry { UpdateId = "yeni", Classification = "Drivers", Title = "Sürücü", Version = new Version(9, 0, 0, 0), Products = "Windows 10 and later drivers, Windows 11 Client, version 22H2 and later, Servicing Drivers" } };
        private static CatalogEntry[] Older() => new[] { new CatalogEntry { UpdateId = "eski", Classification = "Drivers", Version = new Version(0, 1, 0, 0) } };

        private static async Task<(DeviceResult Result, int Changes)> Scan(FakeCatalog catalog, bool complete = true)
        {
            var service = new ScanService(catalog);
            var result = await service.CheckAsync(Device(), CancellationToken.None);
            var changes = 0;
            if (complete) await service.CompleteAsync(new[] { result }, () => changes++, CancellationToken.None);
            return (result, changes);
        }

        [Fact]
        public async Task First_look_makes_one_search_with_the_most_useful_id()
        {
            var catalog = new FakeCatalog { Entries = { [General] = Older() } };
            var (result, _) = await Scan(catalog, complete: false);
            Assert.Equal(new[] { General }, catalog.Asked);
            Assert.Equal((DeviceStatus.UpToDate, false), (result.Status, result.IsComplete));
        }

        [Fact]
        public async Task Limit_never_makes_a_device_fail_at_once_and_it_is_completed_later()
        {
            var catalog = new FakeCatalog { Limit = 0, Entries = { [General] = Older() } };
            Assert.Equal(DeviceStatus.Pending, (await Scan(catalog, complete: false)).Result.Status);
            var (result, changes) = await Scan(catalog);
            Assert.Equal((DeviceStatus.UpToDate, true, 1), (result.Status, result.IsComplete, changes));
        }

        [Fact]
        public async Task Previous_result_is_shown_while_the_new_one_is_unavailable()
        {
            var catalog = new FakeCatalog { Limit = 0, PatientSucceeds = false, Old = { [General] = Older() } };
            var (result, changes) = await Scan(catalog);
            Assert.Equal((DeviceStatus.UpToDate, false, 0), (result.Status, result.IsComplete, changes));
        }

        [Fact]
        public async Task Device_fails_only_when_nothing_is_known_and_waiting_did_not_help()
        {
            var (result, changes) = await Scan(new FakeCatalog { Limit = 0, PatientSucceeds = false });
            Assert.Equal((DeviceStatus.Failed, 1), (result.Status, changes));
        }

        [Fact]
        public async Task Update_known_only_by_a_specific_id_is_added_in_the_background()
        {
            var catalog = new FakeCatalog { Entries = { [General] = Older(), [Specific] = Newer() } };
            var (result, changes) = await Scan(catalog);
            Assert.Equal((DeviceStatus.UpdateAvailable, "yeni", 1), (result.Status, result.Update!.Details.UpdateId, changes));
        }

        [Fact]
        public async Task Windows_updates_own_choice_is_not_overwritten()
        {
            var service = new ScanService(new FakeCatalog());
            var offered = new DriverUpdate { OfferedByWindowsUpdate = true };
            var result = new DeviceResult { Device = Device(), Status = DeviceStatus.UpdateAvailable, Update = offered };
            await service.CompleteAsync(new[] { result }, () => { }, CancellationToken.None);
            Assert.Same(offered, result.Update);
        }

        [Fact]
        public async Task Offer_that_arrives_during_a_background_search_wins()
        {
            var catalog = new FakeCatalog { Entries = { [General] = Newer() } };
            var offered = new DriverUpdate { OfferedByWindowsUpdate = true };
            var result = new DeviceResult { Device = Device(), Status = DeviceStatus.Pending };
            catalog.WhileReadingDetails = () => { result.Update = offered; result.Status = DeviceStatus.UpdateAvailable; };
            await new ScanService(catalog).CompleteAsync(new[] { result }, () => { }, CancellationToken.None);
            Assert.Same(offered, result.Update);
        }

        [Fact]
        public async Task Driver_installed_during_a_background_search_is_not_offered_again()
        {
            var catalog = new FakeCatalog { Entries = { [General] = Newer() } };
            var result = new DeviceResult { Device = Device(), Status = DeviceStatus.Pending };
            catalog.WhileReadingDetails = () => { var now = Device(); now.DriverVersion = new Version(9, 0, 0, 0); result.Device = now; };
            await new ScanService(catalog).CompleteAsync(new[] { result }, () => { }, CancellationToken.None);
            Assert.Equal((DeviceStatus.UpToDate, true), (result.Status, result.Update == null));
        }

        [Fact]
        public void Empty_results_are_kept_longer_and_expired_ones_are_still_available_on_request()
        {
            var path = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                SearchCache.Item Item(double hours, bool empty) => new SearchCache.Item { SavedAt = DateTime.UtcNow.AddHours(-hours).ToString("o"), Rows = empty ? new List<SearchCache.Row>() : new List<SearchCache.Row> { new SearchCache.Row { UpdateId = "x" } } };
                Json.Write(path, new Dictionary<string, SearchCache.Item> { ["yeni"] = Item(5, false), ["eski"] = Item(7, false), ["boş"] = Item(100, true), ["eski boş"] = Item(200, true), ["çok eski"] = Item(24 * 31, false) });
                var cache = new SearchCache(path);
                Assert.Equal(new[] { true, false, true, false, false }, new[] { "yeni", "eski", "boş", "eski boş", "çok eski" }.Select(id => cache.Get(id) != null));
                Assert.Equal(new[] { true, true, true, true, false }, new[] { "yeni", "eski", "boş", "eski boş", "çok eski" }.Select(id => cache.Get(id, allowOld: true) != null));
            }
            finally { File.Delete(path); }
        }
    }
}
