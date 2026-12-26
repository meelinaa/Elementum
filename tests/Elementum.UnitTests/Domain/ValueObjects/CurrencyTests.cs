using Elementum.Domain.Exceptions;
using Elementum.Domain.ValueObjects;

namespace Elementum.UnitTests.Domain.ValueObjects;

public class CurrencyTests
{
    // [R]IGHT-BICEP: Verifies that supported currency codes are accepted and normalized
    [Theory]
    [InlineData("USD", "USD")]
    [InlineData("usd", "USD")]
    [InlineData(" Eur ", "EUR")]
    public void FromCode_WhenSupported_ReturnsNormalizedCode(string code, string expectedCode)
    {
        Assert.Equal(expectedCode, Currency.FromCode(code).Code);
    }

    // RIGHT-[B]ICEP: Verifies that empty, whitespace, or null currency codes throw DomainValidationException
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void FromCode_EmptyOrNullCode_ThrowsDomainValidationException(string? invalidCode)
    {
        // Arrange, Act & Assert
        Assert.Throws<DomainValidationException>(() => Currency.FromCode(invalidCode!));
    }

    // RIGHT-BIC[E]P: Verifies that unsupported or invalid ISO currency codes throw UnsupportedCurrencyException
    [Theory]
    [InlineData("CHF")]
    [InlineData("GBP")]
    [InlineData("JPY")]
    [InlineData("US")]
    [InlineData("USDD")]
    [InlineData("123")]
    public void FromCode_UnsupportedCode_ThrowsUnsupportedCurrencyException(string invalidCode)
    {
        // Arrange, Act & Assert
        Assert.Throws<UnsupportedCurrencyException>(() => Currency.FromCode(invalidCode));
    }
}
