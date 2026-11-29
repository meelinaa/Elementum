namespace Elementum.Application.Inbound.UseCases.Ingestion;

/// <summary>
/// Primary / Inbound Port: Use case for ingesting precious metal prices.
/// </summary>
public interface IIngestPricesUseCase
{
    /// <summary>Fetches and saves the current quote and runs the daily maintenance if it is due.</summary>
    /// <returns>The number of new price ticks. It is 0 if the upstream still sends the previous quote.</returns>
    Task<int> ExecuteAsync(CancellationToken cancellationToken = default);
}
