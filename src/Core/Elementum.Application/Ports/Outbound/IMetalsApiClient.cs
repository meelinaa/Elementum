using Elementum.Application.Models;

namespace Elementum.Application.Ports.Outbound;

/// <summary>
/// Secondary / Driven Outbound Port: Contract for fetching precious metals market quotes from remote vendor APIs.
/// </summary>
public interface IMetalsApiClient
{
    /// <summary>Fetches current market quotes for Gold, Silver, Platinum, and Palladium in USD and EUR from Edelmetalle API.</summary>
    Task<EdelmetalleApiResponse?> GetEdelmetallePricesAsync(CancellationToken cancellationToken = default);
}
