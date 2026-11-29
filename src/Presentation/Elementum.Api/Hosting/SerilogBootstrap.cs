using System.Globalization;
using Serilog;

namespace Elementum.Api.Hosting;

/// <summary>
/// Serilog setup and bootstrap for Elementum.Api.
/// </summary>
public static class SerilogBootstrap
{
    public static LoggerConfiguration CreateBootstrapLoggerConfiguration() =>
        new LoggerConfiguration().WriteTo.Console(formatProvider: CultureInfo.InvariantCulture);

    public static void InitializeGlobalLogger()
    {
        Log.Logger = CreateBootstrapLoggerConfiguration().CreateLogger();
    }

    public static ConfigureHostBuilder UseElementumSerilog(this ConfigureHostBuilder host)
    {
        host.UseSerilog((context, services, configuration) =>
        {
            configuration
                .ReadFrom.Configuration(context.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext();

            // Without a configured sink, all log entries would be lost, including errors.
            if (!context.Configuration.GetSection("Serilog:WriteTo").GetChildren().Any())
                configuration.WriteTo.Console(formatProvider: CultureInfo.InvariantCulture);
        }, preserveStaticLogger: true);
        return host;
    }
}
