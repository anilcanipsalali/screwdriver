using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Services;
using Xunit;

namespace Screwdriver.Tests
{
    public class DownloaderTests : IDisposable
    {
        private readonly string _file = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N") + ".bin");
        private readonly TcpListener _server = new TcpListener(IPAddress.Loopback, 0);
        private readonly HttpClient _http = new HttpClient();
        private readonly List<string> _ranges = new List<string>();
        private static readonly byte[] Data = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();

        public void Dispose() { _server.Stop(); _http.Dispose(); File.Delete(_file); }

        /// <summary>Her bağlantıda verilen kadar bayt gönderip bağlantıyı keser ya da askıda bırakır.</summary>
        private Uri Serve(bool ranges, bool hang, params int[] sizes)
        {
            _server.Start();
            _ = Task.Run(async () =>
            {
                foreach (var size in sizes)
                {
                    var client = await _server.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var buffer = new byte[4096];
                    var request = Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer, 0, buffer.Length));
                    var range = request.Split('\n').FirstOrDefault(l => l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))?.Trim() ?? "";
                    lock (_ranges) _ranges.Add(range);
                    var from = ranges && range.Length > 0 ? int.Parse(range.Split('=')[1].TrimEnd('-')) : 0;
                    var head = (from > 0 ? $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {from}-{Data.Length - 1}/{Data.Length}\r\n" : "HTTP/1.1 200 OK\r\n") + $"Content-Length: {Data.Length - from}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head), 0, head.Length);
                    await stream.WriteAsync(Data, from, Math.Min(size, Data.Length - from));
                    if (!hang) client.Close();
                }
            });
            return new Uri($"http://127.0.0.1:{((IPEndPoint)_server.LocalEndpoint).Port}/a.exe");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Broken_download_is_completed(bool ranges)
        {
            var url = Serve(ranges, hang: false, 100_000, int.MaxValue);
            long last = 0, total = 0;
            await Downloader.DownloadAsync(_http, url, _file, (d, t) => (last, total) = (d, t), CancellationToken.None);
            Assert.Equal(Data, File.ReadAllBytes(_file));
            Assert.Equal((Data.Length, Data.Length), (last, total));
            Assert.Equal(2, _ranges.Count);
            Assert.StartsWith("Range: bytes=", _ranges[1]);
        }

        [Fact]
        public async Task Silent_server_counts_as_a_broken_connection()
        {
            var url = Serve(ranges: true, hang: true, 100_000, int.MaxValue);
            await Downloader.DownloadAsync(_http, url, _file, (_, _) => { }, CancellationToken.None, TimeSpan.FromSeconds(1));
            Assert.Equal(Data, File.ReadAllBytes(_file));
        }

        [Fact]
        public async Task Cancelling_stops_at_once_even_when_no_data_arrives()
        {
            var url = Serve(ranges: true, hang: true, 100_000);
            using var cancel = new CancellationTokenSource();
            var download = Downloader.DownloadAsync(_http, url, _file, (_, _) => cancel.CancelAfter(100), cancel.Token);
            Assert.Same(download, await Task.WhenAny(download, Task.Delay(5000)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        }
    }

    public class SignatureTests
    {
        private static readonly string Signed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");

        [Fact]
        public void Signer_must_be_the_expected_company()
        {
            Assert.True(Signature.IsSignedBy(Signed, "Microsoft Corporation"));
            Assert.False(Signature.IsSignedBy(Signed, "NVIDIA Corporation"));
            Assert.False(Signature.IsSignedBy(Signed, "Microsoft"));
        }

        [Fact]
        public void Changed_or_unsigned_file_is_rejected()
        {
            var copy = Path.Combine(Path.GetTempPath(), "ScrewdriverTests-" + Guid.NewGuid().ToString("N") + ".exe");
            try
            {
                var bytes = File.ReadAllBytes(Signed);
                bytes[bytes.Length / 2] ^= 1;
                File.WriteAllBytes(copy, bytes);
                Assert.False(Signature.IsSignedBy(copy, "Microsoft Corporation"));
            }
            finally { File.Delete(copy); }
            Assert.False(Signature.IsSignedBy(typeof(SignatureTests).Assembly.Location, "Microsoft Corporation"));
        }
    }
}
