extern alias WorkerApplication;

using System.Reflection;
using System.Text.Json.Nodes;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using WorkerApplication::Elementum.Worker.Inbound.Jobs;

namespace Elementum.IntegrationTests.EndToEnd;

/// <summary>
/// Starts the API and the Worker with wrong settings. They must stop before they change the database. Otherwise, the
/// new version would not run, and the previous one may not work with the changed database anymore.
/// </summary>
[Collection(MySqlCollection.Name)]
public sealed class StartupMySqlTests(MySqlContainerFixture fixture) : IAsyncLifetime
{
    private static readonly Assembly Api = typeof(Program).Assembly;
    private static readonly Assembly Worker = typeof(MetalsIngestionJob).Assembly;

    /// <summary>The applications read their appsettings.json from this folder.</summary>
    private readonly DirectoryInfo _contentRoot = Directory.CreateTempSubdirectory("elementum-");

    public Task InitializeAsync() => MySqlTestContext.DropAllTablesAsync(fixture.ConnectionString);

    public Task DisposeAsync()
    {
        _contentRoot.Delete(recursive: true);
        return Task.CompletedTask;
    }

    // RIGHT-BIC[E]P: every required setting of the API is checked
    [Theory]
    [InlineData("MetalsApi:BaseUrl", "MetalsApi:BaseUrl is required and must not be empty.")]
    [InlineData("RateLimiting:PermitLimit", "RateLimiting:PermitLimit must be between 1 and 100,000.")]
    [InlineData("RateLimiting:WindowSeconds", "RateLimiting:WindowSeconds must be between 1 and 86,400 (24h).")]
    [InlineData("RateLimiting:QueueLimit", "RateLimiting:QueueLimit is required.")]
    public async Task Api_WhenSettingIsMissing_StopsBeforeItChangesTheDatabase(string setting, string expectedMessage)
    {
        CopySettings(Api, except: setting);

        await AssertStopsAsync(Api, expectedMessage);
    }

    // RIGHT-BIC[E]P: every required setting of the Worker is checked. Without RetentionDays, the daily maintenance would
    // delete all prices from before the current day. A single run does not start the host, so it needs its own check
    [Theory]
    [InlineData("MetalsApi:BaseUrl", "MetalsApi:BaseUrl is required and must not be empty.")]
    [InlineData("WorkerSchedule:IngestionIntervalMinutes", "WorkerSchedule:IngestionIntervalMinutes must be between 1 and 1440 minutes.")]
    [InlineData("WorkerSchedule:DailyRollupHour", "WorkerSchedule:DailyRollupHour is required.")]
    [InlineData("WorkerSchedule:RetentionDays", "WorkerSchedule:RetentionDays must be between 1 and 365 days.")]
    [InlineData("WorkerSchedule:RetentionDays", "WorkerSchedule:RetentionDays must be between 1 and 365 days.", "--run-once")]
    public async Task Worker_WhenSettingIsMissing_StopsBeforeItChangesTheDatabase(
        string setting,
        string expectedMessage,
        params string[] args)
    {
        CopySettings(Worker, except: setting);

        await AssertStopsAsync(Worker, expectedMessage, args);
    }

    // RIGHT-BIC[E]P: the options for a single run have no value, so they must not use up the next argument. Otherwise, a
    // single run would ignore this setting, and could delete prices that should be kept
    [Theory]
    [InlineData("--run-once")]
    [InlineData("--once")]
    [InlineData("-1")]
    public async Task Worker_WhenSettingFollowsSingleRunOption_UsesTheSetting(string option)
    {
        CopySettings(Worker);

        await AssertStopsAsync(
            Worker,
            "WorkerSchedule:RetentionDays must be between 1 and 365 days.",
            "--MetalsApi:BaseUrl=http://127.0.0.1:1/", // If the setting was ignored, the real upstream would be called
            option,
            "--WorkerSchedule:RetentionDays=0");
    }

    // RIGHT-BIC[E]P: these settings are checked even before the configured logger exists, but the log still contains them
    [Theory]
    [InlineData("--ConnectionStrings:DefaultConnection=", "Connection string is missing.")]
    [InlineData("--ConnectionStrings:Redis=password=x", "Setting ConnectionStrings:Redis (or REDIS_CONNECTION_STRING) is invalid.")]
    [InlineData("--ReverseProxy:TrustedNetworks:0=caddy", "Setting ReverseProxy:TrustedNetworks:0 has the invalid value 'caddy'.")]
    [InlineData("--ApiDocs:Enabled=abc", "ApiDocs:Enabled")]
    public async Task Api_WhenSettingIsInvalid_LogsTheReasonAndStops(string arg, string expectedMessage)
    {
        CopySettings(Api);

        await AssertStopsAsync(Api, expectedMessage, arg);
    }

    /// <summary>Copies the committed settings. They contain everything except for the database connection.</summary>
    private void CopySettings(Assembly application, string? except = null)
    {
        var settings = JsonNode.Parse(File.ReadAllText(
            RepositoryFolder.GetPath("src", "Presentation", application.GetName().Name!, "appsettings.json")))!;
        if (except?.Split(':') is [var section, var key])
            Assert.True(settings[section]!.AsObject().Remove(key), $"{except} is not in the committed settings.");

        File.WriteAllText(Path.Combine(_contentRoot.FullName, "appsettings.json"), settings.ToJsonString());
    }

    private async Task AssertStopsAsync(Assembly application, string expectedMessage, params string[] args)
    {
        var (exitCode, output) = await ApplicationProcess.RunAsync(
            application,
            [
                $"--contentRoot={_contentRoot.FullName}",
                "--environment=Production",
                "--urls=http://127.0.0.1:0",
                $"--ConnectionStrings:DefaultConnection={fixture.ConnectionString}",
                .. args
            ]);

        Assert.NotEqual(0, exitCode);
        Assert.Contains(" FTL] ", output);
        Assert.Contains(expectedMessage, output);

        await using var db = MySqlTestContext.Create(fixture.ConnectionString);
        var tables = await db.Database
            .SqlQuery<string>($"SELECT table_name AS Value FROM information_schema.tables WHERE table_schema = DATABASE()")
            .ToListAsync();
        Assert.Empty(tables);
    }
}
