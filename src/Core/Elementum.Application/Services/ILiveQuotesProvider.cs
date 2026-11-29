using Elementum.Application.Exceptions;
using Elementum.Application.Models;

namespace Elementum.Application.Services;

/// <summary>
/// Provides the current quote. It is always plausible, but it can come from a short-lived cache.
/// </summary>
public interface ILiveQuotesProvider
{
    /// <exception cref="ExternalApiException">The upstream response is empty or is not valid JSON.</exception>
    /// <exception cref="UpstreamValidationException">The quote contains implausible values.</exception>
    Task<EdelmetalleApiResponse> GetLiveQuoteAsync(CancellationToken cancellationToken = default);
}
