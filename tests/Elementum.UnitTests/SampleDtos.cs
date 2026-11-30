using Elementum.Contracts;

namespace Elementum.UnitTests;

/// <summary>
/// Complete answers of the API with values that match each other. Tests only change the values that they check
/// (<c>with</c>).
/// </summary>
internal static class SampleDtos
{
    public static LiveMetalPriceDto LiveMetalPrice { get; } = new()
    {
        Symbol = "XAU",
        Name = "Gold",
        PriceUsd = 2639.45m,
        PriceEur = 2280.30m,
        OpenPriceUsd = 2627.53m,
        OpenPriceEur = 2270.00m,
        ChangePercentUsd = 0.45m,
        ChangePercentEur = 0.45m,
        HighPriceUsd = 2650.68m,
        HighPriceEur = 2290.00m,
        LowPriceUsd = 2615.95m,
        LowPriceEur = 2260.00m,
        PrevCloseUsd = 2621.74m,
        PrevCloseEur = 2265.00m
    };

    public static LiveMarketOverviewDto LiveMarketOverview { get; } = new()
    {
        Items = [LiveMetalPrice],
        ExchangeRateEurUsd = 1.1575m,
        Timestamp = 1787056200
    };

    public static TradingPriceDto TradingPrice { get; } = new()
    {
        Symbol = "XAU",
        MetalName = "Gold",
        Exchange = "EDELMETALLE",
        Currency = "EUR",
        EntryDate = new DateOnly(2026, 8, 18),
        ReferenceTimestamp = 1787056200,
        Price = 2280.30m,
        PrevClosePrice = 2265.00m,
        OpenPrice = 2270.00m,
        LowPrice = 2260.00m,
        HighPrice = 2290.00m,
        Change = 10.30m,
        ChangePercent = 0.45m,
        DifferencePrevClose = 15.30m,
        VolatilityRange = 30.00m,
        VolatilityPercent = 1.33m,
        Status = MarketStatusDto.Bullish,
        ExchangeRateEurUsd = 1.1575m
    };

    public static PriceHistoryDto Tick { get; } = new()
    {
        Id = 42,
        MetalId = 1,
        Currency = "EUR",
        Symbol = "XAUEUR",
        ReferenceTimestamp = 1787056200,
        EntryDate = new DateOnly(2026, 8, 18),
        Price = 2280.30m,
        Metal = new MetalDto { Id = 1, Symbol = "XAU", Name = "Gold" }
    };

    public static PriceHistoryPageDto TickPage { get; } = new()
    {
        Items = [Tick],
        Skip = 0,
        Take = 500,
        TotalCount = 1,
        HasMore = false,
        From = new DateOnly(2026, 7, 19),
        To = new DateOnly(2026, 8, 18)
    };

    public static DailyCandleDto DailyCandle { get; } = new()
    {
        Date = new DateOnly(2026, 8, 18),
        Open = 2270.00m,
        High = 2290.00m,
        Low = 2260.00m,
        Close = 2280.30m
    };

    public static DailyCandlesDto DailyCandles { get; } = new()
    {
        Symbol = "XAU",
        Currency = "EUR",
        From = new DateOnly(2026, 8, 17),
        To = new DateOnly(2026, 8, 18),
        Items = [DailyCandle with { Date = new DateOnly(2026, 8, 17), Close = 2265.00m }, DailyCandle]
    };
}
