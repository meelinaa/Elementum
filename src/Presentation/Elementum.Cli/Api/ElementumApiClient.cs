using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Elementum.Cli.Exceptions;
using Elementum.Contracts;

namespace Elementum.Cli.Api;

/// <inheritdoc cref="IElementumApiClient" />
/// <remarks>
/// Requests use the invariant culture. Otherwise, computers with another calendar would send dates like 2569-11-29.
/// </remarks>
public sealed class ElementumApiClient : IElementumApiClient
{
    /// <summary>Time limit for one request, including its answer.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Largest page that the API returns.</summary>
    private const int TicksPerPage = 2000;

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// An answer with missing values, for example of another API or another version, is an error. Otherwise, the
    /// missing values would look like real ones, for example like a price of 0.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerOptions.Web) { RespectNullableAnnotations = true };

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, CachedAnswer> _cache = new();

    public ElementumApiClient(HttpClient httpClient, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _httpClient = httpClient;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task<LiveMarketOverviewDto> GetMarketOverviewAsync(CancellationToken cancellationToken) =>
        GetAsync<LiveMarketOverviewDto>("prices/live", cancellationToken);

    /// <inheritdoc />
    public Task<TradingPriceDto> GetTradingAnalysisAsync(
        string symbol, string currency, CancellationToken cancellationToken) =>
        GetAsync<TradingPriceDto>($"prices/trading/{symbol}?currency={currency}", cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PriceHistoryDto>> GetTicksAsync(
        string symbol, string currency, DateOnly from, CancellationToken cancellationToken)
    {
        var ticks = new List<PriceHistoryDto>();
        PriceHistoryPageDto page;
        do
        {
            page = await GetAsync<PriceHistoryPageDto>(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"history/{symbol}?currency={currency}&from={from:yyyy-MM-dd}&skip={ticks.Count}&take={TicksPerPage}"),
                cancellationToken);
            ticks.AddRange(page.Items);
        }
        while (page is { HasMore: true, Items.Count: > 0 });

        return ticks;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DailyCandleDto>> GetDailyCandlesAsync(
        string symbol, string currency, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var candles = await GetAsync<DailyCandlesDto>(
            string.Create(
                CultureInfo.InvariantCulture,
                $"history/{symbol}/daily?currency={currency}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"),
            cancellationToken);
        return candles.Items;
    }

    /// <inheritdoc />
    public void ClearCache() => _cache.Clear();

    private async Task<T> GetAsync<T>(string endpoint, CancellationToken cancellationToken) where T : class
    {
        if (_cache.TryGetValue(endpoint, out var cached) && _timeProvider.GetUtcNow() < cached.ValidUntil)
            return (T)cached.Answer;

        var answer = await RequestAsync<T>(endpoint, cancellationToken);
        _cache[endpoint] = new CachedAnswer(answer, _timeProvider.GetUtcNow() + CacheDuration);
        return answer;
    }

    private async Task<T> RequestAsync<T>(string endpoint, CancellationToken cancellationToken) where T : class
    {
        try
        {
            using var response = await _httpClient.GetAsync(endpoint, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw ApiRequestException.ForStatus(response.StatusCode, _httpClient.BaseAddress);

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                ?? throw ApiRequestException.InvalidAnswer(_httpClient.BaseAddress);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw ApiRequestException.TimedOut(_httpClient.Timeout, ex);
        }
        catch (HttpRequestException ex)
        {
            throw ApiRequestException.NotReachable(_httpClient.BaseAddress, ex);
        }
        catch (JsonException ex)
        {
            throw ApiRequestException.InvalidAnswer(_httpClient.BaseAddress, ex);
        }
    }

    private sealed record CachedAnswer(object Answer, DateTimeOffset ValidUntil);
}
