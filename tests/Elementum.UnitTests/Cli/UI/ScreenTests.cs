using System.Net;
using Elementum.Cli.Config;
using Elementum.Cli.Exceptions;
using Elementum.Cli.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Elementum.UnitTests.Cli.UI;

[Collection(ConsoleCollection.Name)]
public sealed class ScreenTests : IDisposable
{
    /// <summary>A load that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly ConsoleCapture _console = new();
    private readonly FakeLogger<Screen> _logger = new();
    private readonly Screen _screen;

    public ScreenTests()
    {
        _screen = new Screen(new CliSettings(new Uri("http://localhost/"), "folder-of-the-logs"), _logger);
    }

    public void Dispose()
    {
        _screen.Dispose();
        _console.Dispose();
    }

    // [R]IGHT-BICEP: the message is visible while the data is loading, then the data
    [Fact]
    public async Task LoadAsync_ShowsMessageAndThenResult()
    {
        // Arrange
        var answer = new TaskCompletionSource<int>();

        // Act & Assert
        var load = _screen.LoadAsync("TITLE", "Loading data…", _ => answer.Task, Console.WriteLine);
        Assert.Contains("║ TITLE ", _console.Text);
        Assert.Contains("  Loading data…", _console.Text);

        _console.Clear();
        answer.SetResult(42);
        await load.WaitAsync(MaxWait);
        Assert.Equal($"42{Environment.NewLine}", _console.Text);
        Assert.Equal(0, _logger.Collector.Count);
    }

    // RIGHT-BIC[E]P: a late answer or a late error must never overwrite the view that is visible now
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadAsync_WhenOtherViewIsShownMeanwhile_DrawsNothingMore(bool fails)
    {
        // Arrange - this answer does not react to the cancellation
        var answer = new TaskCompletionSource<string>();
        var token = CancellationToken.None;
        var load = _screen.LoadAsync(
            "OLD VIEW",
            "Loading…",
            cancellationToken =>
            {
                token = cancellationToken;
                return answer.Task;
            },
            Console.WriteLine);

        // Act
        _screen.Show(() => Console.WriteLine("MENU"));
        _console.Clear();
        if (fails)
            answer.SetException(ApiRequestException.ForStatus(HttpStatusCode.BadGateway, null));
        else
            answer.SetResult("LATE ANSWER");
        await load.WaitAsync(MaxWait);

        // Assert
        Assert.True(token.IsCancellationRequested);
        Assert.Empty(_console.Text);
    }

    // RIGHT-BIC[E]P: reloading a view cancels the first request. Only the second answer is drawn
    [Fact]
    public async Task LoadAsync_WhenLoadedAgain_CancelsFirstLoadSilently()
    {
        // Act
        var first = _screen.LoadAsync("TITLE", "Loading…", WaitForeverAsync, Console.WriteLine);
        var second = _screen.LoadAsync("TITLE", "Loading…", _ => Task.FromResult("SECOND"), Console.WriteLine);
        await Task.WhenAll(first, second).WaitAsync(MaxWait);

        // Assert
        Assert.EndsWith($"SECOND{Environment.NewLine}", _console.Text);
        Assert.Equal(0, _logger.Collector.Count);

        static async Task<string> WaitForeverAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return "FIRST";
        }
    }

    // RIGHT-BIC[E]P: a failed request shows its message and the folder with the details
    [Fact]
    public async Task LoadAsync_WhenRequestFails_ShowsMessageAndLogFolder()
    {
        // Arrange
        var error = ApiRequestException.ForStatus(HttpStatusCode.TooManyRequests, null);

        // Act
        await _screen.LoadAsync<int>("TITLE", "Loading…", _ => throw error, Console.WriteLine).WaitAsync(MaxWait);

        // Assert
        Assert.Contains("  There were too many requests. Wait a moment and press [R].", _console.Text);
        Assert.Contains("  folder-of-the-logs", _console.Text);
        Assert.Equal((LogLevel.Warning, error), (_logger.LatestRecord.Level, _logger.LatestRecord.Exception));
        Assert.Contains("'TITLE'", _logger.LatestRecord.Message);
    }

    // RIGHT-BIC[E]P: unexpected errors, also while drawing, are logged. Their technical message is not shown
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoadAsync_WhenErrorIsUnexpected_ShowsGeneralMessage(bool whileLoading)
    {
        // Act
        await _screen.LoadAsync(
            "TITLE",
            "Loading…",
            _ => whileLoading ? throw new InvalidOperationException("technical") : Task.FromResult(0),
            _ => throw new InvalidOperationException("technical")).WaitAsync(MaxWait);

        // Assert
        Assert.Contains("  An unexpected error occurred. Please try again.", _console.Text);
        Assert.Contains("  folder-of-the-logs", _console.Text);
        Assert.DoesNotContain("technical", _console.Text);
        Assert.Equal((LogLevel.Error, "technical"), (_logger.LatestRecord.Level, _logger.LatestRecord.Exception?.Message));
    }

    // RIGHT-BIC[E]P: when the application ends, a running load is cancelled
    [Fact]
    public async Task Dispose_CancelsRunningLoad()
    {
        // Arrange
        var load = _screen.LoadAsync(
            "TITLE", "Loading…", async token => { await Task.Delay(Timeout.Infinite, token); return 0; }, Console.WriteLine);

        // Act
        _screen.Dispose();

        // Assert
        await load.WaitAsync(MaxWait);
        Assert.Equal(0, _logger.Collector.Count);
    }
}
