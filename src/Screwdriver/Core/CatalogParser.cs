using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Screwdriver.Core
{
    /// <summary>Sayfa beklenen yapıda değilse atılır; "güncelleme yok" ile karışmaması gerekir.</summary>
    public sealed class CatalogFormatException : Exception
    {
        public CatalogFormatException(string message) : base(message) { }
    }

    /// <summary>Katalog "Too many search requests" yanıtını 200 koduyla verir.</summary>
    public sealed class CatalogThrottledException : Exception
    {
        public CatalogThrottledException() : base(L.T("Katalog çok fazla arama yapıldığını bildirdi. Birkaç dakika sonra yeniden tarayın.")) { }
    }

    /// <summary>Microsoft Update Catalog'un resmi bir API'si yok; HTML yanıtları burada ayrıştırılır.</summary>
    public static class CatalogParser
    {
        private const RegexOptions Opt = RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string GuidPattern = "[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}";

        public static IReadOnlyList<CatalogEntry> ParseSearch(string html)
        {
            if (html.IndexOf("searchThrottled", StringComparison.OrdinalIgnoreCase) >= 0) throw new CatalogThrottledException();

            var entries = new List<CatalogEntry>();
            foreach (Match row in Regex.Matches(html, $@"<tr id=""({GuidPattern})_R\d+"".*?</tr>", Opt))
            {
                var cells = Regex.Matches(row.Value, @"_C(\d)_R\d+""[^>]*>(.*?)</td>", Opt).Cast<Match>()
                    .ToDictionary(m => m.Groups[1].Value, m => Text(m.Groups[2].Value));
                string Cell(string n) => cells.TryGetValue(n, out var v) ? v : "";

                var title = Cell("1");
                var size = Regex.Match(row.Value, @"_originalSize""[^>]*>\s*(\d+)", Opt);
                entries.Add(new CatalogEntry
                {
                    UpdateId = row.Groups[1].Value.ToLowerInvariant(),
                    Title = title,
                    Products = Cell("2"),
                    Classification = Cell("3"),
                    Published = Date(Cell("4")),
                    Version = Versions.Parse(Cell("5")) ?? VersionFromTitle(title),
                    SizeBytes = size.Success ? long.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) : 0,
                });
            }

            if (entries.Count == 0 && html.IndexOf("noResultText", StringComparison.OrdinalIgnoreCase) < 0)
                throw new CatalogFormatException(L.T("Katalog beklenmeyen bir arama yanıtı verdi."));
            return entries;
        }

        public static CatalogDetails ParseDetails(string html, string updateId)
        {
            var ids = Regex.Match(html, @"id=""driverhwIDs""[^>]*>(.*?)(?: id=""|$)", Opt);
            if (!ids.Success) throw new CatalogFormatException(L.T("Katalog paketin donanım listesini vermedi."));

            return new CatalogDetails
            {
                UpdateId = updateId,
                Title = Field(html, "titleText"),
                Architecture = Text(Regex.Match(html, @"id=""archDiv""[^>]*>.*?</span>(.*?)</div>", Opt).Groups[1].Value),
                Provider = Field(html, "driverProvider"),
                Company = Field(html, "company"),
                Version = Versions.Parse(Field(html, "version")),
                VersionDate = Date(Field(html, "versionDate")),
                HardwareIds = Regex.Matches(ids.Groups[1].Value, @"<div style=""padding-bottom[^>]*>(.*?)</div>", Opt)
                    .Cast<Match>().Select(m => Text(m.Groups[1].Value)).Where(t => t.Length > 0).ToList(),
            };
        }

        public static IReadOnlyList<CatalogFile> ParseDownloads(string html)
        {
            string Value(string index, string name) => Regex.Match(html,
                $@"files\[{index}\]\.{name}\s*=\s*'([^']*)'", Opt).Groups[1].Value;

            return Regex.Matches(html, @"files\[(\d+)\]\.url\s*=\s*'([^']+)'", Opt).Cast<Match>()
                .Select(m => new CatalogFile
                {
                    Url = m.Groups[2].Value,
                    FileName = Value(m.Groups[1].Value, "fileName"),
                    Sha256 = Value(m.Groups[1].Value, "sha256"),
                }).ToList();
        }

        private static string Field(string html, string name) =>
            Text(Regex.Match(html, $@"id=""ScopedViewHandler_{name}""[^>]*>(.*?)</span>", Opt).Groups[1].Value);

        private static string Text(string html) =>
            Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();

        private static Version? VersionFromTitle(string title)
        {
            var m = Regex.Match(title, @"(\d+(?:\.\d+){1,3})\)?\s*$");
            return m.Success ? Versions.Parse(m.Groups[1].Value) : null;
        }

        private static DateTime? Date(string text) =>
            DateTime.TryParseExact(text, "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }
}
