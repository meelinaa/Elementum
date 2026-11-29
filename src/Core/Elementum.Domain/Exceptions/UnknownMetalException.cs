using Elementum.Domain.Constants;

namespace Elementum.Domain.Exceptions;

/// <summary>
/// Thrown when a symbol does not belong to a metal in the <see cref="MetalCatalog"/>.
/// </summary>
public sealed class UnknownMetalException : DomainException
{
    private UnknownMetalException(string message) : base(message) { }

    public static UnknownMetalException ForSymbol(string? symbol) =>
        new($"There is no metal with the symbol '{symbol}'. " +
            $"Supported symbols: {string.Join(", ", MetalCatalog.All.Select(metal => metal.Symbol))}.");
}
