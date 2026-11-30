using Elementum.Application.Requests;
using Elementum.Application.Validation;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application.Validation;

public class DailyCandlesQueryRequestValidatorTests
{
    private readonly DailyCandlesQueryRequestValidator _validator =
        new(new FakeTimeProvider(new DateTimeOffset(2026, 8, 17, 23, 59, 59, TimeSpan.Zero)));

    // [R]IGHT-BICEP: all parameters are optional
    [Fact]
    public void Validate_WhenDefaults_PassesValidation()
    {
        Assert.True(_validator.Validate(new DailyCandlesQueryRequest()).IsValid);
    }

    // RIGHT-BIC[E]P: the same rules as for the ticks apply to currency and dates
    [Theory]
    [InlineData("GBP", null, null, "Currency")]
    [InlineData(null, "not-a-date", null, "From")]
    [InlineData(null, null, "2026-08-18", "To")]
    [InlineData(null, null, "1999-12-31", "To")]
    [InlineData(null, null, "0001-01-15", "To")] // There is no date 29 days before it
    [InlineData(null, "2020-01-01", "not-a-date", "To")] // The length of these two ranges is unknown
    [InlineData(null, "not-a-date", "2020-01-01", "From")]
    public void Validate_WhenValueIsInvalid_FailsOnIt(string? currency, string? from, string? to, string expectedProperty)
    {
        // Act
        var result = _validator.Validate(new DailyCandlesQueryRequest { Currency = currency, From = from, To = to });

        // Assert
        Assert.Equal(expectedProperty, Assert.Single(result.Errors).PropertyName);
    }

    // RIGHT-BIC[E]P: the range is also checked if one of its dates is not allowed, so the caller sees both problems at once
    [Theory]
    [InlineData("2020-01-01", "2026-08-18", "To cannot be in the future.")]
    [InlineData("1999-12-31", null, "From cannot be before 2000-01-01.")]
    public void Validate_WhenRangeIsTooLongAndDateIsNotAllowed_FailsOnBoth(string from, string? to, string expectedMessage)
    {
        // Act
        var result = _validator.Validate(new DailyCandlesQueryRequest { From = from, To = to });

        // Assert
        Assert.Equal(
            [expectedMessage, "The date range can be at most 366 days long."],
            result.Errors.Select(error => error.ErrorMessage));
    }

    // RIGHT-[B]ICEP: both days count, so one year (366 days) is valid and 367 days are not. Without To, the range ends today
    [Theory]
    [InlineData("2025-08-17", "2026-08-17", true)]
    [InlineData("2025-08-16", "2026-08-17", false)]
    [InlineData("2025-08-17", null, true)]
    [InlineData("2025-08-16", null, false)]
    [InlineData(null, "2020-01-01", true)]
    public void Validate_WhenRangeIsTooLong_FailsOnFrom(string? from, string? to, bool expectedValid)
    {
        // Act
        var result = _validator.Validate(new DailyCandlesQueryRequest { From = from, To = to });

        // Assert
        Assert.Equal(expectedValid, result.IsValid);
        Assert.All(result.Errors, error => Assert.Equal(
            ("From", "The date range can be at most 366 days long."), (error.PropertyName, error.ErrorMessage)));
    }
}
