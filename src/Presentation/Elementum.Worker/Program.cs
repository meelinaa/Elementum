using System.Globalization;
using Elementum.Infrastructure.Outbound.Telemetry;
using Elementum.Worker.Hosting;
using Elementum.Worker.Inbound.Jobs;
using Elementum.Worker.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Extensions.Logging;

// Console logger for the startup phase, until the configured logger exists.
// Without it, an early error (e.g. a missing connection string) would end the process without any output.
using var startupLoggerFactory = new SerilogLoggerFactory(
    new LoggerConfiguration().WriteTo.Console(formatProvider: CultureInfo.InvariantCulture).CreateLogger(), dispose: true);
Microsoft.Extensions.Logging.ILogger logger = startupLoggerFactory.CreateLogger<Program>();

if (!WorkerCommandLine.TryParse(args, out var commandLine, out var commandLineError))
{
    WorkerLogMessages.InvalidCommandLine(logger, commandLineError);
    return 1;
}

try
{
    var builder = WebApplication.CreateBuilder(commandLine.HostArguments);

    builder.ConfigureWorkerListening();
    builder.ConfigureWorkerSerilog();
    builder.AddWorkerApplicationServices();

    // Disposing the app sends the last metrics, also after a single run.
    await using var app = builder.Build();
    logger = app.Services.GetRequiredService<ILogger<Program>>();

    // The host does this again when it starts, but a single run does not start it. The job also changes the database,
    // and this must not happen with wrong settings.
    await app.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);
    app.Services.StartMetricsExport();

    if (commandLine.Mode is WorkerMode.ImportHistory or WorkerMode.RemoveHistory)
    {
        using var scope = app.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<HistoryImportJob>();
        return await job.RunAsync(commandLine.FilePath!, remove: commandLine.Mode == WorkerMode.RemoveHistory);
    }

    if (commandLine.Mode == WorkerMode.SingleRun)
    {
        WorkerLogMessages.SingleRunStarting(logger);
        using var scope = app.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<MetalsIngestionJob>();
        if (!await job.RunAsync())
        {
            WorkerLogMessages.SingleRunSkipped(logger);
            return 2;
        }

        WorkerLogMessages.SingleRunCompleted(logger);
        return 0;
    }

    // Liveness for Compose/orchestrators (process-up). Full checks stay on /health.
    // Probes are not part of the request metrics.
    app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).DisableHttpMetrics();
    app.MapHealthChecks("/health").DisableHttpMetrics();
    WorkerLogMessages.DaemonStarting(logger);
    await app.RunAsync();
    return 0;
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    WorkerLogMessages.ApplicationTerminatedUnexpectedly(logger, ex);
    if (commandLine.Mode == WorkerMode.Daemon && Environment.UserInteractive && !Console.IsInputRedirected)
    {
        Console.WriteLine();
        Console.WriteLine("Press any key to exit...");
        try { Console.ReadKey(true); } catch { /* Ignore */ }
    }
    return 1;
}
finally
{
    Log.CloseAndFlush();
}
