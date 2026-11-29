using Elementum.Application.Requests;
using Elementum.Application.Validation;

namespace Elementum.UnitTests.Application.Validation;

public class SymbolRequestValidatorTests
{
    private readonly SymbolRequestValidator _validator = new();

    // [R]IGHT-BICEP: valid metal symbols pass FluentValidation rules for inbound route binding
    [Theory]
    [InlineData("XAU")]
    [InlineData("XAG")]
    [InlineData("XPT")]
    [InlineData("XPD")]
    [InlineData("GOLD")]
    [InlineData("SILVER")]
    [InlineData("FOREXCOM:XAUUSD")]
    public void Validate_WhenSymbolIsValid_PassesValidation(string symbol)
    {
        // Arrange
        var request = new SymbolRequest(symbol);

        // Act
        var result = _validator.Validate(request);

        // Assert
        Assert.True(result.IsValid);
    }

    // RIGHT-[B]ICEP: symbol at exactly MaxLength(15) is the last acceptable inbound value
    [Fact]
    public void Validate_WhenSymbolIsExactly15Characters_PassesValidation()
    {
        // Arrange
        const string symbolAtMaxLength = "ABCDEFGHIJKLMNO";
        var request = new SymbolRequest(symbolAtMaxLength);

        // Act
        var result = _validator.Validate(request);

        // Assert
        Assert.True(result.IsValid);
    }

    // RIGHT-BIC[E]P: every invalid symbol leads to exactly one message that names the problem
    [Theory]
    [InlineData("", "Symbol is required and cannot be empty.")]
    [InlineData(" ", "Symbol is required and cannot be empty.")]
    [InlineData("A", "Symbol must be at least 2 characters long.")]
    [InlineData("ABCDEFGHIJKLMNOP", "Symbol cannot exceed 15 characters.")]
    [InlineData("XAU$USD", "Symbol must be a valid alphanumeric identifier (e.g. XAU, XAG, XPT, XPD).")]
    public void Validate_WhenSymbolIsInvalid_ReturnsOneError(string symbol, string expectedError)
    {
        // Act
        var result = _validator.Validate(new SymbolRequest(symbol));

        // Assert
        Assert.Equal(expectedError, Assert.Single(result.Errors).ErrorMessage);
    }

    // RIGHT-[B]ICEP: a missing symbol is the same as an empty one
    [Fact]
    public void Validate_WhenSymbolIsMissing_ReturnsOneError()
    {
        // Act
        var result = _validator.Validate(new SymbolRequest());

        // Assert
        Assert.Equal("Symbol is required and cannot be empty.", Assert.Single(result.Errors).ErrorMessage);
    }
}
