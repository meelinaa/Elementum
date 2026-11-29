using Elementum.Application.Models;
using Elementum.Application.Validation;
using FluentValidation.TestHelper;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application.Validation;

public class EdelmetalleApiResponseValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly EdelmetalleApiResponseValidator _validator = new(new FakeTimeProvider(Now));

    /// <summary>Lower and upper limit of every price and of the exchange rate.</summary>
    public static TheoryData<string, decimal, decimal> Limits => new()
    {
        { nameof(EdelmetalleApiResponse.GoldUsd), 100m, 20000m },
        { nameof(EdelmetalleApiResponse.GoldEur), 100m, 20000m },
        { nameof(EdelmetalleApiResponse.SilverUsd), 1m, 1000m },
        { nameof(EdelmetalleApiResponse.SilverEur), 1m, 1000m },
        { nameof(EdelmetalleApiResponse.PlatinumUsd), 50m, 10000m },
        { nameof(EdelmetalleApiResponse.PlatinumEur), 50m, 10000m },
        { nameof(EdelmetalleApiResponse.PalladiumUsd), 50m, 10000m },
        { nameof(EdelmetalleApiResponse.PalladiumEur), 50m, 10000m },
        { nameof(EdelmetalleApiResponse.ExchangeRateEurUsd), 0.4m, 2.5m }
    };

    private static EdelmetalleApiResponse CreateValidResponse() => new()
    {
        GoldUsd = 2500.50m,
        GoldEur = 2280.30m,
        SilverUsd = 30.15m,
        SilverEur = 27.50m,
        PlatinumUsd = 1000.00m,
        PlatinumEur = 910.00m,
        PalladiumUsd = 1050.00m,
        PalladiumEur = 960.00m,
        ExchangeRateEurUsd = 1.0950m,
        Timestamp = Now.ToUnixTimeSeconds()
    };

    // [R]IGHT-BICEP: Verifies that realistic market quotes pass full schema validation
    [Fact]
    public void Validate_ValidPayload_ShouldNotHaveValidationError()
    {
        // Arrange
        var model = CreateValidResponse();

        // Act
        var result = _validator.TestValidate(model);

        // Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    // RIGHT-[B]ICEP: Verifies that non-positive or obsolete historical timestamps fail validation
    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    [InlineData(1600000000)] // Too old (before 2023)
    public void Validate_InvalidTimestamp_ShouldHaveValidationError(long invalidTimestamp)
    {
        // Arrange
        var model = CreateValidResponse() with { Timestamp = invalidTimestamp };

        // Act
        var result = _validator.TestValidate(model);

        // Assert
        result.ShouldHaveValidationErrorFor(x => x.Timestamp);
    }

    // RIGHT-[B]ICEP: The clocks may differ by up to 5 minutes. Timestamps further in the future fail validation
    [Theory]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void Validate_FutureTimestamp_IsOnlyValidWithinTolerance(int secondsInFuture, bool expectedValid)
    {
        // Arrange
        var model = CreateValidResponse() with { Timestamp = Now.ToUnixTimeSeconds() + secondsInFuture };

        // Act
        var result = _validator.TestValidate(model);

        // Assert
        Assert.Equal(expectedValid, result.IsValid);
    }

    // RIGHT-[B]ICEP: Every value has its own limits. The limits themselves are valid
    [Theory]
    [MemberData(nameof(Limits))]
    public void Validate_AcceptsOnlyValuesWithinLimits(string property, decimal min, decimal max)
    {
        Assert.Empty(ValidateWith(property, min));
        Assert.Empty(ValidateWith(property, max));
        Assert.Equal([property], ValidateWith(property, min - 0.01m));
        Assert.Equal([property], ValidateWith(property, max + 0.01m));
    }

    /// <summary>Returns the names of the invalid properties if only the given property is changed.</summary>
    private IEnumerable<string> ValidateWith(string property, decimal value)
    {
        var model = CreateValidResponse();
        typeof(EdelmetalleApiResponse).GetProperty(property)!.SetValue(model, value);
        return _validator.Validate(model).Errors.Select(error => error.PropertyName);
    }
}
