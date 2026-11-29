using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Services;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Elementum.Application;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all application use cases, services, and FluentValidation validators in the DI container.
    /// </summary>
    public static IServiceCollection AddElementumApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<DailyMaintenanceSchedule>();

        // Infrastructure may already have registered caching decorators for these two services. TryAdd keeps them.
        services.TryAddScoped<ILiveQuotesProvider, LiveQuotesProvider>();
        services.TryAddScoped<IGetPriceHistoryUseCase, GetPriceHistoryUseCase>();

        services.AddScoped<IIngestPricesUseCase, IngestPricesUseCase>();
        services.AddScoped<ILivePricesUseCase, LivePricesUseCase>();

        services.AddValidatorsFromAssembly(typeof(ServiceCollectionExtensions).Assembly);

        return services;
    }
}
