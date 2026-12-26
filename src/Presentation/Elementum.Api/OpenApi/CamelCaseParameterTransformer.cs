using System.Text.Json;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Elementum.Api.OpenApi;

/// <summary>
/// Writes the names of parameters like the rest of the API, e.g. "symbol" instead of the property name "Symbol".
/// Otherwise, the path parameter would not match "{symbol}" in the path, so tools could not use it.
/// </summary>
internal sealed class CamelCaseParameterTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
            parameter.Name = JsonNamingPolicy.CamelCase.ConvertName(parameter.Name!);

        return Task.CompletedTask;
    }
}
