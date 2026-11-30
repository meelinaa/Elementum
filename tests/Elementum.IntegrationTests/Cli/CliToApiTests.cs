using Elementum.Cli.Api;
using Elementum.Cli.Exceptions;
using Elementum.Contracts;
using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.Extensions.DependencyInjection;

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

    // RIGHT-BIC[E]P: errors of the API are shown as such
    [Fact]
    public async Task Request_WhenApiReportsAnError_ThrowsApiRequestException()
    {
        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => _client.GetTicksAsync("ABC", "EUR", Today, CancellationToken.None));

        Assert.Contains("HTTP 404", exception.Message);
    }
}
