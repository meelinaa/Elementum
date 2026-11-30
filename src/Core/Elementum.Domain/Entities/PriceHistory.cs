using Elementum.Domain.Exceptions;

namespace Elementum.Domain.Entities;

/// <summary>
/// Domain entity and aggregate root for one price tick: the price of a metal in one currency at the time of the quote.
/// Encapsulates invariants to prevent invalid price states.
/// </summary>
public class PriceHistory
{
    /// <summary>Number of decimals of all saved prices.</summary>
    public const int PriceDecimals = 4;

    public int Id { get; private set; }
    public int MetalId { get; private set; }
    public string Currency { get; private set; } = null!;
    public string Symbol { get; private set; } = null!;
    public long ReferenceTimestamp { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public decimal Price { get; private set; }

    public Metal? Metal { get; private set; }

    private PriceHistory() { }

    /// <summary>
    /// Factory method to create a validated <see cref="PriceHistory"/> instance.
    /// </summary>
    public static PriceHistory Create(
        int metalId,
        string currency,
        DateOnly entryDate,
        decimal price,
        string symbol = "",
        long referenceTimestamp = 0,
        Metal? metal = null)
    {
        DomainThrowHelper.ThrowIfInvalidMetalId(metalId);

        var tick = new PriceHistory
        {
            MetalId = metalId,
            Currency = ValueObjects.Currency.FromCode(currency).Code,
            EntryDate = entryDate,
            Symbol = symbol,
            ReferenceTimestamp = referenceTimestamp,
            Metal = metal
        };
        tick.UpdatePrice(price);
        return tick;
    }

    /// <summary>
    /// Changes the price, e.g. when the same quote is saved again with a corrected price. The price is rounded like in
    /// the database. Otherwise, the same price would look like a new one the next time.
    /// </summary>
    public void UpdatePrice(decimal price)
    {
        var roundedPrice = Math.Round(price, PriceDecimals, MidpointRounding.AwayFromZero);
        DomainThrowHelper.ThrowIfNegativeOrZero(roundedPrice, nameof(price));

        Price = roundedPrice;
    }
}
