using System.Text.Json.Nodes;
using Elementum.Api.Filters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;

namespace Elementum.Api.OpenApi;

/// <summary>
/// Adds all responses that .NET does not know: <c>304 Not Modified</c> and the errors (RFC 9457). They match
/// <c>API-Endpoints.md</c>.
/// </summary>
internal sealed class ErrorResponsesOperationTransformer : IOpenApiOperationTransformer
{
    private const string ProblemJson = "application/problem+json";

    /// <summary>Only these endpoints need current data from the metals API. The others only use the database.</summary>
    private const string PathOfLivePrices = "api/v1/prices/";

    public async Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var path = context.Description.RelativePath ?? string.Empty;
        var problemSchema = await context.GetOrCreateSchemaAsync(typeof(ProblemDetails), cancellationToken: cancellationToken);
        var validationSchema = await context.GetOrCreateSchemaAsync(typeof(ValidationProblemDetails), cancellationToken: cancellationToken);

        if (context.Description.ActionDescriptor.FilterDescriptors.Any(filter => filter.Filter is ETagAttribute))
            AddResponse("304", "Nothing has changed since the response with the ETag in the If-None-Match header.");

        if (path.Contains("{symbol}", StringComparison.Ordinal))
        {
            AddProblem(
                "400",
                "Validation failed (symbol, currency, dates, or paging).",
                """
                {
                  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.1",
                  "title": "One or more validation errors occurred.",
                  "status": 400,
                  "instance": "/api/v1/history/XAU",
                  "errors": {
                    "Currency": ["Currency must be USD or EUR."]
                  }
                }
                """,
                validationSchema);

            AddProblem(
                "404",
                "There is no metal with this symbol.",
                """
                {
                  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.4",
                  "title": "Resource not found",
                  "status": 404,
                  "detail": "There is no metal with the symbol 'ABC'. Supported symbols: XAU, XAG, XPT, XPD.",
                  "instance": "GET /api/v1/prices/trading/ABC"
                }
                """);
        }

        AddProblem(
            "429",
            "IP rate limit exceeded.",
            """
            {
              "type": "https://tools.ietf.org/html/rfc9110#section-15.5.20",
              "title": "Too Many Requests",
              "status": 429,
              "detail": "Rate limit exceeded. Please try again later.",
              "instance": "GET /api/v1/prices/live"
            }
            """,
            hasRetryAfter: true);

        AddProblem(
            "500",
            "Unexpected error in the API, for example because the database is down.",
            """
            {
              "type": "https://tools.ietf.org/html/rfc7231#section-6.6.1",
              "title": "An error occurred",
              "status": 500,
              "instance": "GET /api/v1/history/XAU"
            }
            """);

        if (path.StartsWith(PathOfLivePrices, StringComparison.Ordinal))
        {
            AddProblem(
                "502",
                "The metals API failed or sent an empty, invalid, or implausible response.",
                """
                {
                  "type": "https://tools.ietf.org/html/rfc7231#section-6.6.3",
                  "title": "Upstream service error",
                  "status": 502,
                  "instance": "GET /api/v1/prices/live"
                }
                """);

            AddProblem(
                "503",
                "The metals API has failed several times in a row, so it gets a short break.",
                """
                {
                  "type": "https://tools.ietf.org/html/rfc7231#section-6.6.4",
                  "title": "Service unavailable",
                  "status": 503,
                  "instance": "GET /api/v1/prices/live"
                }
                """,
                hasRetryAfter: true);
        }

        AddProblem(
            "504",
            "The request took too long, for example because the metals API did not answer in time.",
            """
            {
              "type": "https://tools.ietf.org/html/rfc7231#section-6.6.5",
              "title": "Gateway timeout",
              "status": 504,
              "instance": "GET /api/v1/prices/live"
            }
            """,
            hasRetryAfter: true);

        void AddProblem(
            string statusCode, string description, string example, IOpenApiSchema? schema = null, bool hasRetryAfter = false)
        {
            var response = AddResponse(statusCode, description);
            response.Content = new Dictionary<string, IOpenApiMediaType>
            {
                [ProblemJson] = new OpenApiMediaType { Schema = schema ?? problemSchema, Example = JsonNode.Parse(example) }
            };

            if (hasRetryAfter)
            {
                response.Headers = new Dictionary<string, IOpenApiHeader>
                {
                    [HeaderNames.RetryAfter] = new OpenApiHeader
                    {
                        Description = "Seconds until the next request makes sense.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.Integer }
                    }
                };
            }
        }

        OpenApiResponse AddResponse(string statusCode, string description)
        {
            var response = new OpenApiResponse { Description = description };
            operation.Responses ??= [];
            operation.Responses[statusCode] = response;
            return response;
        }
    }
}
