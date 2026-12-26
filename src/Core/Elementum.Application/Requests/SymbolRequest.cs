namespace Elementum.Application.Requests;

/// <summary>
/// Request parameter model for queries filtering by metal symbol.
/// </summary>
public record SymbolRequest
{
    /// <summary>XAU (gold), XAG (silver), XPT (platinum) or XPD (palladium), in upper or lower case.</summary>
    public string Symbol { get; init; } = string.Empty;

    public SymbolRequest() { }
    public SymbolRequest(string symbol) => Symbol = symbol;
}
