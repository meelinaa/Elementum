namespace Elementum.Domain.Exceptions;

/// <summary>
/// Thrown when a metal ID invariant is violated (e.g. non-positive ID).
/// </summary>
public sealed class InvalidMetalIdException : DomainException
{
    private InvalidMetalIdException(string message) : base(message) { }

    public static InvalidMetalIdException MustBePositive(int actualValue) =>
        new($"MetalId must be greater than zero, but was {actualValue}.");
}
