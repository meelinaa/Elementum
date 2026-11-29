using System.Text.Json;
using System.Text.RegularExpressions;
using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.IntegrationTests.Api;

/// <summary>
/// Compares the JSON examples in docs/api/API-Endpoints.md with the real responses. A renamed, new or removed field
/// is a change of the API contract, so it must not happen unnoticed and must be documented.
/// </summary>
public class ApiDocumentationTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public ApiDocumentationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // RIGHT-BI[C]EP: every example has exactly the fields of the real response, at every level
    [Theory]
    [InlineData("/api/v1/prices/live", "/api/v1/prices/live")]
    [InlineData("/api/v1/prices/trading/{symbol}?currency={currency}", "/api/v1/prices/trading/XAU?currency=EUR")]
    [InlineData("/api/v1/history/{symbol}", "/api/v1/history/XAU?currency=USD&take=1")]
    [InlineData("/api/v1/history/{symbol}/daily", "/api/v1/history/XAG/daily")]
    public async Task Example_HasSameFieldsAsResponse(string documentedPath, string requestPath)
    {
        // Arrange
        var client = _factory.CreateClient();
        AddCandle(metalId: 2);

        // Act
        using var example = JsonDocument.Parse(ReadExample(documentedPath));
        using var response = JsonDocument.Parse(await client.GetStringAsync(requestPath));

        // Assert
        Assert.Equal(GetFields(example.RootElement), GetFields(response.RootElement));
    }

    private void AddCandle(int metalId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();
        if (db.DailyPriceSummaries.Any())
            return;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.DailyPriceSummaries.Add(DailyPriceSummary.Create(metalId, "EUR", today, OhlcCandle.FromSinglePrice(1m)));
        db.SaveChanges();
    }

    /// <summary>Returns the first JSON block after the heading of the endpoint.</summary>
    private static string ReadExample(string path)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Elementum.slnx")))
            folder = folder.Parent ?? throw new DirectoryNotFoundException("Elementum.slnx was not found.");

        var documentation = File.ReadAllText(Path.Combine(folder.FullName, "docs", "api", "API-Endpoints.md"));
        var example = Regex.Match(
            documentation,
            $@"^### \d+\. GET `{Regex.Escape(path)}`\s*$.*?^```json\s*$(?<json>.*?)^```",
            RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(example.Success, $"There is no example for {path}.");
        return example.Groups["json"].Value;
    }

    /// <summary>Returns all field names with their path, e.g. "items[].symbol". Lists must not be empty.</summary>
    private static SortedSet<string> GetFields(JsonElement element, string path = "")
    {
        var fields = new SortedSet<string>(StringComparer.Ordinal);
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                fields.Add(path + property.Name);
                fields.UnionWith(GetFields(property.Value, $"{path}{property.Name}."));
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            Assert.NotEqual(0, element.GetArrayLength());
            fields.UnionWith(GetFields(element[0], $"{path.TrimEnd('.')}[]."));
        }

        return fields;
    }
}
