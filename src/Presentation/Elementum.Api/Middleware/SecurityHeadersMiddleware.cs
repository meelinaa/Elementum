using Microsoft.Net.Http.Headers;

namespace Elementum.Api.Middleware;

/// <summary>
/// Adds security headers to every response. They are set right before the response starts, because the exception
/// handler and the request timeouts clear all headers that were added earlier.
/// </summary>
public class SecurityHeadersMiddleware(RequestDelegate next)
{
    /// <summary>Strict default for JSON responses. An endpoint that needs more (the API docs) sets its own policy.</summary>
    public const string DefaultContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    private readonly RequestDelegate _next = next;

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.TryAdd(HeaderNames.ContentSecurityPolicy, DefaultContentSecurityPolicy);
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            return Task.CompletedTask;
        });

        return _next(context);
    }
}
