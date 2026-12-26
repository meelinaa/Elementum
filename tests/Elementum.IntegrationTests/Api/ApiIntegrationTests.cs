using System.Globalization;
using System.Net;
using Elementum.Application.Requests;
using Elementum.Contracts;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc;

namespace Elementum.IntegrationTests.Api;

public class ApiIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public ApiIntegrationTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    // [R]IGHT-BICEP: live prices endpoint returns HTTP 200 with market overview, Cache-Control, and ETag
    [Fact]
    public async Task GetLivePrices_ReturnsOk_WithMarketOverviewAndCachingHeaders()
    {
        // Arrange & Act
        var response = await _client.GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("ETag"));
        Assert.True(response.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.CacheControl?.MaxAge);

        var overview = await response.Content.ReadFromJsonAsync<LiveMarketOverviewDto>();
        Assert.NotNull(overview);
        Assert.NotNull(overview.Items);
        Assert.Equal(4, overview.Items.Count);
        Assert.Contains(overview.Items, m => m.Symbol == "XAU");
    }

    // [R]IGHT-BICEP: new primary trading route /api/v1/prices/trading/{symbol} returns calculated technical indicators
    [Fact]
    public async Task GetLiveTradingAnalysis_UsingDirectTradingRoute_ReturnsTradingPrice()
    {
        // Arrange & Act
        var response = await _client.GetAsync("/api/v1/prices/trading/XAU?currency=EUR");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<TradingPriceDto>();
        Assert.NotNull(dto);
        Assert.Equal("XAU", dto.Symbol);
        Assert.Equal("EUR", dto.Currency);
        Assert.True(dto.Price > 0);
    }

    // [R]IGHT-BICEP: valid trading symbol returns calculated technical indicators via legacy route
    [Fact]
    public async Task GetLiveTradingAnalysis_WhenValidSymbol_ReturnsTradingPrice()
    {
        // Arrange & Act
        var response = await _client.GetAsync("/api/v1/prices/live/trading/XAU?currency=EUR");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<TradingPriceDto>();
        Assert.NotNull(dto);
        Assert.Equal("XAU", dto.Symbol);
        Assert.Equal("EUR", dto.Currency);
        Assert.True(dto.Price > 0);
    }

    // [R]IGHT-BICEP: currency query parameter selects the USD quote on the trading endpoint
    [Fact]
    public async Task GetLiveTradingAnalysis_WhenCurrencyUsd_ReturnsUsdPrice()
    {
        var response = await _client.GetAsync("/api/v1/prices/live/trading/XAU?currency=USD");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<TradingPriceDto>();
        Assert.NotNull(dto);
        Assert.Equal("USD", dto.Currency);
        Assert.Equal(2420m, dto.Price);
    }

    // [R]IGHT-BICEP: history currency filter returns only ticks in the requested code
    [Fact]
    public async Task GetPriceHistoryByMetalSymbol_WhenCurrencyUsd_ReturnsUsdTicks()
    {
        var response = await _client.GetAsync("/api/v1/history/XAU?currency=USD");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<PriceHistoryPageDto>();
        Assert.NotNull(page);
        Assert.NotEmpty(page.Items);
        Assert.All(page.Items, item => Assert.Equal("USD", item.Currency));
        Assert.False(page.HasMore);
        Assert.Equal(page.Items.Count, page.TotalCount);
    }

    // RIGHT-[B]ICEP: take above the hard cap is accepted and the response reports the clamped take
    [Fact]
    public async Task GetPriceHistoryByMetalSymbol_WhenTakeExceedsCap_ReturnsClampedTake()
    {
        var response = await _client.GetAsync($"/api/v1/history/XAU?currency=USD&take={HistoryQueryLimits.MaxTake + 1}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<PriceHistoryPageDto>();
        Assert.NotNull(page);
        Assert.Equal(HistoryQueryLimits.MaxTake, page.Take);
    }

    // RIGHT-BIC[E]P: invalid from date is rejected with 400 before the query runs
    [Fact]
    public async Task GetPriceHistoryByMetalSymbol_WhenFromInvalid_Returns400()
    {
        var response = await _client.GetAsync("/api/v1/history/XAU?from=not-a-date");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // [R]IGHT-BICEP: X-Correlation-Id supplied by client is mirrored in HTTP response headers
    [Fact]
    public async Task GetLivePrices_WhenCorrelationIdHeaderSupplied_MirrorsInResponse()
    {
        // Arrange
        const string expectedCorrelationId = "test-correlation-trace-12345";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/prices/live");
        request.Headers.Add("X-Correlation-Id", expectedCorrelationId);

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Correlation-Id"));
        Assert.Equal(expectedCorrelationId, response.Headers.GetValues("X-Correlation-Id").First());
    }

    // RIGHT-BIC[E]P: chronological inversion (from > to) fails validation with HTTP 400 ValidationProblemDetails
    [Fact]
    public async Task GetPriceHistory_WhenFromDateAfterToDate_Returns400ValidationProblemDetails()
    {
        // Arrange & Act
        var response = await _client.GetAsync("/api/v1/history/XAU?from=2026-08-20&to=2026-08-10");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.5.1", problem.Type);
        Assert.True(problem.Errors.ContainsKey(nameof(DateRangeRequest.From)) || problem.Errors.ContainsKey(""));
    }

    // RIGHT-[B]ICEP: sequential pagination requests traverse non-overlapping slices with valid HasMore flags
    [Fact]
    public async Task GetPriceHistory_WithPagination_ReturnsExpectedPagesAndHasMore()
    {
        // Arrange & Act - Fetch Page 1 (skip=0, take=2)
        var resPage1 = await _client.GetAsync("/api/v1/history/XAU?currency=USD&skip=0&take=2");
        Assert.Equal(HttpStatusCode.OK, resPage1.StatusCode);
        var page1 = await resPage1.Content.ReadFromJsonAsync<PriceHistoryPageDto>();
        Assert.NotNull(page1);

        // Arrange & Act - Fetch Page 2 (skip=2, take=2)
        var resPage2 = await _client.GetAsync("/api/v1/history/XAU?currency=USD&skip=2&take=2");
        Assert.Equal(HttpStatusCode.OK, resPage2.StatusCode);
        var page2 = await resPage2.Content.ReadFromJsonAsync<PriceHistoryPageDto>();
        Assert.NotNull(page2);

        // Assert
        Assert.Equal(2, page1.Items.Count);
        Assert.Single(page2.Items);
        Assert.Equal(3, page1.TotalCount);
        Assert.True(page1.HasMore);
        Assert.False(page2.HasMore);

        // Pages must contain disjoint items
        var page1Ids = page1.Items.Select(x => x.Id).ToHashSet();
        var page2Ids = page2.Items.Select(x => x.Id).ToHashSet();
        Assert.Empty(page1Ids.Intersect(page2Ids));
    }

    // RIGHT-B[I]CEP: the links lead through all pages and back
    [Fact]
    public async Task GetPriceHistory_Links_LeadThroughAllPagesAndBack()
    {
        // Act
        var first = await GetPageAsync("/api/v1/history/XAU?currency=USD&take=2");
        var second = await GetPageAsync(first.NextPageUrl);
        var firstAgain = await GetPageAsync(second.PrevPageUrl);

        // Assert
        Assert.Equal(first.TotalCount, first.Items.Concat(second.Items).Select(tick => tick.Id).Distinct().Count());
        Assert.Equal(first.Items.Select(tick => tick.Id), firstAgain.Items.Select(tick => tick.Id));
        Assert.Null(first.PrevPageUrl);
        Assert.Null(second.NextPageUrl);
    }

    // RIGHT-[B]ICEP: the links keep every filter, also the default dates. The previous page never starts below 0
    [Theory]
    [InlineData("?currency=usd&skip=1&take=1", "&skip=2&take=1&currency=USD", "&skip=0&take=1&currency=USD")]
    [InlineData("?skip=1&take=2", null, "&skip=0&take=2")]
    [InlineData("?take=2", "&skip=2&take=2", null)]
    [InlineData("", null, null)]
    public async Task GetPriceHistory_Links_KeepEveryFilter(string query, string? expectedNext, string? expectedPrevious)
    {
        // Act
        var page = await GetPageAsync($"/api/v1/history/xau{query}");

        // Assert
        var range = string.Create(CultureInfo.InvariantCulture, $"?from={page.From:yyyy-MM-dd}&to={page.To:yyyy-MM-dd}");
        Assert.Equal(expectedNext is null ? null : $"/api/v1/history/xau{range}{expectedNext}", page.NextPageUrl);
        Assert.Equal(expectedPrevious is null ? null : $"/api/v1/history/xau{range}{expectedPrevious}", page.PrevPageUrl);
    }

    private async Task<PriceHistoryPageDto> GetPageAsync(string? url)
    {
        Assert.NotNull(url);
        var page = await _client.GetFromJsonAsync<PriceHistoryPageDto>(url);
        Assert.NotNull(page);
        return page;
    }

    // RIGHT-BIC[E]P: invalid values are rejected. Before, they were ignored or caused an unhandled exception
    [Theory]
    [InlineData("skip=abc", "Skip")]
    [InlineData("skip=-1", "Skip")]
    [InlineData("skip=99999999999", "Skip")]
    [InlineData("take=abc", "Take")]
    [InlineData("take=0", "Take")]
    [InlineData("take=1.5", "Take")]
    [InlineData("from=31.12.2025", "From")]
    [InlineData("from=1999-12-31", "From")]
    [InlineData("to=0001-01-15", "To")]
    [InlineData("to=9999-12-31", "To")]
    [InlineData("from=2026-08-20&to=2026-08-10", "From")]
    public async Task GetPriceHistory_WhenValueIsInvalid_Returns400ForIt(string query, string expectedField)
    {
        // Act
        var response = await _client.GetAsync($"/api/v1/history/XAU?{query}");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal([expectedField], problem?.Errors.Keys);
        Assert.Equal("/api/v1/history/XAU", problem?.Instance);
    }

    // RIGHT-BIC[E]P: the response lists every problem. Before, a value that could not be converted hid all others, and a
    // wrong symbol hid those of the query
    [Fact]
    public async Task GetPriceHistory_WhenSeveralValuesAreInvalid_ReturnsAllProblems()
    {
        // Act
        var response = await _client.GetAsync("/api/v1/history/X?skip=abc&take=0&currency=GBP&from=2026-13-01");

        // Assert
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["Currency", "From", "Skip", "Symbol", "Take"], problem?.Errors.Keys.Order());
    }

    // RIGHT-[B]ICEP: the links also work at the first possible date. Before, the API rejected its own link
    [Fact]
    public async Task GetPriceHistory_WhenRangeStartsAtFirstDate_HasValidLinks()
    {
        // Act
        var page = await GetPageAsync("/api/v1/history/XAU?to=2000-01-10&skip=1");

        // Assert
        Assert.Equal(new DateOnly(2000, 1, 1), page.From);
        Assert.Equal(0, (await GetPageAsync(page.PrevPageUrl)).Skip);
    }

    // [R]IGHT-BICEP: Scalar API documentation endpoint returns HTML UI
    [Fact]
    public async Task ScalarApiDocs_WhenDevelopment_ReturnsHtmlPage()
    {
        // Act
        var response = await _client.GetAsync("/scalar/v1");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("@scalar/api-reference", content);
    }
}
