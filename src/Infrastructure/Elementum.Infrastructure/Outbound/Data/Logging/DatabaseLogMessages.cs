using Microsoft.Extensions.Logging;

namespace Elementum.Infrastructure.Outbound.Data.Logging;

/// <summary>
/// Source-generated logging for database migrations and catalog seeding.
/// </summary>
public static partial class DatabaseLogMessages
{
    [LoggerMessage(
        EventId = 3202,
        Level = LogLevel.Information,
        Message = "Applying pending Entity Framework Core migrations...")]
    public static partial void ApplyingMigrations(ILogger logger);

    [LoggerMessage(
        EventId = 3203,
        Level = LogLevel.Information,
        Message = "Entity Framework Core migrations applied successfully.")]
    public static partial void MigrationsAppliedSuccessfully(ILogger logger);

    [LoggerMessage(
        EventId = 3205,
        Level = LogLevel.Information,
        Message = "Added {Name} ({Symbol}) to the metals.")]
    public static partial void MetalAdded(ILogger logger, string name, string symbol);
}
