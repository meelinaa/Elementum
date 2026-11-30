using Elementum.Api.Exceptions;
using Elementum.Application.Exceptions;
using Elementum.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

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

    // RIGHT-[B]ICEP: production responses must omit exception detail for security
    [Fact]
    public async Task TryHandleAsync_WhenProduction_OmitsExceptionDetail()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);
        var context = CreateHttpContext("POST", "/api/v1/history/XAU");
        var exception = new Exception("internal database connection string");

        // Act
        await handler.TryHandleAsync(context, exception, CancellationToken.None);

        // Assert
        Assert.Null(_capturedContext!.ProblemDetails.Detail);
    }

    // RIGHT-[B]ICEP: messages of domain errors are written for the caller, so production sends them too
    [Fact]
    public async Task TryHandleAsync_WhenDomainErrorInProduction_IncludesItsMessage()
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

    // [R]IGHT-BICEP: only server errors are logged as errors, so client mistakes do not trigger alerts
    [Fact]
    public async Task TryHandleAsync_LogLevelDependsOnStatus()
    {
        (Exception Exception, int Status, LogLevel Level)[] cases =
        [
            (new InvalidOperationException(), 500, LogLevel.Error),
            (ExternalApiException.InvalidPayload(), 502, LogLevel.Error),
            (new TimeoutException(), 504, LogLevel.Error),
            (new ArgumentException(), 400, LogLevel.Information),
            (new KeyNotFoundException(), 404, LogLevel.Information),
            (UnsupportedCurrencyException.ForCode("GBP"), 422, LogLevel.Information),
            (new OperationCanceledException(), 499, LogLevel.Debug)
        ];

        foreach (var (exception, status, level) in cases)
        {
            // Arrange
            var handler = CreateHandler(environmentName: Environments.Production);

            // Act
            await handler.TryHandleAsync(CreateHttpContext("GET", "/api/v1/prices/live"), exception, CancellationToken.None);

            // Assert
            var entry = _logger.LatestRecord;
            Assert.Equal((level, exception), (entry.Level, entry.Exception));
            Assert.Equal($"HTTP request GET /api/v1/prices/live failed with status {status}.", entry.Message);
        }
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

    // [R]IGHT-BICEP: 503 Service Unavailable sets Retry-After header for transient backoff
    [Fact]
    public async Task TryHandleAsync_When503ServiceUnavailable_SetsRetryAfterHeader()
    {
        // Arrange
        var handler = CreateHandler(environmentName: Environments.Production);
        var context = CreateHttpContext("GET", "/api/v1/prices/live");
        var exception = new Polly.CircuitBreaker.BrokenCircuitException("Circuit is open");

        // Act
        await handler.TryHandleAsync(context, exception, CancellationToken.None);

        // Assert
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal("5", context.Response.Headers.RetryAfter.ToString());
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
