using System.Text.Json;
using Elementum.Api.Middleware;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Serilog;
using Serilog.Events;

namespace Elementum.Api.Hosting;

/// <summary>
/// Configures the HTTP request pipeline: forwarded headers, correlation IDs, timeouts, logging, exception handling, CORS, rate limiting, and health endpoints.
/// </summary>
public static class ApiApplicationPipelineExtensions
{
    private static readonly JsonSerializerOptions HealthResponseOptions = new() { WriteIndented = true };

    /// <summary>
    /// Registers middleware and endpoints for the Elementum REST API. Order matters (first registered = outermost for incoming requests).
    /// </summary>
    public static void UseElementumApiPipeline(this WebApplication app)
    {
        // Honor X-Forwarded-For / X-Forwarded-Proto from the TLS-terminating reverse proxy.
        app.UseForwardedHeaders();

        // Propagate or generate X-Correlation-ID for distributed tracing in logs.
        app.UseMiddleware<CorrelationIdMiddleware>();

        // One-line HTTP request logs with optional CorrelationId enrichment.
        app.UseSerilogRequestLogging(options =>
        {
            // The host logger has the configured levels and sinks; the static logger is only for startup.
            options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
            // Probes run every few seconds. Only log them if they fail.
            options.GetLevel = (httpContext, _, exception) =>
                exception is not null || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
                    ? LogEventLevel.Error
                    : httpContext.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Debug : LogEventLevel.Information;
            options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
            // By default, Serilog logs the decoded path. With a line break in it (%0A), a client could add fake entries.
            options.GetMessageTemplateProperties = (httpContext, _, elapsedMilliseconds, statusCode) =>
            [
                new LogEventProperty("RequestMethod", new ScalarValue(httpContext.Request.Method)),
                new LogEventProperty("RequestPath", new ScalarValue(httpContext.Request.Path.ToUriComponent())),
                new LogEventProperty("StatusCode", new ScalarValue(statusCode)),
                new LogEventProperty("Elapsed", new ScalarValue(elapsedMilliseconds))
            ];
            options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            {
                var correlationId = httpContext.Items[CorrelationIdMiddleware.HttpContextItemKey]?.ToString();
                if (!string.IsNullOrEmpty(correlationId))
                    diagnosticContext.Set("CorrelationId", correlationId);
            };
        });

        // Security headers for every response, including error and timeout responses.
        app.UseMiddleware<SecurityHeadersMiddleware>();

        // Map unhandled exceptions to ProblemDetails via registered IExceptionHandler.
        app.UseExceptionHandler();

        // Enforce request timeout policies registered in DI. This must stay inside the exception handler:
        // the other way round, the handler mistakes the timeout for a client abort and answers 499 instead of 504.
        app.UseRequestTimeouts();

        // API reference for visitors: on in Development, elsewhere only if the setting below is true.
        if (app.Configuration.GetValue("ApiDocs:Enabled", app.Environment.IsDevelopment()))
            app.MapElementumApiDocs();

        if (app.Environment.IsDevelopment())
        {
            // Permissive CORS for local frontend tooling; production uses FrontendPolicy below.
            app.UseCors(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
        }
        else
        {
            app.UseHsts();
            app.UseCors("FrontendPolicy");
            // TLS terminates at the reverse proxy (Compose Caddy / load balancer). Do not redirect
            // HTTP→HTTPS inside the container — that would loop or fail on the internal HTTP port.
            var httpsTerminatesAtProxy = app.Configuration.GetValue("ReverseProxy:TerminateHttps", false);
            if (!httpsTerminatesAtProxy)
                app.UseHttpsRedirection();
        }

        // Apply global IP-based rate limiting (the abuse control for this public read API; there is no auth).
        app.UseRateLimiter();

        // Return a small HTML or plain body for 404/405 etc. instead of an empty response body.
        app.UseStatusCodePages();

        // Health probes are exempt from rate limiting: a client that used up its limit must not make
        // a healthy instance look dead. They are also not part of the request metrics, because they would
        // hide slow and failed requests of real clients.

        // Liveness: always 200 (no DB check) — used by orchestrators that only need process-up.
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false
        }).DisableRateLimiting().DisableHttpMetrics();

        // Readiness: runs checks tagged "ready" (database).
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = async (context, report) =>
            {
                context.Response.ContentType = "application/json";
                var response = new
                {
                    Status = report.Status.ToString(),
                    Checks = report.Entries.Select(e => new
                    {
                        Component = e.Key,
                        Status = e.Value.Status.ToString(),
                        e.Value.Description
                    }),
                    Duration = report.TotalDuration
                };
                await context.Response.WriteAsync(JsonSerializer.Serialize(response, HealthResponseOptions));
            }
        }).DisableRateLimiting().DisableHttpMetrics();

        app.MapControllers();
    }
}
