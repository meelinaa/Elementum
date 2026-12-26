using Elementum.Api.Hosting;
using Elementum.Api.Logging;
using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure.Outbound.Telemetry;
using Microsoft.Extensions.Options;
using Serilog;

SerilogBootstrap.InitializeGlobalLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseElementumSerilog();
    builder.Services.AddElementumApiServices(builder.Configuration);

    var app = builder.Build();

    // Everything that can fail because of a wrong setting comes before the migrations. Otherwise, the new version could
    // stop after it has already changed the database, and the previous version may not work with it anymore.
    await app.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);
    app.UseElementumApiPipeline();

    app.Services.StartMetricsExport();
    await app.Services.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

    var logger = app.Services.GetRequiredService<ILogger<Program>>();
    ApiLogMessages.ApiServiceStarted(logger);

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    // The configured logger may not exist yet, or it may already be closed. The process still ends with this error.
    Log.Fatal(ex, "The API was stopped by an error.");
    throw;
}
finally
{
    Log.CloseAndFlush();
}
