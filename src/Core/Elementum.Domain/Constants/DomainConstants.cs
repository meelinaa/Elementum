namespace Elementum.Domain.Constants;

/// <summary>
/// Central domain-wide constants for symbols, currencies, and trading metrics.
/// </summary>
public static class DomainConstants
{
    /// <summary>Standard ISO/Ticker symbols for precious metals.</summary>
    public static class Symbols
    {
        public const string Gold = "XAU";
        public const string Silver = "XAG";
        public const string Platinum = "XPT";
        public const string Palladium = "XPD";
    }

    /// <summary>Supported ISO currency codes.</summary>
    public static class Currencies
    {
        public const string Usd = "USD";
        public const string Eur = "EUR";

        public static IReadOnlyList<string> All { get; } = [Usd, Eur];
    }

    /// <summary>Constants used in technical trading metrics and indicators.</summary>
    public static class Trading
    {
        public const string BullishStatus = "BULLISH ▲";
        public const string BearishStatus = "BEARISH ▼";
        public const decimal PercentageMultiplier = 100m;
        public const int DefaultPrecisionDecimals = 2;
    }
}
