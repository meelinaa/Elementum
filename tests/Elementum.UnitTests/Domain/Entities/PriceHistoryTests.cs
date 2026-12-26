using Elementum.Domain.Entities;
using Elementum.Domain.Exceptions;

namespace Elementum.UnitTests.Domain.Entities;

public class PriceHistoryTests
{
    private static readonly DateOnly Day = new(2026, 8, 17);

    // [R]IGHT-BICEP: every value ends up in the right field, and the currency is normalized
    [Fact]
    public void Create_WithValidParameters_SetsAllValues()
    {
        // Arrange
        var metal = new Metal { Id = 1, Symbol = "XAU", Name = "Gold" };

        // Act
        var tick = PriceHistory.Create(
            metalId: 1,
            currency: " usd ",
            entryDate: Day,
            price: 2500.50m,
            symbol: "XAUUSD",
            referenceTimestamp: 1786975085,
            metal: metal);

        // Assert
        Assert.Equal((1, "USD", Day, 2500.50m), (tick.MetalId, tick.Currency, tick.EntryDate, tick.Price));
        Assert.Equal(("XAUUSD", 1786975085L), (tick.Symbol, tick.ReferenceTimestamp));
        Assert.Same(metal, tick.Metal);
    }

    // RIGHT-BIC[E]P: Verifies that non-positive Metal ID throws InvalidMetalIdException
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithInvalidMetalId_ThrowsInvalidMetalIdException(int invalidMetalId)
    {
        Assert.Throws<InvalidMetalIdException>(() => PriceHistory.Create(invalidMetalId, "USD", Day, 2000m));
    }

    // Attributes cannot contain decimals, and doubles like 43.74485 are not exact.
    public static TheoryData<decimal, decimal> RoundedPrices => new()
    {
        { 43.7448m, 43.7448m },
        { 43.74484m, 43.7448m },
        { 43.74485m, 43.7449m }, // By default, .NET would round to the even digit: 43.7448
        { 0.00005m, 0.0001m } // Not 0
    };

    // RIGHT-BI[C]EP: MySQL also rounds to four decimals, and half values up
    [Theory]
    [MemberData(nameof(RoundedPrices))]
    public void Create_RoundsThePriceLikeTheDatabase(decimal price, decimal expectedPrice)
    {
        Assert.Equal(expectedPrice, PriceHistory.Create(1, "USD", Day, price).Price);
    }

    // RIGHT-[B]ICEP: a price that is rounded to 0 is not valid, either
    [Fact]
    public void Create_WhenRoundedPriceIsZero_Throws()
    {
        Assert.Throws<InvalidPriceException>(() => PriceHistory.Create(1, "USD", Day, 0.00004m));
    }

    // RIGHT-[B]ICEP: 0.0001 is the lowest valid price, 0 and negative ones are not valid
    [Theory]
    [InlineData(0)]
    [InlineData(-0.0001)]
    [InlineData(-100)]
    public void Create_WithNonPositivePrice_ThrowsInvalidPriceException(decimal invalidPrice)
    {
        Assert.Throws<InvalidPriceException>(() => PriceHistory.Create(1, "USD", Day, invalidPrice));
        Assert.Equal(0.0001m, PriceHistory.Create(1, "USD", Day, 0.0001m).Price);
    }

    // RIGHT-BIC[E]P: only EUR and USD are supported, and the currency is required
    [Theory]
    [InlineData("CHF")]
    [InlineData("GBP")]
    [InlineData("XYZ")]
    [InlineData("")]
    [InlineData(null)]
    public void Create_WithInvalidCurrency_ThrowsDomainException(string? invalidCurrency)
    {
        Assert.ThrowsAny<DomainException>(() => PriceHistory.Create(1, invalidCurrency!, Day, 2000m));
    }

    // [R]IGHT-BICEP: an update only changes the price
    [Fact]
    public void UpdatePrice_ChangesOnlyThePrice()
    {
        // Arrange
        var tick = PriceHistory.Create(1, "EUR", Day, 2000m, "XAUEUR", referenceTimestamp: 1786975085);

        // Act
        tick.UpdatePrice(2100.25m);

        // Assert
        Assert.Equal(2100.25m, tick.Price);
        Assert.Equal(
            (1, "EUR", Day, "XAUEUR", 1786975085L),
            (tick.MetalId, tick.Currency, tick.EntryDate, tick.Symbol, tick.ReferenceTimestamp));
    }

    // RIGHT-BIC[E]P: an invalid update is rejected, and the old price stays
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void UpdatePrice_WithNonPositivePrice_ThrowsAndKeepsOldPrice(decimal invalidPrice)
    {
        // Arrange
        var tick = PriceHistory.Create(1, "EUR", Day, 2000m);

        // Act & Assert
        Assert.Throws<InvalidPriceException>(() => tick.UpdatePrice(invalidPrice));
        Assert.Equal(2000m, tick.Price);
    }
}
