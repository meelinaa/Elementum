using Elementum.Application.Requests;
using Elementum.Application.Validation;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application.Validation;

public class DateRangeRequestValidatorTests
{
    private readonly DateRangeRequestValidator _validator =
        new(new FakeTimeProvider(new DateTimeOffset(2026, 8, 17, 23, 59, 59, TimeSpan.Zero)));

    // [R]IGHT-BICEP: Verifies that a valid chronological start-to-end date range passes validation
    [Fact]
    public void Validate_ValidChronologicalRange_PassesValidation()
    {
        // Arrange
        var request = new DateRangeRequest("2024-01-01", "2024-01-15");

        // Act
        var result = _validator.Validate(request);

        // Assert
        Assert.True(result.IsValid);
    }

    // RIGHT-[B]ICEP: omitted or blank from/to is valid — the use case applies the last-30-days default
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Validate_WhenBothDatesOmitted_PassesValidation(string? date)
    {
        var result = _validator.Validate(new DateRangeRequest(date, date));

        Assert.True(result.IsValid);
    }

    // RIGHT-[B]ICEP: Verifies that identical start and end dates (single day query) pass validation
    [Fact]
    public void Validate_SingleDayRange_PassesValidation()
    {
        // Arrange
        var request = new DateRangeRequest("2024-01-15", "2024-01-15");

        // Act
        var result = _validator.Validate(request);

        // Assert
        Assert.True(result.IsValid);
    }

    // RIGHT-BIC[E]P: From cannot be after To
    [Fact]
    public void Validate_WhenFromIsAfterTo_FailsOnFrom()
    {
        // Act
        var result = _validator.Validate(new DateRangeRequest("2024-01-11", "2024-01-10"));

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal(("From", "From cannot be after To."), (error.PropertyName, error.ErrorMessage));
    }

    // RIGHT-BIC[E]P: One problem does not hide another one, so the caller can fix all of them at once
    [Theory]
    [InlineData("2026-08-18", "2026-08-19", "To cannot be in the future.|From cannot be in the future.")]
    [InlineData("2026-08-18", "2026-08-17", "From cannot be after To.|From cannot be in the future.")]
    [InlineData("2026-08-18", "abc", "To must be a valid date in ISO format yyyy-MM-dd.|From cannot be in the future.")]
    [InlineData("1999-12-31", "2026-08-18", "From cannot be before 2000-01-01.|To cannot be in the future.")]
    public void Validate_WhenSeveralProblemsExist_ReturnsAllOfThem(string from, string to, string expectedMessages)
    {
        // Act
        var result = _validator.Validate(new DateRangeRequest(from, to));

        // Assert
        Assert.Equal(expectedMessages.Split('|'), result.Errors.Select(error => error.ErrorMessage));
    }

    // RIGHT-BIC[E]P: Each date is checked on its own, so an error in one does not hide an error in the other
    [Theory]
    [InlineData("20-01-2024", null, "From")]
    [InlineData(null, "not-a-date", "To")]
    [InlineData("2024-01-01", "2024-02-30", "To")]
    [InlineData("2024-1-1", "2024-01-01T00:00:00", "From,To")]
    public void Validate_WhenDateFormatIsInvalid_FailsOnEachInvalidDate(string? from, string? to, string expectedProperties)
    {
        // Act
        var result = _validator.Validate(new DateRangeRequest(from, to));

        // Assert
        Assert.Equal(
            expectedProperties.Split(',').Select(name => (name, $"{name} must be a valid date in ISO format yyyy-MM-dd.")),
            result.Errors.Select(error => (error.PropertyName, error.ErrorMessage)));
    }

    // RIGHT-[B]ICEP: The current UTC day is valid, the next one is in the future
    [Theory]
    [InlineData("2024-01-01", "2026-08-17", true)]
    [InlineData("2024-01-01", "2026-08-18", false)]
    [InlineData("2026-08-17", null, true)]
    [InlineData("2026-08-18", null, false)]
    public void Validate_WhenDateIsInTheFuture_FailsValidation(string from, string? to, bool expectedValid)
    {
        // Act
        var result = _validator.Validate(new DateRangeRequest(from, to));

        // Assert
        Assert.Equal(expectedValid, result.IsValid);
        Assert.All(result.Errors, error => Assert.Contains("future", error.ErrorMessage));
    }

    // RIGHT-[B]ICEP: 2000-01-01 is the first valid day. Before, dates near year 1 caused an unhandled exception
    [Theory]
    [InlineData("2000-01-01", "2000-01-01", true)]
    [InlineData(null, "2000-01-01", true)]
    [InlineData("1999-12-31", "2000-01-01", false)]
    [InlineData("1999-12-31", null, false)]
    [InlineData(null, "1999-12-31", false)]
    [InlineData(null, "0001-01-15", false)]
    public void Validate_WhenDateIsTooOld_FailsValidation(string? from, string? to, bool expectedValid)
    {
        // Act
        var result = _validator.Validate(new DateRangeRequest(from, to));

        // Assert
        Assert.Equal(expectedValid, result.IsValid);
        Assert.All(result.Errors, error => Assert.EndsWith("cannot be before 2000-01-01.", error.ErrorMessage));
    }
}
