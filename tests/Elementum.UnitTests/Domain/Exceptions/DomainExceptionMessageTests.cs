using Elementum.Domain.Exceptions;

namespace Elementum.UnitTests.Domain.Exceptions;

public class DomainExceptionMessageTests
{
    // RIGHT-BI[C]EP: the API sends these messages, so numbers must look the same in every culture
    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void Messages_DoNotDependOnCulture(string culture)
    {
        using var _ = new CultureScope(culture);

        Assert.Equal(
            "The price 'price' must be greater than zero, but was -1.5.",
            InvalidPriceException.MustBePositive("price", -1.5m).Message);
        Assert.Equal(
            "Open (4.5) and Close (0.5) must be between Low (1.25) and High (2.5).",
            PriceRangeInvalidException.For(1.25m, 2.5m, openPrice: 4.5m, closePrice: 0.5m).Message);
        Assert.Equal(
            "MetalId must be greater than zero, but was -1.",
            InvalidMetalIdException.MustBePositive(-1).Message);
        Assert.Equal(
            "Currency 'GBP' is not supported. Supported currencies are USD and EUR.",
            UnsupportedCurrencyException.ForCode("GBP").Message);
        Assert.Equal(
            "Parameter 'code' cannot be null, empty, or whitespace.",
            DomainValidationException.NullOrWhitespace("code").Message);
        Assert.Equal(
            "Parameter 'prices' must contain at least one value.",
            DomainValidationException.Empty("prices").Message);
    }
}
