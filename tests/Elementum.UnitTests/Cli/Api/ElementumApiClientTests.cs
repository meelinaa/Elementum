using System.Net;
using System.Text;
using System.Text.Json;
using Elementum.Cli.Api;
using Elementum.Cli.Exceptions;
using Elementum.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Cli.Api;

public class ElementumApiClientTests
{
    private static readonly DateOnly Day = new(2026, 11, 29);

    /// <summary>A request that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _clock = new();
    private readonly StubHandler _handler = new();
    private readonly HttpClient _httpClient;
    private readonly ElementumApiClient _client;

    public ElementumApiClientTests()
    {
        _httpClient = new HttpClient(_handler) { BaseAddress = new Uri("http://localhost:5093/api/v1/") };
        _client = new ElementumApiClient(_httpClient, _clock);
    }

    private static string Json<T>(T answer) => JsonSerializer.Serialize(answer, JsonSerializerOptions.Web);

    private static string TickPage(bool hasMore, params decimal[] prices) =>
        Json(SampleDtos.TickPage with
        {
            Items = [.. prices.Select(price => SampleDtos.Tick with { Price = price })],
            HasMore = hasMore
        });

    // [R]IGHT-BICEP: the overview is read from the live endpoint
    [Fact]
    public async Task GetMarketOverviewAsync_ReturnsPrices()
    {
        // Arrange - values can be missing
        var gold = SampleDtos.LiveMetalPrice with { OpenPriceEur = null, ChangePercentEur = null };
        _handler.Answers = [Json(SampleDtos.LiveMarketOverview with { Items = [gold] })];

        // Act
        var overview = await _client.GetMarketOverviewAsync(CancellationToken.None);

        // Assert
        Assert.Equal((1787056200, 1.1575m), (overview.Timestamp, overview.ExchangeRateEurUsd));
        Assert.Equal([gold], overview.Items);
        Assert.Equal(["/api/v1/prices/live"], _handler.Requests);
    }

    // [R]IGHT-BICEP: metal and currency are part of the trading request
    [Fact]
    public async Task GetTradingAnalysisAsync_RequestsMetalAndCurrency()
    {
        // Arrange
        var expected = SampleDtos.TradingPrice with { Symbol = "XAG", Status = MarketStatusDto.Bearish };
        _handler.Answers = [Json(expected)];

        // Act
        var analysis = await _client.GetTradingAnalysisAsync("XAG", "USD", CancellationToken.None);

        // Assert
        Assert.Equal(expected, analysis);
        Assert.Contains("\"status\":\"bearish\"", _handler.Answers[0]);
        Assert.Equal(["/api/v1/prices/trading/XAG?currency=USD"], _handler.Requests);
    }

    // RIGHT-B[I]CEP: all pages are loaded. Before, the newest ticks were missing if there were more than 2000
    [Fact]
    public async Task GetTicksAsync_LoadsAllPages()
    {
        // Arrange
        _handler.Answers = [TickPage(hasMore: true, 1m, 2m), TickPage(hasMore: true, 3m), TickPage(hasMore: false, 4m)];

        // Act
        var ticks = await _client.GetTicksAsync("XAU", "EUR", Day, CancellationToken.None);

        // Assert
        Assert.Equal([1m, 2m, 3m, 4m], ticks.Select(tick => tick.Price));
        Assert.Equal(
            [
                "/api/v1/history/XAU?currency=EUR&from=2026-11-29&skip=0&take=2000",
                "/api/v1/history/XAU?currency=EUR&from=2026-11-29&skip=2&take=2000",
                "/api/v1/history/XAU?currency=EUR&from=2026-11-29&skip=3&take=2000"
            ],
            _handler.Requests);
    }

    // RIGHT-BIC[E]P: an empty page ends the loop, even if the API says that there are more
    [Fact]
    public async Task GetTicksAsync_WhenPageIsEmpty_Stops()
    {
        // Arrange
        _handler.Answers = [TickPage(hasMore: true)];

        // Act
        var ticks = await _client.GetTicksAsync("XAU", "EUR", Day, CancellationToken.None).WaitAsync(MaxWait);

        // Assert
        Assert.Empty(ticks);
        Assert.Single(_handler.Requests);
    }

    // RIGHT-[B]ICEP: dates are sent in the ISO format, also on computers with another calendar
    [Theory]
    [InlineData("de-DE")]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public async Task Requests_UseIsoDatesInEveryCulture(string culture)
    {
        // Arrange
        using var _ = new CultureScope(culture);
        _handler.Answers = [TickPage(hasMore: false), Json(SampleDtos.DailyCandles)];

        // Act
        await _client.GetTicksAsync("XAU", "EUR", Day, CancellationToken.None);
        var candles = await _client.GetDailyCandlesAsync("XPT", "USD", Day.AddDays(-1), Day, CancellationToken.None);

        // Assert
        Assert.Equal(SampleDtos.DailyCandles.Items, candles);
        Assert.Equal(
            [
                "/api/v1/history/XAU?currency=EUR&from=2026-11-29&skip=0&take=2000",
                "/api/v1/history/XPT/daily?currency=USD&from=2026-11-28&to=2026-11-29"
            ],
            _handler.Requests);
    }

    // RIGHT-[B]ICEP: answers are cached for 5 minutes, separately for every request
    [Fact]
    public async Task Answers_AreCachedForFiveMinutes()
    {
        // Arrange
        _handler.Answers = [Json(SampleDtos.TradingPrice)];

        // Act & Assert
        var first = await _client.GetTradingAnalysisAsync("XAU", "EUR", CancellationToken.None);
        await _client.GetTradingAnalysisAsync("XAU", "USD", CancellationToken.None);
        Assert.Equal(2, _handler.Requests.Count);

        _clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.Same(first, await _client.GetTradingAnalysisAsync("XAU", "EUR", CancellationToken.None));
        Assert.Equal(2, _handler.Requests.Count);

        _clock.Advance(TimeSpan.FromTicks(1));
        Assert.NotSame(first, await _client.GetTradingAnalysisAsync("XAU", "EUR", CancellationToken.None));
        Assert.Equal(3, _handler.Requests.Count);
    }

    // RIGHT-B[I]CEP: after clearing the cache, the API is asked again
    [Fact]
    public async Task ClearCache_RemovesAllAnswers()
    {
        // Arrange
        var (overview, analysis) = (Json(SampleDtos.LiveMarketOverview), Json(SampleDtos.TradingPrice));
        _handler.Answers = [overview, analysis, overview, analysis];
        await _client.GetMarketOverviewAsync(CancellationToken.None);
        await _client.GetTradingAnalysisAsync("XAU", "EUR", CancellationToken.None);

        // Act
        _client.ClearCache();
        await _client.GetMarketOverviewAsync(CancellationToken.None);
        await _client.GetTradingAnalysisAsync("XAU", "EUR", CancellationToken.None);

        // Assert
        Assert.Equal(4, _handler.Requests.Count);
    }

    // RIGHT-BIC[E]P: every failure has a message that helps the user. The next attempt asks the API again
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "There were too many requests. Wait a minute and press [R].")]
    [InlineData(HttpStatusCode.BadGateway, "The API cannot get current data at the moment (HTTP 502). Wait a few seconds and press [R].")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "The API cannot get current data at the moment (HTTP 503). Wait a few seconds and press [R].")]
    [InlineData(HttpStatusCode.GatewayTimeout, "The API cannot get current data at the moment (HTTP 504). Wait a few seconds and press [R].")]
    [InlineData(HttpStatusCode.NotFound, "The API does not know this request (HTTP 404). Check the address: http://localhost:5093/api/v1/")]
    [InlineData(HttpStatusCode.InternalServerError, "The API reported an error (HTTP 500).")]
    public async Task Requests_WhenStatusIsNotSuccess_ThrowWithMessageForUser(HttpStatusCode status, string expectedMessage)
    {
        // Arrange
        _handler.Status = status;

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None));

        // Assert
        Assert.Equal(expectedMessage, exception.Message);
        _handler.Status = HttpStatusCode.OK;
        Assert.NotNull(await _client.GetMarketOverviewAsync(CancellationToken.None));
    }

    // RIGHT-BIC[E]P: an API that is not running is reported as such. Before, it looked like missing data
    [Fact]
    public async Task Requests_WhenApiIsNotReachable_ThrowWithAddress()
    {
        // Arrange
        var connectionError = new HttpRequestException("Connection refused");
        _handler.BeforeAnswer = _ => throw connectionError;

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None));

        // Assert
        Assert.Equal(
            "The API is not reachable. Is it running? Address: http://localhost:5093/api/v1/", exception.Message);
        Assert.Same(connectionError, exception.InnerException);
    }

    // RIGHT-BIC[E]P: the time limit of the HTTP client is reported as a timeout
    [Fact]
    public async Task Requests_WhenApiDoesNotAnswer_ThrowTimeout()
    {
        // Arrange
        _httpClient.Timeout = TimeSpan.FromMilliseconds(50);
        _handler.BeforeAnswer = cancellationToken => Task.Delay(Timeout.Infinite, cancellationToken);

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None).WaitAsync(MaxWait));

        // Assert
        Assert.Equal("The API did not answer within 0.05 seconds.", exception.Message);
    }

    // RIGHT-BIC[E]P: if the user leaves the view, the request is cancelled. That is no error
    [Fact]
    public async Task Requests_WhenCallerCancels_AreCancelled()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource();
        _handler.BeforeAnswer = cancellationToken =>
        {
            started.SetResult();
            return Task.Delay(Timeout.Infinite, cancellationToken);
        };

        // Act
        var request = _client.GetMarketOverviewAsync(cancellation.Token);
        await started.Task.WaitAsync(MaxWait);
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(MaxWait));
    }

    // RIGHT-BIC[E]P: another web server or another version of the API does not cause a crash. Before, missing values
    // looked like real ones, for example like a price of 0
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("<html><body>Welcome</body></html>")]
    [InlineData("""{"items": null, "exchangeRateEurUsd": 1.1, "timestamp": 1787056200}""")]
    [InlineData("""{"items": [], "exchangeRateUsdEur": 1.1, "timestamp": 1787056200}""")]
    public async Task Requests_WhenAnswerIsNotFromElementum_ThrowWithAddress(string answer)
    {
        // Arrange
        _handler.Answers = [answer];

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None));

        // Assert
        Assert.Equal(
            "This does not seem to be the Elementum API. Check the address: http://localhost:5093/api/v1/", exception.Message);
    }

    /// <summary>Returns the answers one after the other, and then the last one again and again.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        public string[] Answers { get; set; } = [Json(SampleDtos.LiveMarketOverview)];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public Func<CancellationToken, Task> BeforeAnswer { get; set; } = _ => Task.CompletedTask;
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.PathAndQuery);
            await BeforeAnswer(cancellationToken);

            var answer = Answers[Math.Min(Requests.Count, Answers.Length) - 1];
            return new HttpResponseMessage(Status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
