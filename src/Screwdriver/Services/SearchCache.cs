using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>
    /// Katalog kısa sürede çok arama yapanı birkaç dakika engelliyor. Başarılı aramalar bir süre saklanır;
    /// böylece art arda taramalar sınıra takılmaz ve yarım kalan tarama kaldığı yerden sürer.
    /// </summary>
    public sealed class SearchCache
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromHours(6);
        private readonly string _path;
        private readonly ConcurrentDictionary<string, Item> _items = new ConcurrentDictionary<string, Item>(StringComparer.OrdinalIgnoreCase);

        public sealed class Item
        {
            public string SavedAt { get; set; } = "";
            public List<Row> Rows { get; set; } = new List<Row>();
        }

        public sealed class Row
        {
            public string UpdateId { get; set; } = "";
            public string Title { get; set; } = "";
            public string Products { get; set; } = "";
            public string Classification { get; set; } = "";
            public string Published { get; set; } = "";
            public string Version { get; set; } = "";
            public long SizeBytes { get; set; }
        }

        public SearchCache(string? path = null)
        {
            _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Screwdriver", "search-cache.json");
            foreach (var pair in Json.Read<Dictionary<string, Item>>(_path) ?? new Dictionary<string, Item>())
                if (IsFresh(pair.Value)) _items[pair.Key] = pair.Value;
        }

        public IReadOnlyList<CatalogEntry>? Get(string id) => _items.TryGetValue(id, out var item) && IsFresh(item)
            ? item.Rows.Select(r => new CatalogEntry
            {
                UpdateId = r.UpdateId, Title = r.Title, Products = r.Products, Classification = r.Classification,
                Version = Versions.Parse(r.Version), SizeBytes = r.SizeBytes,
                Published = DateTime.TryParseExact(r.Published, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            }).ToList()
            : null;

        public void Put(string id, IReadOnlyList<CatalogEntry> entries) => _items[id] = new Item
        {
            SavedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            Rows = entries.Select(e => new Row
            {
                UpdateId = e.UpdateId, Title = e.Title, Products = e.Products, Classification = e.Classification,
                Version = e.Version?.ToString() ?? "", SizeBytes = e.SizeBytes,
                Published = e.Published?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            }).ToList(),
        };

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                Json.Write(_path, _items.ToDictionary(p => p.Key, p => p.Value));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* Önbellek olmadan da çalışır. */ }
        }

        private static bool IsFresh(Item item) =>
            DateTime.TryParse(item.SavedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var saved)
            && saved <= DateTime.UtcNow && DateTime.UtcNow - saved < Lifetime;
    }
}
