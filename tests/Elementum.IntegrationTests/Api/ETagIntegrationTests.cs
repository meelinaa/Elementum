using System.Net;
using System.Net.Http.Json;
using Elementum.Application.DTOs;
using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.IntegrationTests.Api;

public class ETagIntegrationTests
{
    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? ifNoneMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (ifNoneMatch is not null)
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);

        return client.SendAsync(request);
    }

    // [R]IGHT-BICEP: a client that already has the content gets a 304 without a body, but with the caching headers
    [Theory]
    [InlineData("/api/v1/prices/live")]
    [InlineData("/api/v1/prices/trading/XAU")]
    [InlineData("/api/v1/prices/live/trading/XAU?currency=USD")]
    [InlineData("/api/v1/history/XAU/daily")]
    public async Task Get_WhenClientHasCurrentContent_Returns304(string path)
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        // Act
        var first = await GetAsync(client, path);
        var etag = first.Headers.ETag?.ToString();
        var second = await GetAsync(client, path, ifNoneMatch: etag);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("application/json; charset=utf-8", first.Content.Headers.ContentType?.ToString());
        Assert.Matches("^W/\"[0-9a-f]{32}\"$", etag);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsStringAsync());
        Assert.Equal(etag, second.Headers.ETag?.ToString());
        Assert.NotNull(first.Headers.CacheControl);
        Assert.Equal(first.Headers.CacheControl, second.Headers.CacheControl);
    }

    // RIGHT-[B]ICEP: all forms of the header that the HTTP standard allows
    [Theory]
    [InlineData("{0}", HttpStatusCode.NotModified)]
    [InlineData("\"other\", {0}", HttpStatusCode.NotModified)]
    [InlineData("*", HttpStatusCode.NotModified)]
    [InlineData("W/\"other\"", HttpStatusCode.OK)]
    [InlineData("not an etag", HttpStatusCode.OK)]
    public async Task Get_SupportsAllFormsOfIfNoneMatch(string ifNoneMatch, HttpStatusCode expected)
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        var etag = (await GetAsync(client, "/api/v1/prices/live")).Headers.ETag!.ToString();

        // Act
        var response = await GetAsync(client, "/api/v1/prices/live", ifNoneMatch.Replace("{0}", etag));

        // Assert
        Assert.Equal(expected, response.StatusCode);
    }

    // RIGHT-BI[C]EP: the ETag changes with every value. Before, it only contained the time of the quote, so clients
    // kept outdated values when a candle changed
    [Fact]
    public async Task Get_WhenOnlyCandleChanges_ReturnsNewContentAndETag()
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        var first = await GetAsync(client, "/api/v1/prices/live");
        var before = await first.Content.ReadFromJsonAsync<LiveMarketOverviewDto>();

        // Act - a candle of the previous day appears, and the cached answer has expired
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();
            var yesterday = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(before!.Timestamp).UtcDateTime).AddDays(-1);
            db.DailyPriceSummaries.Add(DailyPriceSummary.Create(1, "EUR", yesterday, OhlcCandle.FromSinglePrice(1234m)));
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<HybridCache>().RemoveAsync("live:overview");
        }

        var second = await GetAsync(client, "/api/v1/prices/live", ifNoneMatch: first.Headers.ETag!.ToString());

        // Assert
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotEqual(first.Headers.ETag, second.Headers.ETag);
        var after = await second.Content.ReadFromJsonAsync<LiveMarketOverviewDto>();
        Assert.Equal(before.Timestamp, after?.Timestamp);
        Assert.Equal(1234m, after?.Items.Single(item => item.Symbol == "XAU").PrevCloseEur);
    }

    // RIGHT-BIC[E]P: errors have no ETag, because clients must not keep them
    [Theory]
    [InlineData("/api/v1/prices/trading/ABC", HttpStatusCode.NotFound)]
    [InlineData("/api/v1/prices/trading/XAU?currency=GBP", HttpStatusCode.BadRequest)]
    public async Task Get_WhenRequestFails_HasNoETag(string path, HttpStatusCode expected)
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();

        // Act
        var response = await GetAsync(factory.CreateClient(), path, ifNoneMatch: "*");

        // Assert
        Assert.Equal(expected, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
