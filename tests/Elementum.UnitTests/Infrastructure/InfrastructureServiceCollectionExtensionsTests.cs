using Elementum.Application;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Services;
using Elementum.Domain.Ports.Outbound;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Caching;
using Elementum.Infrastructure.Outbound.Data.Resilience;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.UnitTests.Infrastructure;

public class InfrastructureServiceCollectionExtensionsTests
{
    private const string ConnectionString = "Server=127.0.0.1;Database=test;User=test;Password=test;";

    // RIGHT-BI[C]EP: The caching decorators are used regardless of the registration order
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddElementumInfrastructure_InAnyOrder_ResolvesCachingDecorators(bool applicationFirst)
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        if (applicationFirst)
            services.AddElementumApplication();
        services.AddElementumInfrastructure(ConnectionString);
        if (!applicationFirst)
            services.AddElementumApplication();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        // Act
        var history = scope.ServiceProvider.GetServices<IGetPriceHistoryUseCase>();
        var live = scope.ServiceProvider.GetServices<ILivePricesUseCase>();
        var quotes = scope.ServiceProvider.GetServices<ILiveQuotesProvider>();

        // Assert
        Assert.IsType<CachedGetPriceHistoryUseCase>(Assert.Single(history));
        Assert.IsType<CachedLivePricesUseCase>(Assert.Single(live));
        Assert.IsType<CachedLiveQuotesProvider>(Assert.Single(quotes));
    }

    // [R]IGHT-BICEP: every database access is repeated after transient errors, for reading and writing
    [Fact]
    public void AddElementumInfrastructure_AddsRetriesToAllRepositoryPorts()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddElementumInfrastructure(ConnectionString);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        // Act & Assert
        Assert.IsType<ResilientPriceHistoryReadRepository>(scope.ServiceProvider.GetRequiredService<IPriceHistoryReadRepository>());
        Assert.IsType<ResilientPriceHistoryWriteRepository>(scope.ServiceProvider.GetRequiredService<IPriceHistoryWriteRepository>());
        Assert.IsType<ResilientPriceHistoryRepository>(scope.ServiceProvider.GetRequiredService<IPriceHistoryRepository>());
    }
}
