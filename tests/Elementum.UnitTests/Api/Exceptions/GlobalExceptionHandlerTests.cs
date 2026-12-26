using Elementum.Api.Exceptions;
using Elementum.Application.Exceptions;
using Elementum.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Polly.CircuitBreaker;

namespace Elementum.UnitTests.Api.Exceptions;

public class GlobalExceptionHandlerTests
{
    private readonly FakeLogger<GlobalExceptionHandler> _logger = new();
    private ProblemDetailsContext? _capturedContext;

    // [R]IGHT-BICEP: handler must write mapped status, title, type, and request instance into ProblemDetails
    [Fact]
    public async Task TryHandleAsync_SetsProblemDetailsFromMappedException()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);
        var context = CreateHttpContext("GET", "/api/v1/prices/live");
        var exception = ExternalApiException.InvalidPayload();

        // Act
        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        // Assert
        Assert.True(handled);
        Assert.Equal(StatusCodes.Status502BadGateway, context.Response.StatusCode);
        Assert.NotNull(_capturedContext);
        Assert.Equal(502, _capturedContext!.ProblemDetails.Status);
        Assert.Equal("Upstream service error", _capturedContext.ProblemDetails.Title);
        Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.6.3", _capturedContext.ProblemDetails.Type);
        Assert.Equal("GET /api/v1/prices/live", _capturedContext.ProblemDetails.Instance);
    }

    // RIGHT-[B]ICEP: messages of server errors could contain internal details, so production does not send them
    [Fact]
    public async Task TryHandleAsync_WhenServerErrorInProduction_OmitsItsMessage()
    {
        Exception[] exceptions =
        [
            new Exception("internal database connection string"),
            PriceRangeInvalidException.For(lowPrice: 2m, highPrice: 1m, openPrice: 1m, closePrice: 1m)
        ];

        foreach (var exception in exceptions)
        {
            // Arrange
            var handler = CreateHandler(environmentName: Environments.Production);

            // Act
            await handler.TryHandleAsync(CreateHttpContext("GET", "/api/v1/history/XAU"), exception, CancellationToken.None);

            // Assert
            Assert.Null(_capturedContext!.ProblemDetails.Detail);
        }
    }

    // RIGHT-[B]ICEP: the message about an unknown metal is written for the caller, so production sends it too
    [Fact]
    public async Task TryHandleAsync_WhenMetalIsUnknownInProduction_IncludesTheMessage()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);
        var context = CreateHttpContext("GET", "/api/v1/history/ABC");

        // Act
        await handler.TryHandleAsync(context, UnknownMetalException.ForSymbol("ABC"), CancellationToken.None);

        // Assert
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.Equal(
            "There is no metal with the symbol 'ABC'. Supported symbols: XAU, XAG, XPT, XPD.",
            _capturedContext!.ProblemDetails.Detail);
    }

    // [R]IGHT-BICEP: every server error is an error in the log, together with the exception
    [Fact]
    public async Task TryHandleAsync_WhenServerError_LogsAnErrorWithTheException()
    {
        (Exception Exception, int Status)[] cases =
        [
            (new InvalidOperationException(), 500),
            (new ArgumentException(), 500),
            (UnsupportedCurrencyException.ForCode("GBP"), 500),
            (ExternalApiException.InvalidPayload(), 502),
            (new TimeoutException(), 504)
        ];

        foreach (var (exception, status) in cases)
        {
            // Arrange
            var handler = CreateHandler(environmentName: Environments.Production);

            // Act
            await handler.TryHandleAsync(CreateHttpContext("GET", "/api/v1/prices/live"), exception, CancellationToken.None);

            // Assert
            var entry = _logger.LatestRecord;
            Assert.Equal((LogLevel.Error, exception), (entry.Level, entry.Exception));
            Assert.Equal($"HTTP request GET /api/v1/prices/live failed with status {status}.", entry.Message);
        }
    }

    // RIGHT-BIC[E]P: during a break, every request fails. The log already contains the errors that caused the break
    [Fact]
    public async Task TryHandleAsync_WhenCircuitIsOpen_LogsAnErrorWithoutStackTrace()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);

        // Act
        await handler.TryHandleAsync(
            CreateHttpContext("GET", "/api/v1/prices/live"), new BrokenCircuitException(), CancellationToken.None);

        // Assert
        var entry = _logger.LatestRecord;
        Assert.Equal("HTTP request GET /api/v1/prices/live failed with status 503.", entry.Message);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Null(entry.Exception);
    }

    // RIGHT-BIC[E]P: anyone can ask for unknown metals. With a stack trace, each of these requests wrote 26 lines to the log
    [Fact]
    public async Task TryHandleAsync_WhenMetalIsUnknown_LogsNoStackTrace()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);

        // Act
        await handler.TryHandleAsync(
            CreateHttpContext("GET", "/api/v1/history/ABC"), UnknownMetalException.ForSymbol("ABC"), CancellationToken.None);

        // Assert
        var entry = _logger.LatestRecord;
        Assert.Equal("HTTP request GET /api/v1/history/ABC failed with status 404.", entry.Message);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Null(entry.Exception);
    }

    // RIGHT-[B]ICEP: development responses include exception message as detail for diagnostics
    [Fact]
    public async Task TryHandleAsync_WhenDevelopment_IncludesExceptionMessageAsDetail()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Development);
        var context = CreateHttpContext("GET", "/api/v1/prices/live");
        var exception = ExternalApiException.InvalidPayload();

        // Act
        await handler.TryHandleAsync(context, exception, CancellationToken.None);

        // Assert
        Assert.Equal(exception.Message, _capturedContext!.ProblemDetails.Detail);
    }

    // [R]IGHT-BICEP: during a break, Retry-After says when it ends. It is rounded up, so clients do not call too early
    [Theory]
    [InlineData(30.0, "30")]
    [InlineData(12.1, "13")]
    [InlineData(0.0, "1")] // The break is just ending
    [InlineData(null, "5")] // Unknown
    public async Task TryHandleAsync_WhenCircuitIsOpen_SetsRetryAfterToTheEndOfTheBreak(double? seconds, string expected)
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);
        var context = CreateHttpContext("GET", "/api/v1/prices/live");
        var exception = seconds is { } value
            ? new BrokenCircuitException(TimeSpan.FromSeconds(value))
            : new BrokenCircuitException();

        // Act
        await handler.TryHandleAsync(context, exception, CancellationToken.None);

        // Assert
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal(expected, context.Response.Headers.RetryAfter.ToString());
    }

    // [R]IGHT-BICEP: 504 Gateway Timeout sets Retry-After header
    [Fact]
    public async Task TryHandleAsync_When504GatewayTimeout_SetsRetryAfterHeader()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);
        var context = CreateHttpContext("GET", "/api/v1/prices/live");
        var exception = new TimeoutException("Upstream timeout");

        // Act
        await handler.TryHandleAsync(context, exception, CancellationToken.None);

        // Assert
        Assert.Equal(StatusCodes.Status504GatewayTimeout, context.Response.StatusCode);
        Assert.Equal("5", context.Response.Headers.RetryAfter.ToString());
    }

    private GlobalExceptionHandler CreateHandler(string environmentName)
    {
        _capturedContext = null;

        var environment = new MockHostingEnvironment { EnvironmentName = environmentName };
        var problemDetailsService = new CapturingProblemDetailsService(ctx => _capturedContext = ctx);

        return new GlobalExceptionHandler(problemDetailsService, environment, _logger);
    }

    private static DefaultHttpContext CreateHttpContext(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        return context;
    }

    private sealed class MockHostingEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Elementum.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private sealed class CapturingProblemDetailsService(Action<ProblemDetailsContext> capture) : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            capture(context);
            return ValueTask.CompletedTask;
        }
    }
}
