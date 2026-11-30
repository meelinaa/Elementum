using Elementum.Application.Mapping;
using Elementum.Application.Models;
using Elementum.Domain.Entities;

namespace Elementum.UnitTests.Application.Mapping;

public class PriceHistoryMapperTests
{
    private static readonly MarketQuote Quote = TestQuote.Create(DateTimeOffset.FromUnixTimeSeconds(1786975085));

    // [R]IGHT-BICEP: Verifies that Metal entity correctly maps to MetalDto
    [Fact]
    public void ToDto_MapsMetalCorrectly()
    {
        // Arrange
        var entity = new Metal { Id = 1, Symbol = "XAU", Name = "Gold" };

        // Act
        var dto = entity.ToDto();

        // Assert
        Assert.Equal(1, dto.Id);
        Assert.Equal("XAU", dto.Symbol);
        Assert.Equal("Gold", dto.Name);
    }

    // [R]IGHT-BICEP: Verifies that PriceHistory entity maps to PriceHistoryDto with normalized properties
    [Fact]
    public void ToPriceHistoryDto_MapsPriceHistoryCorrectly()
    {
        // Arrange
        var metal = new Metal { Id = 1, Symbol = "XAU", Name = "Gold" };
        var entity = PriceHistory.Create(
            metalId: 1,
            currency: "USD",
            entryDate: new DateOnly(2026, 8, 17),
            price: 2500.50m,
            symbol: "XAU",
            referenceTimestamp: 1723900000L,
            metal: metal);

        // Act
        var dto = entity.ToPriceHistoryDto();

        // Assert
        Assert.Equal(entity.Id, dto.Id);
        Assert.Equal(1, dto.MetalId);
        Assert.Equal("USD", dto.Currency);
        Assert.Equal(1723900000L, dto.ReferenceTimestamp);
        Assert.Equal(2500.50m, dto.Price);
        Assert.NotNull(dto.Metal);
        Assert.Equal("Gold", dto.Metal.Name);
    }

    // [R]IGHT-BICEP: A quote becomes one tick per metal and currency. All ticks share the day and time of the quote
    [Fact]
    public void ToPriceHistoryEntities_CreatesOneTickPerMetalAndCurrency()
    {
        // Arrange
        var metalIds = new Dictionary<string, int> { ["XAU"] = 1, ["XAG"] = 2, ["XPT"] = 3, ["XPD"] = 4 };

        // Act
        var ticks = Quote.ToPriceHistoryEntities(metalIds);

        // Assert
        Assert.Equal(
            [
                (1, "USD", "XAUUSD", 2420m), (1, "EUR", "XAUEUR", 2200m),
                (2, "USD", "XAGUSD", 33m), (2, "EUR", "XAGEUR", 30m),
                (3, "USD", "XPTUSD", 990m), (3, "EUR", "XPTEUR", 900m),
                (4, "USD", "XPDUSD", 1100m), (4, "EUR", "XPDEUR", 1000m)
            ],
            ticks.Select(t => (t.MetalId, t.Currency, t.Symbol, t.Price)));
        Assert.All(ticks, t => Assert.Equal((Quote.TradingDay, Quote.Timestamp), (t.EntryDate, t.ReferenceTimestamp)));
    }

    // RIGHT-[B]ICEP: A metal that is missing in the catalog gets no ticks
    [Fact]
    public void ToPriceHistoryEntities_WhenMetalIsMissing_SkipsIt()
    {
        // Act
        var ticks = Quote.ToPriceHistoryEntities(new Dictionary<string, int> { ["XAG"] = 2 });

        // Assert
        Assert.Equal(["XAGUSD", "XAGEUR"], ticks.Select(t => t.Symbol));
    }

    // RIGHT-[B]ICEP: Verifies that null entity arguments throw ArgumentNullException
    [Fact]
    public void ToPriceHistoryDto_WhenEntityNull_ThrowsArgumentNullException()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => ((PriceHistory)null!).ToPriceHistoryDto());
    }
}
