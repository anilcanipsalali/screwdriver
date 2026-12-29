using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Services;
using Xunit;

namespace Screwdriver.Tests
{
    public class AppUpdaterTests : IDisposable
    {
        private const string Prefix = AppUpdater.Repository + "/releases/download/";
        private static readonly string Digest = "sha256:" + new string('a', 64);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-ğşı-" + Guid.NewGuid().ToString("N"));

        public AppUpdaterTests() => Directory.CreateDirectory(_folder);
        public void Dispose() => Directory.Delete(_folder, recursive: true);

        private static string Reply(string tag, string url, string digest) =>
            $"{{\"tag_name\":\"{tag}\",\"assets\":[{{\"name\":\"x.zip\"}},{{\"name\":\"Screwdriver.exe\",\"browser_download_url\":\"{url}\",\"digest\":\"{digest}\"}}]}}";

        [Fact]
        public void Release_is_read()
        {
            var r = AppUpdater.Parse(Reply("v1.2.0", Prefix + "v1.2.0/Screwdriver.exe", Digest), Prefix)!;
            Assert.Equal((new Version(1, 2, 0), new string('a', 64), AppUpdater.Repository + "/releases/tag/v1.2.0"), (r.Version, r.Sha256, r.Page));
        }

        [Theory]
        [InlineData("https://kotu.example/Screwdriver.exe", true)]
        [InlineData("https://github.com/baskasi/screwdriver/releases/download/v9/Screwdriver.exe", true)]
        [InlineData(Prefix + "v1.2.0/Screwdriver.exe", false)]
        public void File_from_elsewhere_or_without_hash_is_never_downloaded(string url, bool withDigest) =>
            Assert.Equal("", AppUpdater.Parse(Reply("v1.2.0", url, withDigest ? Digest : ""), Prefix)!.Url);

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"tag_name\":\"son\"}")]
        [InlineData("{\"message\":\"Not Found\"}")]
        public void Unexpected_reply_gives_no_release(string json) => Assert.Null(AppUpdater.Parse(json, Prefix));

        [Fact]
        public void Swap_keeps_the_old_file_until_it_can_be_deleted()
        {
            string exe = Path.Combine(_folder, "Screwdriver.exe"), next = Path.Combine(_folder, "Screwdriver.new.exe"), old = Path.Combine(_folder, "Screwdriver.old.exe");
            File.WriteAllText(exe, "eski"); File.WriteAllText(next, "yeni"); File.WriteAllText(old, "daha eski");
            AppUpdater.Swap(exe, next);
            Assert.Equal(("yeni", "eski", false), (File.ReadAllText(exe), File.ReadAllText(old), File.Exists(next)));
            AppUpdater.DeleteOld(exe);
            Assert.False(File.Exists(old));
        }

        [Fact]
        public void Leftover_of_an_interrupted_download_is_removed_but_a_running_one_is_not()
        {
            string exe = Path.Combine(_folder, "Screwdriver.exe"), partial = Path.Combine(_folder, "Screwdriver.new.exe");
            File.WriteAllText(partial, "yarım");
            AppUpdater.DeleteOld(exe);
            Assert.True(File.Exists(partial));
            File.SetLastWriteTime(partial, DateTime.Now.AddHours(-1));
            AppUpdater.DeleteOld(exe);
            Assert.False(File.Exists(partial));
        }

        [Fact]
        public void Failed_swap_puts_the_old_file_back()
        {
            var exe = Path.Combine(_folder, "Screwdriver.exe");
            File.WriteAllText(exe, "eski");
            Assert.ThrowsAny<IOException>(() => AppUpdater.Swap(exe, Path.Combine(_folder, "yok.exe")));
            Assert.Equal("eski", File.ReadAllText(exe));
        }

        [Theory]
        [InlineData(true, "özetle eşleşmiyor")]              // indirme sırasında değişmiş dosya
        [InlineData(false, "daha yeni bir sürümü değil")]    // doğru özet, ama aynı sürüm
        public async Task Wrong_file_is_refused_and_the_app_stays_in_place(bool corrupt, string reason)
        {
            var served = File.ReadAllBytes(typeof(AppUpdater).Assembly.Location);
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(served)).Replace("-", "").ToLowerInvariant();
            if (corrupt) served[served.Length / 2] ^= 1;

            var exe = Path.Combine(_folder, "Screwdriver.exe");
            File.WriteAllText(exe, "çalışan sürüm");
            using var server = new HttpListener();
            var address = $"http://localhost:{20000 + new Random(Guid.NewGuid().GetHashCode()).Next(20000)}/";
            server.Prefixes.Add(address);
            server.Start();
            var reply = Task.Run(async () => { var c = await server.GetContextAsync(); await c.Response.OutputStream.WriteAsync(served, 0, served.Length); c.Response.Close(); });

            var updater = new AppUpdater(address, address, exe);
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => updater.InstallAsync(new AppRelease { Url = address + "Screwdriver.exe", Sha256 = hash }, new Progress<double>(), CancellationToken.None));
            await reply;
            Assert.Contains(reason, error.Message);
            Assert.Equal("çalışan sürüm", File.ReadAllText(exe));
            Assert.Single(Directory.GetFiles(_folder));
        }

        [Fact]
        public void Start_menu_shortcut_points_to_the_app_even_in_a_turkish_folder()
        {
            string target = Path.Combine(_folder, "Screwdriver.exe"), link = Path.Combine(_folder, "Kısayol ğüşi.lnk");
            File.WriteAllText(target, "");
            StartMenu.Create(link, target);
            Assert.Equal(target, StartMenu.Target(link));
        }
    }
}
