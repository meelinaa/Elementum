using System.ComponentModel.DataAnnotations;
using Elementum.Application.Options;

namespace Elementum.UnitTests.Application.Options;

public class OptionsValidationTests
{
    private static IList<ValidationResult> ValidateModel(object model)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(model, serviceProvider: null, items: null);
        Validator.TryValidateObject(model, context, results, validateAllProperties: true);
        return results;
    }

    // [R]IGHT-BICEP: Verifies that a valid MetalsApiOptions model passes data annotation validation
    [Fact]
    public void MetalsApiOptions_ValidConfiguration_PassesValidation()
    {
        // Arrange
        var options = new MetalsApiOptions
        {
            BaseUrl = "https://api.edelmetalle.de/public.json"
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.Empty(errors);
    }

    // RIGHT-[B]ICEP: Verifies that missing or whitespace BaseUrl fails options validation
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MetalsApiOptions_MissingBaseUrl_FailsValidation(string? invalidUrl)
    {
        // Arrange
        var options = new MetalsApiOptions
        {
            BaseUrl = invalidUrl!
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(MetalsApiOptions.BaseUrl)));
    }

    // RIGHT-BIC[E]P: Verifies that malformed URL format fails validation
    [Fact]
    public void MetalsApiOptions_InvalidUrlFormat_FailsValidation()
    {
        // Arrange
        var options = new MetalsApiOptions
        {
            BaseUrl = "not-a-valid-url"
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(MetalsApiOptions.BaseUrl)));
    }

    // [R]IGHT-BICEP: Verifies that valid WorkerScheduleOptions passes validation, including the limits
    [Theory]
    [InlineData(60, 22, 7)]
    [InlineData(1, 0, 1)]
    [InlineData(1440, 23, 365)]
    public void WorkerScheduleOptions_ValidConfiguration_PassesValidation(int interval, int rollupHour, int retentionDays)
    {
        // Arrange
        var options = new WorkerScheduleOptions
        {
            IngestionIntervalMinutes = interval,
            DailyRollupHour = rollupHour,
            RetentionDays = retentionDays
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.Empty(errors);
    }

    // RIGHT-[B]ICEP: Verifies that out-of-range interval values fail validation
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1441)]
    public void WorkerScheduleOptions_InvalidInterval_FailsValidation(int invalidInterval)
    {
        // Arrange
        var options = new WorkerScheduleOptions
        {
            IngestionIntervalMinutes = invalidInterval,
            DailyRollupHour = 22,
            RetentionDays = 7
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(WorkerScheduleOptions.IngestionIntervalMinutes)));
    }

    // RIGHT-[B]ICEP: Verifies that a missing rollup hour and values outside [0, 23] fail validation
    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(24)]
    public void WorkerScheduleOptions_InvalidRollupHour_FailsValidation(int? invalidHour)
    {
        // Arrange
        var options = new WorkerScheduleOptions
        {
            IngestionIntervalMinutes = 60,
            DailyRollupHour = invalidHour,
            RetentionDays = 7
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(WorkerScheduleOptions.DailyRollupHour)));
    }

    // RIGHT-[B]ICEP: Verifies that out-of-range retention days fail validation
    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(366)]
    public void WorkerScheduleOptions_InvalidRetentionDays_FailsValidation(int invalidDays)
    {
        // Arrange
        var options = new WorkerScheduleOptions
        {
            IngestionIntervalMinutes = 60,
            DailyRollupHour = 22,
            RetentionDays = invalidDays
        };

        // Act
        var errors = ValidateModel(options);

        // Assert
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(WorkerScheduleOptions.RetentionDays)));
    }
}
