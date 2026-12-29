using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>
    /// Microsoft Update Catalog istemcisi. Sunucuya yalnızca donanım model kimlikleri gider;
    /// seri numarası içerebilen aygıt örnek kimlikleri hiçbir zaman gönderilmez.
    /// </summary>
    public sealed class CatalogClient : IDisposable
    {
        private const string BaseUrl = "https://www.catalog.update.microsoft.com/";
        private const int Attempts = 3;
        private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan ThrottlePause = TimeSpan.FromSeconds(60);

        private readonly HttpClient _http;
        private readonly SearchCache _cache = new SearchCache();
        private readonly SemaphoreSlim _turn = new SemaphoreSlim(1);
        private DateTime _nextStart = DateTime.MinValue;
        private volatile bool _pausedOnce, _givenUp;
        private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<CatalogEntry>>>> _searches =
            new ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<CatalogEntry>>>>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Lazy<Task<CatalogDetails>>> _details =
            new ConcurrentDictionary<string, Lazy<Task<CatalogDetails>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Katalog arama sınırına takılınca, beklenecek süreyle birlikte bildirilir.</summary>
        public event Action<TimeSpan>? Throttled;

        public CatalogClient()
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 8);
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Screwdriver/1.0");
            _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US");
        }

        public Task<IReadOnlyList<CatalogEntry>> SearchAsync(string hardwareId, CancellationToken ct) =>
            _searches.GetOrAdd(hardwareId, id => new Lazy<Task<IReadOnlyList<CatalogEntry>>>(async () =>
            {
                if (_cache.Get(id) is { } cached) return cached;
                var entries = await SendAsync(() =>
                    new HttpRequestMessage(HttpMethod.Get, BaseUrl + "Search.aspx?q=" + Uri.EscapeDataString(id)),
                    CatalogParser.ParseSearch, ct, isSearch: true).ConfigureAwait(false);
                _cache.Put(id, entries);
                return entries;
            })).Value;

        public Task<CatalogDetails> GetDetailsAsync(string updateId, CancellationToken ct) =>
            _details.GetOrAdd(updateId, id => new Lazy<Task<CatalogDetails>>(async () =>
                await SendAsync(() =>
                    new HttpRequestMessage(HttpMethod.Get, BaseUrl + "ScopedViewInline.aspx?updateid=" + Uri.EscapeDataString(id)),
                    html => CatalogParser.ParseDetails(html, id), ct).ConfigureAwait(false))).Value;

        public Task<IReadOnlyList<CatalogFile>> GetFilesAsync(string updateId, CancellationToken ct)
        {
            var body = $"[{{\"size\":0,\"languages\":\"\",\"uidInfo\":\"{updateId}\",\"updateID\":\"{updateId}\"}}]";
            return SendAsync(() => new HttpRequestMessage(HttpMethod.Post, BaseUrl + "DownloadDialog.aspx")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["updateIDs"] = body }),
            }, CatalogParser.ParseDownloads, ct);
        }

        private async Task<T> SendAsync<T>(Func<HttpRequestMessage> create, Func<string, T> parse, CancellationToken ct, bool isSearch = false)
        {
            for (var attempt = 1; ; attempt++)
            {
                await WaitTurnAsync(ct).ConfigureAwait(false);
                // Sınır yalnızca aramaya uygulanıyor; paket ayrıntıları istenmeye devam eder.
                if (_givenUp && isSearch) throw new CatalogThrottledException();
                try
                {
                    using var request = create();
                    using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    return parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
                catch (CatalogThrottledException) when (attempt < Attempts && !_givenUp) { Pause(); }
                catch (Exception ex) when (attempt < Attempts && !ct.IsCancellationRequested
                    && (ex is HttpRequestException || ex is TaskCanceledException || ex is CatalogFormatException))
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct).ConfigureAwait(false);
                }
            }
        }

        /// <summary>İstekleri aralıklı başlatır; katalog sınır bildirdiyse herkes sürenin dolmasını bekler.</summary>
        private async Task WaitTurnAsync(CancellationToken ct)
        {
            await _turn.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                TimeSpan wait;
                while (!_givenUp && (wait = _nextStart - DateTime.UtcNow) > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
                _nextStart = DateTime.UtcNow + Interval;
            }
            finally { _turn.Release(); }
        }

        private void Pause()
        {
            // Aynı anda reddedilen birkaç istek süreyi üst üste uzatmaz.
            if (_nextStart - DateTime.UtcNow > Interval) return;
            // Bekledikten sonra da reddediliyorsak taramayı uzatmayız; bulunanlar önbellekte kalır.
            if (_pausedOnce) { _givenUp = true; return; }
            _pausedOnce = true;
            _nextStart = DateTime.UtcNow + ThrottlePause;
            Throttled?.Invoke(ThrottlePause);
        }

        public void Dispose()
        {
            _cache.Save();
            _http.Dispose();
        }
    }
}
