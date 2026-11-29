using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Elementum.Application;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Caching;

public sealed class RedisOutageTests : IDisposable
{
    /// <summary>Accepts connections but never answers, like a Redis server that hangs.</summary>
    private readonly TcpListener _hangingRedis = new(IPAddress.Loopback, port: 0);

    public RedisOutageTests() => _hangingRedis.Start();

    public void Dispose() => _hangingRedis.Dispose();

    // RIGHT-BIC[E]P: Redis is optional, so its outage must not slow down the requests
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBySymbolAsync_WhenRedisIsDown_StaysFast(bool hangs)
    {
        // Arrange - port 1 refuses connections
        var port = hangs ? ((IPEndPoint)_hangingRedis.LocalEndpoint).Port : 1;
        await using var provider = CreateProvider($"127.0.0.1:{port}");

        // Act - every request has another cache key, so none of them is answered from memory
        var stopwatch = Stopwatch.StartNew();
        for (var skip = 0; skip < 5; skip++)
            await RequestAsync(provider, skip);

        // Assert - only the first request waits for the connection, for half a second.
        // With the default settings of the Redis client, every request would wait for 5 seconds
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"5 requests took {stopwatch.Elapsed}.");
    }

    private static async Task RequestAsync(ServiceProvider provider, int skip)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IGetPriceHistoryUseCase>().GetBySymbolAsync("XAU", skip: skip);
    }

    private static ServiceProvider CreateProvider(string redisConnectionString)
    {
        var repository = new Mock<IPriceHistoryReadRepository>();
        repository.Setup(r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<string?>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Array.Empty<PriceHistory>(), 0));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddElementumApplication();
        services.AddElementumInfrastructure(
            "Server=127.0.0.1;Database=test;User=test;Password=test;", redisConnectionString: redisConnectionString);
        services.AddScoped(_ => repository.Object);
        return services.BuildServiceProvider();
    }
}
