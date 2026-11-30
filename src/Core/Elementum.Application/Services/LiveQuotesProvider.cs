using Elementum.Application.Exceptions;
using Elementum.Application.Models;
using Elementum.Application.Ports.Outbound;
using FluentValidation;

namespace Elementum.Application.Services;

/// <summary>
/// Fetches the current quote directly from the upstream API. Rejects implausible quotes (e.g. zero prices) before they
/// can be served, cached or saved. For the API, a decorator in the Infrastructure layer adds caching.
/// </summary>
public class LiveQuotesProvider : ILiveQuotesProvider
{
    private readonly IMetalsApiClient _apiClient;
    private readonly IValidator<MarketQuote> _validator;

    public LiveQuotesProvider(IMetalsApiClient apiClient, IValidator<MarketQuote> validator)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(validator);

        _apiClient = apiClient;
        _validator = validator;
    }

    /// <inheritdoc />
    public async Task<MarketQuote> GetLiveQuoteAsync(CancellationToken cancellationToken = default)
    {
        var quote = await _apiClient.GetQuoteAsync(cancellationToken);

        var result = await _validator.ValidateAsync(quote, cancellationToken);
        if (!result.IsValid)
            throw UpstreamValidationException.FromErrors(result.Errors.Select(e => e.ErrorMessage));

        return quote;
    }
}
