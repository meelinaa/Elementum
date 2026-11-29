using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Elementum.Api.Filters;

/// <summary>
/// Adds an ETag that is calculated from the content, so every change results in a new ETag. All API instances calculate
/// the same one. If the client already has this content (<c>If-None-Match</c>), the response is 304 without a body.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ETagAttribute : ResultFilterAttribute
{
    /// <summary>16 bytes of the hash are enough to tell different contents apart.</summary>
    private const int HashLength = 16;

    public override void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not ObjectResult { StatusCode: StatusCodes.Status200OK, Value: { } value })
            return;

        var options = context.HttpContext.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value;
        var content = JsonSerializer.SerializeToUtf8Bytes(value, options.JsonSerializerOptions);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content).AsSpan(0, HashLength));

        // This result type also handles If-None-Match.
        context.Result = new FileContentResult(content, "application/json; charset=utf-8")
        {
            // Weak, because a proxy may compress the content.
            EntityTag = new EntityTagHeaderValue($"\"{hash}\"", isWeak: true)
        };
    }
}
