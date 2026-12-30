using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed class NvidiaRelease
    {
        public string Version { get; set; } = "";
        /// <summary>yyyy-MM-dd; bilinmiyorsa boş.</summary>
        public string Released { get; set; } = "";
        public string Size { get; set; } = "";
        /// <summary>Sürümün sayfası.</summary>
        public string Url { get; set; } = "";
        /// <summary>Kurulum dosyası; adres NVIDIA'nın indirme sunucusu değilse boş kalır ve uygulama kurulum önermez.</summary>
        public string DownloadUrl { get; set; } = "";
        /// <summary>Sürüm notları; "# " ile başlayan satırlar başlıktır.</summary>
        public List<string> Notes { get; set; } = new List<string>();
        /// <summary>Notların tamamı (PDF); yoksa boş.</summary>
        public string NotesUrl { get; set; } = "";
    }

    /// <summary>
    /// NVIDIA'nın sürücü arama sayfasının kullandığı servisten en yeni Game Ready sürümünü sorar. Servis belgelenmemiştir;
    /// değişirse denetim sonuç vermez, uygulamanın kalanı etkilenmez. NVIDIA'ya yalnızca kart modelinin numarası gider.
    /// </summary>
    public static class NvidiaSource
    {
        private const string SeriesUrl = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3";
        private const string DriverUrl = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php" +
            "?func=DriverManualLookup&psfid={0}&pfid={1}&osID={2}&languageCode=1033&beta=0&isWHQL=0&dltype=-1&dch=1&upCRD=0&qnf=0&sort1=0&numberOfResults=1";
        public const string LicensePage = "https://www.nvidia.com/en-us/drivers/geforce-license/";
        private const string DownloadPage = "https://www.nvidia.com/en-us/drivers/";
        private static readonly TimeSpan CacheTime = TimeSpan.FromHours(6);
        private const int CacheFormat = 2;

        public sealed class CacheEntry
        {
            public string At { get; set; } = "";
            public string Gpu { get; set; } = "";
            /// <summary>Kaydın içeriği; yeni alan eklenince artırılır ki eski kayıt kullanılmasın.</summary>
            public int Format { get; set; }
            public NvidiaRelease? Release { get; set; }
        }

        private static string CachePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Migration.NewName, "nvidia.json");

        /// <returns>Kart modeli NVIDIA'nın listesinde yoksa null.</returns>
        public static async Task<NvidiaRelease?> GetLatestAsync(string gpuName, CancellationToken ct, bool useCache = true)
        {
            var cache = useCache ? Json.Read<CacheEntry>(CachePath) : null;
            if (cache is { Format: CacheFormat, Release: not null } && cache.Gpu == gpuName && DateTime.TryParse(cache.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                && DateTime.Now - at < CacheTime && at <= DateTime.Now) return cache.Release;

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Screwdriver/1.0");
            if (FindProduct(await GetAsync(http, SeriesUrl, ct).ConfigureAwait(false), gpuName) is not { } product) return null;
            var os = Environment.OSVersion.Version.Build >= 22000 ? 135 : 57; // Windows 11 / Windows 10 64 bit
            var release = ParseRelease(await GetAsync(http, string.Format(CultureInfo.InvariantCulture, DriverUrl, product.Series, product.Id, os), ct).ConfigureAwait(false));
            if (release == null || !useCache) return release;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                Json.Write(CachePath, new CacheEntry { Format = CacheFormat, At = DateTime.Now.ToString("s"), Gpu = gpuName, Release = release });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* Önbellek yalnızca hız içindir. */ }
            return release;
        }

        public static (int Series, int Id)? FindProduct(string xml, string gpuName)
        {
            static string Plain(string name)
            {
                name = name.Trim();
                return name.StartsWith("NVIDIA ", StringComparison.OrdinalIgnoreCase) ? name.Substring(7).Trim() : name;
            }
            var wanted = Plain(gpuName);
            foreach (var item in XDocument.Parse(xml).Descendants("LookupValue"))
            {
                if (Plain((string?)item.Element("Name") ?? "").Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse((string?)item.Attribute("ParentID"), out var series) && int.TryParse((string?)item.Element("Value"), out var id))
                    return (series, id);
            }
            return null;
        }

        public static NvidiaRelease? ParseRelease(string json)
        {
            var root = Json.Deserialize<Dictionary<string, object>>(json);
            if (!root.TryGetValue("IDS", out var ids) || !(ids is System.Collections.IEnumerable list)
                || !(list.Cast<object>().FirstOrDefault() is IDictionary<string, object> first)
                || !first.TryGetValue("downloadInfo", out var value) || !(value is IDictionary<string, object> info)) return null;

            string Text(string key) => info.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
            if (!System.Version.TryParse(Text("Version"), out _)) return null;
            return new NvidiaRelease
            {
                Version = Text("Version"),
                Size = Text("DownloadURLFileSize"),
                Released = DateTime.TryParseExact(Text("ReleaseDateTime"), "ddd MMM dd, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "",
                Url = SafePage(Text("DetailsURL")),
                Notes = ParseNotes(Uri.UnescapeDataString(Text("ReleaseNotes"))),
                NotesUrl = Regex.Matches(Uri.UnescapeDataString(Text("OtherNotes")), @"href=""([^""]+\.pdf)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Cast<Match>()
                    .Select(m => m.Groups[1].Value).FirstOrDefault(IsNvidia) ?? "",
                DownloadUrl = SafeDownload(Uri.UnescapeDataString(Text("DownloadURL"))),
            };
        }

        /// <summary>Windows sürümünü NVIDIA'nın kullandığı numaraya çevirir: 32.0.16.2147 → 621.47.</summary>
        public static string? DriverNumber(Version? windows)
        {
            if (windows == null || windows.Build < 0 || windows.Revision < 0) return null;
            var digits = windows.Build.ToString(CultureInfo.InvariantCulture) + windows.Revision.ToString("0000", CultureInfo.InvariantCulture);
            if (digits.Length < 5) return null;
            digits = digits.Substring(digits.Length - 5);
            return digits.Substring(0, 3) + "." + digits.Substring(3);
        }

        public static bool IsNewer(NvidiaRelease release, Version? installed) =>
            System.Version.TryParse(DriverNumber(installed), out var now) && System.Version.TryParse(release.Version, out var latest) && latest > now;

        /// <summary>NVIDIA'nın HTML notlarını düz satırlara çevirir.</summary>
        public static List<string> ParseNotes(string html)
        {
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline;
            html = Regex.Replace(html, @"<(script|style)\b.*?</\1>", "", options);
            html = Regex.Replace(html, @"<(b|strong|h\d)\b[^>]*>(.*?)</\1>", "\n# $2\n", options);
            html = Regex.Replace(html, @"<br\s*/?>|</?(p|li|ul|ol|div)\b[^>]*>", "\n", options);
            return System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")).Split('\n')
                .Select(l => Regex.Replace(Regex.Replace(l, @"\s+", " ").Trim(), @"\s*\[\d{5,}\]$", "")) // Sondaki hata numarası
                .Where(l => l.Trim('#', ' ', '.').Length > 0 && !l.StartsWith("Learn more", StringComparison.OrdinalIgnoreCase)).Take(80).ToList();
        }

        private static bool IsNvidia(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.EndsWith(".nvidia.com", StringComparison.OrdinalIgnoreCase);

        /// <summary>Servisten gelen adres yalnızca NVIDIA'nın kendi sitesiyse açılır.</summary>
        private static string SafePage(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.EndsWith(".nvidia.com", StringComparison.OrdinalIgnoreCase)
                ? uri.AbsoluteUri : DownloadPage;

        /// <summary>Yönetici olarak çalıştırılacağı için yalnızca NVIDIA'nın indirme sunucusundaki .exe kabul edilir.</summary>
        private static string SafeDownload(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
                && uri.Host.EndsWith(".download.nvidia.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? uri.AbsoluteUri : "";

        /// <summary>Yoksayılanlar listesinde ve geçmişte kullanılan kimlik.</summary>
        public static string KeyOf(string version) => "nvidia-" + version;

        public static InstalledDevice? FindGpu(IEnumerable<InstalledDevice> devices) => devices
            .FirstOrDefault(d => d.HasDriver && d.DeviceClass.Equals("Display", StringComparison.OrdinalIgnoreCase) && d.InstanceId.IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0);

        private static async Task<string> GetAsync(HttpClient http, string url, CancellationToken ct)
        {
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
    }
}
