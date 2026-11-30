using Elementum.Domain.Exceptions;

namespace Elementum.Domain.Constants;

/// <summary>
/// All supported metals. This is the only place that defines their IDs, symbols, names and plausible prices.
/// </summary>
public static class MetalCatalog
{
    /// <summary>A supported metal.</summary>
    /// <param name="Id">Primary key in the <c>metals</c> table.</param>
    /// <param name="Symbol">Symbol, e.g. XAU.</param>
    /// <param name="Name">English name, e.g. Gold.</param>
    /// <param name="MinPrice">Lowest plausible price per troy ounce, in every currency.</param>
    /// <param name="MaxPrice">Highest plausible price per troy ounce, in every currency.</param>
    public sealed record Entry(int Id, string Symbol, string Name, decimal MinPrice, decimal MaxPrice);

    public static IReadOnlyList<Entry> All { get; } =
    [
        new(1, DomainConstants.Symbols.Gold, "Gold", MinPrice: 100m, MaxPrice: 20_000m),
        new(2, DomainConstants.Symbols.Silver, "Silver", MinPrice: 1m, MaxPrice: 1_000m),
        new(3, DomainConstants.Symbols.Platinum, "Platinum", MinPrice: 50m, MaxPrice: 10_000m),
        new(4, DomainConstants.Symbols.Palladium, "Palladium", MinPrice: 50m, MaxPrice: 10_000m)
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
