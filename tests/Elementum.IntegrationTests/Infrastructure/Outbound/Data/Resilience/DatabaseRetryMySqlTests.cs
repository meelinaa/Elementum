using System.Collections.Concurrent;
using System.Data.Common;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Data.Resilience;

/// <summary>
/// Uses the real registration with its real settings. The other tests create their own retries, so they would not
/// notice if the applications had none.
/// </summary>
[Collection(MySqlCollection.Name)]
public sealed class DatabaseRetryMySqlTests(MySqlContainerFixture fixture) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 8, 20);

    /// <summary>One call for every method of the ports. The calls run in parallel, so they use different data.</summary>
    private static readonly Dictionary<string, Func<IServiceProvider, Task>> Calls = new()
    {
        [nameof(IPriceHistoryReadRepository.GetMetalsAsync)] = services => Reader(services).GetMetalsAsync(),
        [nameof(IPriceHistoryReadRepository.GetPriceHistoryByMetalSymbolAndDateRangeAsync)] = services =>
            Reader(services).GetPriceHistoryByMetalSymbolAndDateRangeAsync("XAU", Day, Day, "EUR", skip: 0, take: 10),
        [nameof(IPriceHistoryReadRepository.GetDailySummariesAsync)] = services =>
            Reader(services).GetDailySummariesAsync(Day, Day),
        [nameof(IPriceHistoryReadRepository.GetDailySummariesBySymbolAsync)] = services =>
            Reader(services).GetDailySummariesBySymbolAsync("XAU", "EUR", Day, Day),
        [nameof(IPriceHistoryReadRepository.GetDaysWithTicksAsync)] = services => Reader(services).GetDaysWithTicksAsync(),
        [nameof(IPriceHistoryWriteRepository.SavePricesAsync)] = services => Writer(services).SavePricesAsync(
            [PriceHistory.Create(1, "USD", Day, 2500m, "XAUUSD", referenceTimestamp: 1_787_200_000)]),
        [nameof(IPriceHistoryWriteRepository.AggregateDailySummaryAsync)] = services =>
            Writer(services).AggregateDailySummaryAsync(Day.AddDays(-1)),
        [nameof(IPriceHistoryWriteRepository.FinishDayAsync)] = services => Writer(services).FinishDayAsync(Day.AddDays(-2)),
        [nameof(IPriceHistoryWriteRepository.AddFinishedCandlesAsync)] = services => Writer(services).AddFinishedCandlesAsync(
            [DailyPriceSummary.Create(1, "USD", Day.AddDays(-10), new OhlcCandle(2500m, 2500m, 2500m, 2500m))]),
        [nameof(IPriceHistoryWriteRepository.RemoveFinishedCandlesAsync)] = services => Writer(services).RemoveFinishedCandlesAsync(
            [DailyPriceSummary.Create(2, "USD", Day.AddDays(-11), new OhlcCandle(30m, 30m, 30m, 30m))])
    };

    public Task InitializeAsync() => MySqlTestContext.ResetSchemaAsync(fixture.ConnectionString);

    public Task DisposeAsync() => Task.CompletedTask;

    // RIGHT-BIC[E]P: if the connection breaks for a moment, every method of the repository simply tries again
    [Fact]
    public async Task AddElementumDbContext_RetriesEveryMethodAfterConnectionLoss()
    {
        // Arrange
        var methods = typeof(IPriceHistoryReadRepository).GetMethods()
            .Concat(typeof(IPriceHistoryWriteRepository).GetMethods())
            .Select(method => method.Name);
        Assert.Equal(methods.Order(), Calls.Keys.Order());

        var connectionLoss = new ConnectionLossInterceptor();
        var services = new ServiceCollection();
        services.AddElementumDbContext(fixture.ConnectionString);
        services.ConfigureDbContext<ElementumDbContext>(options => options.AddInterceptors(connectionLoss));
        await using var provider = services.BuildServiceProvider();

        // Act - together, they only have to wait for the first retry once (about one second)
        var errors = await Task.WhenAll(Calls.Select(call => RunAsync(provider, call.Key, call.Value)));

        // Assert
        Assert.Empty(errors.OfType<string>());
        Assert.Equal(Calls.Count, connectionLoss.Count);
    }

    private static async Task<string?> RunAsync(ServiceProvider provider, string method, Func<IServiceProvider, Task> call)
    {
        await using var scope = provider.CreateAsyncScope();
        var error = await Record.ExceptionAsync(() => call(scope.ServiceProvider));
        return error is null ? null : $"{method}: {error.Message}";
    }

    private static IPriceHistoryReadRepository Reader(IServiceProvider services) =>
        services.GetRequiredService<IPriceHistoryReadRepository>();

    private static IPriceHistoryWriteRepository Writer(IServiceProvider services) =>
        services.GetRequiredService<IPriceHistoryWriteRepository>();

    /// <summary>The first command of every context fails. Every call has its own context.</summary>
    private sealed class ConnectionLossInterceptor : DbCommandInterceptor
    {
        private readonly ConcurrentDictionary<Guid, bool> _failedContexts = new();

        public int Count => _failedContexts.Count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            FailOnce(eventData);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            FailOnce(eventData);
            return ValueTask.FromResult(result);
        }

        private void FailOnce(CommandEventData eventData)
        {
            if (_failedContexts.TryAdd(eventData.Context!.ContextId.InstanceId, true))
                throw new IOException("Simulated connection loss");
        }
    }
}
