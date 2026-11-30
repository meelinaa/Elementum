using System.Text.RegularExpressions;
using Serilog.Context;

namespace Elementum.Api.Middleware;

/// <summary>
/// Adds a correlation ID to each request: reads from header (X-Correlation-Id or X-Request-Id) or generates one.
/// Puts it in <see cref="Microsoft.AspNetCore.Http.HttpContext.Items"/> and response header, and enriches Serilog logs for the request scope.
/// </summary>
/// <remarks>Creates the middleware with the next delegate in the pipeline.</remarks>
public partial class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string CorrelationIdHeaderName = "X-Correlation-Id";
    public const string RequestIdHeaderName = "X-Request-Id";
    public const string HttpContextItemKey = "CorrelationId";

    private readonly RequestDelegate _next = next;

    /// <summary>Resolves or generates the correlation ID, adds it to context and response header, and enriches Serilog for the request scope.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = GetValidId(context, CorrelationIdHeaderName)
            ?? GetValidId(context, RequestIdHeaderName)
            ?? Guid.NewGuid().ToString("N");

        context.Items[HttpContextItemKey] = correlationId;
        context.Response.OnStarting(() =>
        {
            if (!context.Response.Headers.ContainsKey(CorrelationIdHeaderName))
                context.Response.Headers.Append(CorrelationIdHeaderName, correlationId);
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("RequestPath", context.Request.Path.ToUriComponent()))
        using (LogContext.PushProperty("RequestMethod", context.Request.Method))
        {
            await _next(context);
        }
    }

    /// <summary>
    /// Every client can send this header, and its value ends up in the response and in the logs. So it is only used if
    /// it looks like an ID.
    /// </summary>
    private static string? GetValidId(HttpContext context, string headerName)
    {
        var value = context.Request.Headers[headerName].ToString();
        return ValidId().IsMatch(value) ? value : null;
    }

    // \z instead of $, because $ would also allow a line break at the end.
    [GeneratedRegex(@"^[A-Za-z0-9._:-]{1,64}\z")]
    private static partial Regex ValidId();
}
