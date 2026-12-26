using Elementum.Api.Exceptions;
using Elementum.Application.Exceptions;
using Elementum.Domain.Exceptions;
using Microsoft.AspNetCore.Http;

namespace Elementum.UnitTests.Api.Exceptions;

public class ExceptionStatusMapperTests
{
    // [R]IGHT-BICEP: an unknown metal is the only error of the caller that the validation does not find
    [Fact]
    public void Map_WhenMetalIsUnknown_Returns404WithNotFoundTypeUri()
    {
        // Act
        var mapping = ExceptionStatusMapper.Map(UnknownMetalException.ForSymbol("ABC"));

        // Assert
        Assert.Equal(StatusCodes.Status404NotFound, mapping.StatusCode);
        Assert.Equal("Resource not found", mapping.Title);
        Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.5.4", mapping.TypeUri);
    }

    // RIGHT-BIC[E]P: everything else that is not caused by the upstream is an error of the server, whatever its type
    [Fact]
    public void Map_WhenServerFails_Returns500WithInternalErrorTypeUri()
    {
        // Arrange
        Exception[] exceptions =
        [
            new Exception("unexpected failure"),
            // These sound like a wrong request, but the request has already been checked
            new ArgumentException("malformed value"),
            new ArgumentOutOfRangeException("take"),
            new KeyNotFoundException(),
            // Broken domain rules, e.g. because of damaged data in the database
            DomainValidationException.NullOrWhitespace("symbol"),
            InvalidMetalIdException.MustBePositive(0),
            InvalidPriceException.MustBePositive("price", 0m),
            PriceRangeInvalidException.For(lowPrice: 2m, highPrice: 1m, openPrice: 1m, closePrice: 1m),
            UnsupportedCurrencyException.ForCode("GBP"),
            // Errors of the application that have nothing to do with the upstream
            ConfigurationException.MissingConnectionString("DefaultConnection"),
            new TestApplicationException(),
            // If the client had closed the connection, ASP.NET Core would not pass these on
            new OperationCanceledException(),
            new TaskCanceledException()
        ];

        // Act & Assert
        Assert.All(exceptions, exception =>
        {
            var mapping = ExceptionStatusMapper.Map(exception);
            Assert.Equal(StatusCodes.Status500InternalServerError, mapping.StatusCode);
            Assert.Equal("An error occurred", mapping.Title);
            Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.6.1", mapping.TypeUri);
        });
    }

    // [R]IGHT-BICEP: useless answers and failed requests are errors of the upstream
    [Fact]
    public void Map_WhenUpstreamFails_Returns502WithBadGatewayTypeUri()
    {
        // Arrange
        Exception[] exceptions =
        [
            ExternalApiException.InvalidPayload(),
            UpstreamValidationException.FromErrors(["Gold (USD) price is outside plausible market boundaries."]),
            new HttpRequestException("connection refused")
        ];

        // Act & Assert
        Assert.All(exceptions, exception =>
        {
            var mapping = ExceptionStatusMapper.Map(exception);
            Assert.Equal(StatusCodes.Status502BadGateway, mapping.StatusCode);
            Assert.Equal("Upstream service error", mapping.Title);
            Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.6.3", mapping.TypeUri);
        });
    }

    // [R]IGHT-BICEP: while the circuit breaker is open, the upstream is not called at all
    [Fact]
    public void Map_WhenCircuitIsOpen_Returns503WithServiceUnavailableTypeUri()
    {
        // Act
        var mapping = ExceptionStatusMapper.Map(new Polly.CircuitBreaker.BrokenCircuitException());

        // Assert
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, mapping.StatusCode);
        Assert.Equal("Service unavailable", mapping.Title);
        Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.6.4", mapping.TypeUri);
    }

    // RIGHT-BIC[E]P: all timeouts that the HTTP pipeline really throws (Polly, HttpClient) are 504, not 500
    [Fact]
    public void Map_WhenUpstreamTimesOut_Returns504WithGatewayTimeoutTypeUri()
    {
        // Arrange
        Exception[] exceptions =
        [
            new TimeoutException(),
            new Polly.Timeout.TimeoutRejectedException(),
            new TaskCanceledException("HttpClient.Timeout elapsed", new TimeoutException())
        ];

        // Act & Assert
        Assert.All(exceptions, exception =>
        {
            var mapping = ExceptionStatusMapper.Map(exception);
            Assert.Equal(StatusCodes.Status504GatewayTimeout, mapping.StatusCode);
            Assert.Equal("Gateway timeout", mapping.Title);
            Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.6.5", mapping.TypeUri);
        });
    }

    private sealed class TestApplicationException()
        : Elementum.Application.Exceptions.ApplicationException("generic failure");
}
