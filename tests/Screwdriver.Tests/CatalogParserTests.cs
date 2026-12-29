using System;
using System.Linq;
using Screwdriver.Core;
using Xunit;

namespace Screwdriver.Tests
{
    public class CatalogParserTests
    {
        private const string Id = "fb91283a-9f24-4f9c-98ae-b905123a372c";

        private static string Row(string title, string version) => $@"
<tr id=""{Id}_R0"" style=""border-width:0px;"">
  <td class=""x"" id=""{Id}_C0_R0""> </td><td class=""x"" id=""{Id}_C1_R0"">
     <a id='{Id}_link' href= ""javascript:void(0);"" onclick='goToDetails(""{Id}"");'>
        {title}
     </a>
  </td><td class=""x"" id=""{Id}_C2_R0"">
     Windows 11 Client,  version 25H2 and later,  Servicing Drivers, Windows 11 Client,  version 25H2 and later,  Upgrade &amp; Servicing Drivers
  </td><td class=""x"" id=""{Id}_C3_R0""> Drivers (Networking) </td><td class=""x"" id=""{Id}_C4_R0""> 7/21/2026 </td>
  <td class=""x"" id=""{Id}_C5_R0""> {version} </td><td class=""x"" id=""{Id}_C6_R0"">
     <span id=""{Id}_size"">379 KB</span> <span class=""noDisplay"" id=""{Id}_originalSize"">388867</span>
  </td><td class=""x"" id=""{Id}_C7_R0""><input id=""{Id}"" type=""button"" value='Download' /></td>
</tr>";

        [Fact]
        public void Search_reads_every_column()
        {
            var e = Assert.Single(CatalogParser.ParseSearch(Row("Intel Net Driver Update (2.1.5.15)", "2.1.5.15")));
            Assert.Equal(Id, e.UpdateId);
            Assert.Equal("Intel Net Driver Update (2.1.5.15)", e.Title);
            Assert.Equal("Drivers (Networking)", e.Classification);
            Assert.Equal(new DateTime(2026, 7, 21), e.Published);
            Assert.Equal(new Version(2, 1, 5, 15), e.Version);
            Assert.Equal(388867, e.SizeBytes);
            Assert.EndsWith("Upgrade & Servicing Drivers", e.Products);
        }

        [Fact]
        public void Search_falls_back_to_version_in_title() =>
            Assert.Equal(new Version(5001, 15, 129, 0),
                CatalogParser.ParseSearch(Row("Realtek Semiconductor Corp. - Net - 5001.15.129.0", "n/a")).Single().Version);

        [Fact]
        public void Search_without_matches_is_empty() =>
            Assert.Empty(CatalogParser.ParseSearch(@"<span id=""ctl00_catalogBody_noResultText"">We did not find any results for </span>"));

        [Fact]
        public void Unexpected_page_is_an_error_not_an_empty_result() =>
            Assert.Throws<CatalogFormatException>(() => CatalogParser.ParseSearch("<html><body>Service unavailable</body></html>"));

        [Fact]
        public void Rate_limit_page_is_recognised() => Assert.Throws<CatalogThrottledException>(() => CatalogParser.ParseSearch(
            @"<span id=""ctl00_catalogBody_searchThrottled"">Too many search requests. Please wait a few minutes and try again.</span>"));

        [Fact]
        public void Cached_search_survives_a_restart()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N"), "cache.json");
            try
            {
                var original = CatalogParser.ParseSearch(Row("Intel Net Driver Update (2.1.5.15)", "2.1.5.15")).Single();
                var cache = new Screwdriver.Services.SearchCache(path);
                cache.Put("PCI\\A", new[] { original });
                cache.Put("PCI\\B", Array.Empty<CatalogEntry>());
                cache.Save();

                var reopened = new Screwdriver.Services.SearchCache(path);
                var e = Assert.Single(reopened.Get("pci\\a")!);
                Assert.Equal((original.UpdateId, original.Version, original.Published, original.Products, original.SizeBytes),
                    (e.UpdateId, e.Version, e.Published, e.Products, e.SizeBytes));
                Assert.Empty(reopened.Get("PCI\\B")!);
                Assert.Null(reopened.Get("PCI\\C"));
            }
            finally { System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(path)!, true); }
        }

        [Fact]
        public void Details_reads_fields_and_only_the_hardware_ids()
        {
            const string html = @"
<span id=""ScopedViewHandler_titleText"">Intel Net Driver Update (2.1.5.15)</span>
<div id=""archDiv""> <span id=""ScopedViewHandler_labelArchitecture_Separator"" class=""labelTitle"">Architecture:</span> AMD64 </div>
<span id=""ScopedViewHandler_company"">HON HAI PRECISION INDUSTRY CO.LTD</span>
<span id=""ScopedViewHandler_driverProvider"">Intel</span>
<span id=""ScopedViewHandler_version"">2.1.5.15</span>
<span id=""ScopedViewHandler_versionDate"">7/22/2026</span>
<div class=""tabDriverPackageContentBox"" id=""driverhwIDs"" TABINDEX=""1"">
  <div style=""padding-bottom: 0.3em;""> pci\ven_8086&amp;dev_15f3&amp;rev_01 </div>
  <div style=""padding-bottom: 0.3em;""> pci\ven_8086&amp;dev_15f3&amp;rev_03 </div>
</div>
<span id=""ScopedViewHandler_labelSupportedUpdateIDs"">Supported Update IDs</span>
<div style=""padding-bottom: 0.3em;"">fb91283a-9f24-4f9c-98ae-b905123a372c</div>";
            var d = CatalogParser.ParseDetails(html, Id);
            Assert.Equal("AMD64", d.Architecture);
            Assert.Equal("Intel", d.Provider);
            Assert.Equal(new Version(2, 1, 5, 15), d.Version);
            Assert.Equal(new DateTime(2026, 7, 22), d.VersionDate);
            Assert.Equal(new[] { @"pci\ven_8086&dev_15f3&rev_01", @"pci\ven_8086&dev_15f3&rev_03" }, d.HardwareIds);
        }

        [Fact]
        public void Downloads_reads_url_and_hash()
        {
            const string js = @"
downloadInformation[0].files[0].url = 'https://catalog.s.download.windowsupdate.com/d/a.cab';
downloadInformation[0].files[0].digest = '6J9C=';
downloadInformation[0].files[0].sha256 = 'er3A688rfJs4CdAzbiZdq8A4wCC21KQNQ+2N4dG/9w8=';
downloadInformation[0].files[0].fileName = 'a.cab';";
            var f = Assert.Single(CatalogParser.ParseDownloads(js));
            Assert.Equal("https://catalog.s.download.windowsupdate.com/d/a.cab", f.Url);
            Assert.Equal("er3A688rfJs4CdAzbiZdq8A4wCC21KQNQ+2N4dG/9w8=", f.Sha256);
            Assert.Equal("a.cab", f.FileName);
        }
    }
}
