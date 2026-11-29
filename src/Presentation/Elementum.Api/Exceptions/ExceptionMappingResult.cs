using Microsoft.AspNetCore.Mvc;

namespace Elementum.Api.Exceptions;

/// <summary>
/// HTTP status and RFC 9457 metadata derived from an unhandled exception.
/// </summary>
public sealed record ExceptionMappingResult(
    int StatusCode,
    string Title,
    string? TypeUri)
{
    /// <summary>
    /// Builds a ProblemDetails document with the mapped status, title, and type URI.
    /// </summary>
    public ProblemDetails ToProblemDetails(string? detail = null, string? instance = null) =>
        new()
        {
            Status = StatusCode,
            Title = Title,
            Type = TypeUri,
            Detail = detail,
            Instance = instance
        };
}

