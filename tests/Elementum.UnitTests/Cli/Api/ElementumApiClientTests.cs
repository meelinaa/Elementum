using System.Net;
using System.Net.Http.Headers;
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
    [InlineData(HttpStatusCode.BadRequest, "The API rejected the request (HTTP 400).")]
    [InlineData(HttpStatusCode.TooManyRequests, "There were too many requests. Wait a moment and press [R].")]
    [InlineData(HttpStatusCode.BadGateway, "The API cannot get current data at the moment (HTTP 502). Wait a moment and press [R].")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "The API cannot get current data at the moment (HTTP 503). Wait a moment and press [R].")]
    [InlineData(HttpStatusCode.GatewayTimeout, "The API cannot get current data at the moment (HTTP 504). Wait a moment and press [R].")]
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

    // RIGHT-[B]ICEP: the API knows best how long to wait. Before, the CLI always said "a few seconds" or "a minute"
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, 60, "There were too many requests. Wait 60 seconds and press [R].")]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2, "(HTTP 503). Wait 2 seconds and press [R].")]
    [InlineData(HttpStatusCode.ServiceUnavailable, 1, "(HTTP 503). Wait a moment and press [R].")]
    public async Task Requests_WhenApiSaysHowLongToWait_TellTheUser(HttpStatusCode status, int seconds, string expectedMessage)
    {
        // Arrange
        _handler.Status = status;
        _handler.ChangeResponse = response => response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None));

        // Assert
        Assert.EndsWith(expectedMessage, exception.Message);
    }

    // RIGHT-BIC[E]P: the user sees what is wrong with the request. Control characters could change the terminal
    [Theory]
    [InlineData("""{"errors": {"To": ["'to' cannot be in the future."], "From": ["'from' is wrong."]}}""", "'to' cannot be in the future. 'from' is wrong.")]
    [InlineData("""{"errors": {"To": null, "From": ["'from' is wrong."]}}""", "'from' is wrong.")]
    [InlineData("""{"detail": "First line\nsecond line\u001b[31m"}""", "First line second line [31m")]
    public async Task Requests_WhenRequestIsWrong_ShowExplanation(string answer, string expectedExplanation)
    {
        // Arrange
        _handler.Status = HttpStatusCode.BadRequest;
        _handler.Answers = [answer];

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None));

        // Assert
        Assert.Equal($"The API rejected the request (HTTP 400). {expectedExplanation}", exception.Message);
    }

    // RIGHT-BIC[E]P: the log file contains everything that helps to find the cause. Before, this was lost. The answer is
    // shortened and cannot add its own lines to the log
    [Fact]
    public async Task Requests_WhenStatusIsNotSuccess_KeepDetailsForTheLog()
    {
        // Arrange
        _handler.Status = HttpStatusCode.InternalServerError;
        _handler.Answers = ["<html>\r\nError" + new string('x', 2000)];
        _handler.ChangeResponse = response => response.Headers.Add("X-Correlation-ID", "id-of-the-request");

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetTradingAnalysisAsync("XAU", "EUR", CancellationToken.None));

        // Assert
        var details = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(HttpStatusCode.InternalServerError, details.StatusCode);
        Assert.Equal(
            "HTTP 500 for http://localhost:5093/api/v1/prices/trading/XAU?currency=EUR, correlation ID: id-of-the-request, "
                + "answer: <html>  Error" + new string('x', 1000 - "<html>  Error".Length),
            details.Message);
    }

    // RIGHT-BIC[E]P: .NET does not know every charset, but the status of an error page must not get lost because of it
    [Fact]
    public async Task Requests_WhenCharsetIsUnknown_StillReportTheStatus()
    {
        // Arrange
        _handler.Status = HttpStatusCode.BadGateway;
        _handler.Answers = ["<html>Bad Gateway</html>"];
        _handler.ChangeResponse = response =>
            response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/html; charset=windows-1252");

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None));

        // Assert
        var details = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(HttpStatusCode.BadGateway, details.StatusCode);
        Assert.EndsWith("answer: <html>Bad Gateway</html>", details.Message);
    }

    // RIGHT-BIC[E]P: the texts of another server cannot change the terminal, e.g. its colors
    [Fact]
    public async Task Answers_DoNotContainControlCharacters()
    {
        // Arrange
        var gold = SampleDtos.LiveMetalPrice with { Symbol = "XAU\u009b31m", Name = "Gold\u001b[2J\r\n" };
        _handler.Answers = [Json(SampleDtos.LiveMarketOverview with { Items = [gold] })];

        // Act
        var overview = await _client.GetMarketOverviewAsync(CancellationToken.None);

        // Assert
        Assert.Equal(("XAU 31m", "Gold [2J  "), (overview.Items[0].Symbol, overview.Items[0].Name));
    }

    // RIGHT-BIC[E]P: an untrusted certificate is reported as such. Before, the API looked as if it was not running
    [Fact]
    public async Task Requests_WhenCertificateIsNotTrusted_SayIt()
    {
        // Arrange
        var connectionError = new HttpRequestException(HttpRequestError.SecureConnectionError, "The SSL connection could not be established");
        _handler.BeforeAnswer = _ => throw connectionError;

        // Act
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetMarketOverviewAsync(CancellationToken.None));

        // Assert
        Assert.Equal(
            "There is no secure connection to the API. Does this computer trust its certificate? "
                + "Address: http://localhost:5093/api/v1/",
            exception.Message);
        Assert.Same(connectionError, exception.InnerException);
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
            "This does not seem to be the Elementum API, or it has a different version than this application. "
                + "Check the address: http://localhost:5093/api/v1/",
            exception.Message);
    }

    /// <summary>Returns the answers one after the other, and then the last one again and again.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        public string[] Answers { get; set; } = [Json(SampleDtos.LiveMarketOverview)];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public Func<CancellationToken, Task> BeforeAnswer { get; set; } = _ => Task.CompletedTask;
        public Action<HttpResponseMessage> ChangeResponse { get; set; } = _ => { };
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.PathAndQuery);
            await BeforeAnswer(cancellationToken);

            var answer = Answers[Math.Min(Requests.Count, Answers.Length) - 1];
            var response = new HttpResponseMessage(Status)
            {
                Content = new StringContent(answer, Encoding.UTF8, "application/json"),
                RequestMessage = request
            };
            ChangeResponse(response);
            return response;
        }
    }
}
