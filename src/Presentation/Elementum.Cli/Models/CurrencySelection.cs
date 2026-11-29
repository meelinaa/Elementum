namespace Elementum.Cli.Models;

/// <summary>The currency that all views use. The user switches it with [C].</summary>
public sealed class CurrencySelection
{
    /// <summary>EUR or USD.</summary>
    public string Code { get; private set; } = "EUR";

    /// <summary>Symbol of the selected currency (€ or $).</summary>
    public string Symbol => Code == "EUR" ? "€" : "$";

    /// <summary>Switches between EUR and USD.</summary>
    public void Toggle() => Code = Code == "EUR" ? "USD" : "EUR";
}
