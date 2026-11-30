using Elementum.Application.Models;

namespace Elementum.Application.Inbound.UseCases.Ingestion;

/// <summary>
/// Primary / Inbound Port: Use case for ingesting precious metal prices.
/// </summary>
public interface IIngestPricesUseCase
{
    /// <summary>Fetches and saves the current quote.</summary>
    Task<IngestionResult> ExecuteAsync(CancellationToken cancellationToken = default);
}
