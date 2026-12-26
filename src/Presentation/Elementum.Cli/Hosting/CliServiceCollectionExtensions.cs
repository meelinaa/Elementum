using Elementum.Cli.Api;
using Elementum.Cli.Config;
using Elementum.Cli.Logging;
using Elementum.Cli.Models;
using Elementum.Cli.UI;
using Elementum.Cli.UI.Navigation;
using Elementum.Cli.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace Elementum.Cli.Hosting;

/// <summary>
/// Registers CLI services: log file, API client with timeout, navigation, and views.
/// </summary>
public static class CliServiceCollectionExtensions
{
    public static ServiceProvider CreateServiceProvider(CliSettings settings)
    {
        var services = new ServiceCollection();
        services.AddElementumCli(settings);
        return services.BuildServiceProvider();
    }

    public static IServiceCollection AddElementumCli(this IServiceCollection services, CliSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        services.AddSingleton(settings);
        services.AddSingleton(TimeProvider.System);
        services.AddLogging(builder => builder.AddSerilog(CliLogFile.CreateLogger(settings.LogFolder), dispose: true));

        services.AddHttpClient(nameof(ElementumApiClient), client =>
        {
            client.BaseAddress = settings.ApiBaseUrl;
            client.Timeout = ElementumApiClient.RequestTimeout;
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        });
        // One instance for the CLI session, because it contains the cache that all views share.
        services.AddSingleton<IElementumApiClient>(sp => new ElementumApiClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ElementumApiClient)),
            sp.GetRequiredService<TimeProvider>()));

        services.AddSingleton<CurrencySelection>();
        services.AddSingleton<Screen>();
        services.AddSingleton<DashboardView>();
        services.AddSingleton<TradingView>();
        services.AddSingleton<HistoryView>();
        services.AddSingleton<InfoView>();
        services.AddSingleton<MainMenu>();
        services.AddSingleton<CliNavigation>();

        return services;
    }
}
