using System.Globalization;
using System.Net;
using System.Text.Json;
using Elementum.Api.Exceptions;
using Elementum.Application.Exceptions;
using Elementum.IntegrationTests.Fixtures;
using Polly.CircuitBreaker;

namespace Elementum.IntegrationTests.Api;

public class OpenApiErrorSchemaTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public OpenApiErrorSchemaTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    // [R]IGHT-BICEP: every endpoint lists exactly the responses that it can return. Before, 304, 500, 502, 503 and 504
    // were missing
    [Theory]
    [InlineData("/api/v1/prices/live", "200, 304, 429, 500, 502, 503, 504")]
    [InlineData("/api/v1/prices/trading/{symbol}", "200, 304, 400, 404, 429, 500, 502, 503, 504")]
    [InlineData("/api/v1/prices/live/trading/{symbol}", "200, 304, 400, 404, 429, 500, 502, 503, 504")]
    [InlineData("/api/v1/history/{symbol}", "200, 400, 404, 429, 500, 504")]
    [InlineData("/api/v1/history/{symbol}/daily", "200, 304, 400, 404, 429, 500, 504")]
    public async Task OpenApiDocument_ListsAllResponses(string path, string expectedStatuses)
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));
        var responses = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("responses")
            .EnumerateObject()
            .ToList();

        Assert.Equal(expectedStatuses, string.Join(", ", responses.Select(response => response.Name).Order()));
        Assert.All(responses, response => Assert.NotEmpty(response.Value.GetProperty("description").GetString()!));
        Assert.All(responses.Where(response => response.Name is "429" or "503" or "504"), response =>
            Assert.Equal("integer", response.Value.GetProperty("headers").GetProperty("Retry-After").GetProperty("schema").GetProperty("type").GetString()));

        // All other answers are always JSON. Before, text/plain was the first type in the list
        var success = responses.Single(response => response.Name == "200").Value.GetProperty("content");
        Assert.Equal(["application/json"], success.EnumerateObject().Select(type => type.Name));

        // Every error has the same format and an example with its own status
        Assert.All(responses.Where(response => response.Name is not ("200" or "304")), response =>
        {
            var content = response.Value.GetProperty("content").GetProperty("application/problem+json");
            Assert.True(content.TryGetProperty("schema", out _));
            Assert.Equal(response.Name, content.GetProperty("example").GetProperty("status").GetRawText());
        });
    }

    // RIGHT-BI[C]EP: the real answers also have this type, even if a client prefers another one
    [Theory]
    [InlineData("/api/v1/prices/live", "text/plain")]
    [InlineData("/api/v1/history/XAU", "text/plain")]
    [InlineData("/api/v1/history/XAU", "text/json")]
    public async Task Answer_IsAlwaysJson(string path, string preferredType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Accept", preferredType);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }

    // RIGHT-BI[C]EP: the examples have the same title and type as the real errors
    [Theory]
    [InlineData("404", "/api/v1/history/ABC")]
    [InlineData("400", "/api/v1/history/XAU?currency=GBP")]
    public async Task OpenApiDocument_ExamplesMatchRealResponses(string status, string request)
    {
        using var real = JsonDocument.Parse(await (await _client.GetAsync(request)).Content.ReadAsStringAsync());

        Assert.Equal(GetTitleAndType(real.RootElement), GetTitleAndType(await GetExampleAsync(status)));
    }

    public static TheoryData<string, Exception> ServerErrors => new()
    {
        { "500", new InvalidOperationException() },
        { "502", ExternalApiException.InvalidPayload() },
        { "503", new BrokenCircuitException() },
        { "504", new TimeoutException() }
    };

    // RIGHT-BI[C]EP: the same for the errors that cannot be caused with a request
    [Theory]
    [MemberData(nameof(ServerErrors), DisableDiscoveryEnumeration = true)]
    public async Task OpenApiDocument_ExamplesMatchServerErrors(string status, Exception exception)
    {
        var expected = ExceptionStatusMapper.Map(exception);

        Assert.Equal(status, expected.StatusCode.ToString(CultureInfo.InvariantCulture));
        Assert.Equal((expected.Title, expected.TypeUri), GetTitleAndType(await GetExampleAsync(status)));
    }

    private async Task<JsonElement> GetExampleAsync(string status)
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));
        return document.RootElement.GetProperty("paths").GetProperty("/api/v1/prices/trading/{symbol}").GetProperty("get")
            .GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/problem+json")
            .GetProperty("example").Clone();
    }

    private static (string?, string?) GetTitleAndType(JsonElement problem) =>
        (problem.GetProperty("title").GetString(), problem.GetProperty("type").GetString());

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
        var schemas = GetResponseSchemas(document);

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

        // Values that only refer to another schema are described there, or the other way round
        Assert.Contains("bullish (higher)", GetProperty(document, "TradingPriceDto", "status").GetRawText());
        missing.RemoveAll(name => name is "PriceHistoryDto.metal" or "TradingPriceDto.status");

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

    // RIGHT-[B]ICEP: these values can be null: those that need saved prices, the links of the first and the last page,
    // and the metal of a tick
    [Fact]
    public async Task OpenApiDocument_OnlyOptionalValuesAreNullable()
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));

        var nullable =
            from schema in GetResponseSchemas(document)
            from property in schema.Value.GetProperty("properties").EnumerateObject()
            where property.Value.GetRawText().Contains("\"null\"", StringComparison.Ordinal)
            group property.Name by schema.Name into names
            orderby names.Key
            select $"{names.Key}: {string.Join(", ", names.Order())}";

        Assert.Equal(
            [
                "LiveMetalPriceDto: changePercentEur, changePercentUsd, highPriceEur, highPriceUsd, lowPriceEur, "
                    + "lowPriceUsd, openPriceEur, openPriceUsd, prevCloseEur, prevCloseUsd",
                "PriceHistoryDto: metal",
                "PriceHistoryPageDto: nextPageUrl, prevPageUrl",
                "TradingPriceDto: change, changePercent, differencePrevClose, highPrice, lowPrice, openPrice, "
                    + "prevClosePrice, status, volatilityPercent, volatilityRange"
            ],
            nullable);
    }

    // RIGHT-BI[C]EP: the types are the same as in the responses. By default, .NET says that every number can also be a
    // string, and adds null to the names of the status
    [Fact]
    public async Task OpenApiDocument_HasExactTypes()
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/openapi/v1.json"));

        var numbersAsText =
            from schema in GetResponseSchemas(document)
            from property in schema.Value.GetProperty("properties").EnumerateObject()
            let types = GetTypes(property.Value)
            where types.Contains("string") && (types.Contains("number") || types.Contains("integer"))
            select $"{schema.Name}.{property.Name}";
        var status = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("MarketStatusDto");

        Assert.Empty(numbersAsText);
        Assert.Equal(["null", "number"], GetTypes(GetProperty(document, "TradingPriceDto", "openPrice")).Order());
        Assert.Equal(["string"], GetTypes(status));
        Assert.Equal(
            ["bearish", "unchanged", "bullish"], status.GetProperty("enum").EnumerateArray().Select(name => name.GetString()));
    }

    /// <summary>Returns the schemas of all responses, without the names of the status.</summary>
    private static List<JsonProperty> GetResponseSchemas(JsonDocument document) =>
        [.. document.RootElement.GetProperty("components").GetProperty("schemas").EnumerateObject()
            .Where(schema => schema.Name.EndsWith("Dto", StringComparison.Ordinal) && schema.Name != "MarketStatusDto")];

    private static JsonElement GetProperty(JsonDocument document, string schema, string property) =>
        document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schema)
            .GetProperty("properties").GetProperty(property);

    /// <summary>Returns the types of a value: a single name, a list of names, or none if it refers to another schema.</summary>
    private static string[] GetTypes(JsonElement value) =>
        !value.TryGetProperty("type", out var type) ? []
        : type.ValueKind == JsonValueKind.Array ? [.. type.EnumerateArray().Select(name => name.GetString()!)]
        : [type.GetString()!];
}
