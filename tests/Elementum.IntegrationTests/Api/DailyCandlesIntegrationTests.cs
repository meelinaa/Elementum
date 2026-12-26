using System.Net;
using System.Text.Json;
using Elementum.Contracts;
using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.IntegrationTests.Api;

public class DailyCandlesIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly DateOnly Day = new(2026, 2, 28);

    private readonly HttpClient _client;

    public DailyCandlesIntegrationTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();
        if (db.DailyPriceSummaries.Any())
            return;

        db.DailyPriceSummaries.AddRange(
            CreateCandle(Day.AddDays(1), close: 3m),
            CreateCandle(Day, close: 2m),
            CreateCandle(Day.AddDays(2), close: 4m),
            CreateCandle(Day, close: 99m, currency: "USD"),
            CreateCandle(Day, close: 99m, metalId: 2));
        db.SaveChanges();
    }

    private static DailyPriceSummary CreateCandle(DateOnly day, decimal close, int metalId = 1, string currency = "EUR") =>
        DailyPriceSummary.Create(metalId, currency, day, new OhlcCandle(open: 1.5m, high: 100m, low: 1m, close));

    // [R]IGHT-BICEP: returns the candles of one metal and currency in order, with dates and prices that are easy to use
    [Fact]
    public async Task GetDailyCandles_ReturnsCandlesInOrder()
    {
        // Act
        var response = await _client.GetAsync("/api/v1/history/xau/daily?from=2026-02-28&to=2026-03-01");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=60", response.Headers.CacheControl?.ToString());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            """
            {"symbol":"XAU","currency":"EUR","from":"2026-02-28","to":"2026-03-01","items":[
            {"date":"2026-02-28","open":1.5,"high":100,"low":1,"close":2},
            {"date":"2026-03-01","open":1.5,"high":100,"low":1,"close":3}]}
            """.ReplaceLineEndings(""),
            json.RootElement.GetRawText());
    }

    // RIGHT-[B]ICEP: without parameters, the last 30 days in EUR are returned
    [Fact]
    public async Task GetDailyCandles_WithoutParameters_UsesDefaults()
    {
        // Act
        var candles = await _client.GetFromJsonAsync<DailyCandlesDto>("/api/v1/history/XPT/daily");

        // Assert
        Assert.NotNull(candles);
        Assert.Equal(("XPT", "EUR"), (candles.Symbol, candles.Currency));
        Assert.Equal(30, candles.To.DayNumber - candles.From.DayNumber + 1);
        Assert.Empty(candles.Items);
    }

    // RIGHT-BIC[E]P: invalid parameters are rejected with the name of the wrong one
    [Theory]
    [InlineData("XAU/daily?currency=GBP", "Currency")]
    [InlineData("XAU/daily?from=tomorrow", "From")]
    [InlineData("XAU/daily?from=2025-01-01&to=2026-01-02", "From")] // 367 days
    [InlineData("XAU/daily?to=0001-01-15", "To")] // There is no date 29 days before it
    [InlineData("X/daily", "Symbol")]
    public async Task GetDailyCandles_WhenParameterIsInvalid_Returns400(string request, string expectedField)
    {
        // Act
        var response = await _client.GetAsync($"/api/v1/history/{request}");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal([expectedField], problem?.Errors.Keys);
    }
}
