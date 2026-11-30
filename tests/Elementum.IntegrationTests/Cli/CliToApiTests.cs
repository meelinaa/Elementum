using Elementum.Cli.Api;
using Elementum.Cli.Exceptions;
using Elementum.Contracts;
using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Elementum.IntegrationTests.Cli;

/// <summary>
/// The real API client of the CLI calls the real API. Only the database and the metals API are replaced.
/// </summary>
public sealed class CliToApiTests : IClassFixture<CustomWebApplicationFactory>, IDisposable
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _httpClient;
    private readonly ElementumApiClient _client;

    public CliToApiTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _httpClient = factory.CreateClient();
        _httpClient.BaseAddress = new Uri(_httpClient.BaseAddress!, "/api/v1/");
        _client = new ElementumApiClient(_httpClient, TimeProvider.System);
        AddGoldCandles();
    }

    public void Dispose() => _httpClient.Dispose();

    /// <summary>Gold has the candles of yesterday and today. The other metals have none.</summary>
    private void AddGoldCandles()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();
        if (db.DailyPriceSummaries.Any())
            return;

        db.DailyPriceSummaries.AddRange(
            DailyPriceSummary.Create(1, "EUR", Today.AddDays(-1), TestCandle.Flat(2000m)),
            DailyPriceSummary.Create(1, "EUR", Today, new OhlcCandle(open: 2100m, high: 2250m, low: 2050m, close: 2150m)));
        db.SaveChanges();
    }

    // RIGHT-BI[C]EP: the CLI understands the prices and values of the API, including those that are missing
    [Fact]
    public async Task MarketOverview_ContainsAllValues()
    {
        // Act
        var overview = await _client.GetMarketOverviewAsync(CancellationToken.None);

        // Assert
        Assert.Equal(["XAU", "XAG", "XPT", "XPD"], overview.Items.Select(item => item.Symbol));
        var gold = overview.Items[0];
        Assert.Equal((2200m, 2100m, 2000m, 4.76m), (gold.PriceEur, gold.OpenPriceEur, gold.PrevCloseEur, gold.ChangePercentEur));
        Assert.Equal((2420m, null, null, null), (gold.PriceUsd, gold.OpenPriceUsd, gold.PrevCloseUsd, gold.ChangePercentUsd));
    }

    // RIGHT-BI[C]EP: the same for the trading analysis and its status
    [Fact]
    public async Task TradingAnalysis_ContainsAllValues()
    {
        // Act
        var gold = await _client.GetTradingAnalysisAsync("XAU", "EUR", CancellationToken.None);
        var silver = await _client.GetTradingAnalysisAsync("XAG", "USD", CancellationToken.None);

        // Assert
        Assert.Equal((2200m, 2250m, 2050m), (gold.Price, gold.HighPrice, gold.LowPrice));
        Assert.Equal((200m, MarketStatusDto.Bullish), (gold.DifferencePrevClose, gold.Status));
        Assert.Equal((33m, null, null), (silver.Price, silver.HighPrice, silver.Status));
    }

    // RIGHT-BI[C]EP: the same for the ticks and the candles
    [Fact]
    public async Task History_ContainsTicksAndCandles()
    {
        // Act
        var ticks = await _client.GetTicksAsync("XAU", "USD", Today.AddDays(-2), CancellationToken.None);
        var candles = await _client.GetDailyCandlesAsync("XAU", "EUR", Today.AddDays(-1), Today, CancellationToken.None);

        // Assert
        Assert.Equal([2455m, 2480m, 2500.5m], ticks.Select(tick => tick.Price));
        Assert.Equal([(Today.AddDays(-1), 2000m), (Today, 2150m)], candles.Select(candle => (candle.Date, candle.Close)));
    }

    // RIGHT-BIC[E]P: the user sees the explanation of the API, and the log file contains its correlation ID
    [Fact]
    public async Task Request_WhenItIsWrong_ContainsExplanationAndCorrelationId()
    {
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetTicksAsync("XAU", "GBP", Today, CancellationToken.None));

        Assert.Equal("The API rejected the request (HTTP 400). Currency must be USD or EUR.", exception.Message);
        Assert.Matches("correlation ID: [0-9a-zA-Z-]{20,}, answer: {", exception.InnerException?.Message);
    }

    // RIGHT-BIC[E]P: during the break of a broken metals API, the user sees how long it takes
    [Fact]
    public async Task Request_WhenMetalsApiGetsABreak_ContainsTheRemainingTime()
    {
        // Arrange
        await using var factory = new UpstreamFailureWebApplicationFactory();
        using var httpClient = factory.CreateClient();
        httpClient.BaseAddress = new Uri(httpClient.BaseAddress!, "/api/v1/");
        var client = new ElementumApiClient(httpClient, TimeProvider.System);

        // Act
        var messages = new List<string>();
        for (var request = 0; request < 3; request++)
        {
            messages.Add((await Assert.ThrowsAsync<ApiRequestException>(
                () => client.GetMarketOverviewAsync(CancellationToken.None))).Message);
        }

        // Assert
        Assert.All(messages[..2], message => Assert.Contains("(HTTP 502). Wait a moment ", message));
        Assert.Matches(@"\(HTTP 503\)\. Wait (30|2\d) seconds and press", messages[2]);
    }

    // RIGHT-[B]ICEP: the API must be able to report its own timeout before the CLI gives up. Before, the CLI was faster
    [Fact]
    public void RequestTimeout_IsLongerThanEveryTimeLimitOfTheApi()
    {
        var limits = _factory.Services.GetRequiredService<IOptions<RequestTimeoutOptions>>().Value;
        var longest = limits.Policies.Values.Append(limits.DefaultPolicy!).Max(policy => policy.Timeout);

        Assert.Equal(TimeSpan.FromSeconds(60), longest);
        Assert.True(ElementumApiClient.RequestTimeout > longest);
    }
}
