namespace Elementum.Domain.ValueObjects;

/// <summary>Calculates all percentages in the same way.</summary>
internal static class Percentage
{
    private const int Decimals = 2;

    /// <summary>
    /// Returns the part in percent of the whole, e.g. 4.17. A 5 is always rounded up (0.125 to 0.13), like the prices.
    /// By default, .NET would round it to the next even digit (0.12).
    /// </summary>
    public static decimal Of(decimal part, decimal whole) =>
        Math.Round(part / whole * 100m, Decimals, MidpointRounding.AwayFromZero);
}
