extern alias WorkerApplication;

using System.Globalization;
using System.Net;
using Elementum.Contracts;
using Elementum.Infrastructure.Outbound.Data.Entities;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using WorkerApplication::Elementum.Worker.Inbound.Jobs;

namespace Elementum.IntegrationTests.EndToEnd;

/// <summary>
/// The whole path of a price: the Worker loads it from the upstream and saves it in MySQL, then the API reads it.
/// Both applications start like in production, with their real settings and the migrations. Only the upstream is
/// replaced. In the Production environment, they also ignore the private settings of a developer.
/// </summary>
[Collection(MySqlCollection.Name)]
public sealed class WorkerToApiMySqlTests : IAsyncLifetime
{
    /// <summary>A Worker that does not end must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(1);

    /// <summary>All quotes belong to the current day, even if the test runs shortly after midnight.</summary>
    private static readonly DateTimeOffset StartOfDay = new(DateTime.UtcNow.Date, TimeSpan.Zero);

    private readonly string _connectionString;
    private readonly FakeUpstream _upstream = new();

    public WorkerToApiMySqlTests(MySqlContainerFixture fixture)
    {
        _connectionString = fixture.ConnectionString;
    }

    public async Task InitializeAsync()
    {
        // The database is empty, so the applications have to create the tables and the metals
        await MySqlTestContext.DropAllTablesAsync(_connectionString);
        await _upstream.StartAsync();
    }

    public async Task DisposeAsync() => await _upstream.DisposeAsync();

    // [R]IGHT-BICEP: two imports and the current quote result in the right ticks, candle and analysis
    [Fact]
    public async Task ImportedPrices_AreAvailableInApi()
    {
        // Act
        _upstream.SetQuote(StartOfDay.AddSeconds(1), goldEur: 2300);
        Assert.Equal(0, await RunWorkerOnceAsync());
        _upstream.SetQuote(StartOfDay.AddSeconds(2), goldEur: 2400);
        Assert.Equal(0, await RunWorkerOnceAsync());
        _upstream.SetQuote(StartOfDay.AddSeconds(3), goldEur: 2350);

        await using var factory = new WebApplicationFactory<Program>();
        await using var api = factory.WithWebHostBuilder(ConfigureApi);
        var client = api.CreateClient();
        var ready = await client.GetAsync("/health/ready");
        var history = await client.GetFromJsonAsync<PriceHistoryPageDto>("/api/v1/history/XAU?currency=EUR");
        var daily = await client.GetFromJsonAsync<DailyCandlesDto>("/api/v1/history/XAU/daily");
        var trading = await client.GetFromJsonAsync<TradingPriceDto>("/api/v1/prices/trading/XAU");

        // Assert
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(
            [("Gold", 2300m, StartOfDay.AddSeconds(1)), ("Gold", 2400m, StartOfDay.AddSeconds(2))],
            history!.Items.Select(tick =>
                (tick.Metal!.Name, tick.Price, DateTimeOffset.FromUnixTimeSeconds(tick.ReferenceTimestamp))));

        var day = DateOnly.FromDateTime(StartOfDay.UtcDateTime);
        Assert.Equal(
            new DailyCandleDto { Date = day, Open = 2300m, High = 2400m, Low = 2300m, Close = 2400m },
            Assert.Single(daily!.Items));
        Assert.Equal(
            (2350m, 2300m, 2400m, 2300m, 50m),
            (trading!.Price, trading.OpenPrice, trading.HighPrice, trading.LowPrice, trading.Change));
    }

    // [R]IGHT-BICEP: a file with historical candles is imported. The API shows the candles of every currency, and the
    // removal takes them back
    [Fact]
    public async Task ImportedHistory_IsAvailableInApiAndCanBeRemoved()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory("elementum-import-");
        try
        {
            var file = Path.Combine(folder.FullName, "history.csv");
            await File.WriteAllTextAsync(
                file,
                """
                # Synthetic prices for this test
                date,symbol,currency,open,high,low,close
                2026-11-02,XAU,EUR,3500,3520,3490,3510
                2026-11-02,XAU,USD,4060,4083.2,4048.4,4071.6
                """);

            // Act
            var importExitCode = await RunWorkerAsync(["--import-history", file]);
            await using var factory = new WebApplicationFactory<Program>();
            await using var api = factory.WithWebHostBuilder(ConfigureApi);
            var client = api.CreateClient();
            var inEur = await client.GetFromJsonAsync<DailyCandlesDto>("/api/v1/history/XAU/daily?currency=EUR&from=2026-11-02&to=2026-11-02");
            var inUsd = await client.GetFromJsonAsync<DailyCandlesDto>("/api/v1/history/XAU/daily?currency=USD&from=2026-11-02&to=2026-11-02");
            var removeExitCode = await RunWorkerAsync(["--remove-history", file]);
            // Another period than before, so the answer does not come from the cache
            var afterRemoval = await client.GetFromJsonAsync<DailyCandlesDto>("/api/v1/history/XAU/daily?currency=EUR&from=2026-11-01&to=2026-11-02");

            // Assert - neither run asks for current prices
            Assert.Equal((0, 0), (importExitCode, removeExitCode));
            Assert.Equal(0, _upstream.Requests);
            Assert.Equal(
                new DailyCandleDto { Date = new DateOnly(2026, 11, 2), Open = 3500m, High = 3520m, Low = 3490m, Close = 3510m },
                Assert.Single(inEur!.Items));
            Assert.Equal(4071.6m, Assert.Single(inUsd!.Items).Close);
            Assert.Empty(afterRemoval!.Items);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // RIGHT-BIC[E]P: a file with an error changes nothing and ends with exit code 1
    [Fact]
    public async Task ImportHistory_WhenFileHasAnError_ReturnsExitCode1()
    {
        var folder = Directory.CreateTempSubdirectory("elementum-import-");
        try
        {
            var file = Path.Combine(folder.FullName, "history.csv");
            await File.WriteAllTextAsync(
                file,
                """
                date,symbol,currency,open,high,low,close
                2026-11-02,XAU,CHF,3500,3520,3490,3510
                """);

            Assert.Equal(1, await RunWorkerAsync(["--import-history", file]));

            await using var db = MySqlTestContext.Create(_connectionString);
            Assert.Equal(0, await db.DailyPriceSummaries.CountAsync());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // RIGHT-BIC[E]P: a run that is skipped because of another instance is neither successful nor failed (exit code 2)
    [Fact]
    public async Task RunOnce_WhenAnotherInstanceHoldsLock_ReturnsExitCode2()
    {
        // Arrange - the first run creates the tables
        _upstream.SetQuote(StartOfDay.AddSeconds(1), goldEur: 2300);
        Assert.Equal(0, await RunWorkerOnceAsync());
        await using (var db = MySqlTestContext.Create(_connectionString))
        {
            db.DistributedLocks.Add(new DistributedLockEntity
            {
                Resource = MetalsIngestionJob.IngestionLockResource,
                AcquiredBy = "another instance",
                AcquiredAtUtc = DateTime.UtcNow,
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(5)
            });
            await db.SaveChangesAsync();
        }

        // Act
        _upstream.SetQuote(StartOfDay.AddSeconds(2), goldEur: 2400);
        var exitCode = await RunWorkerOnceAsync();

        // Assert
        Assert.Equal(2, exitCode);
        Assert.Equal(8, await CountTicksAsync());
    }

    // RIGHT-BIC[E]P: a failed run ends with exit code 1 and saves nothing
    [Fact]
    public async Task RunOnce_WhenUpstreamSendsNoJson_ReturnsExitCode1()
    {
        // Arrange
        _upstream.Body = "<html>Maintenance</html>";

        // Act
        var exitCode = await RunWorkerOnceAsync();

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Equal(0, await CountTicksAsync());
    }

    // RIGHT-BIC[E]P: a missing setting ends the Worker with exit code 1 before it does anything
    [Fact]
    public async Task RunOnce_WhenConnectionStringIsMissing_ReturnsExitCode1()
    {
        Assert.Equal(1, await RunWorkerOnceAsync(connectionString: ""));
        Assert.Equal(0, _upstream.Requests);
    }

    private async Task<int> CountTicksAsync()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        return await db.PriceHistory.CountAsync();
    }

    /// <summary>Runs Program.cs of the Worker with --run-once.</summary>
    /// <returns>The exit code.</returns>
    private Task<int> RunWorkerOnceAsync(string? connectionString = null) =>
        RunWorkerAsync([$"--ConnectionStrings:DefaultConnection={connectionString ?? _connectionString}", "--run-once"]);

    /// <summary>
    /// Runs Program.cs of the Worker with the given options. The metals API is replaced by the fake upstream, so the tests
    /// never call the real service.
    /// </summary>
    /// <returns>The exit code.</returns>
    private Task<int> RunWorkerAsync(string[] options)
    {
        string[] args =
        [
            "--environment=Production",
            $"--contentRoot={RepositoryFolder.GetPath("src", "Presentation", "Elementum.Worker")}",
            $"--ConnectionStrings:DefaultConnection={_connectionString}",
            $"--MetalsApi:BaseUrl={_upstream.Url}",
            .. options
        ];
        var main = typeof(MetalsIngestionJob).Assembly.EntryPoint!;
        return Task.Run(() => (int)main.Invoke(obj: null, [args])!).WaitAsync(MaxWait);
    }

    private void ConfigureApi(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ReverseProxy:TerminateHttps", "true");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("ConnectionStrings:Redis", "");
        builder.UseSetting("MetalsApi:BaseUrl", _upstream.Url);
    }

    /// <summary>A small web server on a free port that sends the current quote.</summary>
    private sealed class FakeUpstream : IAsyncDisposable
    {
        private readonly WebApplication _app;

        public FakeUpstream()
        {
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            builder.WebHost.UseKestrelCore().UseUrls("http://127.0.0.1:0");
            _app = builder.Build();
            _app.Run(context =>
            {
                Requests++;
                context.Response.ContentType = "application/json";
                return context.Response.WriteAsync(Body);
            });
        }

        public string Body { get; set; } = "";

        public int Requests { get; private set; }

        public string Url => $"{_app.Urls.Single()}/public.json";

        public Task StartAsync() => _app.StartAsync();

        public ValueTask DisposeAsync() => _app.DisposeAsync();

        public void SetQuote(DateTimeOffset time, int goldEur) =>
            Body = $$"""
                {
                  "gold_usd": {{(goldEur * 1.1m).ToString(CultureInfo.InvariantCulture)}},
                  "gold_eur": {{goldEur.ToString(CultureInfo.InvariantCulture)}},
                  "silber_usd": 33, "silber_eur": 30, "platin_usd": 990, "platin_eur": 900,
                  "palladium_usd": 1100, "palladium_eur": 1000, "wechselkurs_usd_eur": 1.1,
                  "timestamp": {{time.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}}
                }
                """;
    }
}
