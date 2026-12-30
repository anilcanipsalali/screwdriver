using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>
    /// Kurulu Visual C++, .NET ve Java sürümlerini okur, son sürümleri Microsoft'a sorar. Microsoft'a bilgisayar hakkında
    /// hiçbir bilgi gitmez; herkese açık sürüm listeleri indirilir.
    /// </summary>
    public static class ComponentSource
    {
        public const string Runtime = "runtime", AspNet = "aspnetcore-runtime", Desktop = "windowsdesktop";
        private const string MetadataUrl = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/";
        private static readonly TimeSpan CacheTime = TimeSpan.FromHours(6);
        private static string CachePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Migration.NewName, "components.json");

        public static string VisualCppUrl(string architecture) => $"https://aka.ms/vc14/vc_redist.{architecture}.exe";

        public static IReadOnlyList<InstalledComponent> Detect()
        {
            var found = new List<InstalledComponent>();
            foreach (var (arch, view) in new[] { ("x64", RegistryView.Registry64), ("x86", RegistryView.Registry32) })
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using (var key = root.OpenSubKey($@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\{arch}"))
                    if (key?.GetValue("Installed") is 1 && ComponentRules.Parse(key.GetValue("Version") as string ?? "") is { } version)
                        found.Add(new InstalledComponent { Id = "vc-" + arch, Kind = ComponentKind.VisualCpp, Name = "Visual C++ 2015+", Architecture = arch, Version = version });

                // ProgramFiles, 64 bit süreçte 64 bit klasörü verir.
                var programs = Environment.GetFolderPath(arch == "x64" ? Environment.SpecialFolder.ProgramFiles : Environment.SpecialFolder.ProgramFilesX86);
                found.AddRange(DetectDotNet(Path.Combine(programs, "dotnet", "shared"), arch));
                found.AddRange(DetectJava(root, arch));
            }
            return found.OrderBy(c => c.Kind).ThenByDescending(c => c.Version).ThenBy(c => c.Architecture).ToList();
        }

        public static IEnumerable<InstalledComponent> DetectDotNet(string folder, string architecture)
        {
            var parts = new[] { (Runtime, "Microsoft.NETCore.App"), (AspNet, "Microsoft.AspNetCore.App"), (Desktop, "Microsoft.WindowsDesktop.App") }
                .Select(p => (Part: p.Item1, Folder: Path.Combine(folder, p.Item2))).Where(p => Directory.Exists(p.Folder))
                // Önizleme sürümleri (11.0.0-preview…) atlanır.
                .SelectMany(p => Directory.GetDirectories(p.Folder).Select(d => (p.Part, Version: ComponentRules.Parse(Path.GetFileName(d))))).Where(p => p.Version != null);
            foreach (var channel in parts.GroupBy(p => $"{p.Version!.Major}.{p.Version.Minor}"))
            {
                // Eski yama sürümleri yan yana kalabilir; programlar en yenisini kullanır.
                var newest = channel.GroupBy(p => p.Part).ToDictionary(g => g.Key, g => g.Max(p => p.Version)!);
                yield return new InstalledComponent
                {
                    Id = $"dotnet-{channel.Key}-{architecture}", Kind = ComponentKind.DotNet, Name = ".NET " + channel.Key, Architecture = architecture, Channel = channel.Key,
                    Version = newest.Values.Min()!, Parts = newest, Url = "https://dotnet.microsoft.com/download/dotnet/" + channel.Key,
                };
            }
        }

        private static IEnumerable<InstalledComponent> DetectJava(RegistryKey root, string architecture)
        {
            var homes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kind in new[] { "Java Runtime Environment", "Java Development Kit", "JRE", "JDK" })
            {
                using var key = root.OpenSubKey(@"SOFTWARE\JavaSoft\" + kind);
                foreach (var name in key?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var entry = key!.OpenSubKey(name);
                    // Aynı kurulum hem 1.8 hem 1.8.0_513 adıyla kayıtlıdır; ayrıntılı olanı alınır.
                    if (entry?.GetValue("JavaHome") is string home && File.Exists(Path.Combine(home, "bin", "java.exe")) && (!homes.TryGetValue(home, out var known) || known.Length < name.Length))
                        homes[home] = name;
                }
            }
            foreach (var pair in homes)
            {
                if (ParseJava(pair.Value) is not { } java) continue;
                var isOracle = FileVersionInfo.GetVersionInfo(Path.Combine(pair.Key, "bin", "java.exe")).CompanyName?.StartsWith("Oracle", StringComparison.OrdinalIgnoreCase) == true;
                yield return new InstalledComponent
                {
                    Id = "java-" + pair.Key, Kind = ComponentKind.Java, Name = java.Name, Architecture = architecture, Version = java.Version,
                    Url = !isOracle ? "" : java.Version.Major == 8 ? "https://www.java.com/download/" : "https://www.oracle.com/java/technologies/downloads/",
                };
            }
        }

        /// <summary>1.8.0_513 → Java 8 Update 513; 18.0.1.1 → Java 18.</summary>
        public static (string Name, Version Version)? ParseJava(string text)
        {
            var update = text.Split('_');
            var numbers = update[0].Split('.', '-', '+').Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).TakeWhile(n => n >= 0).ToList();
            if (numbers.Count > 1 && numbers[0] == 1) numbers.RemoveAt(0);
            if (numbers.Count == 0) return null;
            var patch = update.Length > 1 && int.TryParse(update[1], NumberStyles.None, CultureInfo.InvariantCulture, out var u) ? u : 0;
            return patch > 0 ? ($"Java {numbers[0]} Update {patch}", new Version(numbers[0], 0, patch))
                : ($"Java {numbers[0]}", new Version(numbers[0], numbers.ElementAtOrDefault(1), numbers.ElementAtOrDefault(2)));
        }

        /// <param name="useCache">Yönetici süreci, başka programların değiştirebileceği önbelleğe güvenmez.</param>
        public static async Task<ComponentVersions> GetLatestAsync(CancellationToken ct, bool useCache = true)
        {
            if (useCache && Json.Read<ComponentVersions>(CachePath) is { DotNet: { Count: > 0 } } cache && DateTime.TryParse(cache.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                && at <= DateTime.Now && DateTime.Now - at < CacheTime) return cache;

            using var http = Client();
            var result = new ComponentVersions { At = DateTime.Now.ToString("s"), DotNet = ParseIndex(await http.GetStringAsync($"{MetadataUrl}releases-index.json").ConfigureAwait(false)) };
            foreach (var arch in new[] { "x64", "x86" })
                if (await ReadVisualCppAsync(http, arch, ct).ConfigureAwait(false) is { } version) result.VisualCpp[arch] = version.ToString();
            if (!useCache) return result;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                Json.Write(CachePath, result);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* Önbellek yalnızca hız içindir. */ }
            return result;
        }

        public static HttpClient Client()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Screwdriver/1.0");
            return http;
        }

        /// <summary>Visual C++ için sürüm listesi yok; sürüm, kurulum dosyasının ilk bir megabaytındaki bilgi kaydından okunur.</summary>
        private static async Task<Version?> ReadVisualCppAsync(HttpClient http, string architecture, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, VisualCppUrl(architecture));
            request.Headers.Range = new RangeHeaderValue(0, (1 << 20) - 1);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var buffer = new byte[1 << 20];
            int length = 0, read;
            while (length < buffer.Length && (read = await stream.ReadAsync(buffer, length, buffer.Length - length, ct).ConfigureAwait(false)) > 0) length += read;
            return FileVersion(buffer, length);
        }

        /// <summary>Windows dosya sürüm kaydını (VS_FIXEDFILEINFO) imzasından bulur.</summary>
        public static Version? FileVersion(byte[] data, int length)
        {
            for (var i = 0; i + 16 <= length; i += 4) // Kayıt dört bayta hizalıdır.
            {
                if (data[i] != 0xBD || data[i + 1] != 0x04 || data[i + 2] != 0xEF || data[i + 3] != 0xFE) continue;
                return new Version(BitConverter.ToUInt16(data, i + 10), BitConverter.ToUInt16(data, i + 8), BitConverter.ToUInt16(data, i + 14));
            }
            return null;
        }

        public static List<ComponentVersions.Channel> ParseIndex(string json) => Objects(Json.Deserialize<Dictionary<string, object>>(json), "releases-index")
            .Select(r => new ComponentVersions.Channel { Name = Text(r, "channel-version"), Latest = Text(r, "latest-runtime"), EndOfSupport = Text(r, "eol-date") })
            .Where(c => c.Name.Length > 0).ToList();

        public sealed class Package
        {
            public string Url { get; set; } = "";
            /// <summary>Microsoft'un verdiği özet; Visual C++ için yoktur, orada yalnızca imzaya bakılır.</summary>
            public string Sha512 { get; set; } = "";
        }

        /// <summary>Bileşenin eski kalan parçalarının kurulum dosyaları.</summary>
        public static async Task<IReadOnlyList<Package>> GetPackagesAsync(HttpClient http, InstalledComponent component) =>
            component.Kind == ComponentKind.VisualCpp ? new[] { new Package { Url = VisualCppUrl(component.Architecture) } }
                : ParsePackages(await http.GetStringAsync($"{MetadataUrl}{component.Channel}/releases.json").ConfigureAwait(false), component);

        public static IReadOnlyList<Package> ParsePackages(string json, InstalledComponent component)
        {
            var release = Objects(Json.Deserialize<Dictionary<string, object>>(json), "releases")
                .FirstOrDefault(r => r.TryGetValue(Runtime, out var v) && v is IDictionary<string, object> runtime && ComponentRules.Parse(Text(runtime, "version")) == component.Latest)
                ?? throw new InvalidOperationException(L.T("Microsoft bu sürümün dosyalarını vermedi."));
            var outdated = component.Parts.Where(p => p.Value < component.Latest).Select(p => p.Key).ToList();
            // Masaüstü paketi temel çalışma zamanını da içerir.
            if (outdated.Contains(Desktop)) outdated.Remove(Runtime);
            return outdated.Select(part =>
            {
                var file = release.TryGetValue(part, out var v) && v is IDictionary<string, object> section
                    ? Objects(section, "files").FirstOrDefault(f => Text(f, "rid") == "win-" + component.Architecture && Text(f, "name").EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) : null;
                if (file == null || Text(file, "hash").Length != 128) throw new InvalidOperationException(L.T("Microsoft bu sürümün dosyalarını vermedi."));
                return new Package { Url = Installer.SafeDownloadUrl(Text(file, "url")).AbsoluteUri, Sha512 = Text(file, "hash").ToLowerInvariant() };
            }).ToList();
        }

        private static IEnumerable<IDictionary<string, object>> Objects(IDictionary<string, object> from, string key) =>
            from.TryGetValue(key, out var list) && list is System.Collections.IEnumerable items ? items.OfType<IDictionary<string, object>>() : Enumerable.Empty<IDictionary<string, object>>();

        private static string Text(IDictionary<string, object> from, string key) => from.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
    }
}
