using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Büyük dosyaları indirir; bağlantı koparsa kaldığı yerden sürdürür.</summary>
    public static class Downloader
    {
        private const int Attempts = 4;

        /// <param name="progress">İnen ve toplam bayt; toplam bilinmiyorsa 0.</param>
        /// <param name="stall">Bu süre boyunca hiç veri gelmezse bağlantı kopmuş sayılır.</param>
        public static async Task DownloadAsync(HttpClient http, Uri url, string path, Action<long, long> progress, CancellationToken ct, TimeSpan? stall = null)
        {
            var limit = stall ?? TimeSpan.FromSeconds(60);
            using var target = File.Create(path);
            for (var attempt = 1; ; attempt++)
            {
                try { await ReadAsync(http, url, target, progress, limit, ct).ConfigureAwait(false); return; }
                catch (Exception ex) when (attempt < Attempts && !ct.IsCancellationRequested && (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException))
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt), ct).ConfigureAwait(false);
                }
            }
        }

        private static async Task ReadAsync(HttpClient http, Uri url, FileStream target, Action<long, long> progress, TimeSpan stall, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (target.Length > 0) request.Headers.Range = new RangeHeaderValue(target.Length, null);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            // Sunucu kaldığı yerden sürdüremiyorsa baştan başlanır.
            if (response.StatusCode != HttpStatusCode.PartialContent) target.SetLength(0);
            target.Seek(0, SeekOrigin.End);

            var total = response.Content.Headers.ContentLength is { } rest ? target.Length + rest : 0;
            using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var buffer = new byte[1 << 17];
            while (true)
            {
                // .NET Framework'te bekleyen okuma iptal edilemez; akış kapatılınca sona erer.
                var read = source.ReadAsync(buffer, 0, buffer.Length, ct);
                if (await Task.WhenAny(read, Task.Delay(stall, ct)).ConfigureAwait(false) != read)
                {
                    _ = read.ContinueWith(t => t.Exception, TaskScheduler.Default);
                    ct.ThrowIfCancellationRequested();
                    throw new IOException(L.T("Bağlantı kesildi; sunucudan veri gelmiyor."));
                }
                var count = await read.ConfigureAwait(false);
                if (count == 0) break;
                await target.WriteAsync(buffer, 0, count, ct).ConfigureAwait(false);
                progress(target.Length, total);
            }
            await target.FlushAsync(ct).ConfigureAwait(false);
            if (total > 0 && target.Length < total) throw new IOException(L.T("Bağlantı kesildi; dosyanın tamamı inmedi."));
        }
    }
}
