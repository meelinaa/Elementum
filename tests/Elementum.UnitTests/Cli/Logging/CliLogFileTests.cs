using Elementum.Cli.Logging;
using Serilog;
using Serilog.Core;

namespace Elementum.UnitTests.Cli.Logging;

[Collection(ConsoleCollection.Name)]
public class CliLogFileTests
{
    // [R]IGHT-BICEP: messages and exceptions end up in the file of the day, and nothing is written to the console
    [Fact]
    public void CreateLogger_WritesToFileOnly()
    {
        // Arrange
        using var folder = new TemporaryFolder();
        using var console = new ConsoleCapture();

        // Act
        using (var logger = CliLogFile.CreateLogger(folder.Path))
        {
            logger.Warning(new InvalidOperationException("test exception"), "Request failed");
            logger.Debug("not important");
            ForCategory(logger, "System.Net.Http.HttpClient.ElementumApiClient.ClientHandler").Information("every request");
            ForCategory(logger, "System.Net.Http.HttpClient.ElementumApiClient.ClientHandler").Warning("http problem");
        }

        // Assert
        var file = Assert.Single(Directory.GetFiles(folder.Path));
        Assert.Matches(@"cli-\d{8}\.log$", file);
        var log = File.ReadAllText(file);
        Assert.Contains("[WRN] Request failed", log);
        Assert.Contains("System.InvalidOperationException: test exception", log);
        Assert.Contains("http problem", log);
        Assert.DoesNotContain("not important", log);
        Assert.DoesNotContain("every request", log);
        Assert.Empty(console.Text);
    }

    // RIGHT-BIC[E]P: if the folder cannot be used, the CLI still works
    [Fact]
    public void CreateLogger_WhenFolderCannotBeCreated_DoesNotThrow()
    {
        // Arrange - a file with the name of the folder
        using var folder = new TemporaryFolder();
        folder.Write("logs", "");

        // Act & Assert
        using var logger = CliLogFile.CreateLogger(Path.Combine(folder.Path, "logs"));
        logger.Error("cannot be written");
    }

    private static ILogger ForCategory(ILogger logger, string category) =>
        logger.ForContext(Constants.SourceContextPropertyName, category);
}
