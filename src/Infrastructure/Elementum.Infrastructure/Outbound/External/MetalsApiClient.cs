using System.Text.Json;
using Elementum.Application.Exceptions;
using Elementum.Application.Models;
using Elementum.Application.Options;
using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure.Outbound.External.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Elementum.Infrastructure.Outbound.External;

/// <summary>
/// Secondary / Driven Adapter: Client for api.edelmetalle.de.
/// Fetches precious metal spot prices (Gold, Silver, Platinum, Palladium in USD and EUR) in a single request.
/// Employs streaming HTTP deserialization (ResponseHeadersRead + ReadAsStreamAsync) for zero string buffering.
/// Uses source-generated <see cref="MetalsApiClientLogMessages"/> for zero-allocation logging.
/// </summary>
public class MetalsApiClient : IMetalsApiClient
{
    /// <summary>Name of the HTTP client in DI, log messages and metrics.</summary>
    public const string HttpClientName = "MetalsApi";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ILogger<MetalsApiClient> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly MetalsApiOptions _options;

    public MetalsApiClient(
        IHttpClientFactory httpClientFactory,
        ILogger<MetalsApiClient> logger,
        IOptions<MetalsApiOptions> options)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Value);

        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _options = options.Value;
    }

    public async Task<EdelmetalleApiResponse?> GetEdelmetallePricesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var client = _httpClientFactory.CreateClient(HttpClientName);
        var url = _options.BaseUrl;

        // With ResponseHeadersRead, HttpClient.Timeout and the Polly timeouts end with the headers.
        // This limit also covers the body. Without it, a stalled response could block the Worker forever.
        using var callTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        callTimeout.CancelAfter(client.Timeout);

        try
        {
            MetalsApiClientLogMessages.StreamingPricesFromUrl(_logger, url);

            // Stream directly from HTTP response socket to minimize memory footprint
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, callTimeout.Token);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(callTimeout.Token);
            var result = await JsonSerializer.DeserializeAsync<EdelmetalleApiResponse>(stream, JsonOptions, callTimeout.Token);

            if (result == null)
            {
                MetalsApiClientLogMessages.EmptyPayloadReceived(_logger, url);
                return null;
            }

            MetalsApiClientLogMessages.PricesFetchedSuccessfully(
                _logger,
                result.GoldUsd,
                result.GoldEur,
                result.SilverUsd,
                result.SilverEur,
                result.ExchangeRateEurUsd);

            return result;
        }
        catch (JsonException ex)
        {
            // HTTP 200 with an empty body or, for example, an HTML maintenance page.
            MetalsApiClientLogMessages.InvalidPayloadReceived(_logger, url, ex);
            throw ExternalApiException.InvalidPayload(ex);
        }
        catch (OperationCanceledException ex) when (callTimeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            MetalsApiClientLogMessages.FailedToFetchPrices(_logger, url, ex);
            throw new TimeoutException($"The metals API did not send a complete response within {client.Timeout.TotalSeconds:0.#} seconds.", ex);
        }
        catch (Exception ex)
        {
            MetalsApiClientLogMessages.FailedToFetchPrices(_logger, url, ex);
            throw;
        }
    }
}
