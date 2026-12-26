using Elementum.Application.Exceptions;
using Elementum.Application.Models;

namespace Elementum.Application.Ports.Outbound;

/// <summary>
/// Secondary / Driven Outbound Port: Fetches the prices of all metals from a provider.
/// </summary>
public interface IMetalsApiClient
{
    /// <summary>Fetches the current quote. It can contain implausible values.</summary>
    /// <exception cref="ExternalApiException">The response is empty or is not valid JSON.</exception>
    Task<MarketQuote> GetQuoteAsync(CancellationToken cancellationToken = default);
}
