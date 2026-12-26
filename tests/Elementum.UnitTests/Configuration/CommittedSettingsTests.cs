using System.ComponentModel.DataAnnotations;
using Elementum.Api.Options;
using Elementum.Application.Options;
using Elementum.Cli.Config;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Elementum.UnitTests.Configuration;

/// <summary>
/// Checks the committed appsettings.json files. A fresh clone must start with them (only the database connection is
/// added locally), and they must never contain credentials.
/// </summary>
public class CommittedSettingsTests
{
    // [R]IGHT-BICEP: the API starts with the committed settings plus a connection string
    [Fact]
    public void ApiSettings_AreCompleteAndValid()
    {
        // Arrange
        var settings = Load("Elementum.Api");

        // Act & Assert
        AssertValidSection<MetalsApiOptions>(settings, MetalsApiOptions.SectionName);
        AssertValidSection<RateLimitingOptions>(settings, RateLimitingOptions.SectionName);
    }

    // [R]IGHT-BICEP: the Worker starts with the committed settings plus a connection string
    [Fact]
    public void WorkerSettings_AreCompleteAndValid()
    {
        // Arrange
        var settings = Load("Elementum.Worker");

        // Act & Assert
        AssertValidSection<MetalsApiOptions>(settings, MetalsApiOptions.SectionName);
        AssertValidSection<WorkerScheduleOptions>(settings, WorkerScheduleOptions.SectionName);
    }

    // [R]IGHT-BICEP: the CLI finds the API without any local settings
    [Fact]
    public void CliSettings_ContainValidApiBaseUrl()
    {
        // Arrange & Act
        var baseUrl = CliConfig.ResolveApiBaseUrl(fromEnv: null, fromFile: Load("Elementum.Cli")["ApiBaseUrl"]);

        // Assert
        Assert.EndsWith("/api/v1/", baseUrl);
    }

    // RIGHT-BIC[E]P: credentials belong in appsettings.Development.json or environment variables, which are not committed
    [Theory]
    [InlineData("Elementum.Api")]
    [InlineData("Elementum.Worker")]
    [InlineData("Elementum.Cli")]
    public void Settings_DoNotContainCredentials(string project)
    {
        // Arrange & Act
        var settings = Load(project);

        // Assert
        Assert.False(settings.GetSection("ConnectionStrings").Exists());
        Assert.DoesNotContain(settings.AsEnumerable(), entry =>
            entry.Key.Contains("password", StringComparison.OrdinalIgnoreCase)
            || entry.Value?.Contains("password", StringComparison.OrdinalIgnoreCase) == true);
    }

    // RIGHT-BIC[E]P: at lower levels, Polly logs the complete result of every call. With 2000 prices, a single request
    // filled the log with 168 KB. Warnings, for example about retries, must still appear
    [Theory]
    [InlineData("Elementum.Api")]
    [InlineData("Elementum.Worker")]
    public void LogLevel_OnlyAllowsWarningsOfPolly(string project)
    {
        // Arrange
        using var logger = new LoggerConfiguration().ReadFrom.Configuration(Load(project)).CreateLogger();

        // Act
        var pollyLogger = logger.ForContext(Constants.SourceContextPropertyName, "Polly");

        // Assert
        Assert.False(pollyLogger.IsEnabled(LogEventLevel.Information));
        Assert.True(pollyLogger.IsEnabled(LogEventLevel.Warning));
    }

    private static IConfigurationRoot Load(string project) =>
        new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(FindRepositoryRoot(), "src", "Presentation", project, "appsettings.json"), optional: false)
            .Build();

    private static void AssertValidSection<TOptions>(IConfiguration settings, string sectionName) where TOptions : class
    {
        var section = settings.GetSection(sectionName);
        Assert.True(section.Exists(), $"Section '{sectionName}' is missing.");

        var options = section.Get<TOptions>()!;
        Validator.ValidateObject(options, new ValidationContext(options), validateAllProperties: true);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Elementum.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Elementum.slnx not found above the test output.");
    }
}
