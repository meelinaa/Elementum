namespace Elementum.Api.Hosting;

/// <summary>
/// Maps the OpenAPI document and the interactive API reference (Scalar).
/// </summary>
public static class ApiDocsEndpointExtensions
{
    /// <summary>
    /// Pinned version. When updating it, also update <see cref="ScalarScriptIntegrity"/>
    /// (SHA-384 of the file as Base64). Otherwise browsers refuse to run the script.
    /// </summary>
    public const string ScalarScriptUrl =
        "https://cdn.jsdelivr.net/npm/@scalar/api-reference@1.77.0/dist/browser/standalone.js";

    public const string ScalarScriptIntegrity =
        "sha384-+7ESN8b9Ljg46TCYKedZUlhF/wfZbOt78aV/DtoU3anEElh8Q2eXsyhQ9W5lAZD4";

    /// <summary>
    /// Replaces the strict default policy on this page only. Allowed are the one pinned script, the inline styles and
    /// fonts Scalar needs, and requests to this API ("Try it").
    /// </summary>
    public const string ScalarContentSecurityPolicy =
        "default-src 'none'; " +
        $"script-src {ScalarScriptUrl}; " +
        "style-src 'unsafe-inline'; " +
        "font-src https://fonts.scalar.com; " +
        "img-src 'self' data:; " +
        "connect-src 'self'; " +
        "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    private const string ScalarPage =
        $$"""
        <!doctype html>
        <html lang="en">
          <head>
            <title>Elementum Precious Metals API Reference</title>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <link rel="icon" type="image/svg+xml" href="data:image/svg+xml,<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'><text y='.9em' font-size='90'>🪙</text></svg>">
            <style>body { margin: 0; }</style>
          </head>
          <body>
            <!-- Hide features that need Scalar's servers (developer tools, web client, AI chat). Our policy blocks them. -->
            <script id="api-reference" data-url="/openapi/v1.json"
                    data-configuration='{ "theme": "purple", "showDeveloperTools": "never", "hideClientButton": true, "agent": { "disabled": true } }'></script>
            <script src="{{ScalarScriptUrl}}" integrity="{{ScalarScriptIntegrity}}" crossorigin="anonymous"></script>
          </body>
        </html>
        """;

    public static void MapElementumApiDocs(this WebApplication app)
    {
        app.MapOpenApi();

        app.MapGet("/scalar/v1", (HttpContext context) =>
        {
            context.Response.Headers.ContentSecurityPolicy = ScalarContentSecurityPolicy;
            return Results.Content(ScalarPage, "text/html");
        }).ExcludeFromDescription();

        app.MapGet("/docs", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
    }
}
