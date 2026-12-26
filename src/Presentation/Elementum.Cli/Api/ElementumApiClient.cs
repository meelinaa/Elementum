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
    /// <summary>
    /// Time limit for one request, including its answer. The API stops after 60 seconds at the latest and then says why.
    /// With a shorter limit, the user would never see this.
    /// </summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(65);

    /// <summary>Highest number of characters that are used of an error answer.</summary>
    private const int MaxErrorLength = 1000;

    /// <summary>Largest page that the API returns.</summary>
    private const int TicksPerPage = 2000;

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// An answer with missing values, for example of another API or another version, is an error. Otherwise, the
    /// missing values would look like real ones, for example like a price of 0.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerOptions.Web)
    {
        RespectNullableAnnotations = true,
        Converters = { new SafeTextConverter() }
    };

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

            // Reads everything as UTF-8, like the answers of the API. ReadAsStringAsync would fail if the error page of a
            // proxy has a charset that .NET does not know. Then the status would get lost.
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
            var answer = await reader.ReadToEndAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw CreateError(response, answer);

            return JsonSerializer.Deserialize<T>(answer, JsonOptions)
                ?? throw ApiRequestException.InvalidAnswer(_httpClient.BaseAddress);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw ApiRequestException.TimedOut(_httpClient.Timeout, ex);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            throw ApiRequestException.NoSecureConnection(_httpClient.BaseAddress, ex);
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

    private ApiRequestException CreateError(HttpResponseMessage response, string answer)
    {
        // With this ID, the request can be found in the log of the API.
        var correlationId = response.Headers.TryGetValues("X-Correlation-Id", out var ids) ? ids.First() : "none";
        var details = new HttpRequestException(
            $"HTTP {(int)response.StatusCode} for {response.RequestMessage?.RequestUri}, "
                + $"correlation ID: {ToSingleLine(correlationId)}, answer: {ToSingleLine(answer)}",
            inner: null,
            response.StatusCode);

        return ApiRequestException.ForStatus(
            response.StatusCode, _httpClient.BaseAddress, ReadExplanation(answer), response.Headers.RetryAfter?.Delta, details);
    }

    /// <summary>
    /// Reads what is wrong with the request. Returns null if the API does not say this, or if the answer is not from the
    /// API, for example an error page of a proxy.
    /// </summary>
    private static string? ReadExplanation(string answer)
    {
        try
        {
            var problem = JsonSerializer.Deserialize<ProblemAnswer>(answer, JsonSerializerOptions.Web);
            var explanation = problem?.Errors is { } errors
                ? string.Join(" ", errors.Values.SelectMany(texts => texts ?? []))
                : problem?.Detail;
            return explanation is null ? null : ToSingleLine(explanation);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ToSingleLine(string text) =>
        SafeTextConverter.Clean(text[..Math.Min(text.Length, MaxErrorLength)]);

    private sealed record CachedAnswer(object Answer, DateTimeOffset ValidUntil);

    /// <summary>The parts of an error answer (ProblemDetails) that explain what is wrong with the request.</summary>
    private sealed record ProblemAnswer(string? Detail, Dictionary<string, string[]?>? Errors);
}
