using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Elementum.Api.OpenApi;

/// <summary>
/// Corrects the names of an enum that can be missing: .NET adds null to them and omits the type. The value that uses
/// the enum already says that it can be null.
/// </summary>
internal sealed class NullableEnumTransformer : IOpenApiSchemaTransformer
{
    /// <inheritdoc />
    public Task TransformAsync(
        OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) is { IsEnum: true } && schema.Enum is { } names)
        {
            schema.Type = JsonSchemaType.String;
            schema.Enum = [.. names.Where(name => name is not null)];
        }

        return Task.CompletedTask;
    }
}
