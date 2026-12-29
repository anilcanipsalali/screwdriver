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
    /// <summary>Taramanın kullandığı katalog işlemleri; testlerde yerine sahtesi konur.</summary>
    public interface ICatalog : IDisposable
    {
        /// <param name="patient">Arama sınırında beklenip yeniden denensin mi? Değilse hemen <see cref="CatalogThrottledException"/> atılır.</param>
        Task<IReadOnlyList<CatalogEntry>> SearchAsync(string hardwareId, bool patient, CancellationToken ct);
        /// <summary>İstek göndermeden, saklanan sonuç; yoksa null.</summary>
        IReadOnlyList<CatalogEntry>? Cached(string hardwareId, bool allowOld);
        Task<CatalogDetails> GetDetailsAsync(string updateId, CancellationToken ct);
    }

    /// <summary>
    /// Microsoft Update Catalog istemcisi. Sunucuya yalnızca donanım model kimlikleri gider;
    /// seri numarası içerebilen aygıt örnek kimlikleri hiçbir zaman gönderilmez.
    /// </summary>
    public sealed class CatalogClient : ICatalog
    {
        private const string BaseUrl = "https://www.catalog.update.microsoft.com/";
        private const int Attempts = 3, MaxPauses = 6;
        private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan ThrottlePause = TimeSpan.FromSeconds(60);

        private readonly HttpClient _http;
        private readonly SearchCache _cache = new SearchCache();
        private readonly SemaphoreSlim _turn = new SemaphoreSlim(1);
        private DateTime _nextStart = DateTime.MinValue;
        private DateTime _searchBlockedUntil = DateTime.MinValue;
        private int _pauses;
        private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<CatalogEntry>>>> _searches =
            new ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<CatalogEntry>>>>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Lazy<Task<CatalogDetails>>> _details =
            new ConcurrentDictionary<string, Lazy<Task<CatalogDetails>>>(StringComparer.OrdinalIgnoreCase);

        public CatalogClient()
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 8);
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Screwdriver/1.0");
            _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US");
        }

        public IReadOnlyList<CatalogEntry>? Cached(string hardwareId, bool allowOld) => _cache.Get(hardwareId, allowOld);

        public async Task<IReadOnlyList<CatalogEntry>> SearchAsync(string hardwareId, bool patient, CancellationToken ct)
        {
            while (true)
            {
                if (_cache.Get(hardwareId) is { } cached) return cached;
                var blockedFor = _searchBlockedUntil - DateTime.UtcNow;
                if (blockedFor > TimeSpan.Zero)
                {
                    if (!patient || _pauses > MaxPauses) throw new CatalogThrottledException();
                    await Task.Delay(blockedFor, ct).ConfigureAwait(false);
                }
                // Aynı kimliği soran aygıtlar tek isteği paylaşır; başarısız istek saklanmaz ki yeniden denenebilsin.
                var search = _searches.GetOrAdd(hardwareId, id => new Lazy<Task<IReadOnlyList<CatalogEntry>>>(() => FetchAsync(id, ct)));
                try { return await search.Value.ConfigureAwait(false); }
                catch (CatalogThrottledException) when (patient && _pauses <= MaxPauses) { }
                finally { _searches.TryRemove(hardwareId, out _); }
            }
        }

        private async Task<IReadOnlyList<CatalogEntry>> FetchAsync(string hardwareId, CancellationToken ct)
        {
            var entries = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, BaseUrl + "Search.aspx?q=" + Uri.EscapeDataString(hardwareId)),
                CatalogParser.ParseSearch, ct, isSearch: true).ConfigureAwait(false);
            _cache.Put(hardwareId, entries);
            _cache.Save(); // Pencere kapatılsa ya da yeniden taransa da bulunanlar kaybolmasın.
            return entries;
        }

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
                // Sınır yalnızca aramaya uygulanıyor; sırada bekleyen aramalar boşuna gönderilmez, paket ayrıntıları istenmeye devam eder.
                if (isSearch && DateTime.UtcNow < _searchBlockedUntil) throw new CatalogThrottledException();
                try
                {
                    using var request = create();
                    using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    return parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
                catch (CatalogThrottledException) { Block(); throw; }
                catch (Exception ex) when (attempt < Attempts && !ct.IsCancellationRequested
                    && (ex is HttpRequestException || ex is TaskCanceledException || ex is CatalogFormatException))
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct).ConfigureAwait(false);
                }
            }
        }

        /// <summary>İstekleri aralıklı başlatır.</summary>
        private async Task WaitTurnAsync(CancellationToken ct)
        {
            await _turn.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var wait = _nextStart - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
                _nextStart = DateTime.UtcNow + Interval;
            }
            finally { _turn.Release(); }
        }

        private void Block()
        {
            lock (_turn)
            {
                // Aynı anda reddedilen birkaç istek süreyi üst üste uzatmaz.
                if (DateTime.UtcNow < _searchBlockedUntil) return;
                _pauses++;
                _searchBlockedUntil = DateTime.UtcNow + ThrottlePause;
            }
        }

        public void Dispose() => _http.Dispose();
    }
}
