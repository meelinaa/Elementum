using Elementum.Domain.Exceptions;

namespace Elementum.Domain.Constants;

/// <summary>
/// All supported metals. This is the only place that defines their IDs, symbols and names.
/// </summary>
public static class MetalCatalog
{
    /// <summary>A supported metal. The ID is its primary key in the <c>metals</c> table.</summary>
    public sealed record Entry(int Id, string Symbol, string Name);

    public static IReadOnlyList<Entry> All { get; } =
    [
        new(1, DomainConstants.Symbols.Gold, "Gold"),
        new(2, DomainConstants.Symbols.Silver, "Silver"),
        new(3, DomainConstants.Symbols.Platinum, "Platinum"),
        new(4, DomainConstants.Symbols.Palladium, "Palladium")
    ];

    /// <summary>Returns the metal with this symbol, ignoring case and surrounding spaces.</summary>
    /// <exception cref="UnknownMetalException">There is no such metal.</exception>
    public static Entry Get(string? symbol)
    {
        var normalized = symbol?.Trim();
        return All.FirstOrDefault(metal => string.Equals(metal.Symbol, normalized, StringComparison.OrdinalIgnoreCase))
            ?? throw UnknownMetalException.ForSymbol(normalized);
    }
}
