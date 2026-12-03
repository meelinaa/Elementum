using Elementum.Application;
using Elementum.Application.Inbound.UseCases.History;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Inbound.UseCases.Maintenance;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Models;
using Elementum.Application.Requests;
using Elementum.Application.Services;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application;

public class ApplicationServiceCollectionExtensionsTests
{
    // [R]IGHT-BICEP: AddElementumApplication registers all primary use cases and FluentValidation validators
    [Fact]
    public void AddElementumApplication_RegistersExpectedServicesAndValidators()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddElementumApplication();

        // Assert - verify registrations in service collection
        Assert.Contains(services, d => d.ServiceType == typeof(ILiveQuotesProvider) && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d => d.ServiceType == typeof(IIngestPricesUseCase) && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d => d.ServiceType == typeof(IRunDailyMaintenanceUseCase) && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d => d.ServiceType == typeof(IGetPriceHistoryUseCase) && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d => d.ServiceType == typeof(ILivePricesUseCase) && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d => d.ServiceType == typeof(IImportHistoryUseCase) && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d => d.ServiceType == typeof(IValidator<HistoricalCandleRow>));

        // FluentValidation validators registered
        Assert.Contains(services, d => d.ServiceType == typeof(IValidator<SymbolRequest>));
        Assert.Contains(services, d => d.ServiceType == typeof(IValidator<DateRangeRequest>));
        Assert.Contains(services, d => d.ServiceType == typeof(IValidator<CurrencyRequest>));
    }

    // RIGHT-[B]ICEP: The maintenance schedule must remember its last run, so there is only one instance
    [Fact]
    public void AddElementumApplication_RegistersMaintenanceScheduleAsSingleton()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddElementumApplication();

        // Assert
        Assert.Equal(
            ServiceLifetime.Singleton,
            Assert.Single(services, d => d.ServiceType == typeof(DailyMaintenanceSchedule)).Lifetime);
    }

    // [R]IGHT-BICEP: Without a registered clock, the system clock is used
    [Fact]
    public void AddElementumApplication_RegistersSystemClock()
    {
        // Act
        using var provider = new ServiceCollection().AddElementumApplication().BuildServiceProvider();

        // Assert
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    // RIGHT-BI[C]EP: A clock that is already registered, e.g. in tests, is not replaced
    [Fact]
    public void AddElementumApplication_WhenClockIsRegistered_KeepsIt()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);

        // Act
        services.AddElementumApplication();

        // Assert
        using var provider = services.BuildServiceProvider();
        Assert.Same(clock, Assert.Single(provider.GetServices<TimeProvider>()));
    }
}
