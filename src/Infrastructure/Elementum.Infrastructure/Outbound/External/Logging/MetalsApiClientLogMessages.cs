using Microsoft.Extensions.Logging;

namespace Elementum.Infrastructure.Outbound.External.Logging;

/// <summary>
/// Source-generated logging for external metals API interactions.
/// </summary>
public static partial class MetalsApiClientLogMessages
{
    [LoggerMessage(
        EventId = 3001,
        Level = LogLevel.Information,
        Message = "Streaming precious metal prices from {Url}...")]
    public static partial void StreamingPricesFromUrl(ILogger logger, string url);

    [LoggerMessage(
        EventId = 3003,
        Level = LogLevel.Information,
        Message = "Successfully fetched prices: Gold USD={GoldUsd}, EUR={GoldEur}, Silver USD={SilverUsd}, EUR={SilverEur}, Rate={Rate}")]
    public static partial void PricesFetchedSuccessfully(
        ILogger logger,
        decimal goldUsd,
        decimal goldEur,
        decimal silverUsd,
        decimal silverEur,
        decimal rate);
}
