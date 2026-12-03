using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data.Resilience;
using Moq;
using Polly;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data.Resilience;

public class ResilientRepositoryDecoratorTests
{
    private static readonly DateOnly Day = new(2026, 8, 17);

    private readonly ResiliencePipeline _noopPipeline = new ResiliencePipelineBuilder().Build();

    // [R]IGHT-BICEP: Read decorator forwards GetMetalsAsync to inner repository through resilience pipeline
    [Fact]
    public async Task ResilientReadRepository_GetMetalsAsync_DelegatesToInner()
    {
        // Arrange
        var mock = new Mock<IPriceHistoryReadRepository>();
        var expected = new List<Metal> { new() { Id = 1, Symbol = "XAU", Name = "Gold" } };
        mock.Setup(x => x.GetMetalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var decorator = new ResilientPriceHistoryReadRepository(mock.Object, _noopPipeline);

        // Act
        var result = await decorator.GetMetalsAsync();

        // Assert
        Assert.Same(expected, result);
        mock.Verify(x => x.GetMetalsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // [R]IGHT-BICEP: Read decorator forwards GetDailySummariesAsync to inner repository
    [Fact]
    public async Task ResilientReadRepository_GetDailySummariesAsync_DelegatesToInner()
    {
        // Arrange
        var mock = new Mock<IPriceHistoryReadRepository>();
        var expected = new List<DailyPriceSummary>();
        mock.Setup(x => x.GetDailySummariesAsync(Day, Day, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var decorator = new ResilientPriceHistoryReadRepository(mock.Object, _noopPipeline);

        // Act
        var result = await decorator.GetDailySummariesAsync(Day, Day);

        // Assert
        Assert.Same(expected, result);
        mock.Verify(x => x.GetDailySummariesAsync(Day, Day, It.IsAny<CancellationToken>()), Times.Once);
    }

    // [R]IGHT-BICEP: both decorators pass on every parameter, especially the dates in the right order
    [Fact]
    public async Task ResilientDecorators_GetDailySummariesBySymbolAsync_DelegateToInner()
    {
        // Arrange
        var mock = new Mock<IPriceHistoryReadRepository>();
        var expected = new List<DailyPriceSummary>();
        mock.Setup(x => x.GetDailySummariesBySymbolAsync("XAU", "EUR", Day, Day.AddDays(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var decorator = new ResilientPriceHistoryRepository(
            new ResilientPriceHistoryReadRepository(mock.Object, _noopPipeline), Mock.Of<IPriceHistoryWriteRepository>());

        // Act
        var result = await decorator.GetDailySummariesBySymbolAsync("XAU", "EUR", Day, Day.AddDays(1));

        // Assert
        Assert.Same(expected, result);
    }

    // [R]IGHT-BICEP: Write decorator forwards SavePricesAsync to inner repository through resilience pipeline
    [Fact]
    public async Task ResilientWriteRepository_SavePricesAsync_DelegatesToInner()
    {
        // Arrange
        var mock = new Mock<IPriceHistoryWriteRepository>();
        var prices = new List<PriceHistory>
        {
            PriceHistory.Create(1, "USD", Day, 2500m, "XAU")
        };
        mock.Setup(x => x.SavePricesAsync(prices, It.IsAny<CancellationToken>()))
            .ReturnsAsync(8);

        var decorator = new ResilientPriceHistoryWriteRepository(mock.Object, _noopPipeline);

        // Act
        var newTicks = await decorator.SavePricesAsync(prices);

        // Assert
        Assert.Equal(8, newTicks);
        mock.Verify(x => x.SavePricesAsync(prices, It.IsAny<CancellationToken>()), Times.Once);
    }

    // [R]IGHT-BICEP: Write decorator forwards FinishDayAsync to inner repository
    [Fact]
    public async Task ResilientWriteRepository_FinishDayAsync_DelegatesToInner()
    {
        // Arrange
        var mock = new Mock<IPriceHistoryWriteRepository>();
        mock.Setup(x => x.FinishDayAsync(Day, It.IsAny<CancellationToken>())).ReturnsAsync(42);

        var decorator = new ResilientPriceHistoryWriteRepository(mock.Object, _noopPipeline);

        // Act
        var deleted = await decorator.FinishDayAsync(Day);

        // Assert
        Assert.Equal(42, deleted);
        mock.Verify(x => x.FinishDayAsync(Day, It.IsAny<CancellationToken>()), Times.Once);
    }

    // [R]IGHT-BICEP: both decorators pass on the methods of the import of historical candles, with every argument
    [Fact]
    public async Task ResilientDecorators_HistoryImportMethods_DelegateToInner()
    {
        // Arrange
        var writeMock = new Mock<IPriceHistoryWriteRepository>();
        IReadOnlyList<DailyPriceSummary> candles = [DailyPriceSummary.Create(1, "EUR", Day, new OhlcCandle(2m, 4m, 1m, 3m))];
        writeMock.Setup(x => x.AddFinishedCandlesAsync(candles, It.IsAny<CancellationToken>())).ReturnsAsync(3);
        writeMock.Setup(x => x.RemoveFinishedCandlesAsync(candles, It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var composite = new ResilientPriceHistoryRepository(
            Mock.Of<IPriceHistoryReadRepository>(), new ResilientPriceHistoryWriteRepository(writeMock.Object, _noopPipeline));

        // Act & Assert
        Assert.Equal(3, await composite.AddFinishedCandlesAsync(candles));
        Assert.Equal(2, await composite.RemoveFinishedCandlesAsync(candles));
        writeMock.Verify(x => x.AddFinishedCandlesAsync(candles, It.IsAny<CancellationToken>()), Times.Once);
        writeMock.Verify(x => x.RemoveFinishedCandlesAsync(candles, It.IsAny<CancellationToken>()), Times.Once);
    }

    // [R]IGHT-BICEP: Composite ResilientPriceHistoryRepository forwards to segregated read and write decorators
    [Fact]
    public async Task ResilientElementumDbContext_ComposedDelegation_OperatesCorrectly()
    {
        // Arrange
        var readMock = new Mock<IPriceHistoryReadRepository>();
        var writeMock = new Mock<IPriceHistoryWriteRepository>();

        readMock.Setup(x => x.GetDaysWithTicksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Day]);
        writeMock.Setup(x => x.AggregateDailySummaryAsync(Day, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var composite = new ResilientPriceHistoryRepository(readMock.Object, writeMock.Object);

        // Act
        var days = await composite.GetDaysWithTicksAsync();
        await composite.AggregateDailySummaryAsync(Day);

        // Assert
        Assert.Equal([Day], days);
        readMock.Verify(x => x.GetDaysWithTicksAsync(It.IsAny<CancellationToken>()), Times.Once);
        writeMock.Verify(x => x.AggregateDailySummaryAsync(Day, It.IsAny<CancellationToken>()), Times.Once);
    }
}
