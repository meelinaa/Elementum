using System.Collections.Concurrent;
using System.Net;
using Elementum.Application.Models;
using Elementum.Application.Ports.Outbound;
using Elementum.Domain.Entities;
using Elementum.Domain.Exceptions;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog.Core;
using Serilog.Events;

namespace Elementum.IntegrationTests.Api;

/// <summary>
/// The validation finds all errors of the caller. Every other unexpected error is an error of the server, so it must
/// be a 5xx and an error in the log. Otherwise, no alert would notice it.
/// </summary>
public class ServerErrorIntegrationTests
{
    /// <summary>A missing event must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly CollectingSink _sink = new();

    // RIGHT-BIC[E]P: the candle in the database is damaged, so the request was fine. Its details stay in the log
    [Fact]
    public async Task GetLivePrices_WhenStoredCandleIsDamaged_Returns500AndLogsTheError()
    {
        // Arrange
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = AddSink(baseFactory);
        await DamageTodaysCandleAsync(factory);

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        await AssertInternalErrorAsync(response);
        Assert.Contains(_sink.Errors, e => e.Exception is PriceRangeInvalidException);
    }

    // RIGHT-BIC[E]P: exception types that sound like a wrong request can also come from a bug, like all others
    [Theory]
    [InlineData(typeof(ArgumentException))]
    [InlineData(typeof(ArgumentOutOfRangeException))]
    [InlineData(typeof(KeyNotFoundException))]
    [InlineData(typeof(OperationCanceledException))] // Cancelled internally: the client is still waiting
    [InlineData(typeof(TaskCanceledException))]
    public async Task GetLivePrices_WhenServerCodeFails_Returns500AndLogsTheError(Type exceptionType)
    {
        // Arrange
        var exception = (Exception)Activator.CreateInstance(exceptionType)!;
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = ReplaceUpstream(baseFactory, _ => Task.FromException<EdelmetalleApiResponse>(exception));

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        await AssertInternalErrorAsync(response);
        Assert.Contains(_sink.Errors, e => e.Exception?.GetType() == exceptionType);
    }

    // RIGHT-BIC[E]P: if the client closes the connection, nothing is broken. ASP.NET Core itself sets the status 499
    [Fact]
    public async Task GetLivePrices_WhenClientCloses_IsNotAnError()
    {
        // Arrange
        var upstreamCalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = ReplaceUpstream(baseFactory, async cancellationToken =>
        {
            upstreamCalled.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Not reached");
        });
        using var closeConnection = new CancellationTokenSource();

        // Act
        var request = factory.CreateClient().GetAsync("/api/v1/prices/live", closeConnection.Token);
        await upstreamCalled.Task.WaitAsync(MaxWait);
        await closeConnection.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(StatusCodes.Status499ClientClosedRequest, await _sink.RequestCompleted.WaitAsync(MaxWait));
        Assert.Empty(_sink.Errors);
    }

    private WebApplicationFactory<Program> AddSink(WebApplicationFactory<Program> factory) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(_sink)));

    private WebApplicationFactory<Program> ReplaceUpstream(
        WebApplicationFactory<Program> factory,
        Func<CancellationToken, Task<EdelmetalleApiResponse>> getPrices) =>
        AddSink(factory).WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMetalsApiClient>();
            services.AddSingleton<IMetalsApiClient>(new StubMetalsApiClient(getPrices));
        }));

    private static async Task DamageTodaysCandleAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();
        var candle = DailyPriceSummary.Create(
            metalId: 1, "EUR", DateOnly.FromDateTime(DateTime.UtcNow), OhlcCandle.FromSinglePrice(2280m));
        db.DailyPriceSummaries.Add(candle);
        db.Entry(candle).Property(c => c.HighPrice).CurrentValue = 1m; // Lower than the low
        await db.SaveChangesAsync();
    }

    private static async Task AssertInternalErrorAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal((500, "An error occurred"), (problem?.Status, problem?.Title));
    }

    private sealed class StubMetalsApiClient(Func<CancellationToken, Task<EdelmetalleApiResponse>> getPrices) : IMetalsApiClient
    {
        public Task<EdelmetalleApiResponse> GetEdelmetallePricesAsync(CancellationToken cancellationToken = default) =>
            getPrices(cancellationToken);
    }

    private sealed class CollectingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();
        private readonly TaskCompletionSource<int> _requestCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IEnumerable<LogEvent> Errors => _events.Where(e => e.Level >= LogEventLevel.Error);

        /// <summary>The status in the log entry that Serilog writes at the end of a request.</summary>
        public Task<int> RequestCompleted => _requestCompleted.Task;

        public void Emit(LogEvent logEvent)
        {
            _events.Enqueue(logEvent);
            if (logEvent.Properties.ContainsKey("Elapsed")
                && logEvent.Properties.GetValueOrDefault("StatusCode") is ScalarValue { Value: int status })
                _requestCompleted.TrySetResult(status);
        }
    }
}
