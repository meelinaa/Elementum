using Elementum.Worker.Hosting;

namespace Elementum.UnitTests.Worker.Hosting;

public class WorkerCommandLineTests
{
    private static WorkerCommandLine Parse(params string[] args)
    {
        Assert.True(WorkerCommandLine.TryParse(args, out var commandLine, out var error), error);
        return commandLine;
    }

    private static string ParseError(params string[] args)
    {
        Assert.False(WorkerCommandLine.TryParse(args, out var commandLine, out var error));
        Assert.Null(commandLine);
        return error;
    }

    // [R]IGHT-BICEP: without options, the Worker runs as a service, and every argument goes to the configuration
    [Fact]
    public void TryParse_WithoutOptions_RunsAsService()
    {
        var commandLine = Parse("--WorkerSchedule:RetentionDays=30", "--environment", "Development");

        Assert.Equal(WorkerMode.Daemon, commandLine.Mode);
        Assert.Null(commandLine.FilePath);
        Assert.Equal(["--WorkerSchedule:RetentionDays=30", "--environment", "Development"], commandLine.HostArguments);
    }

    // [R]IGHT-BICEP: all spellings of a single run work, in any case, and do not reach the configuration
    [Theory]
    [InlineData("--run-once")]
    [InlineData("--once")]
    [InlineData("-1")]
    [InlineData("--RUN-ONCE")]
    public void TryParse_SingleRun_IsRecognized(string option)
    {
        var commandLine = Parse("--environment", "Development", option);

        Assert.Equal(WorkerMode.SingleRun, commandLine.Mode);
        Assert.Null(commandLine.FilePath);
        Assert.Equal(["--environment", "Development"], commandLine.HostArguments);
    }

    // [R]IGHT-BICEP: the import and the removal take the next argument as their file. It does not reach the configuration
    [Theory]
    [InlineData("--import-history", WorkerMode.ImportHistory)]
    [InlineData("--Import-History", WorkerMode.ImportHistory)]
    [InlineData("--remove-history", WorkerMode.RemoveHistory)]
    public void TryParse_ImportOrRemoval_TakesTheFile(string option, WorkerMode expectedMode)
    {
        var commandLine = Parse("--Logging:LogLevel:Default=Debug", option, "samples/demo history.csv", "--environment", "Development");

        Assert.Equal(expectedMode, commandLine.Mode);
        Assert.Equal("samples/demo history.csv", commandLine.FilePath);
        Assert.Equal(["--Logging:LogLevel:Default=Debug", "--environment", "Development"], commandLine.HostArguments);
    }

    // RIGHT-BIC[E]P: a missing file is named, with an example. The next option is not a file
    [Theory]
    [InlineData("--import-history")]
    [InlineData("--import-history", "--environment", "Development")]
    [InlineData("--import-history", "--run-once")]
    public void TryParse_ImportWithoutFile_ExplainsTheOption(params string[] args)
    {
        Assert.Equal("--import-history needs the path of a file, for example: --import-history history.csv", ParseError(args));
    }

    // RIGHT-BIC[E]P: the removal names itself, in the spelling of the user
    [Fact]
    public void TryParse_RemovalWithoutFile_ExplainsTheOption()
    {
        Assert.Equal("--REMOVE-HISTORY needs the path of a file, for example: --REMOVE-HISTORY history.csv", ParseError("--REMOVE-HISTORY"));
    }

    // RIGHT-BI[C]EP: the Worker can do only one thing at a time, also if the same option appears twice
    [Theory]
    [InlineData("--run-once", "--import-history", "a.csv")]
    [InlineData("--import-history", "a.csv", "--remove-history", "a.csv")]
    [InlineData("--remove-history", "a.csv", "--once")]
    [InlineData("--once", "-1")]
    public void TryParse_SeveralModes_AreRejected(params string[] args)
    {
        Assert.Equal("Use only one of --run-once, --import-history, and --remove-history.", ParseError(args));
    }

    // RIGHT-BIC[E]P: a missing array is a programming error
    [Fact]
    public void TryParse_WithoutArguments_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => WorkerCommandLine.TryParse(null!, out _, out _));
    }
}
