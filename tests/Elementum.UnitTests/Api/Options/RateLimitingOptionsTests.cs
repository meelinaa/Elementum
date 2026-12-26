using System.ComponentModel.DataAnnotations;
using Elementum.Api.Options;

namespace Elementum.UnitTests.Api.Options;

public class RateLimitingOptionsTests
{
    private static IList<ValidationResult> ValidateModel(object model)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(model, serviceProvider: null, items: null);
        Validator.TryValidateObject(model, context, results, validateAllProperties: true);
        return results;
    }

    // [R]IGHT-BICEP: Verifies that valid RateLimitingOptions configuration passes validation
    [Fact]
    public void RateLimitingOptions_ValidConfiguration_PassesValidation()
    {
        // Arrange
        var options = new RateLimitingOptions
        {
            PermitLimit = 100,
            WindowSeconds = 60,
            QueueLimit = 0
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.Empty(errors);
    }

    // RIGHT-BIC[E]P: there are no hidden default values, so every missing setting is reported
    [Fact]
    public void RateLimitingOptions_WhenNothingIsConfigured_ReportsEverySetting()
    {
        // Act
        var errors = ValidateModel(new RateLimitingOptions());

        // Assert
        Assert.Equal(
            [
                nameof(RateLimitingOptions.PermitLimit),
                nameof(RateLimitingOptions.QueueLimit),
                nameof(RateLimitingOptions.WindowSeconds)
            ],
            errors.SelectMany(error => error.MemberNames).Order());
    }

    // RIGHT-[B]ICEP: 0 (no queue) is a valid queue limit, negative or extreme ones are not
    [Theory]
    [InlineData(0, true)]
    [InlineData(1000, true)]
    [InlineData(-1, false)]
    [InlineData(1001, false)]
    public void RateLimitingOptions_ValidatesQueueLimit(int queueLimit, bool expectedValid)
    {
        // Act
        var errors = ValidateModel(new RateLimitingOptions { PermitLimit = 100, WindowSeconds = 60, QueueLimit = queueLimit });

        // Assert
        Assert.Equal(expectedValid, errors.Count == 0);
    }

    // RIGHT-[B]ICEP: Verifies that non-positive or extreme permit limits fail validation
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100001)]
    public void RateLimitingOptions_InvalidPermitLimit_FailsValidation(int invalidLimit)
    {
        // Arrange
        var options = new RateLimitingOptions
        {
            PermitLimit = invalidLimit,
            WindowSeconds = 60,
            QueueLimit = 0
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(RateLimitingOptions.PermitLimit)));
    }

    // RIGHT-[B]ICEP: Verifies that invalid rate-limiting window seconds fail validation
    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(86401)]
    public void RateLimitingOptions_InvalidWindowSeconds_FailsValidation(int invalidWindow)
    {
        // Arrange
        var options = new RateLimitingOptions
        {
            PermitLimit = 100,
            WindowSeconds = invalidWindow,
            QueueLimit = 0
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(RateLimitingOptions.WindowSeconds)));
    }
}
