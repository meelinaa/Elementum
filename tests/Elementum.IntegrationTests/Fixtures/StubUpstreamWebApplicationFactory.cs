using System.Net;
using System.Text;
using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure.Outbound.External;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;

namespace Elementum.IntegrationTests.Fixtures;

/// <summary>
/// Uses the real <see cref="MetalsApiClient"/> with its production HTTP pipeline (Polly). Only the network is replaced.
/// Use this instead of a mocked <see cref="IMetalsApiClient"/> when a test depends on the raw upstream response.
/// </summary>
/// <param name="respond">Receives the number of the request, starting at 1 and including retries.</param>
public sealed class StubUpstreamWebApplicationFactory(
    Func<int, CancellationToken, Task<HttpResponseMessage>> respond) : CustomWebApplicationFactory
{
    private int _requests;

    /// <summary>Number of requests that reached the replaced network, including retries.</summary>
    public int Requests => _requests;

    /// <summary>A valid upstream document with the given gold price.</summary>
    public static string ValidBody(int goldUsd) =>
        $$"""
        {
          "gold_usd": {{goldUsd}}, "gold_eur": 3339.55, "silber_usd": 43.7448, "silber_eur": 39.935,
          "platin_usd": 1331, "platin_eur": 1216.7, "palladium_usd": 903, "palladium_eur": 825.453,
          "timestamp": {{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}, "wechselkurs_usd_eur": 1.0941953257175367
        }
        """;

    public static Task<HttpResponseMessage> Ok(string body, string mediaType = "application/json") =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType)
        });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMetalsApiClient>();
            services.AddSingleton<IMetalsApiClient, MetalsApiClient>();
            services.AddHttpClient(MetalsApiClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new StubHandler(this));

            // Same pipeline, only with short waits so the tests stay fast.
            services.ConfigureAll<HttpStandardResilienceOptions>(options =>
            {
                options.Retry.Delay = TimeSpan.FromMilliseconds(1);
                options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(500);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(1);
            });
        });
    }

    private sealed class StubHandler(StubUpstreamWebApplicationFactory factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            factory.RespondAsync(cancellationToken);
    }

    private Task<HttpResponseMessage> RespondAsync(CancellationToken cancellationToken) =>
        respond(Interlocked.Increment(ref _requests), cancellationToken);
}
