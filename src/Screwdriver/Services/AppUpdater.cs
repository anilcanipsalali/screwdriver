using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    public sealed class AppRelease
    {
        public Version Version { get; set; } = new Version(0, 0, 0);
        public string Page { get; set; } = "";
        /// <summary>Doğrulanabilir .exe yoksa boş; o zaman yalnızca sayfa gösterilir.</summary>
        public string Url { get; set; } = "";
        public string Sha256 { get; set; } = "";
    }

    /// <summary>
    /// Uygulamanın kendi güncellemesi. GitHub'daki en son sürüme bakar; kullanıcı isterse indirir, GitHub'ın verdiği SHA-256
    /// özetiyle doğrular ve çalışan dosyanın yerine koyar. Kendiliğinden hiçbir şey kurmaz.
    /// </summary>
    public sealed class AppUpdater
    {
        public const string Repository = "https://github.com/anilcanipsalali/screwdriver";
        public const string UpdatedVerb = "--updated";
        private const string LatestUrl = "https://api.github.com/repos/anilcanipsalali/screwdriver/releases/latest";
        private const string FileName = "Screwdriver.exe";
        private const long MaxSize = 50_000_000;

        private readonly string _latestUrl, _downloadPrefix, _exe;

        public AppUpdater() : this(LatestUrl, Repository + "/releases/download/", Assembly.GetExecutingAssembly().Location) { }

        /// <summary>Testler için: başka bir sunucu ve dosya.</summary>
        public AppUpdater(string latestUrl, string downloadPrefix, string exe) => (_latestUrl, _downloadPrefix, _exe) = (latestUrl, downloadPrefix, exe);

        public static Version Current
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); }
        }

        /// <returns>Yayımlanmış sürüm yoksa (ya da depo herkese açık değilse) null.</returns>
        public async Task<AppRelease?> GetLatestAsync(CancellationToken ct)
        {
            using var http = Client(TimeSpan.FromSeconds(20));
            using var response = await http.GetAsync(_latestUrl, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false), _downloadPrefix);
        }

        public static AppRelease? Parse(string json, string downloadPrefix)
        {
            var root = Json.Deserialize<Dictionary<string, object>>(json);
            string Text(IDictionary<string, object> from, string key) => from.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
            if (!Version.TryParse(Text(root, "tag_name").TrimStart('v', 'V'), out var version) || version.Build < 0) return null;

            var release = new AppRelease { Version = new Version(version.Major, version.Minor, version.Build), Page = Repository + "/releases/tag/" + Uri.EscapeDataString(Text(root, "tag_name")) };
            var assets = root.TryGetValue("assets", out var list) && list is System.Collections.IEnumerable items ? items.OfType<IDictionary<string, object>>() : Enumerable.Empty<IDictionary<string, object>>();
            var asset = assets.FirstOrDefault(a => Text(a, "name") == FileName);
            if (asset == null) return release;
            var (url, digest) = (Text(asset, "browser_download_url"), Text(asset, "digest"));
            // Özeti olmayan ya da başka yerden inen dosya hiç indirilmez.
            if (!url.StartsWith(downloadPrefix, StringComparison.Ordinal) || !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71) return release;
            (release.Url, release.Sha256) = (url, digest.Substring(7).ToLowerInvariant());
            return release;
        }

        /// <summary>Yeni sürümü indirip doğrular ve çalışan dosyanın yerine koyar. Hata olursa mevcut dosya yerinde kalır.</summary>
        public async Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken ct)
        {
            var next = NewPath(_exe);
            try
            {
                using (var http = Client(TimeSpan.FromMinutes(10)))
                using (var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    var length = response.Content.Headers.ContentLength ?? 0;
                    using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    using var target = File.Create(next);
                    var buffer = new byte[1 << 16];
                    long done = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                    {
                        if ((done += read) > MaxSize) throw new InvalidDataException(L.T("İndirilen dosya beklenenden büyük."));
                        await target.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                        if (length > 0) progress.Report(100.0 * done / length);
                    }
                }
                if (Hash(next) != release.Sha256) throw new InvalidDataException(L.T("İndirilen dosya GitHub'ın verdiği özetle eşleşmiyor."));
                var info = FileVersionInfo.GetVersionInfo(next);
                if (info.ProductName != Migration.NewName || !Version.TryParse(info.FileVersion, out var version) || version <= new Version(Current.Major, Current.Minor, Current.Build, 0))
                    throw new InvalidDataException(L.T("İndirilen dosya Screwdriver'ın daha yeni bir sürümü değil."));
                Swap(_exe, next);
            }
            finally { if (File.Exists(next)) File.Delete(next); }
        }

        /// <summary>winget ile kurulan kopyayı winget günceller; dosyayı kendimiz değiştirirsek winget onu bozulmuş sayar.</summary>
        public static bool IsManagedByWinget(string exe) => exe.IndexOf(@"\WinGet\", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Windows çalışan bir .exe'nin silinmesine izin vermez ama adının değişmesine verir.</summary>
        public static void Swap(string exe, string next)
        {
            var old = OldPath(exe);
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(next, exe); }
            catch { File.Move(old, exe); throw; }
        }

        /// <summary>Güncellemeden kalan eski dosyayı siler; eski süreç henüz kapanmadıysa bir sonraki açılışa kalır.</summary>
        public static void DeleteOld(string exe)
        {
            try
            {
                File.Delete(OldPath(exe));
                // İndirme sırasında uygulama kapatıldıysa yarım kalan dosya; şu an iniyor olabilecek olana dokunulmaz.
                var partial = NewPath(exe);
                if (File.Exists(partial) && DateTime.Now - File.GetLastWriteTime(partial) > TimeSpan.FromMinutes(10)) File.Delete(partial);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private static string NewPath(string exe) => Path.ChangeExtension(exe, ".new.exe");

        private static string OldPath(string exe) => Path.ChangeExtension(exe, ".old.exe");

        private static string Hash(string file)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(file);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static HttpClient Client(TimeSpan timeout)
        {
            var http = new HttpClient { Timeout = timeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Screwdriver/" + Current);
            return http;
        }
    }
}
