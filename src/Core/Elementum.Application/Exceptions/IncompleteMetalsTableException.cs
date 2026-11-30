namespace Elementum.Application.Exceptions;

/// <summary>
/// Thrown when the database does not contain all metals, so some prices of a quote could not be saved.
/// </summary>
public sealed class IncompleteMetalsTableException : ApplicationException
{
    private IncompleteMetalsTableException(string message) : base(message) { }

    public static IncompleteMetalsTableException For(int actualPrices, int expectedPrices) =>
        new($"Only {actualPrices} of {expectedPrices} prices can be saved, because the metals table is incomplete.");
}
