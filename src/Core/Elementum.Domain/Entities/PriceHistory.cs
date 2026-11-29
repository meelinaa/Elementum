using Elementum.Domain.Exceptions;

namespace Elementum.Domain.Entities;

/// <summary>
/// Domain entity and aggregate root for one price tick: the price of a metal in one currency at the time of the quote.
/// Encapsulates invariants to prevent invalid price states.
/// </summary>
public class PriceHistory
{
    public int Id { get; private set; }
    public int MetalId { get; private set; }
    public string Currency { get; private set; } = "USD";
    public string Symbol { get; private set; } = string.Empty;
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
        DomainThrowHelper.ThrowIfNegativeOrZero(metalId, nameof(metalId));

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
    /// Changes the price, e.g. when the same quote is saved again with a corrected price.
    /// </summary>
    public void UpdatePrice(decimal price)
    {
        DomainThrowHelper.ThrowIfNegativeOrZero(price, nameof(price));

        Price = price;
    }
}
