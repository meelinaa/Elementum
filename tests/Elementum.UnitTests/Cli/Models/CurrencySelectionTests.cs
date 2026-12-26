using Elementum.Cli.Models;

namespace Elementum.UnitTests.Cli.Models;

public class CurrencySelectionTests
{
    // RIGHT-B[I]CEP: EUR is the default. Switching twice returns to it, and the symbol always matches
    [Fact]
    public void Toggle_SwitchesBetweenEurAndUsd()
    {
        var currency = new CurrencySelection();
        Assert.Equal(("EUR", "€"), (currency.Code, currency.Symbol));

        currency.Toggle();
        Assert.Equal(("USD", "$"), (currency.Code, currency.Symbol));

        currency.Toggle();
        Assert.Equal(("EUR", "€"), (currency.Code, currency.Symbol));
    }
}
