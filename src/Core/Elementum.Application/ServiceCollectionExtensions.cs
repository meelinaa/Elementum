using Elementum.Application.Inbound.UseCases.History;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Inbound.UseCases.Maintenance;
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

        // Infrastructure may already have registered caching decorators for these services. TryAdd keeps them.
        services.TryAddScoped<ILiveQuotesProvider, LiveQuotesProvider>();
        services.TryAddScoped<IGetPriceHistoryUseCase, GetPriceHistoryUseCase>();
        services.TryAddScoped<ILivePricesUseCase, LivePricesUseCase>();

        // The import must not use cached quotes, so it gets this class instead of the interface.
        services.AddScoped<LiveQuotesProvider>();
        services.AddScoped<IIngestPricesUseCase, IngestPricesUseCase>();
        services.AddScoped<IRunDailyMaintenanceUseCase, RunDailyMaintenanceUseCase>();
        services.AddScoped<IImportHistoryUseCase, ImportHistoryUseCase>();

        services.AddValidatorsFromAssembly(typeof(ServiceCollectionExtensions).Assembly);

        return services;
    }
}
