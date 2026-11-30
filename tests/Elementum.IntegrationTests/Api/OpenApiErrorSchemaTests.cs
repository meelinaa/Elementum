using System.Net;
using System.Text.Json;
using Elementum.IntegrationTests.Fixtures;

namespace Elementum.IntegrationTests.Api;

public class OpenApiErrorSchemaTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public OpenApiErrorSchemaTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    // [R]IGHT-BICEP: generated OpenAPI document describes 400/404/429 ProblemDetails the same way API-Endpoints.md does
    [Fact]
    public async Task OpenApiDocument_IncludesProblemDetailsErrorResponses()
    {
        var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        var live = Operation(paths, "/api/v1/prices/live", "get");
        AssertStatus(live, "429", "rate limit");
        Assert.False(live.GetProperty("responses").TryGetProperty("400", out _));
        Assert.False(live.GetProperty("responses").TryGetProperty("404", out _));

        string[] pathsWithSymbol =
        [
            "/api/v1/prices/trading/{symbol}",
            "/api/v1/prices/live/trading/{symbol}",
            "/api/v1/history/{symbol}",
            "/api/v1/history/{symbol}/daily"
        ];
        Assert.Equal(pathsWithSymbol.Append("/api/v1/prices/live").Order(), paths.EnumerateObject().Select(p => p.Name).Order());
        Assert.All(pathsWithSymbol, path =>
        {
            var operation = Operation(paths, path, "get");
            AssertStatus(operation, "400", "validation");
            AssertStatus(operation, "404", "symbol");
            AssertStatus(operation, "429", "rate limit");
            Assert.Contains("rfc7231#section-6.5.1", ExampleJson(operation, "400"), StringComparison.Ordinal);
            Assert.Contains("rfc7231#section-6.5.4", ExampleJson(operation, "404"), StringComparison.Ordinal);
            Assert.Contains("rfc9110#section-15.5.20", ExampleJson(operation, "429"), StringComparison.Ordinal);
        });
    }

    // [R]IGHT-BICEP: the document has a real title instead of the project name. Its format stays OpenAPI 3.1, because
    // many tools cannot read a newer one yet
    [Fact]
    public async Task OpenApiDocument_HasFormatTitleVersionAndDescription()
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));
        var info = document.RootElement.GetProperty("info");

        Assert.StartsWith("3.1.", document.RootElement.GetProperty("openapi").GetString());
        Assert.Equal("Elementum Precious Metals API", info.GetProperty("title").GetString());
        Assert.Equal("v1", info.GetProperty("version").GetString());
        Assert.StartsWith("Live prices, trading indicators and price history", info.GetProperty("description").GetString());
    }

    // [R]IGHT-BICEP: every endpoint, parameter and value is described. The texts come from the comments in the code.
    // This also finds parameters that are only internal helpers
    [Fact]
    public async Task OpenApiDocument_DescribesEndpointsParametersAndValues()
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));
        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject(), (path, operation) => (path.Name, Operation: operation.Value))
            .ToList();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas").EnumerateObject()
            .Where(schema => schema.Name.EndsWith("Dto", StringComparison.Ordinal))
            .ToList();

        var missing = new List<string>();
        foreach (var (path, operation) in operations)
        {
            Check($"{path} summary", operation, "summary");
            Check(path, operation);
            if (operation.TryGetProperty("parameters", out var parameters))
            {
                foreach (var parameter in parameters.EnumerateArray())
                    Check($"{path} {parameter.GetProperty("name").GetString()}", parameter);
            }
        }

        foreach (var schema in schemas)
        {
            Check(schema.Name, schema.Value);
            foreach (var property in schema.Value.GetProperty("properties").EnumerateObject())
                Check($"{schema.Name}.{property.Name}", property.Value);
        }

        // A value that only refers to another schema is described there
        missing.Remove("PriceHistoryDto.metal");

        Assert.Equal((5, 8), (operations.Count, schemas.Count));
        Assert.Empty(missing);

        void Check(string name, JsonElement element, string field = "description")
        {
            if (!element.TryGetProperty(field, out var text) || string.IsNullOrWhiteSpace(text.GetString()))
                missing.Add(name);
        }
    }

    // RIGHT-BI[C]EP: the name of a path parameter must be exactly the same as in the path, or tools cannot use it. The
    // other names are the same as in the documentation
    [Fact]
    public async Task OpenApiDocument_ParameterNamesMatchPathAndDocumentation()
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));

        var parameters =
            from path in document.RootElement.GetProperty("paths").EnumerateObject()
            from operation in path.Value.EnumerateObject()
            where operation.Value.TryGetProperty("parameters", out _)
            let names = operation.Value.GetProperty("parameters").EnumerateArray()
                .Select(parameter => parameter.GetProperty("name").GetString())
            select $"{path.Name}: {string.Join(", ", names)}";

        Assert.Equal(
            [
                "/api/v1/history/{symbol}/daily: symbol, currency, from, to",
                "/api/v1/history/{symbol}: symbol, currency, from, to, skip, take",
                "/api/v1/prices/live/trading/{symbol}: symbol, currency",
                "/api/v1/prices/trading/{symbol}: symbol, currency"
            ],
            parameters.Order(StringComparer.Ordinal));
    }

    // RIGHT-[B]ICEP: all values are always set, except the links of the first and the last page, and the metal of a tick
    [Fact]
    public async Task OpenApiDocument_OnlyOptionalValuesAreNullable()
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));

        var nullable =
            from schema in document.RootElement.GetProperty("components").GetProperty("schemas").EnumerateObject()
            where schema.Name.EndsWith("Dto", StringComparison.Ordinal)
            from property in schema.Value.GetProperty("properties").EnumerateObject()
            where property.Value.GetRawText().Contains("\"null\"", StringComparison.Ordinal)
            select $"{schema.Name}.{property.Name}";

        Assert.Equal(
            ["PriceHistoryDto.metal", "PriceHistoryPageDto.nextPageUrl", "PriceHistoryPageDto.prevPageUrl"],
            nullable.Order());
    }

    private static JsonElement Operation(JsonElement paths, string path, string method)
    {
        Assert.True(paths.TryGetProperty(path, out var item), $"OpenAPI paths missing '{path}'.");
        Assert.True(item.TryGetProperty(method, out var operation), $"OpenAPI missing {method.ToUpperInvariant()} {path}.");
        return operation;
    }

    private static void AssertStatus(JsonElement operation, string status, string descriptionFragment)
    {
        var responses = operation.GetProperty("responses");
        Assert.True(responses.TryGetProperty(status, out var response), $"Missing {status} response.");
        var description = response.GetProperty("description").GetString() ?? string.Empty;
        Assert.Contains(descriptionFragment, description, StringComparison.OrdinalIgnoreCase);
        Assert.True(
            response.GetProperty("content").TryGetProperty("application/problem+json", out var media),
            $"{status} must be documented as application/problem+json.");
        Assert.True(media.TryGetProperty("schema", out _), $"{status} must include a schema.");
        Assert.True(media.TryGetProperty("example", out _), $"{status} must include an example payload.");
    }

    private static string ExampleJson(JsonElement operation, string status)
    {
        var example = operation
            .GetProperty("responses")
            .GetProperty(status)
            .GetProperty("content")
            .GetProperty("application/problem+json")
            .GetProperty("example");
        return example.GetRawText();
    }
}
