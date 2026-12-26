using System.Globalization;
using System.Net;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.IntegrationTests.Api;

public class RateLimitingIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public RateLimitingIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // RIGHT-[B]ICEP: exceeding PermitLimit returns HTTP 429 Too Many Requests
    [Fact]
    public async Task RateLimiter_WhenPermitLimitExceeded_Returns429TooManyRequests()
    {
        // Arrange
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:PermitLimit"] = "2",
                    ["RateLimiting:WindowSeconds"] = "60",
                    ["RateLimiting:QueueLimit"] = "0"
                });
            });
        }).CreateClient();

        // Act - 1st request (200 OK)
        var res1 = await client.GetAsync("/api/v1/prices/live");

        // Act - 2nd request (200 OK)
        var res2 = await client.GetAsync("/api/v1/prices/live");

        // Act - 3rd request (429 Rate Limited)
        var res3 = await client.GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.OK, res1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, res3.StatusCode);
        Assert.Equal("application/problem+json", res3.Content.Headers.ContentType?.MediaType);

        var problem = await res3.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status429TooManyRequests, problem.Status);
        Assert.Equal("Too Many Requests", problem.Title);
        Assert.Equal("Rate limit exceeded. Please try again later.", problem.Detail);
        Assert.Equal("GET /api/v1/prices/live", problem.Instance);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.20", problem.Type);
    }

    // RIGHT-BIC[E]P: a client cannot get a fresh limit by sending a different X-Forwarded-For with every request
    [Fact]
    public async Task RateLimiter_WhenUntrustedClientForgesXForwardedFor_StillReturns429()
    {
        // Arrange
        await using var factory = CreateFactory(remoteIp: "203.0.113.10", permitLimit: 2);
        var client = factory.CreateClient();

        // Act
        HttpStatusCode[] results =
        [
            await GetLivePricesAsync(client, forwardedFor: "198.51.100.1"),
            await GetLivePricesAsync(client, forwardedFor: "198.51.100.2"),
            await GetLivePricesAsync(client, forwardedFor: "198.51.100.3")
        ];

        // Assert
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], results);
    }

    // [R]IGHT-BICEP: behind a trusted proxy, every real client has its own limit instead of all sharing the proxy's
    [Fact]
    public async Task RateLimiter_WhenProxyIsTrusted_LimitsEachForwardedClientSeparately()
    {
        // Arrange
        await using var factory = CreateFactory(remoteIp: "172.18.0.5", permitLimit: 1, trustedNetwork: "172.18.0.0/16");
        var client = factory.CreateClient();

        // Act
        HttpStatusCode[] results =
        [
            await GetLivePricesAsync(client, forwardedFor: "198.51.100.1"),
            await GetLivePricesAsync(client, forwardedFor: "198.51.100.1"),
            await GetLivePricesAsync(client, forwardedFor: "198.51.100.2")
        ];

        // Assert
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.OK], results);
    }

    // RIGHT-BIC[E]P: a client cannot get a new limit by using another address of its IPv6 network
    [Fact]
    public async Task RateLimiter_WhenClientChangesItsIPv6Address_StillReturns429()
    {
        // Arrange
        await using var factory = CreateFactory(remoteIp: "172.18.0.5", permitLimit: 1, trustedNetwork: "172.18.0.0/16");
        var client = factory.CreateClient();

        // Act
        HttpStatusCode[] results =
        [
            await GetLivePricesAsync(client, forwardedFor: "2001:db8:1:2::1"),
            await GetLivePricesAsync(client, forwardedFor: "2001:db8:1:2:aaaa::2"),
            await GetLivePricesAsync(client, forwardedFor: "2001:db8:1:3::1") // Another network
        ];

        // Assert
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.OK], results);
    }

    // RIGHT-BIC[E]P: a used-up limit must not make the health probes fail, or a healthy instance could be restarted
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthProbes_WhenLimitIsUsedUp_StillReturn200(string path)
    {
        // Arrange
        await using var factory = CreateFactory(remoteIp: "203.0.113.10", permitLimit: 1);
        var client = factory.CreateClient();
        await client.GetAsync("/api/v1/prices/live");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/v1/prices/live")).StatusCode);

        // Act
        var response = await client.GetAsync(path);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private WebApplicationFactory<Program> CreateFactory(string remoteIp, int permitLimit, string trustedNetwork = "") =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ReverseProxy:TrustedNetworks:0", trustedNetwork);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:PermitLimit"] = permitLimit.ToString(CultureInfo.InvariantCulture)
            }));
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter(IPAddress.Parse(remoteIp))));
        });

    private static async Task<HttpStatusCode> GetLivePricesAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/prices/live");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>The test server has no real connection, so it does not set a remote IP address by itself.</summary>
    private sealed class RemoteIpStartupFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
