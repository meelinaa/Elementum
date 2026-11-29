using Elementum.Application.Exceptions;
using Elementum.Application.Logging;
using Elementum.Application.Models;
using Elementum.Application.Ports.Outbound;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace Elementum.Application.Services;

/// <summary>
/// Default implementation of <see cref="ILiveQuotesProvider"/> fetching live metal quotes directly from API.
/// Rejects implausible quotes (e.g. zero prices) before they can be served or cached.
/// Caching is decoupled and handled via decorators in the Infrastructure layer.
/// Uses <see cref="LiveQuotesLogMessages"/> for zero-allocation logging and Exception Factories.
/// </summary>
public class LiveQuotesProvider : ILiveQuotesProvider
{
    private readonly IMetalsApiClient _apiClient;
    private readonly IValidator<EdelmetalleApiResponse> _validator;
    private readonly ILogger<LiveQuotesProvider> _logger;

    public LiveQuotesProvider(
        IMetalsApiClient apiClient,
        IValidator<EdelmetalleApiResponse> validator,
        ILogger<LiveQuotesProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(logger);

        _apiClient = apiClient;
        _validator = validator;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<EdelmetalleApiResponse> GetLiveQuoteAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var quote = await _apiClient.GetEdelmetallePricesAsync(cancellationToken);
            if (quote != null)
            {
                var result = await _validator.ValidateAsync(quote, cancellationToken);
                if (!result.IsValid)
                    throw UpstreamValidationException.FromErrors(string.Join("; ", result.Errors.Select(e => e.ErrorMessage)));

                return quote;
            }
        }
        catch (Exception ex)
        {
            LiveQuotesLogMessages.FailedToFetchLiveQuotes(_logger, ex);
            throw;
        }

        throw ExternalApiException.EmptyLiveQuoteResponse();
    }
}
