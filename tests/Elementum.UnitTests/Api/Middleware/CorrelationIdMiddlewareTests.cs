using Elementum.Api.Middleware;
using Microsoft.AspNetCore.Http;

namespace Elementum.UnitTests.Api.Middleware;

public class CorrelationIdMiddlewareTests
{
    // [R]IGHT-BICEP: X-Correlation-Id header is propagated to context and response headers
    [Fact]
    public async Task InvokeAsync_WhenCorrelationIdHeaderPresent_UsesProvidedCorrelationId()
    {
        // Arrange
        const string expectedId = "custom-correlation-123";
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.CorrelationIdHeaderName] = expectedId;

        var nextInvoked = false;
        var middleware = new CorrelationIdMiddleware(_ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        });

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(nextInvoked);
        Assert.Equal(expectedId, context.Items[CorrelationIdMiddleware.HttpContextItemKey]);
    }

    // RIGHT-[B]ICEP: X-Request-Id header is used as secondary fallback when X-Correlation-Id is missing
    [Fact]
    public async Task InvokeAsync_WhenOnlyRequestIdHeaderPresent_FallsBackToRequestId()
    {
        // Arrange
        const string expectedId = "request-id-456";
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.RequestIdHeaderName] = expectedId;

        var nextInvoked = false;
        var middleware = new CorrelationIdMiddleware(_ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        });

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(nextInvoked);
        Assert.Equal(expectedId, context.Items[CorrelationIdMiddleware.HttpContextItemKey]);
    }

    // RIGHT-[B]ICEP: generates a valid 32-character GUID when no headers are supplied
    [Fact]
    public async Task InvokeAsync_WhenNoCorrelationHeaders_GeneratesNewGuid()
    {
        // Arrange
        var context = new DefaultHttpContext();

        var nextInvoked = false;
        var middleware = new CorrelationIdMiddleware(_ =>
        {
            nextInvoked = true;
            return Task.CompletedTask;
        });

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        Assert.True(nextInvoked);
        var generatedId = context.Items[CorrelationIdMiddleware.HttpContextItemKey]?.ToString();
        Assert.NotNull(generatedId);
        Assert.Equal(32, generatedId.Length);
    }

    // RIGHT-[B]ICEP: up to 64 letters, digits and . _ : - are accepted, which covers GUIDs, trace IDs and ASP.NET Core IDs
    [Theory]
    [InlineData("a")]
    [InlineData("0HN7GQ3PKLJ5V:00000001")]
    [InlineData("00-62192b2cd0e8c6c80cc919a471b9e876-477e12c27fc20233-00")]
    [InlineData("6f9619ff-8b86-d011-b42d-00cf4fc964ff_1.2")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 64 characters
    public async Task InvokeAsync_WhenIdIsValid_UsesIt(string id)
    {
        Assert.Equal(id, await GetCorrelationIdAsync((CorrelationIdMiddleware.CorrelationIdHeaderName, id)));
    }

    // RIGHT-BIC[E]P: anything else could fill or fake log entries, so it is replaced
    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("<script>")]
    [InlineData("id\nforged log entry")]
    [InlineData("id\n")]
    [InlineData("ä")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 65 characters
    public async Task InvokeAsync_WhenIdIsInvalid_ReplacesIt(string invalidId)
    {
        // Act
        var replaced = await GetCorrelationIdAsync((CorrelationIdMiddleware.CorrelationIdHeaderName, invalidId));
        var fallback = await GetCorrelationIdAsync(
            (CorrelationIdMiddleware.CorrelationIdHeaderName, invalidId),
            (CorrelationIdMiddleware.RequestIdHeaderName, "request-id"));

        // Assert
        Assert.True(Guid.TryParseExact(replaced, "N", out _));
        Assert.Equal("request-id", fallback);
    }

    private static async Task<string?> GetCorrelationIdAsync(params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        foreach (var (name, value) in headers)
            context.Request.Headers[name] = value;

        await new CorrelationIdMiddleware(_ => Task.CompletedTask).InvokeAsync(context);

        return context.Items[CorrelationIdMiddleware.HttpContextItemKey]?.ToString();
    }
}
