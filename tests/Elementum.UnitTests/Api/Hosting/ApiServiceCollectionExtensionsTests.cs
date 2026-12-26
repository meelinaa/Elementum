using System.Net;
using Elementum.Api.Hosting;
using Elementum.Api.Options;
using Elementum.Application.Exceptions;
using Elementum.Application.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;

namespace Elementum.UnitTests.Api.Hosting;

public class ApiServiceCollectionExtensionsTests
{
    // RIGHT-BIC[E]P: missing DefaultConnection connection string causes fail-fast ConfigurationException on startup
    [Fact]
    public void AddElementumApiServices_WhenMissingConnectionString_ThrowsConfigurationException()
    {
        // Arrange
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        // Act & Assert
        Assert.Throws<ConfigurationException>(() => services.AddElementumApiServices(configuration));
    }

    // [R]IGHT-BICEP: valid configuration registers API controllers, ProblemDetails, and validated Options
    [Fact]
    public void AddElementumApiServices_WhenValidConfiguration_RegistersExpectedServices()
    {
        // Arrange & Act
        var services = RegisterApiServices();

        // Assert
        Assert.Contains(services, d => d.ServiceType == typeof(IConfigureOptions<MetalsApiOptions>));
        Assert.Contains(services, d => d.ServiceType == typeof(IConfigureOptions<RateLimitingOptions>));
    }

    // RIGHT-[B]ICEP: without configured origins, no other website may read the responses
    [Theory]
    [InlineData(null)]
    [InlineData("https://app.example.com")]
    public void AddElementumApiServices_AllowsOnlyConfiguredOrigins(string? allowedOrigin)
    {
        // Arrange
        (string, string?)[] settings = allowedOrigin is null ? [] : [("Cors:AllowedOrigins:0", allowedOrigin)];

        // Act
        var cors = RegisterApiServices(settings).BuildServiceProvider().GetRequiredService<IOptions<CorsOptions>>().Value;

        // Assert
        var policy = cors.GetPolicy("FrontendPolicy");
        Assert.NotNull(policy);
        Assert.False(policy.AllowAnyOrigin);
        Assert.Equal(allowedOrigin is null ? [] : [allowedOrigin], policy.Origins);
    }

    // RIGHT-[B]ICEP: by default only loopback may set X-Forwarded-For. Compose passes an empty value if nothing is configured.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AddElementumApiServices_WhenNoTrustedNetworkIsSet_TrustsOnlyLoopback(string? trustedNetwork)
    {
        // Arrange & Act
        var options = ForwardedHeaders(RegisterApiServices(("ReverseProxy:TrustedNetworks:0", trustedNetwork)));

        // Assert
        Assert.All(options.KnownIPNetworks, network => Assert.True(IPAddress.IsLoopback(network.BaseAddress)));
        Assert.All(options.KnownProxies, proxy => Assert.True(IPAddress.IsLoopback(proxy)));
        Assert.NotEmpty(options.KnownIPNetworks);
    }

    // [R]IGHT-BICEP: configured proxy networks are trusted in addition to loopback
    [Fact]
    public void AddElementumApiServices_WhenTrustedNetworkIsSet_TrustsIt()
    {
        // Arrange & Act
        var options = ForwardedHeaders(RegisterApiServices(("ReverseProxy:TrustedNetworks:0", " 172.18.0.0/16 ")));

        // Assert
        Assert.Contains(options.KnownIPNetworks, network => network.Contains(IPAddress.Parse("172.18.0.5")));
        Assert.DoesNotContain(options.KnownIPNetworks, network => network.Contains(IPAddress.Parse("172.19.0.5")));
    }

    // RIGHT-BIC[E]P: a typo in the proxy network stops the start with a message that names the setting
    [Fact]
    public void AddElementumApiServices_WhenTrustedNetworkIsInvalid_ThrowsConfigurationException()
    {
        // Arrange, Act & Assert
        var exception = Assert.Throws<ConfigurationException>(
            () => RegisterApiServices(("ReverseProxy:TrustedNetworks:0", "caddy")));
        Assert.Contains("ReverseProxy:TrustedNetworks:0", exception.Message);
        Assert.Contains("'caddy'", exception.Message);
    }

    private static ForwardedHeadersOptions ForwardedHeaders(ServiceCollection services) =>
        services.BuildServiceProvider().GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

    private static ServiceCollection RegisterApiServices(params (string Key, string? Value)[] extraSettings)
    {
        var services = new ServiceCollection();
        var environmentMock = new Mock<IWebHostEnvironment>();
        services.AddSingleton(environmentMock.Object);

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Server=127.0.0.1;Port=1;Database=test;User=root;Password=x;",
            ["MetalsApi:BaseUrl"] = "https://api.edelmetalle.de/public.json",
            ["RateLimiting:PermitLimit"] = "100",
            ["RateLimiting:WindowSeconds"] = "60",
            ["RateLimiting:QueueLimit"] = "0"
        };
        foreach (var (key, value) in extraSettings)
            settings[key] = value;

        services.AddElementumApiServices(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        return services;
    }
}
