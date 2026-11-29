namespace Elementum.Api.Exceptions;

internal static class ProblemDetailsServiceExtensions
{
    /// <summary>
    /// Writes the error response even if the client's Accept header does not allow JSON. <c>WriteAsync</c> would throw
    /// in this case, and the client would get a 500 instead of the real status.
    /// </summary>
    public static async Task WriteForAnyAcceptHeaderAsync(this IProblemDetailsService service, ProblemDetailsContext context)
    {
        if (await service.TryWriteAsync(context))
            return;

        await context.HttpContext.Response.WriteAsJsonAsync(
            context.ProblemDetails,
            options: null,
            contentType: "application/problem+json");
    }
}
