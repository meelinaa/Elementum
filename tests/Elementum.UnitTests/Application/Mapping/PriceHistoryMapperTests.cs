using Elementum.Application.Mapping;
using Elementum.Application.Models;
using Elementum.Domain.Entities;

namespace Elementum.UnitTests.Application.Mapping;

public class PriceHistoryMapperTests
{
    private static readonly EdelmetalleApiResponse Quote = new()
    {
        GoldUsd = 2500m,
        GoldEur = 2300m,
        SilberUsd = 30m,
        SilberEur = 27m,
        PlatinUsd = 1000m,
        PlatinEur = 900m,
        PalladiumUsd = 1100m,
        PalladiumEur = 1050m,
        Timestamp = 1786975085,
        ExchangeRateEurUsd = 1.15m
    };

    // [R]IGHT-BICEP: Verifies that Metals entity correctly maps to MetalDto
    [Fact]
    public void ToDto_MapsMetalsCorrectly()
    {
        // Arrange
        var entity = new Metals { Id = 1, Symbol = "XAU", Name = "Gold" };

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
        var metal = new Metals { Id = 1, Symbol = "XAU", Name = "Gold" };
        var entity = PriceHistory.Create(
            metalId: 1,
            currency: "USD",
            entryDate: new DateOnly(2026, 8, 17),
            price: 2500.50m,
            symbol: "XAU",
            chp: 1.2m,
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
        Assert.Equal(1.2m, dto.Chp);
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
                (1, "USD", "XAUUSD", 2500m), (1, "EUR", "XAUEUR", 2300m),
                (2, "USD", "XAGUSD", 30m), (2, "EUR", "XAGEUR", 27m),
                (3, "USD", "XPTUSD", 1000m), (3, "EUR", "XPTEUR", 900m),
                (4, "USD", "XPDUSD", 1100m), (4, "EUR", "XPDEUR", 1050m)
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
